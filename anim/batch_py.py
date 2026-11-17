import os, subprocess, concurrent.futures as cf, time
RAW=r"G:\ef_anim\acl_raw"; OUT=r"G:\ef_anim\values"; EXE=r"D:\ef\acl_decompress_all.exe"
files=[os.path.join(r,f) for r,_,fs in os.walk(RAW) for f in fs if f.endswith(".transform.bin")]
print(f"待解压 {len(files)} 个", flush=True)
def work(fp):
    name=os.path.basename(fp)[:-len(".transform.bin")]
    d=os.path.join(OUT,name)
    if os.path.exists(os.path.join(d,"values.f32")): return "skip"
    os.makedirs(d,exist_ok=True)
    try:
        r=subprocess.run([EXE,fp,d],capture_output=True,timeout=120)
        return "ok" if (r.returncode==0 and os.path.exists(os.path.join(d,"values.f32"))) else "fail"
    except Exception: return "fail"
t0=time.time(); ok=fail=skip=0
with cf.ThreadPoolExecutor(max_workers=8) as ex:
    for i,res in enumerate(ex.map(work, files),1):
        if res=="ok": ok+=1
        elif res=="fail": fail+=1
        else: skip+=1
        if i%50==0: print(f"[{i}/{len(files)}] ok={ok} fail={fail} skip={skip}  {time.time()-t0:.0f}s", flush=True)
total=sum(os.path.getsize(os.path.join(r,f)) for r,_,fs in os.walk(OUT) for f in fs)
print(f"\nDONE ok={ok} fail={fail} skip={skip}  总大小 {total/1024**3:.2f} GB", flush=True)
