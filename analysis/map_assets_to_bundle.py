"""
不用 manifest：直接扫 .chk 里的 'Assets/' 明文路径，
反查它属于哪个 bundle（用索引的 off/len 区间匹配）
"""
import os, re, csv, sys
from collections import defaultdict

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"

def load_index():
    rows = list(csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t'))
    by_chunk = defaultdict(list)
    for r in rows:
        by_chunk[r['chunk'].upper()].append(r)
    for k in by_chunk:
        by_chunk[k].sort(key=lambda r: int(r['off']))
    return rows, by_chunk

def find_file_at(rows, offset):
    """二分/线性找到覆盖 offset 的记录"""
    lo, hi = 0, len(rows)-1
    while lo <= hi:
        mid = (lo+hi)//2
        r = rows[mid]
        o = int(r['off']); l = int(r['len'])
        if offset < o: hi = mid-1
        elif offset >= o + l: lo = mid+1
        else: return r
    return None

def main():
    rows, by_chunk = load_index()
    print(f"索引 {len(rows)} 条, {len(by_chunk)} 个 chunk\n")

    # chunk md5 -> 路径
    cmap = {}
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.lower().endswith('.chk'):
                cmap[f.rsplit('.',1)[0].upper()] = os.path.join(root,f)

    PAT = re.compile(rb'(Assets/[A-Za-z0-9_/\.\+\-]{6,200})')

    # 先测一个中等 chunk
    test_chunks = sorted(cmap.items(), key=lambda kv: os.path.getsize(kv[1]))[:3]
    for md5, path in test_chunks:
        print(f"\n=== 扫描 {os.path.basename(path)} ({os.path.getsize(path)/1048576:.1f} MB) ===")
        data = open(path,'rb').read()
        hits = list(PAT.finditer(data))
        print(f"  找到 {len(hits)} 个 Assets/ 路径")
        if not hits: continue

        # 反查属于哪个 bundle
        mapping = defaultdict(set)
        for m in hits[:2000]:
            rec = find_file_at(by_chunk.get(md5, []), m.start())
            if rec:
                mapping[rec['name']].add(m.group(1).decode('ascii','replace'))

        print(f"  映射到 {len(mapping)} 个 bundle")
        for bname, assets in list(mapping.items())[:5]:
            print(f"\n  [{bname}]  含 {len(assets)} 个路径")
            for a in list(assets)[:6]:
                print(f"     {a}")

        # 是否有角色相关
        chars = [a for s in mapping.values() for a in s if 'har' in a.lower() or 'npc' in a.lower()]
        if chars:
            print(f"\n  ★ 角色相关路径 {len(chars)} 个，例如:")
            for c in chars[:10]:
                print(f"     {c}")
        break

if __name__ == '__main__':
    main()
