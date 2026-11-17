import csv, collections, re
TSV=r"F:\ek_dump\vfs_index\vfs_index.tsv"
rows=list(csv.DictReader(open(TSV,encoding='utf-8'),delimiter='\t'))
print(f"总 {len(rows)} 条\n")

# 目录前缀统计
pref=collections.Counter()
for r in rows:
    parts=r['name'].split('/')
    if len(parts)>=4:
        pref['/'.join(parts[:4])]+=1
print("=== 路径前缀 Top 25 ===")
for p,c in pref.most_common(25):
    print(f"  {c:>7}  {p}")

# 找角色相关
print("\n=== 含 char/actor/hero 的路径 Top 20（目录级）===")
char=collections.Counter()
for r in rows:
    n=r['name'].lower()
    if any(k in n for k in ('/char','actor','hero','avatar','skin')):
        parts=r['name'].split('/')
        char['/'.join(parts[:5])]+=1
for p,c in char.most_common(20):
    print(f"  {c:>6}  {p}")
