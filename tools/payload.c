/*
 * payload.c —— 注入到游戏进程内部的第一版载荷（只证明"活着"）
 *
 * 在游戏进程内部运行的好处：自己读自己，不需要任何句柄，
 * ACE 关句柄也不影响我们。
 *
 * 第一版做的事情：
 *   1. 写 F:\ek_dump\payload_out.txt（心跳）
 *   2. 用 GetModuleHandle 拿 GameAssembly.dll 基址（进程内直接拿）
 *   3. 验证能不能读 MZ / PE
 *   4. 每 2 秒更新一次心跳（带 tick 计数），证明我们活过了 ACE 初始化
 *
 * 注意：不建窗口、不建线程以外的对象，尽量低调。
 */
#include <windows.h>
#include <stdio.h>

static FILE* g_log = NULL;
static void logf_(const char* fmt, ...)
{
    if(!g_log) return;
    va_list ap; va_start(ap, fmt);
    vfprintf(g_log, fmt, ap);
    va_end(ap);
    fflush(g_log);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    g_log = _wfopen(L"F:\\ek_dump\\payload_out.txt", L"w");
    if(!g_log) return 1;

    logf_("=== payload alive ===\n");
    logf_("pid=%lu  t=%llu ms\n", GetCurrentProcessId(), GetTickCount64());

    HMODULE ga = GetModuleHandleW(L"GameAssembly.dll");
    HMODULE up = GetModuleHandleW(L"unityplayer.dll");
    HMODULE eb = GetModuleHandleW(L"EndfieldBase.dll");
    logf_("GameAssembly = 0x%p\n", ga);
    logf_("unityplayer  = 0x%p\n", up);
    logf_("EndfieldBase = 0x%p\n", eb);

    if(ga){
        const unsigned char* p = (const unsigned char*)ga;
        logf_("GA head: %02X %02X %02X %02X  (4D 5A = MZ)\n", p[0],p[1],p[2],p[3]);
        /* PE 头基本校验 */
        DWORD lfanew = *(DWORD*)(p + 0x3C);
        logf_("e_lfanew = 0x%lX\n", lfanew);
        if(lfanew < 0x1000)
            logf_("PE sig   : %02X %02X %02X %02X (50 45 = PE)\n",
                  p[lfanew], p[lfanew+1], p[lfanew+2], p[lfanew+3]);
        /* 拿 il2cpp 导出：进程内可以直接 GetProcAddress */
        HMODULE h = LoadLibraryW(L"GameAssembly.dll");
        if(h){
            const char* names[] = {
                "il2cpp_domain_get","il2cpp_domain_get_assemblies",
                "il2cpp_assembly_get_image","il2cpp_class_from_name",
                "il2cpp_class_get_field_from_name","il2cpp_field_get_offset",
                "il2cpp_thread_attach","il2cpp_object_new","il2cpp_string_new",
                "il2cpp_gc_disable","il2cpp_image_get_class"
            };
            for(int i=0;i<(int)(sizeof(names)/sizeof(names[0]));i++){
                FARPROC f = GetProcAddress(h, names[i]);
                logf_("  %-34s %s 0x%p\n", names[i], f?"OK ":"MISS", f);
            }
        } else logf_("LoadLibraryW(GameAssembly) failed err=%lu\n", GetLastError());
    }

    /* 心跳：证明活过 ACE 初始化 */
    for(int i=0;i<600;i++){
        Sleep(2000);
        logf_("[beat %d] t=%llu ms alive=yes\n", i, GetTickCount64());
    }
    logf_("=== end ===\n");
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
