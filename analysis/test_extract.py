"""测试：按索引从 .chk 里切出真实文件，检查头部"""
import os, csv, struct, sys

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"
OUT  = r"F:\ek_dump\extract_test"
os.makedirs(OUT, exist_ok=True)

# chunk md5 -> 实际 .chk 路径
chunk_map = {}
for root, dirs, fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith('.chk'):
            chunk_map[f.rsplit('.',1)[0].upper()] = os.path.join(root, f)

print(f"建好 chunk 映射: {len(chunk_map)} 个 .chk\n")

rows = []
with open(TSV, encoding='utf-8') as fh:
    r = csv.DictReader(fh, delimiter='\t')
    for row in r:
        rows.append(row)

print(f"索引总条数: {len(rows)}\n")

def extract(row):
    md5 = row['chunk'].upper()
    p = chunk_map.get(md5)
    if not p:
        return None, f"找不到 chunk {md5[:8]}"
    off = int(row['off']); ln = int(row['len'])
    if ln <= 0 or ln > 200*1024*1024:
        return None, f"len 异常 {ln}"
    with open(p,'rb') as f:
        f.seek(off)
        data = f.read(ln)
    return data, None

# 挑几类文件测试
tests = [
    ("第一个 .ab (InitBundle)", lambda r: r['group']=='InitBundle' and r['name'].endswith('.ab') and int(r['len'])>1000),
    ("第一个 .pck (Audio)",     lambda r: r['name'].endswith('.pck')),
    ("第一个 .usm (Video)",     lambda r: r['name'].endswith('.usm')),
    ("第一个 .json",            lambda r: r['name'].endswith('.json')),
    ("manifest.hgmmap",        lambda r: r['name'].endswith('.hgmmap')),
]

for label, pred in tests:
    hit = next((r for r in rows if pred(r)), None)
    if not hit:
        print(f"[{label}] 没找到匹配记录"); continue
    print(f"\n[{label}]")
    print(f"  name = {hit['name']}")
    print(f"  off={hit['off']} len={hit['len']} enc={hit['enc']} bt={hit['bt']} chunk={hit['chunk'][:10]}…")
    data, err = extract(hit)
    if err:
        print(f"  ✗ {err}"); continue
    head = data[:16]
    asc = ''.join(chr(b) if 32<=b<127 else '.' for b in head)
    print(f"  ✓ 切出 {len(data):,} 字节")
    print(f"  head16 = {head.hex(' ')}   [{asc}]")
    ext = os.path.splitext(hit['name'])[1] or '.bin'
    out = os.path.join(OUT, os.path.basename(hit['name']))
    open(out,'wb').write(data)
    print(f"  -> {out}")
