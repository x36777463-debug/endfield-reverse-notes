/*
 * payload18.c —— 「用 hook 换地址表」
 *
 * 思路：
 *   hook 掉每帧必被调用的 Windows API（QueryPerformanceCounter / Sleep），
 *   在回调里做两件事：
 *     1) 统计调用频率（证明我们在每帧执行）
 *     2) 抓一次调用栈回溯 —— 栈上的返回地址就是游戏自己的代码地址
 *        （GameAssembly.dll 里的函数地址，不用 dump 也能拿到）
 *
 * 输出：
 *   F:\ek_dump\hook_log.txt   频率统计
 *   F:\ek_dump\stack_hits.txt 抓到的 GameAssembly 内返回地址 + 出现次数
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>

static FILE* fo = NULL;
static FILE* fs = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

typedef struct { void* target; void* hookfn; BYTE saved[12]; BOOL installed; } HK;

static void WriteJmp(void* target, void* dest)
{
    BYTE p[12]; p[0]=0x48; p[1]=0xB8;
    *(uint64_t*)(p+2)=(uint64_t)dest; p[10]=0xFF; p[11]=0xE0;
    DWORD old;
    if(!VirtualProtect(target,12,PAGE_EXECUTE_READWRITE,&old)) return;
    memcpy(target,p,12);
    VirtualProtect(target,12,old,&old);
    FlushInstructionCache(GetCurrentProcess(),target,12);
}
static void Restore(HK* h)
{
    if(!h||!h->installed) return;
    DWORD old;
    if(!VirtualProtect(h->target,12,PAGE_EXECUTE_READWRITE,&old)) return;
    memcpy(h->target,h->saved,12);
    VirtualProtect(h->target,12,old,&old);
    FlushInstructionCache(GetCurrentProcess(),h->target,12);
}
static BOOL Install(HK* h, void* target, void* hook)
{
    if(!h||!target||!hook) return FALSE;
    h->target=target; h->hookfn=hook;
    memcpy(h->saved,target,12);
    h->installed=TRUE;
    WriteJmp(target,hook);
    return TRUE;
}

/* ---- 地址表：记录 GameAssembly 内的返回地址 ---- */
#define MAXHITS 4096
typedef struct { uint64_t addr; int count; } HIT;
static HIT g_hits[MAXHITS];
static int g_hitN = 0;
static CRITICAL_SECTION g_cs;
static uint64_t g_gaLo = 0, g_gaHi = 0;

static void RecordHit(uint64_t a)
{
    if(a < g_gaLo || a >= g_gaHi) return;
    EnterCriticalSection(&g_cs);
    for(int i=0;i<g_hitN;i++){
        if(g_hits[i].addr == a){ g_hits[i].count++; LeaveCriticalSection(&g_cs); return; }
    }
    if(g_hitN < MAXHITS){ g_hits[g_hitN].addr=a; g_hits[g_hitN].count=1; g_hitN++; }
    LeaveCriticalSection(&g_cs);
}

static void CaptureStack(void* frame0)
{
    /* 暴力扫栈：把当前栈范围内所有看起来像 GameAssembly 地址的 qword 都记下来 */
    CONTEXT ctx; ZeroMemory(&ctx, sizeof(ctx));
    RtlCaptureContext(&ctx);
    uint64_t* sp = (uint64_t*)ctx.Rsp;
    uint64_t  fp = ctx.Rbp;
    /* 只扫当前栈顶往下 8KB，足够覆盖调用链 */
    for(int i=0;i<1024;i++){
        uint64_t v = sp[i];
        if(v >= g_gaLo && v < g_gaHi) RecordHit(v);
    }
    (void)frame0; (void)fp;
}

/* ---- hook QueryPerformanceCounter ---- */
static HK g_hkQpc;
static volatile LONG64 g_qpcCalls = 0;
static volatile LONG g_capture = 0;
typedef BOOL (WINAPI *tQPC)(LARGE_INTEGER*);

static BOOL WINAPI MyQPC(LARGE_INTEGER* li)
{
    InterlockedIncrement64(&g_qpcCalls);
    if(InterlockedCompareExchange(&g_capture, 0, 1) == 1){
        CaptureStack(_ReturnAddress());
    }
    Restore(&g_hkQpc);
    BOOL r = ((tQPC)g_hkQpc.target)(li);
    WriteJmp(g_hkQpc.target, (void*)&MyQPC);
    return r;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = _wfopen(L"F:\\ek_dump\\hook_log.txt", L"w");
    fs = _wfopen(L"F:\\ek_dump\\stack_hits.txt", L"w");
    InitializeCriticalSection(&g_cs);

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(hGA){
        /* 用 PE 头算 GameAssembly 的范围 */
        BYTE* b=(BYTE*)hGA;
        DWORD lfanew=*(DWORD*)(b+0x3C);
        DWORD sizeOfImage=*(DWORD*)(b+lfanew+0x18+0x38);
        g_gaLo=(uint64_t)hGA;
        g_gaHi=(uint64_t)hGA+sizeOfImage;
    }
    L("=== payload18 hook->address-table ===\npid=%lu GA=0x%p range=[0x%llX,0x%llX)\n",
      GetCurrentProcessId(), hGA, (unsigned long long)g_gaLo, (unsigned long long)g_gaHi);

    HMODULE k32=GetModuleHandleW(L"kernel32.dll");
    void* pQpc=(void*)GetProcAddress(k32,"QueryPerformanceCounter");
    L("[*] QueryPerformanceCounter @ 0x%p head=%02X %02X %02X %02X\n", pQpc,
      ((BYTE*)pQpc)[0],((BYTE*)pQpc)[1],((BYTE*)pQpc)[2],((BYTE*)pQpc)[3]);

    if(Install(&g_hkQpc, pQpc, (void*)&MyQPC)) L("[+] QPC hook installed\n");
    else L("[-] QPC hook failed\n");

    L("[*] 每 3 秒报告；前 10 次 QPC 调用会抓栈\n");
    for(int i=0;i<100;i++){
        Sleep(3000);
        LONG64 c = g_qpcCalls;
        L("[hook] t=%llus  QPC调用=%lld  （约 %lld 次/秒）  已记录地址=%d\n",
          (unsigned long long)(GetTickCount64()/1000), (long long)c, (long long)(c/3), g_hitN);
        /* 前 10 秒内持续抓 */
        if(i < 3) InterlockedExchange(&g_capture, 1);
    }

    /* 导出地址表 */
    EnterCriticalSection(&g_cs);
    for(int i=0;i<g_hitN;i++){
        for(int j=i+1;j<g_hitN;j++){
            if(g_hits[j].count > g_hits[i].count){ HIT t=g_hits[i]; g_hits[i]=g_hits[j]; g_hits[j]=t; }
        }
    }
    L("\n=== 抓到 %d 个 GameAssembly 内部地址（按出现次数排序，前 80）===\n", g_hitN);
    for(int i=0;i<g_hitN && i<80;i++){
        uint64_t rva = g_hits[i].addr - g_gaLo;
        fprintf(fs, "0x%llX  rva=0x%llX  count=%d\n",
                (unsigned long long)g_hits[i].addr, (unsigned long long)rva, g_hits[i].count);
        L("  addr=0x%llX  rva=0x%llX  count=%d\n",
          (unsigned long long)g_hits[i].addr, (unsigned long long)rva, g_hits[i].count);
    }
    LeaveCriticalSection(&g_cs);

    Restore(&g_hkQpc);
    L("=== end ===\n");
    if(fo){ fclose(fo); fo=NULL; }
    if(fs){ fclose(fs); fs=NULL; }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason==DLL_PROCESS_ATTACH){ DisableThreadLibraryCalls(hMod);
        HANDLE t=CreateThread(NULL,0,Worker,NULL,0,NULL); if(t) CloseHandle(t); }
    return TRUE;
}
