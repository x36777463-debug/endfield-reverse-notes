/*
 * payload26.c —— 内存里 carve UnityFS bundle
 *
 * 原理：游戏加载 .ab 时，会先把混淆容器解成标准 UnityFS 才交给引擎解析。
 *       这个 UnityFS 在内存里是完整的（头部 + 块表 + 数据块），
 *       我们把它整块 dump 出来，就是可以直接用 AssetStudio / UnityPy 打开的文件。
 *
 * UnityFS 头部布局：
 *   +0   char signature[16]  "UnityFS\0..."
 *   +16  u32 version          (6 / 7 / 8)
 *   +20  char unityVersion[]  (null 结尾)
 *        char unityRevision[] (null 结尾)
 *        i64 size            ← 整个 bundle 大小
 *        u32 compressedBlocksInfoSize
 *        u32 uncompressedBlocksInfoSize
 *        u32 flags
 *        [blocksInfo ...]
 *
 * 输出：F:\ek_dump\bundles\bundle_0x<addr>.unity3d
 *       F:\ek_dump\bundle_list.txt
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

#define OUT_DIR   L"F:\\ek_dump\\carve"
#define MAX_DUMP  300
#define MAX_SIZE  (200u*1024*1024)

static FILE* fo = NULL;      /* 日志 */
static int   g_saved = 0;
static int   g_found = 0;
static unsigned long long g_faults = 0;

static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static uint32_t rd32(const BYTE* p){ uint32_t v; memcpy(&v,p,4); return v; }
static uint64_t rd64(const BYTE* p){ uint64_t v; memcpy(&v,p,8); return v; }

/* 从一个 UnityFS 起点尝试解析头部，返回总大小（0 = 不是有效 bundle） */
static uint64_t ParseBundleHeader(const BYTE* p, uint64_t avail)
{
    if(avail < 64) return 0;
    if(memcmp(p, "UnityFS", 7) != 0) return 0;

    uint32_t ver = rd32(p + 16);
    if(ver < 5 || ver > 9) return 0;

    /* unityVersion 字符串 */
    uint64_t pos = 20;
    uint64_t n = 0;
    while(pos < avail && p[pos] != 0 && n < 64){ pos++; n++; }
    if(pos >= avail || p[pos] != 0) return 0;
    pos++;                     /* 跳过 \0 */

    /* unityRevision 字符串 */
    n = 0;
    while(pos < avail && p[pos] != 0 && n < 64){ pos++; n++; }
    if(pos >= avail || p[pos] != 0) return 0;
    pos++;

    if(pos + 8 + 4 + 4 + 4 > avail) return 0;
    uint64_t size = rd64(p + pos); pos += 8;
    uint32_t cbis = rd32(p + pos); pos += 4;
    uint32_t ubis = rd32(p + pos); pos += 4;
    uint32_t flags= rd32(p + pos); pos += 4;

    if(size < 256 || size > MAX_SIZE) return 0;
    if(cbis > 4*1024*1024 || ubis > 8*1024*1024) return 0;
    if(size > avail) return 0;                 /* 内存里截断了，跳过 */

    return size;
}

static void TryDump(const BYTE* p, uint64_t size, uint64_t addr)
{
    if(g_saved >= MAX_DUMP) return;

    wchar_t path[MAX_PATH];
    swprintf_s(path, MAX_PATH, OUT_DIR L"\\bundle_0x%llX.unity3d", (unsigned long long)addr);

    HANDLE h = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if(h == INVALID_HANDLE_VALUE) return;

    DWORD wr = 0;
    WriteFile(h, p, (DWORD)size, &wr, NULL);
    CloseHandle(h);

    g_saved++;
    L("[dump %d] addr=0x%llX size=%llu  -> %ls\n", g_saved,
      (unsigned long long)addr, (unsigned long long)size, path);
}

/* 多签名扫描：任一命中就记一条，并 dump 附近 64KB 供分析 */
typedef struct { const char* sig; int len; const char* name; } SIG;
static const SIG g_sigs[] = {
    { "UnityFS",        7,  "UnityFS" },
    { "CAB-",           4,  "CAB(SerializedFile)" },
    { "Assets/",        7,  "AssetsPath" },
    { "m_LocalPosition",15, "Transform.m_LocalPosition" },
    { "Texture2D",      9,  "Texture2D" },
    { "Mesh",           4,  "Mesh" },
    { "Animator",       8,  "Animator" },
    { "SkinnedMeshRenderer",19,"SkinnedMeshRenderer" },
};
#define NSIG (int)(sizeof(g_sigs)/sizeof(g_sigs[0]))
static int g_sigCount[NSIG] = {0};

static void ScanRegion(uintptr_t base, size_t sz)
{
    if(sz < 128) return;
    const BYTE* q = (const BYTE*)base;

    __try {
        for(size_t i = 0; i + 128 <= sz; i += 2){
            BYTE c = q[i];
            if(c != 'U' && c != 'C' && c != 'A' && c != 'm' && c != 'T' && c != 'M' && c != 'S') continue;
            for(int s = 0; s < NSIG; s++){
                int n = g_sigs[s].len;
                if(i + n > sz) continue;
                if(memcmp(q + i, g_sigs[s].sig, n) != 0) continue;
                g_found++;
                g_sigCount[s]++;
                /* 命中：dump 附近 64KB（上限 MAX_DUMP） */
                if(g_saved < MAX_DUMP){
                    size_t want = 65536;
                    if(i + want > sz) want = sz - i;
                    wchar_t path[MAX_PATH];
                    swprintf_s(path, MAX_PATH, OUT_DIR L"\\%s_0x%llX.bin",
                               g_sigs[s].name, (unsigned long long)(base + i));
                    HANDLE h = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
                    if(h != INVALID_HANDLE_VALUE){
                        DWORD wr = 0;
                        WriteFile(h, q + i, (DWORD)want, &wr, NULL);
                        CloseHandle(h);
                        g_saved++;
                        L("[%s] addr=0x%llX  -> %ls\n", g_sigs[s].name,
                          (unsigned long long)(base + i), path);
                    }
                }
                i += n;
                break;
            }
        }
    } __except(EXCEPTION_EXECUTE_HANDLER){
        g_faults++;
    }
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    CreateDirectoryW(OUT_DIR, NULL);
    fo = fopen("F:\\ek_dump\\bundle_list.txt", "w");
    L("=== payload26 UnityFS carver ===\npid=%lu\n", GetCurrentProcessId());

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    L("[+] GameAssembly=0x%p\n", hGA);

    /* 等游戏把资源载进来：分三轮扫，每轮间隔 15 秒 */
    for(int round = 1; round <= 3; round++){
        L("\n[*] round %d: waiting 15s...\n", round);
        Sleep(15000);
        L("[*] scanning...\n");
        uintptr_t addr = 0x10000, maxAddr = 0x00007FFFFFFFF000ULL;
        unsigned long long scanned = 0; int regions = 0;
        DWORD t0 = GetTickCount();
        while(addr < maxAddr){
            MEMORY_BASIC_INFORMATION mbi;
            if(VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) != sizeof(mbi)) break;
            uintptr_t base = (uintptr_t)mbi.BaseAddress; size_t sz = (size_t)mbi.RegionSize;
            BOOL ok = (mbi.State == MEM_COMMIT) &&
                      !(mbi.Protect & (PAGE_NOACCESS|PAGE_GUARD)) &&
                      (mbi.Protect & (PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|
                                      PAGE_EXECUTE_READ|PAGE_WRITECOPY|PAGE_EXECUTE_WRITECOPY));
            if(ok && sz > 128 && sz < 0x40000000ULL){
                ScanRegion(base, sz);
                scanned += sz; regions++;
            }
            uintptr_t nx = base + sz;
            if(nx <= addr) break;
            addr = nx;
            if(g_saved >= MAX_DUMP) break;
        }
        L("[round %d] regions=%d scanned=%llu MB  found=%d saved=%d faults=%llu t=%lus\n",
          round, regions, scanned/1048576, g_found, g_saved, g_faults,
          (GetTickCount()-t0)/1000);
        if(g_saved >= MAX_DUMP) break;
    }

    L("\n=== DONE found=%d saved=%d faults=%llu ===\n", g_found, g_saved, g_faults);
    for(int s=0;s<NSIG;s++) L("  %-26s %d\n", g_sigs[s].name, g_sigCount[s]);
    if(fo){ fclose(fo); fo = NULL; }
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason == DLL_PROCESS_ATTACH){
        DisableThreadLibraryCalls(hMod);
        HANDLE t = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
        if(t) CloseHandle(t);
    }
    return TRUE;
}
