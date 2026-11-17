/*
 * loader.c —— 常驻加载器（被 autoinject 注入一次，之后按命令文件动态加载载荷）
 *
 * 工作方式：
 *   每 0.8 秒读 F:\ek_dump\cmd.txt
 *   内容变化且是存在的 dll 路径 → LoadLibraryW 它
 *
 * 命令文件示例（一行一个路径）：
 *   F:\ek_dump\payload20.dll
 *
 * 好处：换载荷不用重启游戏、不用重新注入 —— 我改 cmd.txt，你什么都不用做。
 * 日志：F:\ek_dump\loader.log
 */
#include <windows.h>
#include <stdio.h>
#include <string.h>

static void Log(const char* fmt, ...)
{
    FILE* f = fopen("F:\\ek_dump\\loader.log", "a");
    if(!f) return;
    SYSTEMTIME st; GetLocalTime(&st);
    fprintf(f, "[%02d:%02d:%02d] ", st.wHour, st.wMinute, st.wSecond);
    va_list ap; va_start(ap,fmt); vfprintf(f, fmt, ap); va_end(ap);
    fputc('\n', f);
    fclose(f);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    Log("=== loader alive in pid=%lu ===", GetCurrentProcessId());
    fflush(stdout);

    wchar_t last[512] = { 0 };
    int firstRound = 1;
    for(;;){
        wchar_t cur[512] = { 0 };
        HANDLE h = CreateFileW(L"F:\\ek_dump\\cmd.txt", GENERIC_READ,
                               FILE_SHARE_READ|FILE_SHARE_WRITE, NULL,
                               OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
        if(h != INVALID_HANDLE_VALUE){
            DWORD rd = 0;
            char buf[512] = { 0 };
            ReadFile(h, buf, sizeof(buf)-1, &rd, NULL);
            CloseHandle(h);
            /* 取第一行，去掉 \r\n */
            for(int i=0;i<rd;i++){
                if(buf[i]=='\r'||buf[i]=='\n'){ buf[i]=0; break; }
            }
            if(buf[0]){
                MultiByteToWideChar(CP_UTF8, 0, buf, -1, cur, 512);
            }
        }

        if(cur[0] && wcscmp(cur, last) != 0){
            wcscpy_s(last, 512, cur);
            if(GetFileAttributesW(cur) != INVALID_FILE_ATTRIBUTES){
                HMODULE m = LoadLibraryW(cur);
                Log("load %ls -> 0x%p  err=%lu", cur, m, m?0:GetLastError());
            } else {
                Log("skip %ls (file not found)", cur);
            }
        }
        if(firstRound){ firstRound = 0; Log("watching F:\\ek_dump\\cmd.txt"); }
        Sleep(800);
    }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason == DLL_PROCESS_ATTACH){
        DisableThreadLibraryCalls(hMod);
        HANDLE t = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
        if(t) CloseHandle(t);
    }
    return TRUE;
}
