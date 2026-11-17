/*
 * probe_read.c —— 测 ACE 对 ReadProcessMemory 的限制规则
 * 早鸟抢句柄后，对不同地址 × 不同大小做读取测试，打印 ok/rd/err。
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
#define LDR_SIZEOFIMAGE 0x40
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
    SetConsoleOutputCP(CP_UTF8); setvbuf(stdout,NULL,_IONBF,0);
    const wchar_t* target=L"Endfield.exe";
    ULONGLONG t0=GetTickCount64();
    wprintf(L"[*] waiting for %s ...\n", target);

    HANDLE h=NULL; DWORD pid=0;
    for(;;){
        DWORD p=FindPid(target);
        if(p){ for(int i=0;i<60&&!h;i++){ h=OpenProcess(PROCESS_ALL_ACCESS,FALSE,p); if(!h) h=OpenProcess(0x438,FALSE,p); if(!h) Sleep(1);} if(h){pid=p;break;} }
        if(GetTickCount64()-t0>300000) return 2;
        Sleep(1);
    }
    wprintf(L"[+] HANDLE pid=%lu 0x%p\n",pid,h);

    typedef NTSTATUS (NTAPI *pQ)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    pQ NtQIP=(pQ)GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi,sizeof(pbi)); ULONG rr=0; NtQIP(h,0,&pbi,sizeof(pbi),&rr);
    ULONGLONG peb=(ULONGLONG)pbi.PebBaseAddress, ldr=0;
    for(int i=0;i<240;i++){ ldr=0; if(Rd(h,peb+PEB_LDR_OFFSET,&ldr,8)&&ldr) break; Sleep(250); }

    ULONGLONG ga=0;
    for(int r2=0;r2<600&&!ga;r2++){
        ULONGLONG head=ldr+LDR_LIST_OFFSET, cur=0;
        if(Rd(h,head,&cur,8)){
            int n=0;
            while(cur&&cur!=head&&n++<600){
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
    if(!ga){ wprintf(L"[-] no GameAssembly\n"); return 5; }
    wprintf(L"[+] GameAssembly base=0x%llX\n\n", ga);

    struct { const wchar_t* name; ULONGLONG off; } addrs[] = {
        {L"base+0x0",        0x0},
        {L"base+0x400",      0x400},
        {L"base+0x1000",     0x1000},
        {L"base+0x10000",    0x10000},
        {L"base+0x100000",   0x100000},
        {L"base+0x1000000",  0x1000000},
        {L"base+0x10000000", 0x10000000},
    };
    SIZE_T sizes[] = {16,64,256,1024,4096,65536};

    wprintf(L"%-18s", L"addr \\ size");
    for(int s=0;s<6;s++) wprintf(L"%9llu", (unsigned long long)sizes[s]);
    wprintf(L"\n");

    for(int a=0;a<7;a++){
        wprintf(L"%-18s", addrs[a].name);
        for(int s=0;s<6;s++){
            BYTE* buf=(BYTE*)malloc(sizes[s]);
            SIZE_T rd=0; SetLastError(0);
            BOOL ok=ReadProcessMemory(h,(LPCVOID)(ga+addrs[a].off),buf,sizes[s],&rd);
            if(ok) wprintf(L"%9s", L"OK");
            else wprintf(L"%9lu", (unsigned long)GetLastError());
            free(buf);
        }
        wprintf(L"\n");
    }
    wprintf(L"\n说明: 数字是 GetLastError()，5=拒绝访问, 87=参数错, 299=部分拷贝\n");
    wprintf(L"      16=ERROR_NOT_ENOUGH_MEMORY, 998=坏的地址\n");
    CloseHandle(h);
    return 0;
}
