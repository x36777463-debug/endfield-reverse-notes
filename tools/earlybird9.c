/*
 * earlybird9.c —— 早鸟句柄 + 等 GameAssembly.dll + 从内存 dump 出来
 *
 * 为什么要 dump：磁盘上的 GameAssembly.dll 很可能是加密的（Il2CppDumper 搜不到
 * MetadataRegistration），但游戏运行时内存里是解密后的镜像。
 * 我们有句柄 + 读权限，直接按 SizeOfImage 整块读出来，再用 fix_dump.py 转成
 * 正常 PE 文件，然后喂 Il2CppDumper。
 *
 * 输出：
 *   dump\GameAssembly_mem.bin   内存镜像（base 起 SizeOfImage 字节）
 *   dump\dump_info.txt          base / size / 时间
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <locale.h>

typedef LONG NTSTATUS;
typedef struct _PBI { PVOID R1; PVOID PebBaseAddress; PVOID R2[2]; ULONG_PTR UniqueProcessId; PVOID R3; } PBI;
typedef struct _USTR { USHORT Length; USHORT MaximumLength; PWSTR Buffer; } USTR;

#define PEB_LDR_OFFSET   0x18
#define LDR_LIST_OFFSET  0x10
#define LDR_DLLBASE      0x30
#define LDR_SIZEOFIMAGE  0x40
#define LDR_BASEDLLNAME  0x58

static DWORD FindPid(const wchar_t* exe)
{
    DWORD pid = 0;
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    PROCESSENTRY32W pe;
    if (snap == INVALID_HANDLE_VALUE) return 0;
    ZeroMemory(&pe, sizeof(pe)); pe.dwSize = sizeof(pe);
    if (Process32FirstW(snap, &pe)) { do { if (_wcsicmp(pe.szExeFile, exe) == 0) { pid = pe.th32ProcessID; break; } } while (Process32NextW(snap, &pe)); }
    CloseHandle(snap);
    return pid;
}
static BOOL Rd(HANDLE h, ULONGLONG a, void* b, SIZE_T n)
{ SIZE_T r = 0; return ReadProcessMemory(h, (LPCVOID)a, b, n, &r) && r == n; }

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout, NULL, _IONBF, 0);

    const wchar_t* target = (argc > 1) ? argv[1] : L"Endfield.exe";
    ULONGLONG t0 = GetTickCount64();
    wprintf(L"[*] target: %s\n[*] waiting... click START in the launcher\n\n", target);

    HANDLE hProc = NULL; DWORD pid = 0;
    for (;;) {
        DWORD p = FindPid(target);
        if (p) {
            for (int i = 0; i < 60 && !hProc; i++) {
                hProc = OpenProcess(PROCESS_ALL_ACCESS, FALSE, p);
                if (!hProc) hProc = OpenProcess(0x438, FALSE, p);
                if (!hProc) Sleep(1);
            }
            if (hProc) { pid = p; wprintf(L"[+] GOT HANDLE pid=%lu handle=0x%p t=%llu ms\n", pid, hProc, GetTickCount64()-t0); break; }
        }
        if (GetTickCount64() - t0 > 300000) { wprintf(L"[-] timeout\n"); return 2; }
        Sleep(1);
    }

    typedef NTSTATUS (NTAPI *pNtQIP)(HANDLE, ULONG, PVOID, ULONG, PULONG);
    pNtQIP NtQIP = (pNtQIP)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi, sizeof(pbi)); ULONG rr = 0;
    NtQIP(hProc, 0, &pbi, sizeof(pbi), &rr);
    ULONGLONG peb = (ULONGLONG)pbi.PebBaseAddress, ldr = 0;
    for (int i = 0; i < 240; i++) { ldr = 0; if (Rd(hProc, peb + PEB_LDR_OFFSET, &ldr, 8) && ldr) break; Sleep(250); }
    if (!ldr) { wprintf(L"[-] no Ldr\n"); return 4; }

    /* 等 GameAssembly.dll 出现 */
    ULONGLONG gaBase = 0, gaSize = 0;
    for (int round = 0; round < 240 && !gaBase; round++) {
        ULONGLONG head = ldr + LDR_LIST_OFFSET, cur = 0;
        if (Rd(hProc, head, &cur, 8)) {
            int n = 0;
            while (cur && cur != head && n++ < 600) {
                ULONGLONG db = 0, sz = 0; USTR nm; ZeroMemory(&nm, sizeof(nm));
                if (!Rd(hProc, cur + LDR_DLLBASE, &db, 8)) break;
                Rd(hProc, cur + LDR_SIZEOFIMAGE, &sz, 4);
                Rd(hProc, cur + LDR_BASEDLLNAME, &nm, sizeof(nm));
                WCHAR s[96] = { 0 };
                if (nm.Buffer && nm.Length) { USHORT L = nm.Length > 190 ? 190 : nm.Length; Rd(hProc, (ULONGLONG)nm.Buffer, s, L); }
                if (wcsstr(s, L"GameAssembly")) { gaBase = db; gaSize = sz; wprintf(L"[+] GameAssembly.dll base=0x%012llX size=0x%llX (%llu MB) t=%llu ms\n", db, sz, sz / 1048576, GetTickCount64()-t0); break; }
                if (!Rd(hProc, cur, &cur, 8)) break;
            }
        }
        if (!gaBase) { wprintf(L"[i] GameAssembly not loaded yet (round %d)\n", round); Sleep(500); }
    }
    if (!gaBase) { wprintf(L"[-] GameAssembly.dll never appeared\n"); return 5; }

    /* 等它稳定几秒（初始化/解密） */
    wprintf(L"[*] waiting 5s for it to settle...\n");
    Sleep(5000);

    /* dump */
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    const wchar_t* out = L"F:\\ek_dump\\GameAssembly_mem.bin";
    HANDLE f = CreateFileW(out, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) { wprintf(L"[-] cannot create output file err=%lu\n", GetLastError()); return 6; }

    const SIZE_T CHUNK = 0x100000;           /* 1MB */
    BYTE* buf = (BYTE*)malloc(CHUNK);
    ULONGLONG done = 0, fail = 0;
    ULONGLONG startT = GetTickCount64();
    while (done < gaSize) {
        SIZE_T want = (SIZE_T)min((ULONGLONG)CHUNK, gaSize - done);
        SIZE_T rd = 0;
        if (ReadProcessMemory(hProc, (LPCVOID)(gaBase + done), buf, want, &rd) && rd == want) {
            DWORD wr = 0; WriteFile(f, buf, (DWORD)want, &wr, NULL);
            done += want;
        } else {
            memset(buf, 0, want);
            DWORD wr = 0; WriteFile(f, buf, (DWORD)want, &wr, NULL);
            done += want; fail++;
        }
        if ((done % (32 * 1048576)) == 0)
            wprintf(L"  dumped %llu / %llu MB  (%.1fs)\n", done / 1048576, gaSize / 1048576,
                    (GetTickCount64() - startT) / 1000.0);
    }
    CloseHandle(f);
    free(buf);

    wprintf(L"\n[+] DUMP DONE: %ls\n", out);
    wprintf(L"    size=%llu MB  failed_chunks=%llu  base=0x%012llX\n", gaSize / 1048576, fail, gaBase);

    /* 写 info */
    HANDLE fi = CreateFileW(L"F:\\ek_dump\\dump_info.txt", GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (fi != INVALID_HANDLE_VALUE) {
        char line[256];
        int n = sprintf_s(line, sizeof(line), "base=0x%llX\r\nsizeofimage=0x%llX\r\npid=%lu\r\n", gaBase, gaSize, pid);
        DWORD wr = 0; WriteFile(fi, line, n, &wr, NULL); CloseHandle(fi);
    }

    wprintf(L"[i] 关掉游戏后，把这个目录告诉我：F:\\ek_dump\\\n");
    WaitForSingleObject(hProc, INFINITE);
    CloseHandle(hProc);
    return 0;
}
