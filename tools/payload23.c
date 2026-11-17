/*
 * payload23.c —— 真正的 inline hook（trampoline + 机器码 stub，线程安全）
 *
 * 目标：RVA 0x05AEBB80（il2cpp 段，每帧被调用 ~440 次的那个游戏函数）
 *
 * 为什么安全：
 *   1) 前 12 字节正好是 4 条完整指令（40 53 / 48 83 EC 20 / 48 8B 41 18 / 48 8B DA）
 *      把这 12 字节整段搬到 trampoline，再 jmp 回 target+12 → 指令边界不会被切坏
 *   2) 补丁一写就永不还原 → 没有 restore/repatch 的竞态（payload18 就是那样崩的）
 *   3) 我们的 stub 用 push/pop 等量恢复栈，不移动调用者的栈参数位置
 *
 * 做的事：拦截该函数，记录前 40 次调用的 4 个参数寄存器（RCX/RDX/R8/R9），
 *         然后原样跳到 trampoline 执行原逻辑。
 *
 * 输出：F:\ek_dump\hook_calls.txt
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

static volatile LONG g_calls = 0;
static uint64_t g_gaBase = 0;

/* 被 stub 调用：记录 4 个参数寄存器 */
static void LogArgs(void* a1, void* a2, void* a3, void* a4)
{
    LONG n = InterlockedIncrement(&g_calls);
    if(n <= 40){
        L("[call %ld] rcx=%p rdx=%p r8=%p r9=%p\n", (long)n, a1, a2, a3, a4);
    }
    if(n % 200 == 0){
        L("[stat] calls=%ld\n", (long)n);
    }
}

static void* AllocExec(size_t n)
{
    return VirtualAlloc(NULL, n, MEM_COMMIT|MEM_RESERVE, PAGE_EXECUTE_READWRITE);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\hook_calls.txt", "w");

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    if(!hGA){ if(fo) fclose(fo); return 0; }
    g_gaBase = (uint64_t)hGA;

    L("=== payload23 real inline hook ===\n");
    L("pid=%lu GA=0x%llX target=GA+0x%llX = 0x%llX\n",
      GetCurrentProcessId(), (unsigned long long)g_gaBase,
      (unsigned long long)TARGET_RVA, (unsigned long long)(g_gaBase+TARGET_RVA));

    BYTE* target = (BYTE*)(g_gaBase + TARGET_RVA);
    L("[*] target head = %02X %02X %02X %02X %02X %02X %02X %02X %02X %02X %02X %02X %02X\n",
      target[0],target[1],target[2],target[3],target[4],target[5],
      target[6],target[7],target[8],target[9],target[10],target[11],target[12]);

    /* 校验指纹，版本不一致就放弃（不冒险打补丁） */
    if(memcmp(target, EXPECT, 13) != 0){
        L("[-] prologue mismatch, abort (game version differs).\n");
        L("    期望: ");
        for(int i=0;i<13;i++) L("%02X ", EXPECT[i]);
        L("\n    实际: ");
        for(int i=0;i<13;i++) L("%02X ", target[i]);
        L("\n");
        if(fo){ fclose(fo); fo=NULL; }
        return 0;
    }

    /* ---- 1) 建 trampoline：12 字节原文 + mov rax, target+12 ; jmp rax ---- */
    BYTE* tramp = (BYTE*)AllocExec(64);
    if(!tramp){ L("[-] tramp alloc failed\n"); if(fo) fclose(fo); return 0; }
    memcpy(tramp, target, 13);
    tramp[12]=0x48; tramp[13]=0xB8;
    *(uint64_t*)(tramp+14) = (uint64_t)(target+13);
    tramp[23]=0xFF; tramp[24]=0xE0;

    /* ---- 2) 建 stub（机器码，保持栈参数位置） ---- */
    BYTE* stub = (BYTE*)AllocExec(96);
    if(!stub){ L("[-] stub alloc failed\n"); if(fo) fclose(fo); return 0; }
    int i=0;
    stub[i++]=0x51;                       /* push rcx */
    stub[i++]=0x52;                       /* push rdx */
    stub[i++]=0x41; stub[i++]=0x50;       /* push r8  */
    stub[i++]=0x41; stub[i++]=0x51;       /* push r9  */
    stub[i++]=0x48; stub[i++]=0x83; stub[i++]=0xEC; stub[i++]=0x20;   /* sub rsp,0x20 */
    stub[i++]=0x48; stub[i++]=0x8B; stub[i++]=0x4C; stub[i++]=0x24; stub[i++]=0x38; /* mov rcx,[rsp+0x38] */
    stub[i++]=0x48; stub[i++]=0x8B; stub[i++]=0x54; stub[i++]=0x24; stub[i++]=0x30; /* mov rdx,[rsp+0x30] */
    stub[i++]=0x4C; stub[i++]=0x8B; stub[i++]=0x44; stub[i++]=0x24; stub[i++]=0x28; /* mov r8 ,[rsp+0x28] */
    stub[i++]=0x4C; stub[i++]=0x8B; stub[i++]=0x4C; stub[i++]=0x24; stub[i++]=0x20; /* mov r9 ,[rsp+0x20] */
    stub[i++]=0x48; stub[i++]=0xB8;
    *(uint64_t*)(stub+i) = (uint64_t)&LogArgs; i+=8;
    stub[i++]=0xFF; stub[i++]=0xD0;                     /* call rax */
    stub[i++]=0x48; stub[i++]=0x83; stub[i++]=0xC4; stub[i++]=0x20;   /* add rsp,0x20 */
    stub[i++]=0x41; stub[i++]=0x59;       /* pop r9  */
    stub[i++]=0x41; stub[i++]=0x58;       /* pop r8  */
    stub[i++]=0x5A;                       /* pop rdx */
    stub[i++]=0x59;                       /* pop rcx */
    stub[i++]=0x48; stub[i++]=0xB8;
    *(uint64_t*)(stub+i) = (uint64_t)tramp; i+=8;
    stub[i++]=0xFF; stub[i++]=0xE0;                     /* jmp rax */

    L("[+] trampoline @ 0x%p  stub @ 0x%p (%d bytes)\n", tramp, stub, i);

    /* ---- 3) 打补丁：target = mov rax, stub ; jmp rax ---- */
    DWORD old;
    if(!VirtualProtect(target, 13, PAGE_EXECUTE_READWRITE, &old)){
        L("[-] VirtualProtect failed err=%lu\n", GetLastError());
        if(fo){ fclose(fo); fo=NULL; }
        return 0;
    }
    BYTE patch[13];
    patch[0]=0x48; patch[1]=0xB8;
    *(uint64_t*)(patch+2)=(uint64_t)stub;
    patch[10]=0xFF; patch[11]=0xE0; patch[12]=0x90;
    memcpy(target, patch, 13);
    VirtualProtect(target, 13, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 13);

    L("[+] HOOKED. 现在这个游戏函数每帧都会经过我们的代码。\n");

    /* 常驻，持续统计 */
    for(int k=0;k<300;k++){
        Sleep(2000);
        L("[alive] calls=%ld\n", (long)g_calls);
    }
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
