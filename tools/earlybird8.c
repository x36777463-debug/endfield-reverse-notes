/*
 * earlybird8.c —— 早鸟句柄 + 实时模块监控（新模块一出现就打印）
 *
 * 用途：确认这个游戏到底把引擎/IL2CPP 放在哪个模块里。
 *   Endfield 的 GameAssembly/UnityPlayer 可能被合并重命名成 EndfieldBase.dll，
 *   而且模块是分批加载的，所以需要"持续盯着看"。
 *
 * 用法：先跑它 → 点开始游戏 → 进大厅/加载场景时观察新增模块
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

typedef struct { ULONGLONG base; WCHAR name[96]; } SEEN;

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

    /* 等 Ldr */
    typedef NTSTATUS (NTAPI *pNtQIP)(HANDLE, ULONG, PVOID, ULONG, PULONG);
    pNtQIP NtQIP = (pNtQIP)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi, sizeof(pbi)); ULONG rr = 0;
    NtQIP(hProc, 0, &pbi, sizeof(pbi), &rr);
    ULONGLONG peb = (ULONGLONG)pbi.PebBaseAddress, ldr = 0;
    for (int i = 0; i < 240; i++) { ldr = 0; if (Rd(hProc, peb + PEB_LDR_OFFSET, &ldr, 8) && ldr) break; Sleep(250); }
    if (!ldr) { wprintf(L"[-] no Ldr\n"); return 4; }
    wprintf(L"[*] PEB=0x%llX Ldr=0x%llX\n\n", peb, ldr);

    static SEEN seen[1024];
    int nseen = 0;

    for (;;) {
        if (WaitForSingleObject(hProc, 0) == WAIT_OBJECT_0) { wprintf(L"[i] target exited\n"); break; }

        ULONGLONG head = ldr + LDR_LIST_OFFSET, cur = 0;
        if (!Rd(hProc, head, &cur, 8)) { Sleep(500); continue; }

        int total = 0, added = 0;
        while (cur && cur != head && total < 600) {
            ULONGLONG db = 0, sz = 0; USTR nm; ZeroMemory(&nm, sizeof(nm));
            if (!Rd(hProc, cur + LDR_DLLBASE, &db, 8)) break;
            Rd(hProc, cur + LDR_SIZEOFIMAGE, &sz, 4);
            Rd(hProc, cur + LDR_BASEDLLNAME, &nm, sizeof(nm));
            WCHAR s[96] = { 0 };
            if (nm.Buffer && nm.Length) { USHORT L = nm.Length > 190 ? 190 : nm.Length; Rd(hProc, (ULONGLONG)nm.Buffer, s, L); }

            BOOL dup = FALSE;
            for (int i = 0; i < nseen; i++) if (seen[i].base == db) { dup = TRUE; break; }
            if (!dup && nseen < 1024) {
                seen[nseen].base = db;
                wcsncpy_s(seen[nseen].name, 96, s, _TRUNCATE);
                nseen++;
                BYTE hd[2] = { 0 };
                BOOL mz = Rd(hProc, db, hd, 2) && hd[0] == 'M' && hd[1] == 'Z';
                wprintf(L"[+new] %-42s base=0x%012llX size=0x%08llX %s  t=%llu\n",
                        s, db, sz, mz ? L"MZ" : L"--", GetTickCount64() - t0);
                added++;
            }
            total++;
            if (!Rd(hProc, cur, &cur, 8)) break;
        }
        static ULONGLONG lastPrint = 0;
        if (added == 0 && GetTickCount64() - lastPrint > 10000) {
            lastPrint = GetTickCount64();
            wprintf(L"[stat] modules=%d  t=%llu ms\n", total, GetTickCount64() - t0);
        }
        Sleep(500);
    }

    wprintf(L"\n=== 最终模块数: %d ===\n", nseen);
    for (int i = 0; i < nseen; i++)
        wprintf(L"  %-42s 0x%012llX\n", seen[i].name, seen[i].base);

    CloseHandle(hProc);
    return 0;
}
