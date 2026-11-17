/*
 * heapsnap.c —— 早鸟句柄 + 把游戏进程的私有内存整块快照下来
 *
 * 目的：不依赖 IL2CPP 偏移表，直接在内存里找 viewMatrix / 实体列表。
 *      快照下来后可以离线（Python）随便扫，不用一直开着游戏。
 *
 * 输出：
 *   F:\ek_dump\heap.bin    所有私有可读区域的原始字节（按区域表顺序拼接）
 *   F:\ek_dump\heap.txt    base  size  prot  在 heap.bin 里的偏移
 *   F:\ek_dump\heap_info.txt  汇总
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

    const wchar_t* target=L"Endfield.exe";
    ULONGLONG t0=GetTickCount64();
    wprintf(L"[*] waiting for %s ...\n", target);

    HANDLE h=NULL; DWORD pid=0;
    for(;;){
        DWORD p=FindPid(target);
        if(p){
            for(int i=0;i<60&&!h;i++){ h=OpenProcess(PROCESS_ALL_ACCESS,FALSE,p); if(!h) h=OpenProcess(0x438,FALSE,p); if(!h) Sleep(1); }
            if(h){ pid=p; break; }
        }
        if(GetTickCount64()-t0>300000){ wprintf(L"[-] timeout\n"); return 2; }
        Sleep(1);
    }
    wprintf(L"[+] HANDLE pid=%lu 0x%p t=%llu\n", pid, h, GetTickCount64()-t0);

    /* 等 GameAssembly 出现，确保游戏加载完了 */
    typedef NTSTATUS (NTAPI *pQ)(HANDLE,ULONG,PVOID,ULONG,PULONG);
    pQ NtQIP=(pQ)GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"NtQueryInformationProcess");
    PBI pbi; ZeroMemory(&pbi,sizeof(pbi)); ULONG rr=0;
    NtQIP(h,0,&pbi,sizeof(pbi),&rr);
    ULONGLONG peb=(ULONGLONG)pbi.PebBaseAddress, ldr=0;
    for(int i=0;i<240;i++){ ldr=0; if(Rd(h,peb+PEB_LDR_OFFSET,&ldr,8)&&ldr) break; Sleep(250); }
    if(!ldr){ wprintf(L"[-] no Ldr\n"); return 4; }

    for(int r2=0;r2<600;r2++){
        ULONGLONG head=ldr+LDR_LIST_OFFSET, cur=0; BOOL found=FALSE;
        if(Rd(h,head,&cur,8)){
            int n=0;
            while(cur&&cur!=head&&n++<800){
                ULONGLONG db=0; USTR nm; ZeroMemory(&nm,sizeof(nm));
                if(!Rd(h,cur+LDR_DLLBASE,&db,8)) break;
                Rd(h,cur+LDR_BASEDLLNAME,&nm,sizeof(nm));
                WCHAR s[96]={0};
                if(nm.Buffer&&nm.Length){USHORT L=nm.Length>190?190:nm.Length; Rd(h,(ULONGLONG)nm.Buffer,s,L);}
                if(wcsstr(s,L"GameAssembly")){ found=TRUE; break; }
                if(!Rd(h,cur,&cur,8)) break;
            }
        }
        if(found){ wprintf(L"[+] GameAssembly loaded, t=%llu ms\n", GetTickCount64()-t0); break; }
        Sleep(300);
    }

    wprintf(L"[*] waiting 8s for the world to load...\n");
    Sleep(8000);

    CreateDirectoryW(L"F:\\ek_dump", NULL);
    HANDLE fo=CreateFileW(L"F:\\ek_dump\\heap.bin",GENERIC_WRITE,0,NULL,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
    HANDLE ft=CreateFileW(L"F:\\ek_dump\\heap.txt",GENERIC_WRITE,0,NULL,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
    if(fo==INVALID_HANDLE_VALUE||ft==INVALID_HANDLE_VALUE){ wprintf(L"[-] create files failed\n"); return 6; }

    char line[256];
    int ln=sprintf_s(line,sizeof(line),"base,size,prot,fileoff\r\n");
    DWORD wr=0; WriteFile(ft,line,ln,&wr,NULL);

    const SIZE_T PG=0x1000;
    BYTE* buf=(BYTE*)malloc(PG);
    ULONGLONG addr=0, off=0, readOK=0, zero=0;
    int regions=0, pages=0;
    ULONGLONG st=GetTickCount64();

    while(addr < 0x00007FFFFFFFFFFFULL){
        MEMORY_BASIC_INFORMATION mbi;
        SIZE_T q=VirtualQueryEx(h,(LPCVOID)addr,&mbi,sizeof(mbi));
        if(q!=sizeof(mbi)) break;
        ULONGLONG base=(ULONGLONG)mbi.BaseAddress;
        ULONGLONG sz=(ULONGLONG)mbi.RegionSize;
        BOOL readable = (mbi.State==MEM_COMMIT) && (mbi.Type==MEM_PRIVATE) &&
                        !(mbi.Protect & (PAGE_NOACCESS|PAGE_GUARD)) &&
                        (mbi.Protect & (PAGE_READONLY|PAGE_READWRITE|PAGE_EXECUTE_READ|PAGE_EXECUTE_READWRITE|PAGE_WRITECOPY|PAGE_EXECUTE_WRITECOPY));
        if(readable && sz<=0x40000000ULL){          /* 跳过 >1GB 的怪区域 */
            ULONGLONG foff=off;
            ULONGLONG done=0;
            while(done<sz){
                SIZE_T want=(SIZE_T)min((ULONGLONG)PG, sz-done);
                SIZE_T rd=0;
                memset(buf,0,want);
                if(ReadProcessMemory(h,(LPCVOID)(base+done),buf,want,&rd)) readOK+=want;
                else zero+=want;
                DWORD w2=0; WriteFile(fo,buf,(DWORD)want,&w2,NULL);
                off+=want; done+=want; pages++;
            }
            ln=sprintf_s(line,sizeof(line),"%llX,%llX,%lX,%llX\r\n",base,sz,(unsigned long)mbi.Protect,foff);
            WriteFile(ft,line,ln,&wr,NULL);
            regions++;
            if(regions%200==0)
                wprintf(L"  regions=%d  written=%llu MB  t=%.0fs\n",regions,off/1048576,(GetTickCount64()-st)/1000.0);
        }
        ULONGLONG next=base+sz;
        if(next<=addr) break;
        addr=next;
    }
    CloseHandle(fo); CloseHandle(ft);
    free(buf);

    wprintf(L"\n[+] SNAP DONE\n");
    wprintf(L"    regions=%d  pages=%d\n", regions, pages);
    wprintf(L"    total=%llu MB  readOK=%llu MB  failed=%llu MB\n", off/1048576, readOK/1048576, zero/1048576);
    wprintf(L"    -> F:\\ek_dump\\heap.bin / heap.txt\n");
    wprintf(L"[i] 保持这个窗口开着（句柄还在手上）；关掉游戏后它会自己退出\n");
    WaitForSingleObject(h, INFINITE);
    CloseHandle(h);
    return 0;
}
