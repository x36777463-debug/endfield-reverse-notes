/*
 * earlyinject.c —— 在 ACE 起来之前（4 秒窗口内）把 payload.dll 注入进游戏
 *
 * 原理：
 *   游戏进程刚创建 ~3 秒内，ACE 驱动还没注册 ObRegisterCallbacks，
 *   这时候 OpenProcess(ALL_ACCESS) 是完整权限，
 *   VirtualAllocEx / WriteProcessMemory / CreateRemoteThread 全部可用。
 *
 *   注入成功后 payload.dll 在游戏进程内部运行 —— 自己读自己，不需要句柄，
 *   ACE 之后关句柄也影响不到它。
 *
 * 用法：先跑它 → 点启动器「开始游戏」
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>

static DWORD FindPid(const wchar_t* e)
{
    DWORD pid=0; HANDLE s=CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0); PROCESSENTRY32W pe;
    if(s==INVALID_HANDLE_VALUE) return 0;
    ZeroMemory(&pe,sizeof(pe)); pe.dwSize=sizeof(pe);
    if(Process32FirstW(s,&pe)){ do{ if(_wcsicmp(pe.szExeFile,e)==0){ pid=pe.th32ProcessID; break; } }while(Process32NextW(s,&pe)); }
    CloseHandle(s); return pid;
}

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout,NULL,_IONBF,0);

    const wchar_t* target = (argc>1)?argv[1]:L"Endfield.exe";
    const wchar_t* dll    = (argc>2)?argv[2]:L"F:\\ek_dump\\payload.dll";
    ULONGLONG t0=GetTickCount64();

    if(GetFileAttributesW(dll)==INVALID_FILE_ATTRIBUTES){
        wprintf(L"[-] DLL not found: %ls\n", dll); return 1;
    }
    wprintf(L"[*] target=%ls\n[*] dll=%ls\n[*] waiting (1ms poll)... click START now\n\n", target, dll);

    HANDLE h=NULL; DWORD pid=0;
    for(;;){
        DWORD p=FindPid(target);
        if(p){
            for(int i=0;i<200 && !h;i++){
                h=OpenProcess(PROCESS_ALL_ACCESS,FALSE,p);
                if(!h) h=OpenProcess(0x1F0FFF,FALSE,p);
                if(!h) Sleep(1);
            }
            if(h){ pid=p; break; }
        }
        if(GetTickCount64()-t0>300000){ wprintf(L"[-] timeout\n"); return 2; }
        Sleep(1);
    }
    wprintf(L"[+] HANDLE pid=%lu 0x%p t=%llu ms\n", pid, h, GetTickCount64()-t0);

    SIZE_T bytes = (wcslen(dll)+1)*sizeof(wchar_t);
    SIZE_T alloc = bytes + 0x100;

    /* 进程刚创建的头几百毫秒地址空间还没准备好，VirtualAllocEx 会 err=5，需要重试 */
    LPVOID remote = NULL;
    for(int i=0;i<400 && !remote;i++){
        remote = VirtualAllocEx(h, NULL, alloc, MEM_COMMIT|MEM_RESERVE, PAGE_READWRITE);
        if(!remote){
            if(i==0) wprintf(L"[i] VirtualAllocEx err=%lu, retrying...\n", GetLastError());
            Sleep(10);
        }
    }
    if(!remote){ wprintf(L"[-] VirtualAllocEx failed after retries err=%lu\n", GetLastError()); return 3; }
    wprintf(L"[+] VirtualAllocEx -> 0x%p t=%llu ms\n", remote, GetTickCount64()-t0);

    if(!WriteProcessMemory(h, remote, dll, bytes, NULL)){
        wprintf(L"[-] WriteProcessMemory failed err=%lu\n", GetLastError()); return 4;
    }
    wprintf(L"[+] WriteProcessMemory ok t=%llu\n", GetTickCount64()-t0);

    HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
    FARPROC loadLib = GetProcAddress(k32, "LoadLibraryW");

    HANDLE th = CreateRemoteThread(h, NULL, 0, (LPTHREAD_START_ROUTINE)loadLib, remote, 0, NULL);
    if(!th){ wprintf(L"[-] CreateRemoteThread failed err=%lu\n", GetLastError()); return 5; }
    wprintf(L"[+] CreateRemoteThread ok t=%llu\n", GetTickCount64()-t0);

    WaitForSingleObject(th, 10000);
    DWORD ec=0; GetExitCodeThread(th,&ec);
    wprintf(L"[+] LoadLibraryW returned 0x%lX (0=fail) t=%llu\n", ec, GetTickCount64()-t0);
    if(ec==0) wprintf(L"[!] 注入失败（LoadLibrary 返回 0）\n");
    else      wprintf(L"[OK] payload 已在游戏进程内运行\n");

    CloseHandle(th);
    CloseHandle(h);
    return 0;
}
