/*
 * payload20.c —— 被动抓地址表（不 hook、不改任何代码 → 零崩溃风险）
 *
 * 原理：我们在游戏进程内部，可以
 *   1) 枚举本进程所有线程
 *   2) 短暂 SuspendThread
 *   3) GetThreadContext 拿 RSP / RIP
 *   4) 直接读 [RSP, RSP+64KB] 这段栈内存（自己的进程，直接指针访问）
 *   5) 把落在 GameAssembly.dll 范围内的 qword 记下来（这些就是返回地址 = 函数地址）
 *   6) ResumeThread
 *
 * 完全不修改代码，不 hook，不会崩。拿到的是同一样东西：游戏函数地址表。
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

static FILE* fo = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

#define MAXHITS 8192
typedef struct { uint64_t addr; int count; } HIT;
static HIT g_hits[MAXHITS];
static int g_hitN = 0;
static uint64_t g_gaLo=0, g_gaHi=0;
static CRITICAL_SECTION g_cs;
static unsigned long long g_faults = 0;

static void Record(uint64_t a)
{
    if(a < g_gaLo || a >= g_gaHi) return;
    for(int k=0;k<g_hitN;k++){ if(g_hits[k].addr==a){ g_hits[k].count++; return; } }
    if(g_hitN < MAXHITS){ g_hits[g_hitN].addr=a; g_hits[g_hitN].count=1; g_hitN++; }
}

/* 扫一段栈，SEH 保护 */
static void ScanStack(uint64_t lo, uint64_t hi)
{
    if(hi <= lo) return;
    __try {
        uint64_t* p = (uint64_t*)lo;
        for(uint64_t a=lo; a+8<=hi; a+=8){
            uint64_t v = *p++;
            if(v >= g_gaLo && v < g_gaHi) Record(v);
        }
    } __except(EXCEPTION_EXECUTE_HANDLER) {
        g_faults++;
    }
}

static void SnapshotThreads(void)
{
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if(snap == INVALID_HANDLE_VALUE) return;
    THREADENTRY32 te; ZeroMemory(&te,sizeof(te)); te.dwSize=sizeof(te);
    DWORD me = GetCurrentThreadId();

    if(Thread32First(snap, &te)){
        do {
            if(te.th32OwnerProcessID != GetCurrentProcessId()) continue;
            if(te.th32ThreadID == me) continue;

            HANDLE h = OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_QUERY_INFORMATION,
                                  FALSE, te.th32ThreadID);
            if(!h) continue;
            if(SuspendThread(h) == (DWORD)-1){ CloseHandle(h); continue; }

            CONTEXT ctx; ZeroMemory(&ctx,sizeof(ctx));
            ctx.ContextFlags = CONTEXT_CONTROL;
            if(GetThreadContext(h, &ctx)){
                /* RIP 本身也是地址 */
                if(ctx.Rip >= g_gaLo && ctx.Rip < g_gaHi) Record(ctx.Rip);
                /* 栈：从 RSP 往上扫 64KB */
                uint64_t lo = ctx.Rsp;
                uint64_t hi = lo + 0x10000ULL;
                /* 确认可读范围（用 VirtualQuery 截断） */
                MEMORY_BASIC_INFORMATION mbi;
                if(VirtualQuery((LPCVOID)lo,&mbi,sizeof(mbi)) == sizeof(mbi)){
                    uint64_t regionEnd = (uint64_t)mbi.BaseAddress + mbi.RegionSize;
                    if(hi > regionEnd) hi = regionEnd;
                    if(mbi.State == MEM_COMMIT && !(mbi.Protect & (PAGE_NOACCESS|PAGE_GUARD)))
                        ScanStack(lo, hi);
                }
            }
            ResumeThread(h);
            CloseHandle(h);
        } while(Thread32Next(snap, &te));
    }
    CloseHandle(snap);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\addr_table.txt", "w");
    InitializeCriticalSection(&g_cs);

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(!hGA){ if(fo) fclose(fo); return 0; }
    {
        BYTE* b=(BYTE*)hGA;
        DWORD lf=*(DWORD*)(b+0x3C);
        DWORD soi=*(DWORD*)(b+lf+0x18+0x38);
        g_gaLo=(uint64_t)hGA; g_gaHi=(uint64_t)hGA+soi;
    }
    L("=== payload20 passive stack walker (no hook, no patch) ===\n");
    L("pid=%lu  GA=0x%p  range=[0x%llX, 0x%llX)\n",
      GetCurrentProcessId(), hGA, (unsigned long long)g_gaLo, (unsigned long long)g_gaHi);
    Sleep(0); L("[*] waiting 20s for world...\n");
    Sleep(20000);

    for(int round=0; round<40; round++){
        SnapshotThreads();
        if(round % 4 == 3)
            L("[walk] round=%d  addrs=%d  faults=%llu\n", round, g_hitN, g_faults);
        if(g_hitN > 1500) break;
        Sleep(500);
    }

    /* 按出现次数排序 */
    EnterCriticalSection(&g_cs);
    for(int i=0;i<g_hitN;i++){
        for(int j=i+1;j<g_hitN;j++){
            if(g_hits[j].count>g_hits[i].count){ HIT t=g_hits[i]; g_hits[i]=g_hits[j]; g_hits[j]=t; }
        }
    }
    L("\n=== captured %d addresses in GameAssembly ===\n", g_hitN);
    L("%-6s %-14s %-18s\n","#","rva","addr");
    for(int i=0;i<g_hitN;i++){
        L("%-6d 0x%08llX     0x%llX   count=%d\n",
          i, (unsigned long long)(g_hits[i].addr-g_gaLo),
          (unsigned long long)g_hits[i].addr, g_hits[i].count);
    }
    L("\n=== DONE hits=%d faults=%llu ===\n", g_hitN, g_faults);
    LeaveCriticalSection(&g_cs);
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
