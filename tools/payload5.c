/*
 * payload5.c —— 进程内 4x4 矩阵扫描器（完全不碰 il2cpp API）
 *
 * 目标：找到 Unity 的 worldToCameraMatrix（视图矩阵）。
 *
 * 判据（视图矩阵的特征）：
 *   1) m[3] == 0, m[7] == 0, m[11] == 0    （仿射矩阵第 4 列）
 *   2) m[15] ≈ 1
 *   3) 左上 3x3 是正交矩阵：三行（或三列）长度 ≈ 1，两两点积 ≈ 0
 *   4) 所有分量有限，|v| < 1e6
 *
 * 输出：F:\ek_dump\matrix_hits.txt
 *   每个命中的地址 + 16 个 float
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>

static FILE* g_out = NULL;

static void L(const char* fmt, ...)
{
    if(!g_out) return;
    va_list ap; va_start(ap, fmt); vfprintf(g_out, fmt, ap); va_end(ap);
    fflush(g_out);
}

static int fin(float v){ return v > -1e6f && v < 1e6f; }

/* 3x3 正交性检查（同时兼容行主序/列主序） */
static int Ortho3(const float* m)
{
    /* 行解释：r0=(m0,m4,m8) r1=(m1,m5,m9) r2=(m2,m6,m10) */
    float r0[3] = { m[0], m[4], m[8] };
    float r1[3] = { m[1], m[5], m[9] };
    float r2[3] = { m[2], m[6], m[10] };
    float l0 = r0[0]*r0[0]+r0[1]*r0[1]+r0[2]*r0[2];
    float l1 = r1[0]*r1[0]+r1[1]*r1[1]+r1[2]*r1[2];
    float l2 = r2[0]*r2[0]+r2[1]*r2[1]+r2[2]*r2[2];
    if(fabsf(l0-1.f)>0.02f || fabsf(l1-1.f)>0.02f || fabsf(l2-1.f)>0.02f) return 0;
    float d01 = r0[0]*r1[0]+r0[1]*r1[1]+r0[2]*r1[2];
    float d02 = r0[0]*r2[0]+r0[1]*r2[1]+r0[2]*r2[2];
    float d12 = r1[0]*r2[0]+r1[1]*r2[1]+r1[2]*r2[2];
    if(fabsf(d01)>0.02f || fabsf(d02)>0.02f || fabsf(d12)>0.02f) return 0;
    return 1;
}

static int IsViewMatrix(const float* m)
{
    /* 快速排除：先看 m[15] */
    if(!(m[15] > 0.999f && m[15] < 1.001f)) return 0;
    if(!fin(m[0])||!fin(m[1])||!fin(m[2])) return 0;
    if(fabsf(m[3])>1e-3f || fabsf(m[7])>1e-3f || fabsf(m[11])>1e-3f) return 0;
    return Ortho3(m);
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    g_out = _wfopen(L"F:\\ek_dump\\matrix_hits.txt", L"w");
    if(!g_out) return 1;

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    L("=== payload5 matrix scanner ===\npid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);

    /* 等世界加载（给游戏 25 秒） */
    L("[*] waiting 25s for world load...\n");
    Sleep(25000);

    HMODULE hSelf = GetModuleHandleW(NULL);
    uintptr_t addr = 0x10000;
    uintptr_t maxAddr = 0x00007FFFFFFFFFFFULL;
    unsigned long long scanned = 0, hits = 0;
    int regions = 0;
    DWORD t0 = GetTickCount();

    while(addr < maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi)) != sizeof(mbi)) break;
        uintptr_t base = (uintptr_t)mbi.BaseAddress;
        size_t sz = (size_t)mbi.RegionSize;

        BOOL ok = (mbi.State == MEM_COMMIT) && (mbi.Type == MEM_PRIVATE) &&
                  !(mbi.Protect & (PAGE_NOACCESS|PAGE_GUARD)) &&
                  (mbi.Protect & (PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        /* 跳过我们自己的模块 */
        if(ok && sz > 64 && sz < 0x40000000ULL){
            const unsigned char* q = (const unsigned char*)base;
            size_t n = sz - 64;
            size_t i = 0;
            /* 4 字节步进，先用 m[15] 快速过滤 */
            for(; i + 64 <= n; i += 4){
                const float* m = (const float*)(q + i);
                if(m[15] < 0.999f || m[15] > 1.001f) continue;
                if(!IsViewMatrix(m)) continue;
                hits++;
                if(hits <= 500){
                    L("\n[HIT %llu] addr=0x%llX (region=0x%llX +0x%llX)\n",
                      hits, (unsigned long long)(base+i), (unsigned long long)base, (unsigned long long)i);
                    for(int r=0;r<4;r++)
                        L("    %12.6f %12.6f %12.6f %12.6f\n", m[r*4+0],m[r*4+1],m[r*4+2],m[r*4+3]);
                }
            }
            scanned += sz;
            regions++;
            if(regions % 100 == 0)
                L("[progress] regions=%d scanned=%llu MB hits=%llu t=%lus\n",
                  regions, scanned/1048576, hits, (GetTickCount()-t0)/1000);
        }
        uintptr_t next = base + sz;
        if(next <= addr) break;
        addr = next;
    }

    L("\n=== DONE regions=%d scanned=%llu MB hits=%llu t=%lus ===\n",
      regions, scanned/1048576, hits, (GetTickCount()-t0)/1000);
    if(g_out){ fclose(g_out); g_out=NULL; }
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
