/*
 * payload24.c —— 修正版 inline hook（栈对齐 0x28 + stub 不碰 CRT）
 *
 * payload23 崩的两个原因：
 *   1) sub rsp,0x20 → rsp 只到 8 字节对齐，call 进 C 函数后 movaps 触发 #GP
 *      修正：sub rsp,0x28（40），保证 call 前 rsp 16 字节对齐
 *   2) stub 里直接调用了 fprintf/fopen —— 在游戏的任意线程上下文里碰 CRT 很危险
 *      修正：stub 只调 RecordArgs（纯 InterlockedIncrement + 数组写入，无 CRT），
 *            写文件全部由我们自己的 worker 线程做
 *
 * 目标仍是 RVA 0x05AEBB80（il2cpp 段），带 13 字节指纹校验。
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

#define TARGET_RVA   0x05AEBB80ULL
static const BYTE EXPECT[13] = { 0x40,0x53, 0x48,0x83,0xEC,0x20, 0x48,0x8B,0x41,0x18, 0x48,0x8B,0xDA };

static FILE* fo = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static volatile LONG  g_calls = 0;
static volatile LONG  g_slot  = 0;
#define RING 128
static uint64_t g_ring[RING][4];

/* ★ 只做原子计数 + 数组写入，绝不调用任何 CRT / 系统 API */
static void __stdcall RecordArgs(void* a1, void* a2, void* a3, void* a4)
{
    LONG n = InterlockedIncrement(&g_calls);
    LONG s = InterlockedIncrement(&g_slot) & (RING-1);
    g_ring[s][0]=(uint64_t)a1;
    g_ring[s][1]=(uint64_t)a2;
    g_ring[s][2]=(uint64_t)a3;
    g_ring[s][3]=(uint64_t)a4;
}

static void* AllocExec(size_t n)
{ return VirtualAlloc(NULL, n, MEM_COMMIT|MEM_RESERVE, PAGE_EXECUTE_READWRITE); }

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\hook_calls.txt", "w");

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(!hGA){ if(fo) fclose(fo); return 0; }
    uint64_t base=(uint64_t)hGA;

    L("=== payload24 inline hook (fixed alignment) ===\n");
    L("pid=%lu GA=0x%llX target=0x%llX\n",
      GetCurrentProcessId(),(unsigned long long)base,
      (unsigned long long)(base+TARGET_RVA));

    BYTE* target=(BYTE*)(base+TARGET_RVA);
    L("[*] head:");
    for(int i=0;i<13;i++) L(" %02X", target[i]);
    L("\n");

    if(memcmp(target, EXPECT, 13)!=0){
        L("[-] prologue mismatch -> abort (不冒险打补丁)\n");
        if(fo){fclose(fo);fo=NULL;}
        return 0;
    }

    /* trampoline: 13 字节原文 + mov rax, target+13 ; jmp rax */
    BYTE* tramp=(BYTE*)AllocExec(64);
    if(!tramp){ L("[-] tramp alloc failed\n"); if(fo){fclose(fo);fo=NULL;} return 0; }
    memcpy(tramp, target, 13);
    tramp[13]=0x48; tramp[14]=0xB8;
    *(uint64_t*)(tramp+15)=(uint64_t)(target+13);
    tramp[23]=0xFF; tramp[24]=0xE0;

    /* stub: 栈对齐 0x28，只调 RecordArgs */
    BYTE* stub=(BYTE*)AllocExec(96);
    if(!stub){ L("[-] stub alloc failed\n"); if(fo){fclose(fo);fo=NULL;} return 0; }
    int i=0;
    stub[i++]=0x51;                                  /* push rcx */
    stub[i++]=0x52;                                  /* push rdx */
    stub[i++]=0x41; stub[i++]=0x50;                   /* push r8  */
    stub[i++]=0x41; stub[i++]=0x51;                   /* push r9  */
    stub[i++]=0x48; stub[i++]=0x83; stub[i++]=0xEC; stub[i++]=0x28;   /* sub rsp,0x28  ← 对齐修正 */
    stub[i++]=0x48; stub[i++]=0x8B; stub[i++]=0x4C; stub[i++]=0x24; stub[i++]=0x40; /* mov rcx,[rsp+0x40] */
    stub[i++]=0x48; stub[i++]=0x8B; stub[i++]=0x54; stub[i++]=0x24; stub[i++]=0x38; /* mov rdx,[rsp+0x38] */
    stub[i++]=0x4C; stub[i++]=0x8B; stub[i++]=0x44; stub[i++]=0x24; stub[i++]=0x30; /* mov r8 ,[rsp+0x30] */
    stub[i++]=0x4C; stub[i++]=0x8B; stub[i++]=0x4C; stub[i++]=0x24; stub[i++]=0x28; /* mov r9 ,[rsp+0x28] */
    stub[i++]=0x48; stub[i++]=0xB8;
    *(uint64_t*)(stub+i)=(uint64_t)&RecordArgs; i+=8;
    stub[i++]=0xFF; stub[i++]=0xD0;                    /* call rax */
    stub[i++]=0x48; stub[i++]=0x83; stub[i++]=0xC4; stub[i++]=0x28;   /* add rsp,0x28 */
    stub[i++]=0x41; stub[i++]=0x59;                    /* pop r9  */
    stub[i++]=0x41; stub[i++]=0x58;                    /* pop r8  */
    stub[i++]=0x5A;                                    /* pop rdx */
    stub[i++]=0x59;                                    /* pop rcx */
    stub[i++]=0x48; stub[i++]=0xB8;
    *(uint64_t*)(stub+i)=(uint64_t)tramp; i+=8;
    stub[i++]=0xFF; stub[i++]=0xE0;                    /* jmp rax */

    L("[+] tramp=0x%p stub=0x%p (%d bytes)\n", tramp, stub, i);

    DWORD old;
    if(!VirtualProtect(target,13,PAGE_EXECUTE_READWRITE,&old)){
        L("[-] VirtualProtect failed err=%lu\n", GetLastError());
        if(fo){fclose(fo);fo=NULL;} return 0;
    }
    BYTE patch[13];
    patch[0]=0x48; patch[1]=0xB8;
    *(uint64_t*)(patch+2)=(uint64_t)stub;
    patch[10]=0xFF; patch[11]=0xE0; patch[12]=0x90;
    memcpy(target, patch, 13);
    VirtualProtect(target,13,old,&old);
    FlushInstructionCache(GetCurrentProcess(), target, 13);
    L("[+] HOOKED. Waiting for calls...\n");

    LONG last=-1;
    for(int k=0;k<900;k++){
        Sleep(1000);
        LONG n=g_calls;
        if(n!=last){
            last=n;
            L("[calls] total=%ld\n", (long)n);
            int cnt = n<RING?n:RING;
            for(int j=0;j<cnt && j<8;j++){
                LONG s=(g_slot-j)&(RING-1);
                L("   rcx=0x%llX rdx=0x%llX r8=0x%llX r9=0x%llX\n",
                  (unsigned long long)g_ring[s][0],(unsigned long long)g_ring[s][1],
                  (unsigned long long)g_ring[s][2],(unsigned long long)g_ring[s][3]);
            }
        }
    }
    if(fo){fclose(fo);fo=NULL;}
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason==DLL_PROCESS_ATTACH){ DisableThreadLibraryCalls(hMod);
        HANDLE t=CreateThread(NULL,0,Worker,NULL,0,NULL); if(t) CloseHandle(t); }
    return TRUE;
}
