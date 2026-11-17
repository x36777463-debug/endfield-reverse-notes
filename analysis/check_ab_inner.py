"""切出真实 .ab 样本，检查内部是否含 UnityFS / CAB- / 明文路径"""
import os, csv, struct, re, sys
from collections import Counter

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"

rows = list(csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t'))
cmap = {}
for root, dirs, fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith('.chk'):
            cmap[f.rsplit('.',1)[0].upper()] = os.path.join(root, f)

abs_ = [r for r in rows if r['name'].endswith('.ab')]
print(f".ab 总数: {len(abs_)}")

# 取不同大小的样本
abs_.sort(key=lambda r: int(r['len']))
samples = []
for idx in [0, 100, 1000, 5000, 20000, 50000, 100000, 150000, 200000, 250000, len(abs_)-1]:
    if idx < len(abs_):
        samples.append(abs_[idx])
# 也挑几个大的
samples += sorted(abs_, key=lambda r: -int(r['len']))[:5]

print(f"抽样 {len(samples)} 个\n")
print(f"{'文件':<58} {'大小':>10}  {'UnityFS':>8} {'CAB-':>6} {'明文路径':>8}")
print("-"*100)

stats = Counter()
details = []
for r in samples:
    p = cmap.get(r['chunk'].upper())
    if not p: continue
    ln = int(r['len'])
    if ln > 60*1024*1024:   # 太大只读前 50MB
        read = 50*1024*1024
    else:
        read = ln
    with open(p,'rb') as f:
        f.seek(int(r['off']))
        data = f.read(read)
    n_ufs = data.count(b'UnityFS')
    n_cab = data.count(b'CAB-')
    n_path = len(re.findall(rb'(?:Assets|assets)/[A-Za-z0-9_/\.\+\-]{6,120}', data))
    stats['ufs'] += n_ufs; stats['cab'] += n_cab; stats['path'] += n_path
    short = os.path.basename(r['name'])
    print(f"{short:<58} {ln:>10,}  {n_ufs:>8} {n_cab:>6} {n_path:>8}")
    if n_ufs or n_cab or n_path:
        details.append((r, data))

print("\n合计:", dict(stats))

# 有命中的，看具体位置
for r, data in details[:3]:
    print(f"\n=== {r['name']}  ({len(data)} 字节) ===")
    for sig in (b'UnityFS', b'CAB-'):
        i = data.find(sig)
        while i >= 0 and i < len(data):
            print(f"  {sig.decode()} @0x{i:X}")
            i = data.find(sig, i+1)
            if i > 2**31: break
    m = re.search(rb'(?:Assets|assets)/[A-Za-z0-9_/\.\+\-]{6,120}', data)
    if m:
        print(f"  首个路径 @0x{m.start():X}: {m.group().decode('latin1')}")
    print(f"  头 48 字节: {data[:48].hex(' ')}")
