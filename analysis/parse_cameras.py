import re, math, sys

def parse(path, tag):
    txt = open(path, "r", encoding="utf-8", errors="ignore").read()
    blocks = re.split(r"\[" + tag + r"\]", txt)
    out = []
    for b in blocks[1:]:
        mh = re.search(r"addr=0x([0-9A-Fa-f]+) \(region=0x([0-9A-Fa-f]+) \+0x([0-9A-Fa-f]+)\)", b)
        if not mh: continue
        addr = int(mh.group(1), 16); region = int(mh.group(2), 16); off = int(mh.group(3), 16)
        rows = re.findall(r"^\s*(-?\d+\.\d+)\s+(-?\d+\.\d+)\s+(-?\d+\.\d+)\s+(-?\d+\.\d+)\s*$", b, re.M)
        if len(rows) < 4: continue
        m = [float(x) for r in rows[:4] for x in r]
        out.append((addr, region, off, m))
    return out

views = parse(r"F:\ek_dump\camera_view.txt", "VIEW")
projs = parse(r"F:\ek_dump\camera_proj.txt", "PROJ")
print(f"view 命中: {len(views)}   proj 命中: {len(projs)}")

# 统计平移量分布
def trans(m): return math.sqrt(m[12]**2 + m[13]**2 + m[14]**2)

uniq = {}
for a, r, o, m in views:
    uniq[a] = (r, o, m)
print(f"view 去重后: {len(uniq)}")

bysize = sorted(uniq.items(), key=lambda kv: -trans(kv[1][2]))
print("\n=== 平移量最大的 25 个（相机应该在前面）===")
for a, (r, o, m) in bysize[:25]:
    t = trans(m)
    print(f"  0x{a:X}  |t|={t:10.3f}  t=({m[12]:9.2f},{m[13]:9.2f},{m[14]:9.2f})  region=0x{r:X}")

print("\n=== 平移量分布 ===")
buckets = [(0,5),(5,20),(20,100),(100,500),(500,2000),(2000,1e9)]
for lo,hi in buckets:
    n = sum(1 for _,_,m in uniq.values() if lo <= trans(m) < hi)
    print(f"  {lo:>6} ~ {hi:<10} : {n}")

# 投影矩阵去重
pu = {}
for a,r,o,m in projs: pu[a]=(r,o,m)
print(f"\nproj 去重后: {len(pu)}")
print("=== 投影矩阵（前 10）===")
for a,(r,o,m) in list(pu.items())[:10]:
    print(f"  0x{a:X} region=0x{r:X}  m0={m[0]:.4f} m5={m[5]:.4f} m10={m[10]:.4f} m11={m[11]:.4f} m14={m[14]:.4f}")
