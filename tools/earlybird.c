/*
 * earlybird.c —— 早鸟句柄：在 ACE 注册回调之前把游戏句柄抢到手
 *
 * 原理
 * ----
 * ACE 的 ObRegisterCallbacks 只在"创建句柄"那一刻剥权限。
 * 游戏进程刚 CreateProcess 出来时，ACE 驱动还没加载/还没注册回调，
 * 这个窗口里 OpenProcess 拿到的句柄是**完整权限**，之后 ACE 再注册也拿不回去。
 *
 * 做法
 * ----
 *   1) 死循环轮询进程列表（1ms），一看到 Endfield.exe 立刻 OpenProcess
 *   2) 抢到了就一直持有（进程活着期间不关闭）
 *   3) 打印实测：能不能 ReadProcessMemory
 *
 * 用法
 * ----
 *   先运行它 → 再去启动器点"开始游戏"
 *
 * 编译（x64）:
 *   cl /nologo /O2 earlybird.c /link /OUT:earlybird.exe
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <string.h>
#include <locale.h>
#include <psapi.h>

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

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout, NULL, _IONBF, 0);   /* 关键：关掉缓冲，重定向到文件也能立刻看到 */
    setlocale(LC_ALL, ".UTF8");

    const wchar_t* target = (argc > 1) ? argv[1] : L"Endfield.exe";
    ULONGLONG t0 = GetTickCount64();

    wprintf(L"[*] target: %s\n", target);
    wprintf(L"[*] waiting for the process (1ms poll). Now click START in the launcher...\n\n");

    /* ---- 阶段1：等进程出现，一出现就抢 ---- */
    HANDLE hProc = NULL;
    DWORD  pid = 0;
    int    attempts = 0;

    ULONGLONG lastBeat = 0;
    int procsSeen = 0, endsSeen = 0;
    for (;;) {
        DWORD p = FindPid(target);
        {
            ULONGLONG now = GetTickCount64();
            if (now - lastBeat > 2000) {
                lastBeat = now;
                /* 心跳：顺便统计一次枚举结果 */
                procsSeen = 0; endsSeen = 0;
                HANDLE s2 = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (s2 != INVALID_HANDLE_VALUE) {
                    PROCESSENTRY32W q; ZeroMemory(&q, sizeof(q)); q.dwSize = sizeof(q);
                    if (Process32FirstW(s2, &q)) {
                        do { procsSeen++; if (wcsstr(q.szExeFile, L"ndfield") || wcsstr(q.szExeFile, L"Endfield")) endsSeen++; } while (Process32NextW(s2, &q));
                    }
                    CloseHandle(s2);
                }
                wprintf(L"[beat] t=%llu ms procs=%d endfield-ish=%d foundPid=%lu\n",
                        now - t0, procsSeen, endsSeen, p);
            }
        }
        if (p) {
            /* 进程刚出来，连开 40 次（有时候前几次会碰到还在初始化的瞬间） */
            for (int i = 0; i < 40 && !hProc; i++) {
                hProc = OpenProcess(PROCESS_ALL_ACCESS, FALSE, p);
                if (!hProc)
                    hProc = OpenProcess(PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION |
                                        PROCESS_QUERY_INFORMATION, FALSE, p);
                attempts++;
                if (!hProc) Sleep(1);
            }
            if (hProc) {
                pid = p;
                wprintf(L"[+] GOT HANDLE! pid=%lu  handle=0x%p  tries=%d  elapsed=%llu ms\n",
                        pid, hProc, attempts, GetTickCount64() - t0);
                break;
            } else {
                wprintf(L"[-] process up (pid=%lu) but OpenProcess failed err=%lu, retrying...\n",
                        p, GetLastError());
            }
        }
        if (GetTickCount64() - t0 > 300000) {   /* 5 分钟超时 */
            wprintf(L"[-] timeout: process never appeared\n");
            return 2;
        }
        Sleep(1);
    }

    /* ---- 阶段2：验证句柄真能用 ---- */
    wprintf(L"\n[*] verifying handle...\n");
    BYTE buf[16] = { 0 };
    SIZE_T rd = 0;
    BOOL ok = ReadProcessMemory(hProc, (LPCVOID)0x7FFE0000, buf, sizeof(buf), &rd);
    wprintf(L"    ReadProcessMemory(KUSER_SHARED_DATA) -> %s  rd=%llu err=%lu\n",
            ok ? L"OK" : L"FAIL", (unsigned long long)rd, GetLastError());
    if (ok)
        wprintf(L"    [OK] handle works\n");

    /* 试着读模块头（说明能读游戏内存了） */
    HMODULE mods[1024]; DWORD need = 0;
    if (EnumProcessModulesEx(hProc, mods, sizeof(mods), &need, LIST_MODULES_ALL)) {
        wprintf(L"    modules: %lu\n", (unsigned long)(need / sizeof(HMODULE)));
        for (DWORD i = 0; i < (DWORD)(need / sizeof(HMODULE)) && i < 8; i++) {
            wchar_t name[MAX_PATH] = { 0 };
            if (GetModuleBaseNameW(hProc, mods[i], name, MAX_PATH)) {
                BYTE hdr[2] = { 0 };
                BOOL r = ReadProcessMemory(hProc, mods[i], hdr, 2, &rd);
                wprintf(L"      %-28s base=%p  hdr=%02X%02X %s\n", name, mods[i], hdr[0], hdr[1],
                        (hdr[0] == 'M' && hdr[1] == 'Z') ? L"MZ" : L"");
            }
        }
    } else {
        wprintf(L"    EnumProcessModulesEx failed err=%lu (not fatal)\n", GetLastError());
    }

    wprintf(L"\n[+] handle held. DO NOT close this window. It exits when the game exits.\n");
    WaitForSingleObject(hProc, INFINITE);
    wprintf(L"[i] target exited, handle released.\n");
    CloseHandle(hProc);
    return 0;
}
