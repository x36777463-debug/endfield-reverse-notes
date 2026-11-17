import os, struct, sys
sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY
BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
p = None
for root,dirs,fs in os.walk(BASE):
    for f in fs:
        if f=='C3442D43.blc': p=os.path.join(root,f)
d = open(p,'rb').read()
pt = d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]
print("前 128 字节:")
for i in range(0,128,16):
    row=pt[i:i+16]; asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
    print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")
print()
print("按文档逐字段尝试:")
o=0
def u32(o): return struct.unpack_from('<I',pt,o)[0], o+4
def u16(o): return struct.unpack_from('<H',pt,o)[0], o+2
def u64(o): return struct.unpack_from('<Q',pt,o)[0], o+8
v,o=u32(o); print(f"  version   = {v}   (next @0x{o:X})")
w,o=u32(o); print(f"  unk       = 0x{w:X}")
sl,o=u16(o); print(f"  strLen    = {sl}")
s=pt[o:o+sl]; o+=sl; print(f"  groupStr  = {s!r}")
gh,o=u64(o); print(f"  groupHash = 0x{gh:X}")
fn,o=u32(o); print(f"  fileNum   = {fn}")
cl,o=u64(o); print(f"  chunksLen = 0x{cl:X}")
bt,o=o.__class__(o) and pt[o], o  # dummy
bt=pt[o]; o+=1; print(f"  blockType = {bt}")
cc,o=u32(o); print(f"  chunkCount= {cc}")
print(f"  -> 解析完 @0x{o:X}（第一条记录应在 0x65）")
rem = 0x65 - o
print(f"  剩余 {rem} 字节: {pt[o:0x65].hex(' ')}")
