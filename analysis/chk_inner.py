"""看两类 .chk 的内部结构，找出真正的容器头"""
import os, struct, re, collections, math

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def find_by_prefix(prefix_hex, limit=1):
    """找以指定 4 字节开头的文件"""
    prefix = bytes.fromhex(prefix_hex)
    out = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if not f.endswith('.chk'): continue
            p = os.path.join(root, f)
            try:
                with open(p,'rb') as fh:
                    if fh.read(4) == prefix:
                        out.append(p)
                        if len(out) >= limit: return out
            except OSError:
                pass
    return out

def dump(p, n=320):
    print(f"\n{'='*80}\n{p}  {os.path.getsize(p)/1048576:.2f} MB")
    d = open(p,'rb').read(65536)
    print("--- 前 320 字节 ---")
    for i in range(0, min(n, len(d)), 16):
        row = d[i:i+16]
        asc = ''.join(chr(b) if 32 <= b < 127 else '.' for b in row)
        print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")
    print("--- 前 64KB 里的字符串(>=6) ---")
    seen = 0
    for m in re.finditer(rb'[\x20-\x7e]{6,}', d):
        s = m.group().decode('latin1')
        print("   ", s[:110])
        seen += 1
        if seen >= 18: break
    if seen == 0:
        print("    （无）")
    def ent(b):
        c = collections.Counter(b); e = 0.0
        for v in c.values():
            q = v/len(b); e -= q*math.log2(q)
        return e
    print(f"--- 熵: {ent(d[:65536]):.2f} ---")

for ph in ["03000003", "18000000", "d4010000", "1c090000"]:
    fs = find_by_prefix(ph, 1)
    for p in fs:
        dump(p)
