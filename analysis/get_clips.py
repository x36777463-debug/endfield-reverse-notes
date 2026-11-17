import os, csv
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
rows=list(csv.DictReader(open(r"F:\ek_dump\vfs_index\vfs_index.tsv",encoding="utf-8"),delimiter="\t"))
cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith(".chk"): cmap[f.rsplit(".",1)[0].upper()]=os.path.join(root,f)

targets = ["09013ce24aa961437370f408","3e43509f5d153873041f9006","2bdc7a3b317ce91d33f50d2a"]
out = r"D:\ef\clips"
os.makedirs(out, exist_ok=True)
for t in targets:
    hit = next((r for r in rows if t in r["name"]), None)
    if not hit:
        print(f"✗ {t} 没在索引里"); continue
    p = cmap.get(hit["chunk"].upper())
    if not p: print(f"✗ {t} chunk 找不到"); continue
    with open(p,"rb") as f:
        f.seek(int(hit["off"])); data=f.read(int(hit["len"]))
    dst = os.path.join(out, os.path.basename(hit["name"]))
    open(dst,"wb").write(data)
    print(f"✓ {os.path.basename(hit['name'])}  {len(data):,} B  -> {dst}")
    print(f"   off={hit['off']} chunk={hit['chunk'][:12]}… enc={hit['enc']}")
