import struct, csv, os
def ror32(x,n): x&=0xFFFFFFFF; return ((x>>n)|(x<<(32-n)))&0xFFFFFFFF
def check(a,b):
    x=a^0x4A92F0CD
    pred=((4*x)&0xFFFF0000)^ror32(x,14)^0xD8B1E637
    return (pred&0xFFFFFFFF)==(b&0xFFFFFFFF)

# 测 .ab
p=r"F:\ek_dump\extract_test\9f92bbd1e0f2191cffd3be18.ab"
d=open(p,'rb').read(64)
a,b=struct.unpack_from('<II',d,0)
print(f".ab  a=0x{a:08X} b=0x{b:08X}  A2自校验: {'✓ 通过' if check(a,b) else '✗ 不通过'}")

# 测 .pck
p2=r"F:\ek_dump\extract_test\init_banks.pck"
d2=open(p2,'rb').read(64)
a2,b2=struct.unpack_from('<II',d2,0)
print(f".pck a=0x{a2:08X} b=0x{b2:08X}  A2自校验: {'✓ 通过' if check(a2,b2) else '✗ 不通过'}")

# 测 usm
p3=r"F:\ek_dump\extract_test\sketch_guide_video_battle_enemy_break_poise_1_ct.usm"
d3=open(p3,'rb').read(64)
print(f".usm head = {d3[:16].hex(' ')}")

# .ab 文件的实际大小 vs 索引
import glob
for f in glob.glob(r"F:\ek_dump\extract_test\*.ab"):
    print(f"\n.AB 文件: {os.path.basename(f)}  {os.path.getsize(f)} 字节")
    dd=open(f,'rb').read(48)
    print("  头48:", dd.hex(' '))
