/*
 * payload14.c —— 扫 Transform 签名，列出相机附近的实体
 *
 * 不依赖任何 dump / 偏移表，用 Unity Transform 的内存特征：
 *   +0x00  Quaternion m_LocalRotation  (x,y,z,w)  x²+y²+z²+w² ≈ 1
 *   +0x10  Vector3    m_LocalPosition
 *   +0x1C  Vector3    m_LocalScale     （很多对象 ≈ (1,1,1)）
 * 这是 Unity 2021+ x64 的常见布局；我们同时试几个候选起点，命中率高的那个就是真的。
 *
 * 流程：
 *   1. 扫出相机 view/proj（同前）
 *   2. 反解相机世界坐标 camPos
 *   3. 扫 Transform 签名，记录位置
 *   4. 输出「离相机 < 300」的前 500 个，按距离排序
 *
 * 输出：F:\ek_dump\entities.txt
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

typedef struct { float d; uintptr_t addr; float p[3]; float q[4]; float s[3]; } ENT;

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
    L("=== payload14 transform scanner ===\npid=%lu GA=0x%p aspect=%.4f\n", GetCurrentProcessId(), hGA, g_aspect);
    L("[*] waiting 35s for world...\n");
    Sleep(35000);

    /* ---- 1) 找相机 ---- */
    uintptr_t addr=0x10000, maxAddr=0x00007FFFFFFFF000ULL;
    unsigned long long scanned=0; int regions=0;
    uintptr_t bv=0, bp=0;
    while(addr<maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT)&&(mbi.Type==MEM_PRIVATE)&&
                !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD))&&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>64 && sz<0x40000000ULL && base>=0x10000000ULL){
            const unsigned char* q=(const unsigned char*)base; size_t n=sz>64?sz-64:0;
            for(size_t i=0;i+64<=n;i+=4){
                if(bv && bp) break;
                const float* m=(const float*)(q+i);
                if(!bp && fabsf(m[15])<1e-3f && fabsf(m[11]+1.f)<1e-3f && IsProj(m)){
                    /* 配对：在 ±0x800 内找视图矩阵，且要求它带真实平移 */
                    uintptr_t pa = base + i;
                    uintptr_t lo = (pa > 0x800) ? pa - 0x800 : base;
                    uintptr_t hi = pa + 0x800;
                    if(lo < base) lo = base;
                    if(hi > base + n) hi = base + n;
                    for(uintptr_t s=(lo & ~3ULL); s + 64 <= hi; s += 4){
                        const float* v=(const float*)(s);
                        if(fabsf(v[15]-1.f) > 1e-3f) continue;
                        float tt = v[12]*v[12]+v[13]*v[13]+v[14]*v[14];
                        if(tt < 0.25f) continue;                 /* 排除单位矩阵 */
                        if(!IsView(v)) continue;
                        bp = pa; bv = s; break;
                    }
                }
            }
            scanned+=sz; regions++;
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }
    g_view=bv; g_proj=bp;
    if(g_view){
        const float* v=(const float*)g_view;
        g_cam[0]=-(v[0]*v[12]+v[1]*v[13]+v[2]*v[14]);
        g_cam[1]=-(v[4]*v[12]+v[5]*v[13]+v[6]*v[14]);
        g_cam[2]=-(v[8]*v[12]+v[9]*v[13]+v[10]*v[14]);
    }
    L("[+] camera view=0x%llX proj=0x%llX camPos=(%.2f, %.2f, %.2f)  (scanned %llu MB)\n",
      (unsigned long long)g_view,(unsigned long long)g_proj, g_cam[0],g_cam[1],g_cam[2], scanned/1048576);

    /* ---- 2) 扫 Transform 签名 ---- */
    static ENT ents[4000];
    int ne = 0;
    addr=0x10000; regions=0; scanned=0;
    DWORD t0=GetTickCount();
    while(addr<maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT)&&(mbi.Type==MEM_PRIVATE)&&
                !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD))&&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>64 && sz<0x40000000ULL && base>=0x10000000ULL){
            const unsigned char* q=(const unsigned char*)base; size_t n=sz>64?sz-64:0;
            for(size_t i=0;i+64<=n;i+=4){
                const float* f=(const float*)(q+i);
                /* 四元数归一化 */
                float qq = f[0]*f[0]+f[1]*f[1]+f[2]*f[2]+f[3]*f[3];
                if(qq < 0.999f || qq > 1.001f) continue;
                /* 位置有限且不太离谱 */
                if(!fin(f[4])||!fin(f[5])||!fin(f[6])) continue;
                /* 缩放 ≈ 1 */
                float s0=f[7],s1=f[8],s2=f[9];
                if(fabsf(s0-1.f)>0.001f||fabsf(s1-1.f)>0.001f||fabsf(s2-1.f)>0.001f) continue;
                /* 位置向量长度合理 */
                float pl = sqrtf(f[4]*f[4]+f[5]*f[5]+f[6]*f[6]);
                if(pl > 1e5f) continue;
                if(pl < 0.0001f) continue;
                if(ne < 4000){
                    float dx=f[4]-g_cam[0], dy=f[5]-g_cam[1], dz=f[6]-g_cam[2];
                    ents[ne].d = sqrtf(dx*dx+dy*dy+dz*dz);
                    ents[ne].addr = base+i-0;      /* 四元数起点（Transform + 0x38 附近） */
                    ents[ne].p[0]=f[4]; ents[ne].p[1]=f[5]; ents[ne].p[2]=f[6];
                    ents[ne].q[0]=f[0]; ents[ne].q[1]=f[1]; ents[ne].q[2]=f[2]; ents[ne].q[3]=f[3];
                    ents[ne].s[0]=s0; ents[ne].s[1]=s1; ents[ne].s[2]=s2;
                    ne++;
                }
            }
            scanned+=sz; regions++;
            if(regions%800==0) L("[scan] regions=%d scanned=%llu MB found=%d t=%lus\n",
                                 regions,scanned/1048576,ne,(GetTickCount()-t0)/1000);
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }
    L("\n[+] transform 候选: %d 个（扫了 %llu MB / %d 区）\n", ne, scanned/1048576, regions);

    /* ---- 3) 按离相机距离排序，输出去重后的前 300 ---- */
    /* 简单插入排序（取前 300） */
    for(int i=1;i<ne;i++){
        ENT k=ents[i]; int j=i-1;
        while(j>=0 && ents[j].d>k.d){ ents[j+1]=ents[j]; j--; }
        ents[j+1]=k;
    }
    L("\n=== 离相机最近的 120 个实体 ===\n");
    L("%-6s %-16s %-34s %s\n","#","addr","position","dist");
    int shown=0; float lastp[3]={1e9f,1e9f,1e9f};
    for(int i=0;i<ne && shown<120;i++){
        /* 位置去重（同一物体多份拷贝） */
        if(fabsf(ents[i].p[0]-lastp[0])<0.01f &&
           fabsf(ents[i].p[1]-lastp[1])<0.01f &&
           fabsf(ents[i].p[2]-lastp[2])<0.01f) continue;
        lastp[0]=ents[i].p[0]; lastp[1]=ents[i].p[1]; lastp[2]=ents[i].p[2];
        L("%-6d 0x%012llX  (%9.2f,%9.2f,%9.2f)  %8.2f\n",
          shown, (unsigned long long)ents[i].addr,
          ents[i].p[0],ents[i].p[1],ents[i].p[2], ents[i].d);
        shown++;
    }
    L("\n=== DONE candidates=%d unique_shown=%d ===\n", ne, shown);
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
