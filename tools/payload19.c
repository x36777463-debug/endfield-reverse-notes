/*
 * payload19.c —— 线程安全版：hook QPC（完全替换，不还原字节）+ 正规栈回溯
 *
 * 上一版崩因：restore/repatch 在多线程下会撕裂代码 → 0xc0000005
 * 本版：
 *   1) QPC 直接**完全替换**：用 RDTSC 自己算，永不还原字节 → 无竞态
 *   2) 抓栈用 RtlCaptureStackBackTrace（安全，不需要手动扫栈）
 *   3) 日志用窄字符流（上一版中文乱码是这个原因）
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <intrin.h>

static FILE* fo = NULL;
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
static BOOL Install(HK* h, void* target, void* hook)
{
    if(!h||!target||!hook) return FALSE;
    h->target=target; h->hookfn=hook;
    memcpy(h->saved,target,12);
    h->installed=TRUE;
    WriteJmp(target,hook);
    return TRUE;
}

/* ---- 地址表 ---- */
#define MAXHITS 2048
typedef struct { uint64_t addr; int count; } HIT;
static HIT g_hits[MAXHITS];
static int g_hitN = 0;
static uint64_t g_gaLo=0, g_gaHi=0;
static volatile LONG g_busy = 0;
static CRITICAL_SECTION g_cs;

static void RecordFrames(void** f, USHORT n)
{
    for(USHORT i=0;i<n;i++){
        uint64_t a=(uint64_t)f[i];
        if(a < g_gaLo || a >= g_gaHi) continue;
        EnterCriticalSection(&g_cs);
        int found=0;
        for(int k=0;k<g_hitN;k++){ if(g_hits[k].addr==a){ g_hits[k].count++; found=1; break; } }
        if(!found && g_hitN<MAXHITS){ g_hits[g_hitN].addr=a; g_hits[g_hitN].count=1; g_hitN++; }
        LeaveCriticalSection(&g_cs);
    }
}

/* ---- QPC 完全替换：RDTSC 换算 ---- */
static volatile LONG64 g_qpcCalls = 0;
static double  g_tscPerQpc = 1.0;
static int64_t g_baseTsc = 0, g_baseQpc = 0;
static volatile LONG g_capture = 0;

typedef BOOL (WINAPI *tQPC)(LARGE_INTEGER*);

static BOOL WINAPI MyQPC(LARGE_INTEGER* li)
{
    int64_t now = (int64_t)__rdtsc();
    if(li) li->QuadPart = g_baseQpc + (LONGLONG)((double)(now - g_baseTsc) / g_tscPerQpc);

    LONG64 c = InterlockedIncrement64(&g_qpcCalls);

    /* 每秒最多抓一次栈，避免开销和竞态 */
    if(g_capture && (c & 0x3FF) == 0 && InterlockedCompareExchange(&g_busy,1,0)==0){
        void* frames[32];
        USHORT n = RtlCaptureStackBackTrace(0, 32, frames, NULL);
        RecordFrames(frames, n);
        InterlockedExchange(&g_busy,0);
    }
    return TRUE;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\hook_log.txt", "w");        /* 窄字符流，避免乱码 */
    InitializeCriticalSection(&g_cs);

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(hGA){
        BYTE* b=(BYTE*)hGA;
        DWORD lf=*(DWORD*)(b+0x3C);
        DWORD soi=*(DWORD*)(b+lf+0x38);
        g_gaLo=(uint64_t)hGA; g_gaHi=(uint64_t)hGA+soi;
    }
    L("=== payload19 (thread-safe) ===\npid=%lu GA=0x%p range=[0x%llX,0x%llX)\n",
      GetCurrentProcessId(), hGA, (unsigned long long)g_gaLo, (unsigned long long)g_gaHi);

    /* 校准 TSC */
    LARGE_INTEGER qf, q1, q2;
    QueryPerformanceFrequency(&qf);
    QueryPerformanceCounter(&q1);
    int64_t t1=(int64_t)__rdtsc();
    Sleep(120);
    int64_t t2=(int64_t)__rdtsc();
    QueryPerformanceCounter(&q2);
    double dq=(double)(q2.QuadPart-q1.QuadPart);
    if(dq > 0) g_tscPerQpc = (double)(t2-t1)/dq;
    g_baseTsc = t2; g_baseQpc = q2.QuadPart;
    L("[+] calibrate: qpcFreq=%lld  tscPerQpc=%.4f\n", (long long)qf.QuadPart, g_tscPerQpc);

    HMODULE k32=GetModuleHandleW(L"kernel32.dll");
    void* pQpc=(void*)GetProcAddress(k32,"QueryPerformanceCounter");
    L("[*] QPC @ 0x%p head=%02X %02X %02X\n", pQpc,
      ((BYTE*)pQpc)[0],((BYTE*)pQpc)[1],((BYTE*)pQpc)[2]);

    HK hk; ZeroMemory(&hk,sizeof(hk));
    if(Install(&hk, pQpc, (void*)&MyQPC)) L("[+] QPC replaced (no restore, no race)\n");
    else { L("[-] install failed\n"); if(fo){fclose(fo);fo=NULL;} return 0; }

    InterlockedExchange(&g_capture, 1);
    L("[*] 抓栈已开启，每 3 秒报告\n");

    for(int i=0;i<60;i++){
        Sleep(3000);
        L("[hook] t=%llus  QPC调用=%lld  地址数=%d\n",
          (unsigned long long)(GetTickCount64()/1000),
          (long long)g_qpcCalls, g_hitN);
        if(g_hitN > 200) break;
    }

    EnterCriticalSection(&g_cs);
    L("\n=== GameAssembly 内部地址（按次数）===\n");
    for(int i=0;i<g_hitN;i++){
        for(int j=i+1;j<g_hitN;j++){
            if(g_hits[j].count>g_hits[i].count){ HIT t=g_hits[i]; g_hits[i]=g_hits[j]; g_hits[j]=t; }
        }
    }
    for(int i=0;i<g_hitN && i<100;i++)
        L("  rva=0x%08llX  count=%-6d addr=0x%llX\n",
          (unsigned long long)(g_hits[i].addr-g_gaLo), g_hits[i].count,
          (unsigned long long)g_hits[i].addr);
    LeaveCriticalSection(&g_cs);

    L("=== end ===\n");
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
