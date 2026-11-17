/*
 * payload2.c —— 进程内 IL2CPP 反射器
 *
 * 在游戏进程内部直接调用 GameAssembly.dll 导出的 il2cpp_* API，
 * 把「程序集 → 类 → 字段(偏移) / 方法」全部 dump 出来。
 *
 * 这比静态 Il2CppDumper 强：不需要 registration 表，偏移是运行时的精确值。
 *
 * 输出：
 *   F:\ek_dump\il2cpp_dump.txt    全量类/字段/方法
 *   F:\ek_dump\il2cpp_key.txt     只挑关键类（Camera/Player/Entity/Unit/...）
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
typedef void*   (*fn_class_get_parent)(void* klass);
typedef int32_t (*fn_class_instance_size)(void* klass);
typedef void*   (*fn_class_get_fields)(void* klass, void** iter);
typedef const char* (*fn_field_get_name)(void* field);
typedef size_t  (*fn_field_get_offset)(void* field);
typedef void*   (*fn_field_get_type)(void* field);
typedef char*   (*fn_type_get_name)(void* type);
typedef void    (*fn_free)(void* p);
typedef void*   (*fn_class_get_methods)(void* klass, void** iter);
typedef const char* (*fn_method_get_name)(void* method);
typedef const void* (*fn_method_get_pointer)(void* method);
typedef uint32_t (*fn_method_get_param_count)(void* method);
typedef uint32_t (*fn_method_get_flags)(void* method);
typedef void    (*fn_thread_attach)(void* domain);

typedef struct {
    fn_domain_get dg;
    fn_domain_get_assemblies dga;
    fn_assembly_get_image agi;
    fn_image_get_name ign;
    fn_image_get_class_count igcc;
    fn_image_get_class igc;
    fn_class_get_name cgn;
    fn_class_get_namespace cgns;
    fn_class_get_parent cgp;
    fn_class_instance_size cis;
    fn_class_get_fields cgf;
    fn_field_get_name fgn;
    fn_field_get_offset fgo;
    fn_field_get_type fgt;
    fn_type_get_name tgn;
    fn_free fr;
    fn_class_get_methods cgm;
    fn_method_get_name mgn;
    fn_method_get_pointer mgp;
    fn_method_get_param_count mgpc;
    fn_method_get_flags mgf;
    fn_thread_attach ta;
} IL2API;

static IL2API g;
static FILE* g_all = NULL;
static FILE* g_key = NULL;

#define RESOLVE(dst, name) do { \
    *(FARPROC*)&g.dst = GetProcAddress(hGA, name); \
    if(!g.dst) logline("  [miss] %s\n", name); \
} while(0)

static void logline(const char* fmt, ...)
{
    if(!g_all) return;
    va_list ap; va_start(ap, fmt); vfprintf(g_all, fmt, ap); va_end(ap);
}

static int IsKeyClass(const char* ns, const char* nm)
{
    static const char* keys[] = {
        "Camera","CameraManager","Player","PlayerManager","Character","Entity",
        "Unit","Actor","Pawn","Avatar","Monster","Enemy","Npc","NPC","Transform",
        "GameObject","Component","Behaviour","Matrix4x4","Vector3","Quaternion",
        "SceneManager","World","Battle","Skill","Buff","Spawn","Team"
    };
    for(int i=0;i<(int)(sizeof(keys)/sizeof(keys[0]));i++)
        if(strstr(nm, keys[i])) return 1;
    return 0;
}

static DWORD WINAPI Worker(LPVOID p)
{
    (void)p;
    CreateDirectoryW(L"F:\\ek_dump", NULL);
    g_all = _wfopen(L"F:\\ek_dump\\il2cpp_dump.txt", L"w");
    g_key = _wfopen(L"F:\\ek_dump\\il2cpp_key.txt", L"w");
    if(!g_all || !g_key) return 1;
    logline("=== in-process il2cpp dumper ===\npid=%lu\n", GetCurrentProcessId());

    /* 等 GameAssembly 加载（注入时可能还没加载） */
    HMODULE hGA = NULL;
    for(int i=0;i<1200;i++){
        hGA = GetModuleHandleW(L"GameAssembly.dll");
        if(hGA) break;
        Sleep(100);
    }
    if(!hGA){ logline("[-] GameAssembly never loaded\n"); return 1; }
    logline("[+] GameAssembly = 0x%p (waited %d ms)\n", hGA, 0);

    RESOLVE(dg,"il2cpp_domain_get");
    RESOLVE(dga,"il2cpp_domain_get_assemblies");
    RESOLVE(agi,"il2cpp_assembly_get_image");
    RESOLVE(ign,"il2cpp_image_get_name");
    RESOLVE(igcc,"il2cpp_image_get_class_count");
    RESOLVE(igc,"il2cpp_image_get_class");
    RESOLVE(cgn,"il2cpp_class_get_name");
    RESOLVE(cgns,"il2cpp_class_get_namespace");
    RESOLVE(cgp,"il2cpp_class_get_parent");
    RESOLVE(cis,"il2cpp_class_get_instance_size");
    RESOLVE(cgf,"il2cpp_class_get_fields");
    RESOLVE(fgn,"il2cpp_field_get_name");
    RESOLVE(fgo,"il2cpp_field_get_offset");
    RESOLVE(fgt,"il2cpp_field_get_type");
    RESOLVE(tgn,"il2cpp_type_get_name");
    RESOLVE(fr,"il2cpp_free");
    RESOLVE(cgm,"il2cpp_class_get_methods");
    RESOLVE(mgn,"il2cpp_method_get_name");
    RESOLVE(mgp,"il2cpp_method_get_pointer");
    RESOLVE(mgpc,"il2cpp_method_get_param_count");
    RESOLVE(mgf,"il2cpp_method_get_flags");
    RESOLVE(ta,"il2cpp_thread_attach");

    if(!g.dg || !g.dga || !g.agi){ logline("[-] core exports missing\n"); return 1; }

    void* domain = g.dg();
    logline("[+] domain = 0x%p\n", domain);
    if(!domain) return 1;

    /* 关键：必须把当前线程挂到 IL2CPP 域上，否则 GC 会报
       "Collecting from unknown thread" 直接崩 */
    if(g.ta){ g.ta(domain); logline("[+] thread attached to domain\n"); }
    else    { logline("[!] no il2cpp_thread_attach, risky\n"); }

    size_t nAsm = 0;
    void** asms = g.dga(domain, &nAsm);
    logline("[+] assemblies = %llu\n\n", (unsigned long long)nAsm);

    int totalClasses = 0, totalFields = 0;
    for(size_t a=0; a<nAsm; a++){
        void* img = g.agi(asms[a]);
        const char* iname = img && g.ign ? g.ign(img) : "?";
        logline("\n########## IMAGE %s ##########\n", iname);

        size_t ncls = 0;
        if(g.igcc) ncls = g.igcc(img);
        if(ncls > 200000) ncls = 200000;

        for(size_t c=0; c<ncls; c++){
            void* k = g.igc ? g.igc(img, c) : NULL;
            if(!k) continue;
            const char* nm = g.cgn ? g.cgn(k) : "?";
            const char* ns = g.cgns ? g.cgns(k) : "";
            int32_t isz = g.cis ? g.cis(k) : -1;
            totalClasses++;

            int key = IsKeyClass(ns, nm);
            FILE* out = key ? g_key : g_all;

            logline("\n", 0);
            fprintf(out, "\nclass %s%s%s  size=0x%X  [%s]\n",
                    ns && ns[0] ? ns : "", ns && ns[0] ? "." : "", nm, (unsigned)isz, iname);
            if(key) logline("KEY class %s.%s size=0x%X\n", ns, nm, (unsigned)isz);

            /* fields */
            if(g.cgf && g.fgn && g.fgo){
                void* iter = NULL;
                void* f;
                while((f = g.cgf(k, &iter)) != NULL){
                    const char* fn = g.fgn(f);
                    size_t off = g.fgo(f);
                    char* tn = (g.fgt && g.tgn) ? g.tgn(g.fgt(f)) : NULL;
                    fprintf(out, "  field %-40s off=0x%04llX  type=%s\n",
                            fn ? fn : "?", (unsigned long long)off, tn ? tn : "?");
                    if(tn && g.fr) g.fr(tn);
                    totalFields++;
                }
            }
            /* methods */
            if(g.cgm && g.mgn){
                void* it2 = NULL; void* m; int mc = 0;
                while((m = g.cgm(k, &it2)) != NULL && mc < 400){
                    const char* mn = g.mgn(m);
                    const void* fp = g.mgp ? g.mgp(m) : NULL;
                    fprintf(out, "  method %-40s ptr=%p params=%u\n",
                            mn ? mn : "?", fp, g.mgpc ? g.mgpc(m) : 0);
                    mc++;
                }
            }
        }
    }

    logline("\n=== done: classes=%d fields=%d ===\n", totalClasses, totalFields);
    if(g_all){ fflush(g_all); fclose(g_all); g_all=NULL; }
    if(g_key){ fflush(g_key); fclose(g_key); g_key=NULL; }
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
