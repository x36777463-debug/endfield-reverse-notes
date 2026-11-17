/*
 * payload11.c —— 进程内透明覆盖层（HUD）
 *
 * 已经确认：
 *   - 我们能注入并长期存活在 ACE 眼皮底下
 *   - 主相机的 view/proj 矩阵地址是活的（相机动就变）
 *
 * 本版做的事：
 *   1. 扫出相机矩阵地址（复用 payload8 的判据）
 *   2. 创建一个 WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST 的全屏透明窗口
 *      （鼠标点击穿透，永远在最上层）
 *   3. 用 GDI 在上面实时画：相机世界坐标 / FOV / 帧计数
 *      + 屏幕中心十字准星
 *
 * 这一步验证的是「我们能在游戏画面上画画」——之后把实体坐标套进 W2S 就是 ESP。
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <math.h>

static FILE* fo = NULL;
static double   g_aspect = 0;
static uintptr_t g_view = 0, g_proj = 0;
static volatile LONG g_frames = 0;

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
    double asp = (double)m[5]/(double)m[0];
    if(g_aspect > 0.1 && fabs(asp - g_aspect) > 0.2) return 0;
    return 1;
}

typedef struct { DWORD pid; HWND best; LONG area; RECT rc; } FINDW;
static BOOL CALLBACK EnumWndProc(HWND h, LPARAM lp)
{
    FINDW* f=(FINDW*)lp; DWORD pid=0;
    GetWindowThreadProcessId(h,&pid);
    if(pid != f->pid || !IsWindowVisible(h)) return TRUE;
    RECT r; if(!GetClientRect(h,&r)) return TRUE;
    LONG a=(r.right-r.left)*(r.bottom-r.top);
    if(a > f->area){ f->area=a; f->best=h; f->rc=r; }
    return TRUE;
}

/* ---------------- 覆盖层 ---------------- */
static HWND g_ov = NULL;
static int  g_w = 1920, g_h = 1080;

static LRESULT CALLBACK OvProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if(m == WM_DESTROY){ PostQuitMessage(0); return 0; }
    return DefWindowProcW(h, m, w, l);
}

static DWORD WINAPI OverlayThread(LPVOID p)
{
    (void)p;
    WNDCLASSEXW wc; ZeroMemory(&wc, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = OvProc;
    wc.hInstance = GetModuleHandleW(NULL);
    wc.lpszClassName = L"EkOvHud";
    RegisterClassExW(&wc);

    g_ov = CreateWindowExW(
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        L"EkOvHud", L"hud",
        WS_POPUP,
        0, 0, g_w, g_h,
        NULL, NULL, wc.hInstance, NULL);
    if(!g_ov){ L("[-] CreateWindowEx failed err=%lu\n", GetLastError()); return 0; }
    ShowWindow(g_ov, SW_SHOWNOACTIVATE);
    L("[+] overlay window created %dx%d hwnd=0x%p\n", g_w, g_h, g_ov);

    HDC screen = GetDC(NULL);
    HDC mem = CreateCompatibleDC(screen);
    HBITMAP bmp = CreateCompatibleBitmap(screen, g_w, g_h);
    SelectObject(mem, bmp);

    HFONT font = CreateFontW(22,0,0,0,FW_BOLD,0,0,0,DEFAULT_CHARSET,0,0,0,0,L"Consolas");
    HGDIOBJ oldFont = SelectObject(mem, font);
    HPEN penCross = CreatePen(PS_SOLID, 2, RGB(0,255,120));
    HGDIOBJ oldPen = SelectObject(mem, penCross);

    MSG msg;
    for(;;){
        while(PeekMessageW(&msg, NULL, 0, 0, PM_REMOVE)){
            if(msg.message == WM_QUIT) goto done;
            TranslateMessage(&msg); DispatchMessageW(&msg);
        }

        /* 清成透明 */
        RECT rc = { 0,0,g_w,g_h };
        HBRUSH br = (HBRUSH)GetStockObject(BLACK_BRUSH);
        FillRect(mem, &rc, br);
        SetBkMode(mem, TRANSPARENT);

        /* 粗红边框：一眼看出覆盖层是否生效 */
        {
            HBRUSH rb = CreateSolidBrush(RGB(255,0,0));
            RECT e;
            e.left=0; e.top=0; e.right=g_w; e.bottom=6;                       FillRect(mem,&e,rb);
            e.top=g_h-6; e.bottom=g_h;                                         FillRect(mem,&e,rb);
            e.left=0; e.right=6; e.top=0; e.bottom=g_h;                        FillRect(mem,&e,rb);
            e.left=g_w-6; e.right=g_w;                                         FillRect(mem,&e,rb);
            DeleteObject(rb);
        }

        /* 十字准星 */
        int cx = g_w/2, cy = g_h/2;
        MoveToEx(mem, cx-14, cy, NULL); LineTo(mem, cx-4, cy);
        MoveToEx(mem, cx+4, cy, NULL);  LineTo(mem, cx+14, cy);
        MoveToEx(mem, cx, cy-14, NULL); LineTo(mem, cx, cy-4);
        MoveToEx(mem, cx, cy+4, NULL);  LineTo(mem, cx, cy+14);

        /* 文字：相机坐标 */
        wchar_t buf[256];
        double camx=0,camy=0,camz=0; int ok = 0;
        if(g_view){
            const float* v = (const float*)g_view;
            camx = -(v[0]*v[12] + v[1]*v[13] + v[2]*v[14]);
            camy = -(v[4]*v[12] + v[5]*v[13] + v[6]*v[14]);
            camz = -(v[8]*v[12] + v[9]*v[13] + v[10]*v[14]);
            ok = IsView(v);
        }
        double fov = 0;
        if(g_proj){ const float* p=(const float*)g_proj; if(p[5]>0.01f) fov = 2.0*atan(1.0/p[5])*57.2957795; }

        swprintf_s(buf, 256, L"Endfield HUD  frame=%ld", (long)g_frames);
        SetTextColor(mem, RGB(0,255,120));
        TextOutW(mem, 30, 30, buf, (int)wcslen(buf));
        swprintf_s(buf, 256, L"cam  = (%.2f, %.2f, %.2f)  %s", camx, camy, camz, ok?L"LIVE":L"STALE");
        TextOutW(mem, 30, 60, buf, (int)wcslen(buf));
        swprintf_s(buf, 256, L"fov  = %.1f deg   view=0x%llX", fov, (unsigned long long)g_view);
        TextOutW(mem, 30, 90, buf, (int)wcslen(buf));

        /* 分层窗口必须用 UpdateLayeredWindow 提交，BitBlt 无效 */
        {
            POINT ptSrc = { 0, 0 };
            POINT ptDst = { 0, 0 };
            SIZE  sz    = { g_w, g_h };
            BLENDFUNCTION bf;
            bf.BlendOp = AC_SRC_OVER;
            bf.BlendFlags = 0;
            bf.SourceConstantAlpha = 255;
            bf.AlphaFormat = 0;
            if(!UpdateLayeredWindow(g_ov, NULL, &ptDst, &sz, mem, &ptSrc, RGB(0,0,0), &bf, ULW_COLORKEY)){
                static int once = 0;
                if(!once){ once = 1; L("[-] UpdateLayeredWindow failed err=%lu\n", GetLastError()); }
            }
        }

        InterlockedIncrement(&g_frames);
        if((g_frames & 63) == 0){   /* 约每秒 */
            SetWindowPos(g_ov, HWND_TOPMOST, 0, 0, g_w, g_h, SWP_NOACTIVATE|SWP_SHOWWINDOW);
        }
        Sleep(16);
    }
done:
    SelectObject(mem, oldFont); SelectObject(mem, oldPen);
    DeleteObject(bmp); DeleteObject(font); DeleteObject(penCross);
    DeleteDC(mem); ReleaseDC(NULL, screen);
    return 0;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    fo = _wfopen(L"F:\\ek_dump\\hud_log.txt", L"w");

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }

    FINDW fw; fw.pid=GetCurrentProcessId(); fw.best=NULL; fw.area=0; ZeroMemory(&fw.rc,sizeof(fw.rc));
    EnumWindows(EnumWndProc, (LPARAM)&fw);
    if(fw.rc.right > 0){ g_w = fw.rc.right; g_h = fw.rc.bottom; g_aspect = (double)g_w/g_h; }
    if(g_aspect < 0.1){
        g_w = GetSystemMetrics(SM_CXSCREEN); g_h = GetSystemMetrics(SM_CYSCREEN);
        if(g_h > 0) g_aspect = (double)g_w/g_h;
    }
    L("=== payload11 HUD ===\npid=%lu GA=0x%p screen=%dx%d aspect=%.4f\n",
      GetCurrentProcessId(), hGA, g_w, g_h, g_aspect);

    L("[*] waiting 25s for world...\n");
    Sleep(25000);

    /* 扫相机 */
    uintptr_t addr = 0x10000, maxAddr = 0x00007FFFFFFFF000ULL;
    unsigned long long scanned=0; int regions=0;
    /* 先扫一遍全量，只在「高地址(>=0x10000000)且带平移」时才采纳，避免抓到低地址假矩阵 */
    uintptr_t bestView = 0, bestProj = 0;
    while(addr < maxAddr){
        MEMORY_BASIC_INFORMATION mbi;
        if(VirtualQuery((LPCVOID)addr,&mbi,sizeof(mbi))!=sizeof(mbi)) break;
        uintptr_t base=(uintptr_t)mbi.BaseAddress; size_t sz=(size_t)mbi.RegionSize;
        BOOL ok=(mbi.State==MEM_COMMIT)&&(mbi.Type==MEM_PRIVATE)&&
                !(mbi.Protect&(PAGE_NOACCESS|PAGE_GUARD))&&
                (mbi.Protect&(PAGE_READWRITE|PAGE_EXECUTE_READWRITE|PAGE_READONLY|PAGE_EXECUTE_READ));
        if(ok && sz>64 && sz<0x40000000ULL){
            const unsigned char* q=(const unsigned char*)base;
            size_t n = sz>64?sz-64:0;
            for(size_t i=0;i+64<=n;i+=4){
                const float* m=(const float*)(q+i);
                if(base >= 0x10000000ULL){
                    if(!bestProj && fabsf(m[15])<1e-3f && fabsf(m[11]+1.f)<1e-3f && IsProj(m)) bestProj = base+i;
                    else if(!bestView && fabsf(m[15]-1.f)<1e-3f && IsView(m)){
                        float t2 = m[12]*m[12]+m[13]*m[13]+m[14]*m[14];
                        if(t2 > 1.0f) bestView = base+i;
                    }
                }
            }
            scanned+=sz; regions++;
        }
        uintptr_t nx=base+sz; if(nx<=addr) break; addr=nx;
    }
    g_view = bestView; g_proj = bestProj;
    L("[+] camera: view=0x%llX proj=0x%llX (scanned %llu MB / %d regions)\n",
      (unsigned long long)g_view,(unsigned long long)g_proj,scanned/1048576,regions);

    OverlayThread(NULL);     /* 直接在 worker 里跑 overlay 循环 */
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
