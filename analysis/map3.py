import os, re, csv
from collections import defaultdict, Counter
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"
rows = list(csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t'))

# 统计 Bundle 组里 .ab 分布在哪些 chunk
cnt = Counter(); size = Counter()
for r in rows:
    if r['name'].startswith('Data/Bundles/Windows/main'):
        cnt[r['chunk'].upper()] += 1
        size[r['chunk'].upper()] += int(r['len'])
print("=== Data/Bundles/Windows/main 的 chunk 分布 Top 10 ===")
for c,n in cnt.most_common(10):
    print(f"  {c[:20]}…  {n:>6} 个 .ab    {size[c]/1048576:>8.1f} MB")

# 拿最多的那个 chunk 扫描
top = cnt.most_common(1)[0][0]
cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith('.chk'): cmap[f.rsplit('.',1)[0].upper()]=os.path.join(root,f)
p = cmap.get(top)
print(f"\n扫描 {os.path.basename(p)}  {os.path.getsize(p)/1048576:.1f} MB")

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

data=open(p,'rb').read(min(os.path.getsize(p), 300*1024*1024))
PAT=re.compile(rb'(Assets/[A-Za-z0-9_/\.\+\-]{6,200})')
hits=list(PAT.finditer(data))
print(f"  找到 {len(hits)} 个 Assets/ 路径")
mp=defaultdict(set)
for m in hits[:20000]:
    rec=find_at(by_chunk.get(top,[]), m.start())
    if rec: mp[rec['name']].add(m.group(1).decode('ascii','replace'))
print(f"  映射到 {len(mp)} 个 bundle")
for b,assets in list(mp.items())[:6]:
    print(f"\n  [{os.path.basename(b)}] {len(assets)} 个路径")
    for a in list(assets)[:6]: print(f"     {a}")
chars=[(b,a) for b,s in mp.items() for a in s if any(k in a.lower() for k in ('char','npc','actor','avatar'))]
print(f"\n★ 角色相关 {len(chars)} 个")
for b,a in chars[:15]: print(f"   [{os.path.basename(b)}] {a}")
