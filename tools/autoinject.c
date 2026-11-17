/*
 * autoinject.c —— 常驻自动注入器
 *
 * 常驻后台，每 50ms 看一次 Endfield.exe：
 *   一出现就立刻注入 loader.dll（抢在 ACE 注册回调前的那 4 秒窗口内完成）
 *
 * 之后 loader.dll 会常驻在游戏进程里，通过命令文件动态加载新载荷，
 * 所以换功能不需要重启游戏、也不需要重新注入。
 *
 * 用法：直接运行（无需管理员），然后正常启动游戏即可。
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

static void Log(const char* fmt, ...)
{
    FILE* f = fopen("F:\\ek_dump\\autoinject.log", "a");
    if(!f) return;
    SYSTEMTIME st; GetLocalTime(&st);
    fprintf(f, "[%02d:%02d:%02d] ", st.wHour, st.wMinute, st.wSecond);
    va_list ap; va_start(ap,fmt); vfprintf(f, fmt, ap); va_end(ap);
    fputc('\n', f);
    fclose(f);
}

static BOOL Inject(DWORD pid, const wchar_t* dll)
{
    HANDLE h=NULL;
    for(int i=0;i<300 && !h;i++){
        h = OpenProcess(PROCESS_ALL_ACCESS, FALSE, pid);
        if(!h) h = OpenProcess(0x1F0FFF, FALSE, pid);
        if(!h) Sleep(5);
    }
    if(!h){ Log("  OpenProcess failed err=%lu", GetLastError()); return FALSE; }

    SIZE_T bytes = (wcslen(dll)+1)*sizeof(wchar_t);
    SIZE_T alloc = bytes + 0x100;
    LPVOID remote=NULL;
    for(int i=0;i<400 && !remote;i++){
        remote = VirtualAllocEx(h, NULL, alloc, MEM_COMMIT|MEM_RESERVE, PAGE_READWRITE);
        if(!remote) Sleep(10);
    }
    if(!remote){ Log("  VirtualAllocEx failed err=%lu", GetLastError()); CloseHandle(h); return FALSE; }

    BOOL ok = WriteProcessMemory(h, remote, dll, bytes, NULL);
    if(!ok){ Log("  WriteProcessMemory failed err=%lu", GetLastError()); CloseHandle(h); return FALSE; }

    FARPROC loadLib = GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "LoadLibraryW");
    HANDLE th = CreateRemoteThread(h, NULL, 0, (LPTHREAD_START_ROUTINE)loadLib, remote, 0, NULL);
    if(!th){ Log("  CreateRemoteThread failed err=%lu", GetLastError()); CloseHandle(h); return FALSE; }

    WaitForSingleObject(th, 8000);
    DWORD ec=0; GetExitCodeThread(th,&ec);
    CloseHandle(th); CloseHandle(h);
    Log("  injected pid=%lu -> LoadLibrary returned 0x%lX", pid, ec);
    return ec != 0;
}

int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout,NULL,_IONBF,0);
    CreateDirectoryW(L"F:\\ek_dump", NULL);

    const wchar_t* target = (argc>1)?argv[1]:L"Endfield.exe";
    const wchar_t* dll    = (argc>2)?argv[2]:L"F:\\ek_dump\\loader.dll";

    printf("[*] auto-inject 常驻中\n");
    printf("[*] target: %ls\n[*] payload: %ls\n", target, dll);
    printf("[*] 现在正常启动游戏即可；这个窗口可以最小化，别关。\n\n");
    Log("=== autoinject started, target=%ls dll=%ls", target, dll);

    DWORD lastPid = 0;
    for(;;){
        DWORD pid = FindPid(target);
        if(pid && pid != lastPid){
            lastPid = pid;
            printf("[+] 发现 %ls pid=%lu，注入中...\n", target, pid);
            Log("found pid=%lu", pid);
            if(Inject(pid, dll))
                printf("[OK] 注入成功，之后由 loader 接管（换功能不用重启游戏）\n");
            else
                printf("[-] 注入失败，等下次启动再试\n");
        }
        if(!pid && lastPid){
            Log("target exited (last pid=%lu)", lastPid);
            printf("[i] 游戏已退出，继续等待下次启动\n");
            lastPid = 0;
        }
        Sleep(50);
    }
    return 0;
}
