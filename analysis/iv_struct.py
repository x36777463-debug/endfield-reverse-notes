import struct, os, glob, collections
d = r"F:\ek_dump\extracted_lighting"
files = glob.glob(os.path.join(d, "**", "iv_*.bytes"), recursive=True)
print(f"找到 {len(files)} 个 iv_*.bytes\n")
for f in files[:4]:
    b = open(f,'rb').read()
    print(f"=== {os.path.basename(f)}  {len(b):,} B ===")
    head = struct.unpack_from("<II", b, 0)
    print(f"  head = {head}   (0x{head[0]:X})")
    # 找 magic 0x3003 出现次数与间隔
    pat = b'\x03\x30\x00\x00'
    pos = [m for m in range(0, min(len(b), 200000)) if b[m:m+4] == pat]
    gaps = collections.Counter(pos[i+1]-pos[i] for i in range(len(pos)-1))
    print(f"  0x3003 出现 {len(pos)} 次（前 200KB），最常见间隔: {gaps.most_common(3)}")
    # 头部之后当 float 看
    fl = struct.unpack_from("<8f", b, 8)
    print(f"  头部后 8 个 float: {[round(x,3) for x in fl]}")
    # 总量推算
    if head[1]:
        print(f"  len/{head[1]} = {len(b)/head[1]:.1f}   (若每块 = 头 + 数据)")
    print()
