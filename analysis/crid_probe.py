"""看 CRID 容器到底是不是明文"""
import os, struct, re

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TARGET = "004FBFC2D4BC89BA5F70D60A8FB5A4CB.chk"

def find(path):
    for root, dirs, files in os.walk(BASE):
        if os.path.basename(path) in files:
            return os.path.join(root, os.path.basename(path))
    return None

p = find(TARGET)
print("文件:", p, os.path.getsize(p), "bytes\n")

d = open(p, 'rb').read(4096)
print("=== 前 256 字节 ===")
for i in range(0, 256, 16):
    row = d[i:i+16]
    asc = ''.join(chr(b) if 32 <= b < 127 else '.' for b in row)
    print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")

print("\n=== 按 qword 解释前 64 字节 ===")
for i in range(0, 64, 8):
    print(f"  +0x{i:02X}: 0x{struct.unpack_from('<Q', d, i)[0]:016X}")

print("\n=== 前 4KB 里的可读字符串(>=5) ===")
for m in re.finditer(rb'[\x20-\x7e]{5,}', d[:4096]):
    print("   ", m.group().decode('latin1'))

# 熵
import math, collections
def ent(b):
    c = collections.Counter(b)
    e = 0.0
    for v in c.values():
        p_ = v/len(b); e -= p_*math.log2(p_)
    return e
full = open(p,'rb').read(65536)
print(f"\n前 64KB 熵: {ent(full):.2f}  (8.0=完全随机/加密, <7.5=有结构)")
