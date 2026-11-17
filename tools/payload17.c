/*
 * payload17.c —— 进程内 Inline Hook 框架 + 实测验证
 *
 * 通用 hook API：
 *     hk_install(&hk, 目标地址, 我们的函数)
 *     hk_remove(&hk)
 *     调原函数：hk_call_original(&hk, 参数...)   —— 内部临时还原字节，调完再挂回
 *
 * 实现：把目标函数前 12 字节改成
 *     48 B8 <8字节>   mov rax, 我们的函数
 *     FF E0           jmp rax
 *   不需要指令长度反汇编器。
 *
 * 实测：hook kernel32!Sleep，统计调用次数 —— 能统计到就证明
 *       hook 在这个 ACE 保护的进程里完全有效。
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>

static FILE* fo = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

/* ---------------- 通用 inline hook ---------------- */
typedef struct {
    void* target;
    void* hookfn;
    BYTE  saved[12];
    BOOL  installed;
} HK;

static void WriteJmp(void* target, void* dest)
{
    BYTE patch[12];
    patch[0]=0x48; patch[1]=0xB8;
    *(uint64_t*)(patch+2) = (uint64_t)dest;
    patch[10]=0xFF; patch[11]=0xE0;
    DWORD old;
    if(!VirtualProtect(target,12,PAGE_EXECUTE_READWRITE,&old)) return;
    memcpy(target, patch, 12);
    VirtualProtect(target,12,old,&old);
    FlushInstructionCache(GetCurrentProcess(), target, 12);
}

static void RestoreBytes(HK* h)
{
    if(!h || !h->installed) return;
    DWORD old;
    if(!VirtualProtect(h->target,12,PAGE_EXECUTE_READWRITE,&old)) return;
    memcpy(h->target, h->saved, 12);
    VirtualProtect(h->target,12,old,&old);
    FlushInstructionCache(GetCurrentProcess(), h->target, 12);
}

BOOL hk_install(HK* h, void* target, void* hook)
{
    if(!h || !target || !hook) return FALSE;
    h->target = target;
    h->hookfn = hook;
    memcpy(h->saved, target, 12);
    h->installed = TRUE;
    WriteJmp(target, hook);
    return TRUE;
}

void hk_remove(HK* h)
{
    if(!h || !h->installed) return;
    RestoreBytes(h);
    h->installed = FALSE;
}

/* 调原函数：还原 → 调用 → 重新挂上 */
#define HK_CALL(hk, type, ...)                     \
    (RestoreBytes(hk),                             \
     ((type)(hk)->target)(__VA_ARGS__),            \
     WriteJmp((hk)->target, (void*)(hk)->hookfn))

/* ---------------- 实测：hook Sleep ---------------- */
static HK   g_hkSleep;
static void* g_hookfn = NULL;
static volatile LONG64 g_calls = 0;
static volatile LONG64 g_ms = 0;

typedef VOID (WINAPI *tSleep)(DWORD);

static VOID WINAPI MySleep(DWORD ms)
{
    InterlockedIncrement64(&g_calls);
    InterlockedAdd64(&g_ms, (LONG64)ms);

    RestoreBytes(&g_hkSleep);
    ((tSleep)g_hkSleep.target)(ms);
    WriteJmp(g_hkSleep.target, (void*)&MySleep);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = _wfopen(L"F:\\ek_dump\\hook_log.txt", L"w");

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    L("=== payload17 inline-hook framework ===\npid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);

    HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
    void* pSleep = (void*)GetProcAddress(k32, "Sleep");
    L("[*] Sleep @ 0x%p  head = %02X %02X %02X %02X\n", pSleep,
      ((BYTE*)pSleep)[0], ((BYTE*)pSleep)[1], ((BYTE*)pSleep)[2], ((BYTE*)pSleep)[3]);

    g_hkSleep.hookfn = (void*)&MySleep;
    if(hk_install(&g_hkSleep, pSleep, (void*)&MySleep))
        L("[+] hook installed on Sleep\n");
    else
        L("[-] hook install FAILED\n");

    L("[*] 每 2 秒报告一次（这个报告用的是 hook 之后的 Sleep）\n");
    for(int i=0;i<90;i++){
        Sleep(2000);
        L("[hook] t=%llus  Sleep调用=%lld  累计=%lld ms\n",
          (unsigned long long)(GetTickCount64()/1000),
          (long long)g_calls, (long long)g_ms);
    }

    hk_remove(&g_hkSleep);
    L("=== end, hook removed ===\n");
    if(fo){ fclose(fo); fo=NULL; }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason==DLL_PROCESS_ATTACH){ DisableThreadLibraryCalls(hMod);
        HANDLE t=CreateThread(NULL,0,Worker,NULL,0,NULL); if(t) CloseHandle(t); }
    return TRUE;
}
