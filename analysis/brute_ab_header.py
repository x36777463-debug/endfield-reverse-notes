import os, csv, struct
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"
rows=list(csv.DictReader(open(TSV,encoding="utf-8"),delimiter="\t"))
cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith(".chk"): cmap[f.rsplit(".",1)[0].upper()]=os.path.join(root,f)

def ror32(x,n): x&=0xFFFFFFFF; return ((x>>n)|(x<<(32-n)))&0xFFFFFFFF
def rol32(x,n): x&=0xFFFFFFFF; return ((x<<n)|(x>>(32-n)))&0xFFFFFFFF

def chk_ab(a,b):
    x=a^0x4A92F0CD
    return ((((4*x)&0xFFFF0000)^ror32(x,14)^0xD8B1E637)&0xFFFFFFFF)==(b&0xFFFFFFFF)

# 取 8 个不同大小的 .ab
abs_=[r for r in rows if r["name"].endswith(".ab")]
abs_.sort(key=lambda r:int(r["len"]))
picks=[abs_[i] for i in [0,50,500,3000,15000,60000,150000,len(abs_)-1]]

print(f"{'文件':<40} {'大小':>10}  命中的偏移")
print("-"*80)
total_hits=0
for r in picks:
    p=cmap.get(r["chunk"].upper())
    if not p: continue
    with open(p,"rb") as f:
        f.seek(int(r["off"])); data=f.read(min(int(r["len"]), 4096))
    hits=[]
    for off in range(0, 200, 2):
        if off+8>len(data): break
        a,b=struct.unpack_from("<II",data,off)
        if chk_ab(a,b): hits.append(("LE",off))
        if chk_ab(b,a): hits.append(("swapped",off))
    total_hits+=len(hits)
    print(f"{os.path.basename(r['name']):<40} {int(r['len']):>10,}  {hits if hits else '无'}")

print(f"\n总命中: {total_hits}")

# 再试试别的常数组合：也许是 b = f(a) 的变体
print("\n=== 试变体：b == (a*4 & 0xFFFF0000) ^ ror(a,K) ^ C ===")
r0=picks[0]
p=cmap.get(r0["chunk"].upper())
with open(p,"rb") as f:
    f.seek(int(r0["off"])); d=f.read(256)
a,b=struct.unpack_from("<II",d,0)
print(f"a=0x{a:08X} b=0x{b:08X}")
found=False
for K in range(1,32):
    for C in (0xD8B1E637,0x4A92F0CD,0xF74324EE,0xA7F49310):
        x=a^0x4A92F0CD
        if ((((4*x)&0xFFFF0000)^ror32(x,K)^C)&0xFFFFFFFF)==b:
            print(f"  命中! K={K} C=0x{C:08X}"); found=True
if not found: print("  变体也没命中")
