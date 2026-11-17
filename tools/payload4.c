/*
 * payload4.c —— 零分配版进程内 IL2CPP 反射器
 *
 * 上一版崩在 "Fatal error in GC / Collecting from unknown thread"，
 * 根因是 il2cpp_type_get_name() 会分配托管内存 → 触发 GC → 我们的线程没被 GC 认识。
 *
 * 本版策略：
 *  1) 等 il2cpp 真正就绪（assemblies 数量稳定且 > 50，连续 3 次）
 *  2) 调用 il2cpp_thread_attach(domain)
 *  3) 只用「不分配」的 API：
 *       il2cpp_image_get_name      (返回静态字符串，不分配)
 *       il2cpp_class_get_name/namespace (不分配)
 *       il2cpp_class_get_fields/field_get_name/field_get_offset (不分配)
 *       il2cpp_class_get_methods/method_get_name/method_get_pointer (不分配)
 *     完全不用 il2cpp_type_get_name / il2cpp_free
 *  4) 输出两个文件：全量 dump + 关键类 dump
 */
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <stddef.h>
#include <stdarg.h>
#include <string.h>

typedef void*   (*fn_domain_get)(void);
typedef void**  (*fn_domain_get_assemblies)(void* domain, size_t* count);
typedef void*   (*fn_assembly_get_image)(void* assembly);
typedef const char* (*fn_image_get_name)(void* image);
typedef size_t  (*fn_image_get_class_count)(void* image);
typedef void*   (*fn_image_get_class)(void* image, size_t index);
typedef const char* (*fn_class_get_name)(void* klass);
typedef const char* (*fn_class_get_namespace)(void* klass);
typedef int32_t (*fn_class_instance_size)(void* klass);
typedef void*   (*fn_class_get_fields)(void* klass, void** iter);
typedef const char* (*fn_field_get_name)(void* field);
typedef size_t  (*fn_field_get_offset)(void* field);
typedef void*   (*fn_class_get_methods)(void* klass, void** iter);
typedef const char* (*fn_method_get_name)(void* method);
typedef const void* (*fn_method_get_pointer)(void* method);
typedef uint32_t (*fn_method_get_param_count)(void* method);
typedef void    (*fn_thread_attach)(void* domain);

static fn_domain_get p_dg;
static fn_domain_get_assemblies p_dga;
static fn_assembly_get_image p_agi;
static fn_image_get_name p_ign;
static fn_image_get_class_count p_igcc;
static fn_image_get_class p_igc;
static fn_class_get_name p_cgn;
static fn_class_get_namespace p_cgns;
static fn_class_instance_size p_cis;
static fn_class_get_fields p_cgf;
static fn_field_get_name p_fgn;
static fn_field_get_offset p_fgo;
static fn_class_get_methods p_cgm;
static fn_method_get_name p_mgn;
static fn_method_get_pointer p_mgp;
static fn_method_get_param_count p_mgpc;
static fn_thread_attach p_ta;

static FILE* f_all = NULL;
static FILE* f_key = NULL;

static void L(const char* fmt, ...)
{
    if(!f_all) return;
    va_list ap; va_start(ap, fmt); vfprintf(f_all, fmt, ap); va_end(ap);
    fflush(f_all);
}

static int IsKey(const char* ns, const char* nm)
{
    static const char* k[] = {
        "Camera","Player","Character","Entity","Unit","Actor","Avatar","Monster",
        "Enemy","Npc","NPC","Transform","Matrix4x4","Vector3","Scene","World",
        "Battle","Skill","Buff","Spawn","Team","Manager"
    };
    (void)ns;
    for(int i=0;i<(int)(sizeof(k)/sizeof(k[0]));i++) if(strstr(nm,k[i])) return 1;
    return 0;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    f_all = _wfopen(L"F:\\ek_dump\\il2cpp_dump.txt", L"w");
    f_key = _wfopen(L"F:\\ek_dump\\il2cpp_key.txt", L"w");
    if(!f_all || !f_key) return 1;

    HMODULE hGA = NULL;
    for(int i=0;i<1800;i++){ hGA = GetModuleHandleW(L"GameAssembly.dll"); if(hGA) break; Sleep(100); }
    L("=== payload4 zero-alloc dumper ===\npid=%lu GA=0x%p\n", GetCurrentProcessId(), hGA);
    if(!hGA) return 1;

#define R(v,n) *(FARPROC*)&p_##v = GetProcAddress(hGA,n); if(!p_##v) L("  [miss] %s\n",n)
    R(dg,"il2cpp_domain_get");
    R(dga,"il2cpp_domain_get_assemblies");
    R(agi,"il2cpp_assembly_get_image");
    R(ign,"il2cpp_image_get_name");
    R(igcc,"il2cpp_image_get_class_count");
    R(igc,"il2cpp_image_get_class");
    R(cgn,"il2cpp_class_get_name");
    R(cgns,"il2cpp_class_get_namespace");
    R(cis,"il2cpp_class_get_instance_size");
    R(cgf,"il2cpp_class_get_fields");
    R(fgn,"il2cpp_field_get_name");
    R(fgo,"il2cpp_field_get_offset");
    R(cgm,"il2cpp_class_get_methods");
    R(mgn,"il2cpp_method_get_name");
    R(mgp,"il2cpp_method_get_pointer");
    R(mgpc,"il2cpp_method_get_param_count");
    R(ta,"il2cpp_thread_attach");
#undef R

    if(!p_dg || !p_dga || !p_agi){ L("[-] core exports missing\n"); return 1; }

    /* 等 il2cpp 真正就绪：assemblies 数量连续 3 次相同且 > 50 */
    void* domain = NULL;
    size_t nAsm = 0, prev = (size_t)-1; int stable = 0;
    for(int i=0;i<600;i++){
        domain = p_dg();
        if(domain){
            void** a = p_dga(domain, &nAsm);
            (void)a;
            if(nAsm > 50){
                if(nAsm == prev) stable++; else { stable = 0; prev = nAsm; }
                if(stable >= 3) break;
            }
        }
        Sleep(1000);
    }
    L("[+] domain=0x%p assemblies=%llu stable=%d\n", domain, (unsigned long long)nAsm, stable);
    if(!domain || nAsm < 50) { L("[-] il2cpp not ready\n"); return 1; }

    if(p_ta){ p_ta(domain); L("[+] thread attached\n"); }

    void** asms = p_dga(domain, &nAsm);
    L("[+] enumerating %llu assemblies...\n\n", (unsigned long long)nAsm);

    int nc = 0, nf = 0;
    for(size_t a=0;a<nAsm;a++){
        void* img = p_agi(asms[a]);
        if(!img) continue;
        const char* iname = p_ign ? p_ign(img) : "?";
        L("\n########## %s ##########\n", iname);

        size_t n = p_igcc ? p_igcc(img) : 0;
        if(n > 300000) n = 300000;
        for(size_t c=0;c<n;c++){
            void* k = p_igc ? p_igc(img, c) : NULL;
            if(!k) continue;
            const char* nm = p_cgn ? p_cgn(k) : "?";
            const char* ns = p_cgns ? p_cgns(k) : "";
            if(!nm) nm = "?";
            int32_t isz = p_cis ? p_cis(k) : -1;
            nc++;
            int key = IsKey(ns, nm);
            FILE* o = key ? f_key : f_all;
            fprintf(o, "\nclass %s%s%s size=0x%X [%s]\n",
                    ns?ns:"", (ns&&ns[0])?".":"", nm, (unsigned)isz, iname);

            if(p_cgf && p_fgn && p_fgo){
                void* it = NULL; void* f;
                while((f = p_cgf(k, &it)) != NULL){
                    fprintf(o, "  field %-44s off=0x%04llX\n",
                            p_fgn(f)?p_fgn(f):"?", (unsigned long long)p_fgo(f));
                    nf++;
                }
            }
            if(p_cgm && p_mgn){
                void* it2 = NULL; void* m; int mc = 0;
                while((m = p_cgm(k, &it2)) != NULL && mc < 300){
                    fprintf(o, "  method %-43s ptr=%p params=%u\n",
                            p_mgn(m)?p_mgn(m):"?", p_mgp?p_mgp(m):NULL, p_mgpc?p_mgpc(m):0);
                    mc++;
                }
            }
        }
        fflush(f_all); fflush(f_key);
        L("[img done] %s  classes=%d fields=%d\n", iname, nc, nf);
    }

    L("\n=== DONE classes=%d fields=%d ===\n", nc, nf);
    if(f_all){ fclose(f_all); f_all=NULL; }
    if(f_key){ fclose(f_key); f_key=NULL; }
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
