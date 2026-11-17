import os, re, csv
from collections import defaultdict
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"
rows = list(csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t'))
by_chunk = defaultdict(list)
for r in rows: by_chunk[r['chunk'].upper()].append(r)
for k in by_chunk: by_chunk[k].sort(key=lambda r:int(r['off']))

def find_at(lst, off):
    lo,hi=0,len(lst)-1
    while lo<=hi:
        mid=(lo+hi)//2; r=lst[mid]; o=int(r['off']); l=int(r['len'])
        if off<o: hi=mid-1
        elif off>=o+l: lo=mid+1
        else: return r
    return None

cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith('.chk'): cmap[f.rsplit('.',1)[0].upper()]=os.path.join(root,f)

# 挑最大的 3 个 chunk，各扫前 150MB
big = sorted(cmap.items(), key=lambda kv: -os.path.getsize(kv[1]))[:3]
PAT = re.compile(rb'(Assets/[A-Za-z0-9_/\.\+\-]{6,200})')
for md5, path in big:
    sz=os.path.getsize(path)
    print(f"\n=== {os.path.basename(path)}  {sz/1048576:.0f} MB ===")
    with open(path,'rb') as f: data=f.read(min(sz, 150*1024*1024))
    hits=list(PAT.finditer(data))
    print(f"  前 {len(data)/1048576:.0f} MB 里找到 {len(hits)} 个 Assets/ 路径")
    if not hits: continue
    mp=defaultdict(set)
    for m in hits[:5000]:
        rec=find_at(by_chunk.get(md5,[]), m.start())
        if rec: mp[rec['name']].add(m.group(1).decode('ascii','replace'))
    print(f"  映射到 {len(mp)} 个 bundle")
    for b,assets in list(mp.items())[:4]:
        print(f"\n  [{b}]  {len(assets)} 个路径:")
        for a in list(assets)[:8]: print(f"     {a}")
    chars=[a for s in mp.values() for a in s if any(k in a.lower() for k in ('char','npc','actor','avatar'))]
    if chars:
        print(f"\n  ★ 角色相关 {len(chars)} 个:")
        for c in chars[:12]: print(f"     {c}")
    break
