/*
 * payload22.c —— 把返回地址解析成「可 hook 的函数地址」
 *
 * 输入：线程栈上的返回地址（payload20/21 抓到的那些）
 * 输出：每个返回地址
 *    - callee_rva   : 往前找 E8 rel32 算出的被调函数地址（可直接 hook）
 *    - caller_rva   : 往前找函数序言得到的调用者函数入口（也可 hook）
 *    - section      : text / il2cpp / rdata / data
 *    - count        : 出现次数（越高越热）
 *
 * 输出文件：F:\ek_dump\hookable.txt
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

static FILE* fo = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static uint64_t g_gaLo=0, g_gaHi=0;
static uint64_t g_textLo=0, g_textHi=0, g_il2Lo=0, g_il2Hi=0;

/* 段分类 */
static const char* Sect(uint64_t a)
{
    if(a>=g_textLo && a<g_textHi) return "text";
    if(a>=g_il2Lo  && a<g_il2Hi ) return "il2cpp";
    return "other";
}

/* 从 ret 地址往前找 call rel32，返回被调地址（0=没找到） */
static uint64_t FindCallee(uint64_t ret)
{
    const BYTE* p = (const BYTE*)ret;
    for(int back=2; back<=16; back++){
        const BYTE* q = p - back;
        if(q[0] == 0xE8){
            int32_t rel = *(const int32_t*)(q+1);
            uint64_t target = (uint64_t)(q+5) + (int64_t)rel;
            if(target >= g_gaLo && target < g_gaHi) return target;
        }
        if(q[0] == 0xFF && q[1] == 0x15){          /* call [rip+disp32] —— 间接调用，跳过 */
            return 0;
        }
    }
    return 0;
}

/* 往前找函数序言 → 函数入口（启发式） */
static uint64_t FindFuncStart(uint64_t addr)
{
    const BYTE* p = (const BYTE*)addr;
    for(int back=1; back<=2048; back++){
        const BYTE* q = p - back;
        if(q < (const BYTE*)g_gaLo) break;
        /* 常见 x64 序言 */
        if(q[0]==0x48 && q[1]==0x83 && q[2]==0xEC) return (uint64_t)q;   /* sub rsp, imm8 */
        if(q[0]==0x48 && q[1]==0x81 && q[2]==0xEC) return (uint64_t)q;   /* sub rsp, imm32 */
        if(q[0]==0x48 && q[1]==0x89 && q[2]==0x5C && q[3]==0x24) return (uint64_t)q; /* mov [rsp+x],rbx */
        if(q[0]==0x48 && q[1]==0x89 && q[2]==0x4C && q[3]==0x24) return (uint64_t)q;
        if(q[0]==0x40 && q[1]==0x53) return (uint64_t)q;                 /* push rbx */
        if(q[0]==0x40 && q[1]==0x55) return (uint64_t)q;                 /* push rbp */
        if(q[0]==0x40 && q[1]==0x56) return (uint64_t)q;
        if(q[0]==0x40 && q[1]==0x57) return (uint64_t)q;
        if(q[0]==0x55 && q[1]==0x48 && q[2]==0x8B && q[3]==0xEC) return (uint64_t)q; /* push rbp; mov rbp,rsp */
        /* 前面是 int3 填充 + 这里是新函数开头 */
        if(back>=2 && q[-1]==0xCC && q[-2]==0xCC) return (uint64_t)q;
    }
    return 0;
}

/* ---------- 抓栈 ---------- */
#define MAXRET 8192
typedef struct { uint64_t ret; int count; } RET;
static RET g_ret[MAXRET];
static int g_n = 0;
static unsigned long long g_faults=0;

static void AddRet(uint64_t a){
    if(a<g_gaLo||a>=g_gaHi) return;
    for(int i=0;i<g_n;i++){ if(g_ret[i].ret==a){ g_ret[i].count++; return; } }
    if(g_n<MAXRET){ g_ret[g_n].ret=a; g_ret[g_n].count=1; g_n++; }
}

static void ScanStack(uint64_t lo, uint64_t hi)
{
    if(hi<=lo) return;
    __try {
        uint64_t* p=(uint64_t*)lo;
        for(uint64_t a=lo;a+8<=hi;a+=8){
            uint64_t v=*p++;
            if(v>=g_gaLo&&v<g_gaHi) AddRet(v);
        }
    } __except(EXCEPTION_EXECUTE_HANDLER){ g_faults++; }
}

static void SnapshotThreads(void)
{
    HANDLE snap=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);
    if(snap==INVALID_HANDLE_VALUE) return;
    THREADENTRY32 te; ZeroMemory(&te,sizeof(te)); te.dwSize=sizeof(te);
    DWORD me=GetCurrentThreadId();
    if(Thread32First(snap,&te)){
        do{
            if(te.th32OwnerProcessID!=GetCurrentProcessId()||te.th32ThreadID==me) continue;
            HANDLE h=OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_QUERY_INFORMATION,
                                FALSE,te.th32ThreadID);
            if(!h) continue;
            if(SuspendThread(h)==(DWORD)-1){ CloseHandle(h); continue; }
            CONTEXT c; ZeroMemory(&c,sizeof(c)); c.ContextFlags=CONTEXT_CONTROL;
            if(GetThreadContext(h,&c)){
                if(c.Rip>=g_gaLo&&c.Rip<g_gaHi) AddRet(c.Rip);
                uint64_t lo=c.Rsp, hi=lo+0x10000ULL;
                MEMORY_BASIC_INFORMATION mbi;
                if(VirtualQuery((LPCVOID)lo,&mbi,sizeof(mbi))==sizeof(mbi)){
                    uint64_t end=(uint64_t)mbi.BaseAddress+mbi.RegionSize;
                    if(hi>end) hi=end;
                    if(mbi.State==MEM_COMMIT && !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD)))
                        ScanStack(lo,hi);
                }
            }
            ResumeThread(h);
            CloseHandle(h);
        }while(Thread32Next(snap,&te));
    }
    CloseHandle(snap);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\hookable.txt", "w");

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(!hGA){ if(fo) fclose(fo); return 0; }

    {
        BYTE* b=(BYTE*)hGA;
        DWORD lf=*(DWORD*)(b+0x3C);
        DWORD soi=*(DWORD*)(b+lf+0x18+0x38);
        WORD nsec=*(WORD*)(b+lf+0x06);
        DWORD optsz=*(WORD*)(b+lf+0x14);
        BYTE* sec=(BYTE*)(b+lf+0x18+optsz);
        g_gaLo=(uint64_t)hGA; g_gaHi=g_gaLo+soi;
        for(int i=0;i<nsec;i++){
            BYTE* s=sec+i*40;
            char name[9]={0}; memcpy(name,s,8);
            DWORD vsize=*(DWORD*)(s+8), va=*(DWORD*)(s+12);
            if(!strcmp(name,".text")){ g_textLo=g_gaLo+va; g_textHi=g_textLo+vsize; }
            if(!strcmp(name,"il2cpp")){ g_il2Lo=g_gaLo+va; g_il2Hi=g_il2Lo+vsize; }
        }
    }
    L("=== payload22 resolve hookable targets ===\n");
    L("pid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);
    L("text=[0x%llX,0x%llX)  il2cpp=[0x%llX,0x%llX)\n",
      (unsigned long long)g_textLo,(unsigned long long)g_textHi,
      (unsigned long long)g_il2Lo,(unsigned long long)g_il2Hi);

    for(int round=0;round<40;round++){
        SnapshotThreads();
        if(round%4==3) L("[walk] round=%d rets=%d faults=%llu\n", round, g_n, g_faults);
        Sleep(500);
    }

    /* 排序 */
    for(int i=0;i<g_n;i++)
        for(int j=i+1;j<g_n;j++)
            if(g_ret[j].count>g_ret[i].count){ RET t=g_ret[i]; g_ret[i]=g_ret[j]; g_ret[j]=t; }

    L("\n=== resolved (top 200) ===\n");
    L("%-5s %-12s %-12s %-8s %-12s %s\n","#","callee_rva","caller_rva","sect","ret_rva","count");
    for(int i=0;i<g_n && i<200;i++){
        uint64_t ret=g_ret[i].ret;
        uint64_t callee=FindCallee(ret);
        uint64_t caller=FindFuncStart(ret);
        L("%-5d 0x%08llX   0x%08llX   %-8s 0x%08llX   %d\n",
          i,
          (unsigned long long)(callee?callee-g_gaLo:0),
          (unsigned long long)(caller?caller-g_gaLo:0),
          Sect(ret),
          (unsigned long long)(ret-g_gaLo),
          g_ret[i].count);
    }
    L("\n=== DONE rets=%d faults=%llu ===\n", g_n, g_faults);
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
