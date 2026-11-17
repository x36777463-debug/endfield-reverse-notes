/*
 * payload16.c —— 一次性扫描（SEH 保护）+ 相机配对 + Transform 收集
 *
 * 相对 payload15 的修复：
 *   1) 每个内存区域的扫描都包在 __try/__except 里 —— 游戏随时会释放堆页，
 *      直接读会 0xc0000005 崩掉整个游戏（payload15 就是这样挂的）
 *   2) 只扫一遍（相机和 Transform 同时收集），速度快一倍
 *   3) Transform 判定收紧 + 位置去重
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>

static FILE* fo = NULL;
static double g_aspect = 0;
static uintptr_t g_view = 0, g_proj = 0;
static float g_cam[3] = {0,0,0};

static void L(const char* fmt, ...)
{ if(!fo) return; va_list ap; va_start(ap,fmt); vfprintf(fo,fmt,ap); va_end(ap); fflush(fo); }

static int fin(float v){ return v > -1e7f && v < 1e7f; }
static int allfin(const float* m){ for(int i=0;i<16;i++) if(!fin(m[i])) return 0; return 1; }
static float Det3(const float* m)
{ return m[0]*(m[5]*m[10]-m[6]*m[9]) - m[4]*(m[1]*m[10]-m[2]*m[9]) + m[8]*(m[1]*m[6]-m[2]*m[5]); }

static int IsView(const float* m)
{
    if(!allfin(m)) return 0;
    if(fabsf(m[15]-1.f) > 1e-3f) return 0;
    if(fabsf(m[3])>1e-3f || fabsf(m[7])>1e-3f || fabsf(m[11])>1e-3f) return 0;
    float d = Det3(m); if(d < 0.9f || d > 1.1f) return 0;
    float r0[3]={m[0],m[4],m[8]}, r1[3]={m[1],m[5],m[9]}, r2[3]={m[2],m[6],m[10]};
    float l0=r0[0]*r0[0]+r0[1]*r0[1]+r0[2]*r0[2];
    float l1=r1[0]*r1[0]+r1[1]*r1[1]+r1[2]*r1[2];
    float l2=r2[0]*r2[0]+r2[1]*r2[1]+r2[2]*r2[2];
    if(fabsf(l0-1)>0.03f||fabsf(l1-1)>0.03f||fabsf(l2-1)>0.03f) return 0;
    if(fabsf(r0[0]*r1[0]+r0[1]*r1[1]+r0[2]*r1[2])>0.03f) return 0;
    if(fabsf(r0[0]*r2[0]+r0[1]*r2[1]+r0[2]*r2[2])>0.03f) return 0;
    if(fabsf(r1[0]*r2[0]+r1[1]*r2[1]+r1[2]*r2[2])>0.03f) return 0;
    float off = fabsf(m[0]-1)+fabsf(m[5]-1)+fabsf(m[10]-1)
              + fabsf(m[1])+fabsf(m[2])+fabsf(m[4])+fabsf(m[6])+fabsf(m[8])+fabsf(m[9]);
    if(off < 0.02f) return 0;
    return 1;
}
static int IsProj(const float* m)
{
    if(!allfin(m)) return 0;
    if(fabsf(m[15]) > 1e-3f) return 0;
    if(fabsf(m[11] + 1.f) > 1e-3f) return 0;
    if(fabsf(m[10] + 1.f) > 1e-2f) return 0;
    if(!(m[14] < -1e-3f)) return 0;
    if(!(m[0] > 0.1f) || !(m[5] > 0.1f)) return 0;
    double asp=(double)m[5]/(double)m[0];
    if(g_aspect>0.1 && fabs(asp-g_aspect)>0.2) return 0;
    return 1;
}

typedef struct { DWORD pid; HWND best; LONG area; RECT rc; } FINDW;
static BOOL CALLBACK EnumWndProc(HWND h, LPARAM lp)
{
    FINDW* f=(FINDW*)lp; DWORD pid=0;
    GetWindowThreadProcessId(h,&pid);
    if(pid!=f->pid||!IsWindowVisible(h)) return TRUE;
    RECT r; if(!GetClientRect(h,&r)) return TRUE;
    LONG a=(r.right-r.left)*(r.bottom-r.top);
    if(a>f->area){ f->area=a; f->best=h; f->rc=r; }
    return TRUE;
}

#define MAXE 6000
typedef struct { float d; uintptr_t q; float p[3]; float rot[4]; } ENT;
static ENT g_e[MAXE];
static int g_ne = 0;
static unsigned long long g_faults = 0;

/* 扫一个区域（SEH 保护：游戏释放堆页不会崩） */
static void ScanRegion(uintptr_t base, size_t sz)
{
    if(sz < 96) return;
    size_t n = sz - 64;
    const unsigned char* q = (const unsigned char*)base;

    __try {
        for(size_t i=0;i+64<=n;i+=4){
            const float* f=(const float*)(q+i);

            /* ---- 相机：投影矩阵 → 附近配视图矩阵 ---- */
            if(!g_proj && fabsf(f[15])<1e-3f && fabsf(f[11]+1.f)<1e-3f && IsProj(f)){
                uintptr_t pa = base + i;
                uintptr_t lo = (pa > 0x800) ? pa - 0x800 : base;
                uintptr_t hi = pa + 0x800;
                if(lo < base) lo = base;
                if(hi > base + n) hi = base + n;
                for(uintptr_t s=(lo & ~3ULL); s + 64 <= hi; s += 4){
                    const float* v=(const float*)(s);
                    if(fabsf(v[15]-1.f) > 1e-3f) continue;
                    float tt=v[12]*v[12]+v[13]*v[13]+v[14]*v[14];
                    if(tt < 0.25f) continue;
                    if(!IsView(v)) continue;
                    g_proj = pa; g_view = s; break;
                }
            }

            /* ---- Transform 签名：四元数归一 + 位置 + 缩放=1 ---- */
            float qq = f[0]*f[0]+f[1]*f[1]+f[2]*f[2]+f[3]*f[3];
            if(qq < 0.999f || qq > 1.001f) continue;
            if(!fin(f[4])||!fin(f[5])||!fin(f[6])) continue;
            if(fabsf(f[7]-1.f)>0.001f||fabsf(f[8]-1.f)>0.001f||fabsf(f[9]-1.f)>0.001f) continue;
            float pl2 = f[4]*f[4]+f[5]*f[5]+f[6]*f[6];
            if(pl2 > 1e10f || pl2 < 1e-8f) continue;
            if(g_ne < MAXE){
                ENT* e = &g_e[g_ne++];
                e->q = base + i;
                e->p[0]=f[4]; e->p[1]=f[5]; e->p[2]=f[6];
                e->rot[0]=f[0]; e->rot[1]=f[1]; e->rot[2]=f[2]; e->rot[3]=f[3];
                e->d = 0;
            }
        }
    } __except(EXCEPTION_EXECUTE_HANDLER) {
        g_faults++;
    }
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = _wfopen(L"F:\\ek_dump\\entities.txt", L"w");

    HMODULE hGA=NULL;
    for(int i=0;i<1800;i++){ hGA=GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }

    FINDW fw; fw.pid=GetCurrentProcessId(); fw.best=NULL; fw.area=0; ZeroMemory(&fw.rc,sizeof(fw.rc));
    EnumWindows(EnumWndProc,(LPARAM)&fw);
    if(fw.rc.right>0) g_aspect=(double)fw.rc.right/fw.rc.bottom;
    if(g_aspect<0.1){
        int sw=GetSystemMetrics(SM_CXSCREEN), sh=GetSystemMetrics(SM_CYSCREEN);
        if(sh>0) g_aspect=(double)sw/sh;
    }
    L("=== payload16 (SEH-protected) ===\npid=%lu GA=0x%p aspect=%.4f\n", GetCurrentProcessId(), hGA, g_aspect);
    L("[*] waiting 35s for world...\n");
    Sleep(35000);

    uintptr_t addr=0x10000, maxAddr=0x00007FFFFFFFF000ULL;
    unsigned long long scanned=0; int regions=0; DWORD t0=GetTickCount();
    while(addr<maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT)&&(mbi.Type==MEM_PRIVATE)&&
                !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD))&&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>96 && sz<0x40000000ULL && base>=0x10000000ULL){
            ScanRegion(base, sz);
            scanned+=sz; regions++;
            if(regions%800==0)
                L("[scan] regions=%d scanned=%llu MB ents=%d faults=%llu t=%lus\n",
                  regions,scanned/1048576,g_ne,g_faults,(GetTickCount()-t0)/1000);
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }

    if(g_view){
        const float* v=(const float*)g_view;
        g_cam[0]=-(v[0]*v[12]+v[1]*v[13]+v[2]*v[14]);
        g_cam[1]=-(v[4]*v[12]+v[5]*v[13]+v[6]*v[14]);
        g_cam[2]=-(v[8]*v[12]+v[9]*v[13]+v[10]*v[14]);
    }
    L("\n[+] camera view=0x%llX proj=0x%llX camPos=(%.2f, %.2f, %.2f)\n",
      (unsigned long long)g_view,(unsigned long long)g_proj,g_cam[0],g_cam[1],g_cam[2]);
    L("[+] transforms=%d  faults(skipped regions)=%llu  scanned=%llu MB\n",
      g_ne, g_faults, scanned/1048576);

    if(!(fabsf(g_cam[0])+fabsf(g_cam[1])+fabsf(g_cam[2]) > 0.01f)){
        L("[!] 相机没找到（camPos=0），实体距离无法排序，仍会输出原始列表\n");
    }

    for(int i=0;i<g_ne;i++){
        float dx=g_e[i].p[0]-g_cam[0], dy=g_e[i].p[1]-g_cam[1], dz=g_e[i].p[2]-g_cam[2];
        g_e[i].d = sqrtf(dx*dx+dy*dy+dz*dz);
    }
    /* 插入排序（前 300 即可） */
    int lim = g_ne < 300 ? g_ne : 300;
    for(int i=1;i<g_ne;i++){
        ENT k=g_e[i]; int j=i-1;
        while(j>=0 && g_e[j].d>k.d){ g_e[j+1]=g_e[j]; j--; }
        g_e[j+1]=k;
        if(i>lim && g_e[lim].d < k.d) { /* 已足够 */ }
    }

    L("\n=== 离相机最近的实体（位置去重）===\n");
    L("%-5s %-16s %-36s %s\n","#","quat_addr","position","dist");
    int shown=0; float lp[3]={1e9f,1e9f,1e9f};
    for(int i=0;i<g_ne && shown<120;i++){
        if(fabsf(g_e[i].p[0]-lp[0])<0.05f && fabsf(g_e[i].p[1]-lp[1])<0.05f && fabsf(g_e[i].p[2]-lp[2])<0.05f) continue;
        lp[0]=g_e[i].p[0]; lp[1]=g_e[i].p[1]; lp[2]=g_e[i].p[2];
        L("%-5d 0x%012llX  (%10.3f,%10.3f,%10.3f)  %9.2f\n",
          shown,(unsigned long long)g_e[i].q, g_e[i].p[0],g_e[i].p[1],g_e[i].p[2], g_e[i].d);
        shown++;
    }
    L("\n=== DONE ents=%d shown=%d faults=%llu ===\n", g_ne, shown, g_faults);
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
