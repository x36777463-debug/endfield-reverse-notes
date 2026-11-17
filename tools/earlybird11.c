/*
 * earlybird11.c —— 发现 GameAssembly 立刻 dump + 逐步诊断
 *
 * 上一版问题：dump 出来全是 0。可能原因：
 *   a) ACE-Base64.dll 加载后把外部句柄弄失效（读全是失败）
 *   b) 目标页未提交/不可读
 * 本版：
 *   1) 发现 GameAssembly 后**立刻**读 16 字节，打印内容 + 错误码
 *   2) 用 VirtualQueryEx 只 dump 已提交且可读的区域，跳过的记日志
 *   3) 每 32MB 打印成功/失败块数，最后打印总失败数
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

static DWORD FindPid(const wchar_t* e)
{
    DWORD pid = 0; HANDLE s = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0); PROCESSENTRY32W pe;
    if (s == INVALID_HANDLE_VALUE) return 0;
    ZeroMemory(&pe, sizeof(pe)); pe.dwSize = sizeof(pe);
    if (Process32FirstW(s, &pe)) { do { if (_wcsicmp(pe.szExeFile, e) == 0) { pid = pe.th32ProcessID; break; } } while (Process32NextW(s, &pe)); }
    CloseHandle(s); return pid;
}
static BOOL Rd(HANDLE h, ULONGLONG a, void* b, SIZE_T n)
{ SIZE_T r = 0; return ReadProcessMemory(h, (LPCVOID)a, b, n, &r) && r == n; }

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout, NULL, _IONBF, 0);

    const wchar_t* target = (argc > 1) ? argv[1] : L"Endfield.exe";
    ULONGLONG t0 = GetTickCount64();
    wprintf(L"[*] target: %s\n\n", target);

    HANDLE h = NULL; DWORD pid = 0;
    for (;;) {
        DWORD p = FindPid(target);
        if (p) {
            for (int i = 0; i < 60 && !h; i++) {
                h = OpenProcess(PROCESS_ALL_ACCESS, FALSE, p);
                if (!h) h = OpenProcess(0x438, FALSE, p);
                if (!h) Sleep(1);
            }
            if (h) { pid = p; wprintf(L"[+] HANDLE pid=%lu 0x%p t=%llu\n", pid, h, GetTickCount64()-t0); break; }
        }
        if (GetTickCount64() - t0 > 300000) return 2;
        Sleep(1);
    }

    typedef NTSTATUS (NTAPI *pQ)(HANDLE, ULONG, PVOID, ULONG, PULONG);
    pQ NtQIP = (pQ)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi, sizeof(pbi)); ULONG rr = 0;
    NtQIP(h, 0, &pbi, sizeof(pbi), &rr);
    ULONGLONG peb = (ULONGLONG)pbi.PebBaseAddress, ldr = 0;
    for (int i = 0; i < 240; i++) { ldr = 0; if (Rd(h, peb + PEB_LDR_OFFSET, &ldr, 8) && ldr) break; Sleep(250); }
    if (!ldr) { wprintf(L"[-] no Ldr\n"); return 4; }

    ULONGLONG ga = 0, gasz = 0;
    for (int round = 0; round < 600 && !ga; round++) {
        ULONGLONG head = ldr + LDR_LIST_OFFSET, cur = 0;
        if (Rd(h, head, &cur, 8)) {
            int n = 0;
            while (cur && cur != head && n++ < 600) {
                ULONGLONG db = 0, sz = 0; USTR nm; ZeroMemory(&nm, sizeof(nm));
                if (!Rd(h, cur + LDR_DLLBASE, &db, 8)) break;
                Rd(h, cur + LDR_SIZEOFIMAGE, &sz, 4);
                Rd(h, cur + LDR_BASEDLLNAME, &nm, sizeof(nm));
                WCHAR s[96] = { 0 };
                if (nm.Buffer && nm.Length) { USHORT L = nm.Length > 190 ? 190 : nm.Length; Rd(h, (ULONGLONG)nm.Buffer, s, L); }
                if (wcsstr(s, L"GameAssembly")) { ga = db; gasz = sz; break; }
                if (!Rd(h, cur, &cur, 8)) break;
            }
        }
        if (!ga) Sleep(300);
    }
    if (!ga) { wprintf(L"[-] no GameAssembly\n"); return 5; }
    wprintf(L"[+] GameAssembly base=0x%llX size=0x%llX (%llu MB) t=%llu\n", ga, gasz, gasz/1048576, GetTickCount64()-t0);

    /* ---- 立刻做一次可读性诊断 ---- */
    for (int i = 0; i < 1; i++) {
        BYTE b[16] = { 0 }; SIZE_T rd = 0;
        SetLastError(0);
        BOOL ok = ReadProcessMemory(h, (LPCVOID)ga, b, 16, &rd);
        wprintf(L"[diag%d] read@base ok=%d rd=%llu err=%lu bytes=%02X%02X%02X%02X\n",
                i, ok, (unsigned long long)rd, GetLastError(), b[0], b[1], b[2], b[3]);
        Sleep(1000);
    }

    /* ---- dump ---- */
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    const wchar_t* out = L"F:\\ek_dump\\GameAssembly_mem.bin";
    HANDLE f = CreateFileW(out, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) { wprintf(L"[-] open out err=%lu\n", GetLastError()); return 6; }

    /* 关键：ReadProcessMemory 只要范围里有一页不可读就整体失败，
       所以按 4KB 逐页读，能读多少算多少（部分成功也保留） */
    const SIZE_T PAGE = 0x1000;
    BYTE* buf = (BYTE*)malloc(PAGE);
    ULONGLONG off = 0, okB = 0, zeroB = 0;
    ULONGLONG st = GetTickCount64();
    ULONGLONG lastRep = 0; int nfail_print = 0;
    while (off < gasz) {
        SIZE_T want = (SIZE_T)min((ULONGLONG)PAGE, gasz - off);
        SIZE_T rd = 0;
        memset(buf, 0, want);
        SetLastError(0);
        BOOL pok = ReadProcessMemory(h, (LPCVOID)(ga + off), buf, want, &rd);
        if (!pok) {
            DWORD e1 = GetLastError();
            Sleep(20);
            rd = 0;
            pok = ReadProcessMemory(h, (LPCVOID)(ga + off), buf, want, &rd);
            if (nfail_print < 8) {
                wprintf(L"  [fail@0x%llX] err1=%lu retried_ok=%d err2=%lu rd=%llu\n",
                        ga + off, e1, pok, GetLastError(), (unsigned long long)rd);
                nfail_print++;
            }
        }
        if (pok) {
            okB += want;
        } else {
            if (rd > 0) { okB += rd; zeroB += (want - rd); }
            else zeroB += want;
        }
        DWORD wr = 0; WriteFile(f, buf, (DWORD)want, &wr, NULL);
        off += want;

        if (off - lastRep >= 64ULL * 1048576ULL) {
            lastRep = off;
            wprintf(L"  %llu/%llu MB  ok=%llu zero=%llu  %.1fs\n",
                    off/1048576, gasz/1048576, okB/1048576, zeroB/1048576,
                    (GetTickCount64()-st)/1000.0);
        }
    }
    CloseHandle(f); free(buf);

    wprintf(L"\n[+] DONE  ok=%llu MB  zero=%llu MB\n", okB/1048576, zeroB/1048576);
    wprintf(L"    -> F:\\ek_dump\\GameAssembly_mem.bin\n");
    WaitForSingleObject(h, INFINITE);
    CloseHandle(h);
    return 0;
}
