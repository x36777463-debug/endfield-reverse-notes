import csv, collections
rows=list(csv.DictReader(open(r"F:\ek_dump\vfs_index\vfs_index.tsv",encoding="utf-8"),delimiter="\t"))
# 二级目录统计（Data/X/Y）
c=collections.Counter(); sz=collections.Counter()
for r in rows:
    p=r["name"].split("/")
    key="/".join(p[:3]) if len(p)>=3 else r["name"]
    c[key]+=1; sz[key]+=int(r["len"])
print(f"{'分类':<40} {'数量':>8} {'大小':>12}")
print("-"*66)
for k,v in c.most_common(30):
    print(f"{k:<40} {v:>8} {sz[k]/1048576:>10.1f} MB")
print(f"\n合计 {len(rows)} 个文件, {sum(int(r['len']) for r in rows)/1024**3:.2f} GB")
