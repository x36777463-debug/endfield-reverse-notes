import os, csv, shutil
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
rows=list(csv.DictReader(open(r"F:\ek_dump\vfs_index\vfs_index.tsv",encoding="utf-8"),delimiter="\t"))
cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith(".chk"): cmap[f.rsplit(".",1)[0].upper()]=os.path.join(root,f)

def extract(prefix, outdir):
    sel=[r for r in rows if r["name"].startswith(prefix)]
    n=0; sz=0
    for r in sel:
        p=cmap.get(r["chunk"].upper())
        if not p: continue
        tgt=os.path.join(outdir, r["name"].replace("/", "\\"))
        os.makedirs(os.path.dirname(tgt), exist_ok=True)
        with open(p,"rb") as f:
            f.seek(int(r["off"])); data=f.read(int(r["len"]))
        open(tgt,"wb").write(data)
        n+=1; sz+=len(data)
    print(f"  {prefix}  ->  {n} 个, {sz/1048576:.1f} MB  -> {outdir}")
    return n

print("提取中...")
extract("Data/IrradianceVolume/PC/gacha",        r"F:\ek_dump\extracted_lighting")
extract("Data/IrradianceVolume/PC/base01_lv001", r"F:\ek_dump\extracted_lighting")
extract("Data/Json/StringPool",                  r"F:\ek_dump\extracted_text")
