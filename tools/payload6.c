/*
 * payload6.c —— 精确定位 Camera：同时找「视图矩阵」和「投影矩阵」
 *
 * 上一版命中 29 万个（UI 的仿射矩阵全被抓了）。
 * 本版判据收紧：
 *
 *   视图矩阵 V（worldToCameraMatrix）:
 *     m[3]=m[7]=m[11]=0, m[15]≈1
 *     左上 3x3 正交、det>0.9（真旋转，不是镜像）
 *     |平移| = sqrt(m12²+m13²+m14²) > 2      ← 关键：排除 UI（UI 平移≈0）
 *
 *   投影矩阵 P（projectionMatrix，透视）:
 *     m[15]≈0, |m[11]|≈1（通常 -1）
 *     m[0]>0.1, m[5]>0.1                     ← 透视缩放
 *
 * 输出：
 *   F:\ek_dump\camera_view.txt   视图矩阵候选（含地址和 16 个 float）
 *   F:\ek_dump\camera_proj.txt   投影矩阵候选
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>

static FILE* fv = NULL;
static FILE* fp = NULL;

static void LV(const char* fmt, ...)
{ if(!fv) return; va_list ap; va_start(ap,fmt); vfprintf(fv,fmt,ap); va_end(ap); fflush(fv); }
static void LP(const char* fmt, ...)
{ if(!fp) return; va_list ap; va_start(ap,fmt); vfprintf(fp,fmt,ap); va_end(ap); fflush(fp); }

static int fin(float v){ return v > -1e7f && v < 1e7f; }

static float Det3(const float* m)
{
    return m[0]*(m[5]*m[10]-m[6]*m[9])
         - m[4]*(m[1]*m[10]-m[2]*m[9])
         + m[8]*(m[1]*m[6]-m[2]*m[5]);
}

static int IsViewM(const float* m)
{
    if(!(m[15] > 0.999f && m[15] < 1.001f)) return 0;
    if(fabsf(m[3])>1e-3f || fabsf(m[7])>1e-3f || fabsf(m[11])>1e-3f) return 0;
    if(!fin(m[0])||!fin(m[5])||!fin(m[10])) return 0;
    float d = Det3(m);
    if(d < 0.9f || d > 1.1f) return 0;
    /* 正交性（行向量） */
    float r0[3]={m[0],m[4],m[8]}, r1[3]={m[1],m[5],m[9]};
    float l0=r0[0]*r0[0]+r0[1]*r0[1]+r0[2]*r0[2];
    float l1=r1[0]*r1[0]+r1[1]*r1[1]+r1[2]*r1[2];
    if(fabsf(l0-1.f)>0.03f || fabsf(l1-1.f)>0.03f) return 0;
    float dot = r0[0]*r1[0]+r0[1]*r1[1]+r0[2]*r1[2];
    if(fabsf(dot)>0.03f) return 0;
    /* 平移量：相机在世界里的位置，排除 UI */
    float t2 = m[12]*m[12]+m[13]*m[13]+m[14]*m[14];
    if(t2 < 400.0f) return 0;        /* |t| < 20 丢弃（UI/小物件） */
    return 1;
}

static int IsProjM(const float* m)
{
    if(fabsf(m[15]) > 1e-3f) return 0;                 /* 投影矩阵 m15 = 0 */
    if(fabsf(fabsf(m[11]) - 1.0f) > 1e-3f) return 0;   /* m11 = ±1 */
    if(!(m[0] > 0.1f) || !(m[5] > 0.1f)) return 0;      /* 透视缩放 > 0 */
    if(!fin(m[0])||!fin(m[5])||!fin(m[10])||!fin(m[14])) return 0;
    if(fabsf(m[1])>1e-3f || fabsf(m[4])>1e-3f) return 0;/* 无斜切 */
    return 1;
}

static void DumpM(FILE* f, const char* tag, uintptr_t addr, uintptr_t region, const float* m)
{
    if(f==fv) LV("\n[%s] addr=0x%llX (region=0x%llX +0x%llX)\n",
                 tag,(unsigned long long)addr,(unsigned long long)region,(unsigned long long)(addr-region));
    else      LP("\n[%s] addr=0x%llX (region=0x%llX +0x%llX)\n",
                 tag,(unsigned long long)addr,(unsigned long long)region,(unsigned long long)(addr-region));
    char buf[400];
    for(int r=0;r<4;r++){
        sprintf_s(buf,sizeof(buf),"    %13.6f %13.6f %13.6f %13.6f\n",
                  m[r*4+0],m[r*4+1],m[r*4+2],m[r*4+3]);
        if(f==fv) LV("%s",buf); else LP("%s",buf);
    }
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fv = _wfopen(L"F:\\ek_dump\\camera_view.txt", L"w");
    fp = _wfopen(L"F:\\ek_dump\\camera_proj.txt", L"w");
    if(!fv || !fp) return 1;

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    LV("=== payload6 camera locator ===\npid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);
    LP("=== payload6 camera locator ===\npid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);

    LV("[*] waiting 30s for world load...\n");
    Sleep(30000);

    uintptr_t addr = 0x10000, maxAddr = 0x00007FFFFFFFF000ULL;
    unsigned long long scanned=0; int regions=0;
    int nv=0, np=0;
    DWORD t0=GetTickCount();

    while(addr < maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;

        BOOL ok = (mbi.State==MEM_COMMIT) && (mbi.Type==MEM_PRIVATE) &&
                  !(mbi.Protect & (PAGE_NOACCESS|PAGE_GUARD)) &&
                  (mbi.Protect & (PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>64 && sz<0x40000000ULL){
            const unsigned char* q=(const unsigned char*)base;
            size_t n = sz>64 ? sz-64 : 0;
            for(size_t i=0;i+64<=n;i+=4){
                const float* m=(const float*)(q+i);
                /* 先快速判断两种特征 */
                if(m[15] > 0.999f && m[15] < 1.001f){
                    if(IsViewM(m)){
                        static float lastV[16]; static int haveV = 0;
                        if(!haveV || memcmp(lastV, m, 64) != 0){
                            memcpy(lastV, m, 64); haveV = 1;
                            if(nv < 20000) DumpM(fv,"VIEW",base+i,base,m);
                            nv++;
                        }
                    }
                } else if(fabsf(m[15]) < 1e-3f && fabsf(fabsf(m[11])-1.f) < 1e-3f){
                    if(IsProjM(m)){
                        static float lastP[16]; static int haveP = 0;
                        if(!haveP || memcmp(lastP, m, 64) != 0){
                            memcpy(lastP, m, 64); haveP = 1;
                            if(np < 5000) DumpM(fp,"PROJ",base+i,base,m);
                            np++;
                        }
                    }
                }
            }
            scanned += sz; regions++;
            if(regions % 500 == 0)
                LV("[progress] regions=%d scanned=%llu MB view=%d proj=%d t=%lus\n",
                   regions, scanned/1048576, nv, np, (GetTickCount()-t0)/1000);
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }

    LV("\n=== DONE regions=%d scanned=%llu MB view_hits=%d proj_hits=%d t=%lus ===\n",
       regions, scanned/1048576, nv, np, (GetTickCount()-t0)/1000);
    LP("\n=== DONE regions=%d scanned=%llu MB view_hits=%d proj_hits=%d t=%lus ===\n",
       regions, scanned/1048576, nv, np, (GetTickCount()-t0)/1000);
    if(fv){fclose(fv);fv=NULL;} if(fp){fclose(fp);fp=NULL;}
    return 0;
}

BOOL APIENTRY DllMain(HMODULE hMod, DWORD reason, LPVOID lpReserved)
{
    (void)lpReserved;
    if(reason==DLL_PROCESS_ATTACH){ DisableThreadLibraryCalls(hMod);
        HANDLE t=CreateThread(NULL,0,Worker,NULL,0,NULL); if(t) CloseHandle(t); }
    return TRUE;
}
