/*
 * payload8.c —— 用「宽高比」精确定位主相机
 *
 * 硬判据：
 *   投影矩阵 P： m[15]≈0, m[11]≈-1, m[5]>0.1
 *               aspect = m[5]/m[0] 必须 ≈ 游戏窗口宽高比（唯一性极强）
 *   视图矩阵 V： m[15]≈1, m[3]=m[7]=m[11]=0, 3x3 正交, 非单位阵
 *
 * 对每个投影矩阵，在 ±0x1000 范围内找视图矩阵 → 两者相邻 = Camera 对象
 * 输出两者地址差，就是 Camera 结构里两个矩阵的字段距离。
 *
 * 所有比较都做 NaN / Inf 检查（上一版被 NaN 骗了）。
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>

static FILE* fo = NULL;
static double g_aspect = 0;
static uintptr_t g_firstView = 0;

static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static int fin(float v){ return v > -1e7f && v < 1e7f; }   /* NaN 也会返回 0 */
static int allfin(const float* m){ for(int i=0;i<16;i++) if(!fin(m[i])) return 0; return 1; }

static float Det3(const float* m)
{
    return m[0]*(m[5]*m[10]-m[6]*m[9]) - m[4]*(m[1]*m[10]-m[2]*m[9]) + m[8]*(m[1]*m[6]-m[2]*m[5]);
}

static int IsView(const float* m)
{
    if(!allfin(m)) return 0;
    if(fabsf(m[15]-1.f) > 1e-3f) return 0;
    if(fabsf(m[3])>1e-3f || fabsf(m[7])>1e-3f || fabsf(m[11])>1e-3f) return 0;
    float d = Det3(m);
    if(d < 0.9f || d > 1.1f) return 0;
    float r0[3]={m[0],m[4],m[8]}, r1[3]={m[1],m[5],m[9]}, r2[3]={m[2],m[6],m[10]};
    float l0=r0[0]*r0[0]+r0[1]*r0[1]+r0[2]*r0[2];
    float l1=r1[0]*r1[0]+r1[1]*r1[1]+r1[2]*r1[2];
    float l2=r2[0]*r2[0]+r2[1]*r2[1]+r2[2]*r2[2];
    if(fabsf(l0-1)>0.03f||fabsf(l1-1)>0.03f||fabsf(l2-1)>0.03f) return 0;
    float d01=r0[0]*r1[0]+r0[1]*r1[1]+r0[2]*r1[2];
    float d02=r0[0]*r2[0]+r0[1]*r2[1]+r0[2]*r2[2];
    float d12=r1[0]*r2[0]+r1[1]*r2[1]+r1[2]*r2[2];
    if(fabsf(d01)>0.03f||fabsf(d02)>0.03f||fabsf(d12)>0.03f) return 0;
    /* 排除单位阵：旋转部分不能全是 (1,0,0)/(0,1,0)/(0,0,1) */
    float off = fabsf(m[0]-1)+fabsf(m[5]-1)+fabsf(m[10]-1)
              + fabsf(m[1])+fabsf(m[2])+fabsf(m[4])+fabsf(m[6])+fabsf(m[8])+fabsf(m[9]);
    if(off < 0.02f) return 0;
    /* 平移要有意义（相机在世界里） */
    float t2 = m[12]*m[12]+m[13]*m[13]+m[14]*m[14];
    if(t2 < 1.0f) return 0;
    return 1;
}

static int IsProj(const float* m)
{
    if(!allfin(m)) return 0;
    if(fabsf(m[15]) > 1e-3f) return 0;
    /* 透视投影：m11 = -1（UI 正交是 +1，靠这个排除） */
    if(fabsf(m[11] + 1.f) > 1e-3f) return 0;
    /* m10 ≈ -1（far >> near） */
    if(fabsf(m[10] + 1.f) > 1e-2f) return 0;
    /* m14 < 0（= -2*near/(far-near)） */
    if(!(m[14] < -1e-3f)) return 0;
    if(!(m[0] > 0.1f) || !(m[5] > 0.1f)) return 0;
    if(fabsf(m[1])>1e-3f || fabsf(m[4])>1e-3f) return 0;
    double asp = (double)m[5] / (double)m[0];
    if(g_aspect > 0.1 && fabs(asp - g_aspect) > 0.2) return 0;
    return 1;
}

static void DumpM(const char* tag, uintptr_t a, const float* m)
{
    L("\n[%s] addr=0x%llX\n", tag, (unsigned long long)a);
    for(int r=0;r<4;r++)
        L("    %13.6f %13.6f %13.6f %13.6f\n", m[r*4+0],m[r*4+1],m[r*4+2],m[r*4+3]);
}

typedef struct { DWORD pid; HWND best; LONG area; RECT rc; } FINDW;

static BOOL CALLBACK EnumWndProc(HWND h, LPARAM lp)
{
    FINDW* f = (FINDW*)lp;
    DWORD pid = 0;
    GetWindowThreadProcessId(h, &pid);
    if(pid != f->pid) return TRUE;
    if(!IsWindowVisible(h)) return TRUE;
    RECT r;
    if(!GetClientRect(h, &r)) return TRUE;
    LONG a = (r.right - r.left) * (r.bottom - r.top);
    if(a > f->area){ f->area = a; f->best = h; f->rc = r; }
    return TRUE;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = _wfopen(L"F:\\ek_dump\\camera_found.txt", L"w");
    if(!fo) return 1;

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }

    /* 拿游戏窗口宽高比：按本进程 PID 找最大的可见窗口 */
    FINDW fw;
    fw.pid = GetCurrentProcessId(); fw.best = NULL; fw.area = 0; ZeroMemory(&fw.rc, sizeof(fw.rc));
    EnumWindows(EnumWndProc, (LPARAM)&fw);
    RECT rc = fw.rc;
    if(rc.bottom > 0) g_aspect = (double)(rc.right - rc.left) / (double)(rc.bottom - rc.top);
    if(g_aspect < 0.1){
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        if(sh > 0){ g_aspect = (double)sw / (double)sh; rc.right = sw; rc.bottom = sh; }
    }
    L("=== payload8 camera finder ===\npid=%lu GA=0x%p aspect=%.4f (win %ldx%ld)\n",
      GetCurrentProcessId(), hGA, g_aspect, (long)rc.right, (long)rc.bottom);

    L("[*] waiting 30s for world...\n");
    Sleep(30000);

    uintptr_t addr = 0x10000, maxAddr = 0x00007FFFFFFFF000ULL;
    unsigned long long scanned = 0; int regions = 0, npair = 0, nproj = 0, nview = 0;
    DWORD t0 = GetTickCount();

    while(addr < maxAddr && npair < 40){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT)&&(mbi.Type==MEM_PRIVATE)&&
                !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD))&&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>64 && sz<0x40000000ULL){
            const unsigned char* q=(const unsigned char*)base;
            size_t n = sz>64 ? sz-64 : 0;
            for(size_t i=0;i+64<=n;i+=4){
                const float* m=(const float*)(q+i);
                if(fabsf(m[15]) < 1e-3f && fabsf(fabsf(m[11])-1.f) < 1e-3f){
                    if(IsProj(m)){
                        nproj++;
                        uintptr_t pa = base + i;
                        /* 附近找视图矩阵 */
                        uintptr_t lo = (pa > 0x4000) ? pa - 0x4000 : 0;
                        uintptr_t hi = pa + 0x4000;
                        if(lo < base) lo = base;
                        if(hi > base + n) hi = base + n;
                        for(uintptr_t s = (lo & ~3ULL); s + 64 <= hi; s += 4){
                            const float* v = (const float*)s;
                            if(fabsf(v[15]-1.f) > 1e-3f) continue;
                            if(!IsView(v)) continue;
                            nview++;
                            if(!g_firstView) g_firstView = s;
                            if(npair < 40){
                                npair++;
                                L("\n########## PAIR %d ##########\n", npair);
                                L("proj_addr=0x%llX  view_addr=0x%llX  delta=%lld (0x%llX)\n",
                                  (unsigned long long)pa, (unsigned long long)s,
                                  (long long)s - (long long)pa,
                                  (unsigned long long)(s>pa ? s-pa : pa-s));
                                DumpM("PROJ", pa, m);
                                DumpM("VIEW", s, v);
                            }
                            break;   /* 一个 proj 只配一个 view */
                        }
                    }
                }
            }
            scanned += sz; regions++;
            if(regions % 800 == 0)
                L("[progress] regions=%d scanned=%llu MB proj=%d view=%d pairs=%d t=%lus\n",
                  regions, scanned/1048576, nproj, nview, npair, (GetTickCount()-t0)/1000);
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }

    L("\n=== DONE regions=%d scanned=%llu MB proj=%d view=%d pairs=%d t=%lus ===\n",
      regions, scanned/1048576, nproj, nview, npair, (GetTickCount()-t0)/1000);

    /* ---- 实时采样：验证矩阵是否随相机变化 ---- */
    if(g_firstView){
        L("\n===== LIVE SAMPLING (12 x 500ms) =====\n");
        L("# 现在请用鼠标转动视角 / 移动角色\n");
        const float* v = (const float*)g_firstView;
        float prev[16]; memcpy(prev, v, 64);
        for(int k=0;k<12;k++){
            Sleep(500);
            float cur[16]; memcpy(cur, v, 64);
            int changed = memcmp(prev, cur, 64) != 0;
            /* 反解相机世界坐标：camPos = -R^T * t */
            double cx = -(cur[0]*cur[12] + cur[1]*cur[13] + cur[2]*cur[14]);
            double cy = -(cur[4]*cur[12] + cur[5]*cur[13] + cur[6]*cur[14]);
            double cz = -(cur[8]*cur[12] + cur[9]*cur[13] + cur[10]*cur[14]);
            L("[%2d] changed=%d  t=(%9.3f,%9.3f,%9.3f)  camPos=(%9.2f,%9.2f,%9.2f)\n",
              k, changed, cur[12], cur[13], cur[14], cx, cy, cz);
            memcpy(prev, cur, 64);
        }
        L("===== SAMPLING DONE =====\n");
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
