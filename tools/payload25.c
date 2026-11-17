/*
 * payload25.c —— 内存里找 ChaCha20 密钥
 *
 * ChaCha20 的 state 是 64 字节：
 *   [0..16)  "expand 32-byte k"  (常量)
 *   [16..48) key   (32 字节)      ← 我们要的
 *   [48..52) counter
 *   [52..64) nonce
 *
 * 所以在进程内存里搜 "expand 32-byte k"，紧跟的 32 字节就是候选密钥。
 * 同时也支持搜其它可能布局（key 在常量前面 / 只有 key 单独出现）。
 *
 * 输出：F:\ek_dump\chacha_keys.txt
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

static FILE* fo = NULL;
static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static const char SIGMA[17] = "expand 32-byte k";

static unsigned long long g_hits = 0;
static unsigned long long g_faults = 0;

static void Hex(const BYTE* p, int n, char* out)
{
    static const char* h = "0123456789ABCDEF";
    for(int i=0;i<n;i++){ out[i*2]=h[p[i]>>4]; out[i*2+1]=h[p[i]&15]; }
    out[n*2]=0;
}

static void ScanRegion(uintptr_t base, size_t sz)
{
    if(sz < 64) return;
    const BYTE* q = (const BYTE*)base;
    size_t n = sz;
    __try {
        for(size_t i=0;i+64<=n;i++){
            if(q[i] != 'e') continue;
            if(memcmp(q+i, SIGMA, 16) != 0) continue;
            /* 命中：i 处是常量 */
            g_hits++;
            char key[65], cnt[9], non[25];
            Hex(q+i+16, 32, key);
            Hex(q+i+48, 4, cnt);
            Hex(q+i+52, 12, non);
            L("[sigma+key] addr=0x%llX\n  KEY  = %s\n  ctr  = %s\n  nonce= %s\n",
              (unsigned long long)(base+i), key, cnt, non);
        }
    } __except(EXCEPTION_EXECUTE_HANDLER){ g_faults++; }
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = fopen("F:\\ek_dump\\chacha_keys.txt", "w");
    L("=== payload25 chacha key hunter ===\npid=%lu\n", GetCurrentProcessId());

    /* 给游戏 25 秒去开始读资源（读 .blc 时密钥会进内存） */
    L("[*] waiting 25s...\n");
    Sleep(25000);

    uintptr_t addr = 0x10000, maxAddr = 0x00007FFFFFFFF000ULL;
    unsigned long long scanned = 0;
    int regions = 0;
    DWORD t0 = GetTickCount();

    while(addr < maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT) && !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD)) &&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ|PAGE_WRITECOPY|PAGE_EXECUTE_WRITECOPY));
        if(ok && sz>64 && sz<0x40000000ULL){
            ScanRegion(base, sz);
            scanned += sz; regions++;
            if(regions%1500==0)
                L("[scan] regions=%d scanned=%llu MB hits=%llu faults=%llu t=%lus\n",
                  regions, scanned/1048576, g_hits, g_faults, (GetTickCount()-t0)/1000);
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }

    L("\n=== DONE regions=%d scanned=%llu MB hits=%llu faults=%llu t=%lus ===\n",
      regions, scanned/1048576, g_hits, g_faults, (GetTickCount()-t0)/1000);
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
