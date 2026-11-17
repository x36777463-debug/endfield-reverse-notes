import os, csv, struct, re
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"
rows=list(csv.DictReader(open(TSV,encoding="utf-8"),delimiter="\t"))
cmap={}
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f.lower().endswith(".chk"): cmap[f.rsplit(".",1)[0].upper()]=os.path.join(root,f)

def get(name):
    r=next(x for x in rows if x["name"].endswith(name))
    p=cmap[r["chunk"].upper()]
    with open(p,"rb") as f:
        f.seek(int(r["off"])); return f.read(int(r["len"])), r

data, r = get("ec373c01bf5ea9019af16ee7.ab")
print(f"文件: {r['name']}  {len(data)} 字节")
i = data.find(b"CAB-")
print(f"CAB- @0x{i:X}\n")

# CAB- 是文件名字段，往回找 SerializedFile 头
print("=== CAB- 前后 96 字节 ===")
st = max(0, i-64)
for off in range(st, min(i+96, len(data)), 16):
    row=data[off:off+16]
    asc="".join(chr(b) if 32<=b<127 else "." for b in row)
    mark=" <-- CAB" if off<=i<off+16 else ""
    print(f"  {off:06X}  {row.hex(' '):<48} {asc}{mark}")

# 试着从候选头部起点解析
print("\n=== 尝试多个起点解析 SerializedFile 头 ===")
for start in range(max(0,i-0x40), i+1, 4):
    try:
        meta_size, file_size, ver = struct.unpack_from(">III", data, start)
    except Exception:
        continue
    if ver in (6,7,8,9,11,13,15,17,19,21,22) and 0 < file_size <= len(data)-start and 0 < meta_size < file_size:
        print(f"  start=0x{start:X}  meta={meta_size} file={file_size} ver={ver}  ★可能")
