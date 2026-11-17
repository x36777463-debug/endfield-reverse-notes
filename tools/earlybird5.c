/*
 * earlybird5.c —— 早鸟句柄 + PEB 模块遍历 + 实测读内存
 *
 * 流程：
 *   1) 1ms 轮询等 Endfield.exe，一出现立刻 OpenProcess（抢在 ACE 注册回调前）
 *   2) 用 NtQueryInformationProcess 拿 PEB → 遍历 InLoadOrderModuleList
 *      （EnumProcessModulesEx 会被 ACE 挡，PEB 是纯内存读，挡不住）
 *   3) 打印每个模块的 base / 是否 MZ，重点标出 GameAssembly.dll / UnityPlayer.dll
 *   4) 一直持有句柄，直到游戏退出
 *
 * 编译： build_earlybird5.bat
 * 用法： 先跑它，再去启动器点"开始游戏"
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <locale.h>

typedef LONG NTSTATUS;
typedef struct _PBI {
    PVOID Reserved1;
    PVOID PebBaseAddress;
    PVOID Reserved2[2];
    ULONG_PTR UniqueProcessId;
    PVOID Reserved3;
} PBI;

typedef struct _USTR {
    USHORT Length;
    USHORT MaximumLength;
    PWSTR  Buffer;
} USTR;

/* x64 PEB / LDR 偏移（Win10/11 稳定） */
#define PEB_LDR_OFFSET      0x18
#define LDR_LIST_OFFSET     0x10
#define LDR_DLLBASE         0x30
#define LDR_SIZEOFIMAGE     0x40
#define LDR_BASEDLLNAME     0x58

static DWORD FindPid(const wchar_t* exe)
{
    DWORD pid = 0;
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    PROCESSENTRY32W pe;
    if (snap == INVALID_HANDLE_VALUE) return 0;
    ZeroMemory(&pe, sizeof(pe));
    pe.dwSize = sizeof(pe);
    if (Process32FirstW(snap, &pe)) {
        do {
            if (_wcsicmp(pe.szExeFile, exe) == 0) { pid = pe.th32ProcessID; break; }
        } while (Process32NextW(snap, &pe));
    }
    CloseHandle(snap);
    return pid;
}

static BOOL Rd(HANDLE h, ULONGLONG addr, void* buf, SIZE_T n)
{
    SIZE_T rd = 0;
    return ReadProcessMemory(h, (LPCVOID)addr, buf, n, &rd) && rd == n;
}

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout, NULL, _IONBF, 0);

    const wchar_t* target = (argc > 1) ? argv[1] : L"Endfield.exe";
    ULONGLONG t0 = GetTickCount64();

    wprintf(L"[*] target: %s\n", target);
    wprintf(L"[*] waiting for the process (1ms poll). Now click START in the launcher...\n\n");

    HANDLE hProc = NULL;
    DWORD  pid = 0;
    ULONGLONG lastBeat = 0;

    for (;;) {
        DWORD p = FindPid(target);
        if (p) {
            for (int i = 0; i < 60 && !hProc; i++) {
                hProc = OpenProcess(PROCESS_ALL_ACCESS, FALSE, p);
                if (!hProc)
                    hProc = OpenProcess(PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION |
                                        PROCESS_QUERY_INFORMATION, FALSE, p);
                if (!hProc) Sleep(1);
            }
            if (hProc) {
                pid = p;
                wprintf(L"[+] GOT HANDLE! pid=%lu handle=0x%p elapsed=%llu ms\n",
                        pid, hProc, GetTickCount64() - t0);
                break;
            }
        }
        {
            ULONGLONG now = GetTickCount64();
            if (now - lastBeat > 3000) {
                lastBeat = now;
                wprintf(L"[beat] t=%llu ms waiting...\n", now - t0);
            }
        }
        if (GetTickCount64() - t0 > 300000) { wprintf(L"[-] timeout\n"); return 2; }
        Sleep(1);
    }

    /* ---------- 1) 验证基本读 ---------- */
    BYTE tmp[16];
    wprintf(L"\n[*] read test (KUSER_SHARED_DATA): %s\n",
            Rd(hProc, 0x7FFE0000ULL, tmp, 16) ? L"OK" : L"FAIL");

    /* ---------- 2) 拿 PEB ---------- */
    typedef NTSTATUS (NTAPI *pNtQIP)(HANDLE, ULONG, PVOID, ULONG, PULONG);
    pNtQIP NtQIP = (pNtQIP)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi, sizeof(pbi));
    ULONG ret = 0;
    NTSTATUS st = NtQIP(hProc, 0, &pbi, sizeof(pbi), &ret);
    wprintf(L"[*] NtQueryInformationProcess -> 0x%lX  PEB=0x%p\n", (unsigned long)st, pbi.PebBaseAddress);
    if (!pbi.PebBaseAddress) { wprintf(L"[-] no PEB\n"); return 3; }

    ULONGLONG peb = (ULONGLONG)pbi.PebBaseAddress;
    ULONGLONG ldr = 0;

    /* 进程刚出生时 PEB->Ldr 还是 0（加载器没初始化完），句柄本身有效，等它填好即可 */
    for (int wait_i = 0; wait_i < 120; wait_i++) {
        ldr = 0;
        if (Rd(hProc, peb + PEB_LDR_OFFSET, &ldr, 8) && ldr) break;
        if (wait_i % 4 == 0)
            wprintf(L"[i] Ldr not ready yet (t=%llu ms), waiting...\n", GetTickCount64() - t0);
        Sleep(250);
    }
    if (!ldr) { wprintf(L"[-] PEB->Ldr still 0 after 30s\n"); return 4; }
    wprintf(L"[*] PEB->Ldr = 0x%llX  (ready in %llu ms)\n", ldr, GetTickCount64() - t0);

    ULONGLONG listHead = ldr + LDR_LIST_OFFSET;
    ULONGLONG cur = 0;
    if (!Rd(hProc, listHead, &cur, 8)) { wprintf(L"[-] read Ldr list failed\n"); return 5; }

    /* ---- 等关键模块加载进来（游戏启动要好几秒）---- */
    {
        int tryn = 0;
        for (;;) {
            ULONGLONG head = ldr + LDR_LIST_OFFSET, c = 0, tot = 0, ga = 0;
            int cnt = 0;
            if (!Rd(hProc, head, &c, 8)) { Sleep(300); continue; }
            while (c && c != head && cnt++ < 400) {
                ULONGLONG db = 0; USTR nm; ZeroMemory(&nm, sizeof(nm));
                if (!Rd(hProc, c + LDR_DLLBASE, &db, 8)) break;
                Rd(hProc, c + LDR_BASEDLLNAME, &nm, sizeof(nm));
                wchar_t s[128] = { 0 };
                if (nm.Buffer && nm.Length) { USHORT L = nm.Length > 254 ? 254 : nm.Length; Rd(hProc, (ULONGLONG)nm.Buffer, s, L); }
                tot++;
                if (wcsstr(s, L"GameAssembly") || wcsstr(s, L"UnityPlayer") || wcsstr(s, L"EndfieldBase")) ga++;
                if (!Rd(hProc, c, &c, 8)) break;
            }
            tryn++;
            if (tryn % 4 == 1)
                wprintf(L"[i] modules=%llu key=%llu (t=%llu ms)\n", tot, ga, GetTickCount64() - t0);
            if (ga > 0 && tot > 60) break;
            if (tryn > 120) { wprintf(L"[!] 60s 后仍未看到关键模块，继续打印已有列表\n"); break; }
            Sleep(500);
        }
    }

    wprintf(L"\n=== module list (PEB walk) ===\n");
    int n = 0;
    ULONGLONG gaBase = 0, upBase = 0, exeBase = 0;
    while (cur && cur != listHead && n < 200) {
        ULONGLONG dllBase = 0, sizeImg = 0;
        USTR name; ZeroMemory(&name, sizeof(name));

        if (!Rd(hProc, cur + LDR_DLLBASE, &dllBase, 8)) break;
        Rd(hProc, cur + LDR_SIZEOFIMAGE, &sizeImg, 4);
        Rd(hProc, cur + LDR_BASEDLLNAME, &name, sizeof(name));

        wchar_t nm[128] = { 0 };
        if (name.Buffer && name.Length) {
            USHORT len = name.Length > 254 ? 254 : name.Length;
            Rd(hProc, (ULONGLONG)name.Buffer, nm, len);
        }

        BYTE hdr[2] = { 0 };
        BOOL mz = Rd(hProc, dllBase, hdr, 2) && hdr[0] == 'M' && hdr[1] == 'Z';

        if (n < 25 || wcsstr(nm, L"GameAssembly") || wcsstr(nm, L"UnityPlayer") || wcsstr(nm, L"Endfield"))
            wprintf(L"  %-28s base=0x%012llX size=0x%08llX %s\n",
                    nm, dllBase, sizeImg, mz ? L"MZ" : L"--");

        if (wcsstr(nm, L"GameAssembly")) gaBase = dllBase;
        if (wcsstr(nm, L"UnityPlayer"))  upBase = dllBase;
        if (wcsstr(nm, L"Endfield.exe")) exeBase = dllBase;

        if (!Rd(hProc, cur, &cur, 8)) break;
        n++;
    }

    wprintf(L"\n=== KEY BASES ===\n");
    wprintf(L"  Endfield.exe     = 0x%012llX\n", exeBase);
    wprintf(L"  GameAssembly.dll = 0x%012llX\n", gaBase);
    wprintf(L"  UnityPlayer.dll  = 0x%012llX\n", upBase);

    if (gaBase) {
        BYTE dos[64] = { 0 };
        if (Rd(hProc, gaBase, dos, sizeof(dos)))
            wprintf(L"  GameAssembly MZ  = %02X %02X %02X %02X  %s\n", dos[0], dos[1], dos[2], dos[3],
                    (dos[0] == 'M' && dos[1] == 'Z') ? L"OK" : L"BAD");
        DWORD lfanew = 0; ULONGLONG nt = 0; BYTE sig[4] = { 0 };
        Rd(hProc, gaBase + 0x3C, &lfanew, 4);
        nt = gaBase + lfanew;
        if (Rd(hProc, nt, sig, 4))
            wprintf(L"  PE signature     = %02X %02X %02X %02X  %s\n", sig[0], sig[1], sig[2], sig[3],
                    (sig[0] == 'P' && sig[1] == 'E') ? L"OK" : L"BAD");
    }

    wprintf(L"\n[+] handle held. DO NOT close this window. It exits when the game exits.\n");
    wprintf(L"[i] 把上面 KEY BASES 那几行发我。\n");

    WaitForSingleObject(hProc, INFINITE);
    wprintf(L"[i] target exited.\n");
    CloseHandle(hProc);
    return 0;
}
