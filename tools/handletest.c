/*
 * handletest.c —— 诊断：句柄什么时候失效？读模块 vs 读堆 有区别吗？
 */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <locale.h>

typedef LONG NTSTATUS;
typedef struct _PBI { PVOID R1; PVOID PebBaseAddress; PVOID R2[2]; ULONG_PTR UniqueProcessId; PVOID R3; } PBI;
typedef struct _USTR { USHORT Length; USHORT MaximumLength; PWSTR Buffer; } USTR;
#define PEB_LDR_OFFSET 0x18
#define LDR_LIST_OFFSET 0x10
#define LDR_DLLBASE 0x30
#define LDR_BASEDLLNAME 0x58

static DWORD FindPid(const wchar_t* e)
{
    DWORD pid=0; HANDLE s=CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0); PROCESSENTRY32W pe;
    if(s==INVALID_HANDLE_VALUE) return 0;
    ZeroMemory(&pe,sizeof(pe)); pe.dwSize=sizeof(pe);
    if(Process32FirstW(s,&pe)){ do{ if(_wcsicmp(pe.szExeFile,e)==0){pid=pe.th32ProcessID;break;} }while(Process32NextW(s,&pe)); }
    CloseHandle(s); return pid;
}
static BOOL Rd(HANDLE h, ULONGLONG a, void* b, SIZE_T n)
{ SIZE_T r=0; return ReadProcessMemory(h,(LPCVOID)a,b,n,&r)&&r==n; }

int wmain(void)
{
    SetConsoleOutputCP(CP_UTF8);
    setvbuf(stdout,NULL,_IONBF,0);
    ULONGLONG t0=GetTickCount64();
    HANDLE h=NULL; DWORD pid=0;
    wprintf(L"[*] waiting...\n");
    for(;;){
        DWORD p=FindPid(L"Endfield.exe");
        if(p){ for(int i=0;i<60&&!h;i++){ h=OpenProcess(PROCESS_ALL_ACCESS,FALSE,p); if(!h) h=OpenProcess(0x438,FALSE,p); if(!h) Sleep(1);} if(h){pid=p;break;} }
        Sleep(1);
    }
    wprintf(L"[+] HANDLE pid=%lu t=%llu\n", pid, GetTickCount64()-t0);

    typedef NTSTATUS (NTAPI *pQ)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    pQ NtQIP=(pQ)GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi,sizeof(pbi)); ULONG rr=0; NtQIP(h,0,&pbi,sizeof(pbi),&rr);
    ULONGLONG peb=(ULONGLONG)pbi.PebBaseAddress, ldr=0;
    for(int i=0;i<240;i++){ ldr=0; if(Rd(h,peb+PEB_LDR_OFFSET,&ldr,8)&&ldr) break; Sleep(250); }
    wprintf(L"[+] Ldr=0x%llX t=%llu\n", ldr, GetTickCount64()-t0);

    ULONGLONG ga=0;
    for(int r2=0;r2<600&&!ga;r2++){
        ULONGLONG head=ldr+LDR_LIST_OFFSET, cur=0;
        if(Rd(h,head,&cur,8)){
            int n=0;
            while(cur&&cur!=head&&n++<800){
                ULONGLONG db=0; USTR nm; ZeroMemory(&nm,sizeof(nm));
                if(!Rd(h,cur+LDR_DLLBASE,&db,8)) break;
                Rd(h,cur+LDR_BASEDLLNAME,&nm,sizeof(nm));
                WCHAR s[96]={0};
                if(nm.Buffer&&nm.Length){USHORT L=nm.Length>190?190:nm.Length; Rd(h,(ULONGLONG)nm.Buffer,s,L);}
                if(wcsstr(s,L"GameAssembly")){ga=db;break;}
                if(!Rd(h,cur,&cur,8)) break;
            }
        }
        if(!ga) Sleep(300);
    }
    wprintf(L"[+] GameAssembly=0x%llX t=%llu\n\n", ga, GetTickCount64()-t0);

    /* 找一个堆区（MEM_PRIVATE, 可读, >64KB） */
    ULONGLONG heapAddr=0, addr=0;
    while(addr < 0x7FFFFFFFFFFFULL){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQueryEx(h,(LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        if(mbi.State==MEM_COMMIT && mbi.Type==MEM_PRIVATE && mbi.RegionSize>0x10000 &&
           !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD)) &&
           (mbi.Protect&(PAGE_READWRITE|PAGE_READONLY))){ heapAddr=(ULONGLONG)mbi.BaseAddress; break; }
        ULONGLONG nx=(ULONGLONG)mbi.BaseAddress+mbi.RegionSize;
        if(nx<=addr) break; addr=nx;
    }
    wprintf(L"[*] heap sample = 0x%llX\n\n", heapAddr);

    for(int k=0;k<10;k++){
        BYTE b1[16]={0}, b2[4096]={0};
        SIZE_T rd1=0, rd2=0;
        SetLastError(0);
        BOOL ok1=ReadProcessMemory(h,(LPCVOID)ga,b1,16,&rd1);
        DWORD e1=GetLastError();
        SetLastError(0);
        BOOL ok2=ReadProcessMemory(h,(LPCVOID)heapAddr,b2,4096,&rd2);
        DWORD e2=GetLastError();
        wprintf(L"t=%6llu ms | module: ok=%d rd=%llu err=%lu | heap: ok=%d rd=%llu err=%lu\n",
                GetTickCount64()-t0, ok1, (unsigned long long)rd1, e1, ok2, (unsigned long long)rd2, e2);
        Sleep(2000);
    }
    CloseHandle(h);
    return 0;
}
