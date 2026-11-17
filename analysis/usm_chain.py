import struct, re
p = r"F:\ek_dump\videos\Data\Video\PC\Narrative\Cutscene\cs_video_e1m10_2.usm"
d = open(p,'rb').read()
print(f"文件 {len(d)/1048576:.1f} MB")
offs = [m.start() for m in re.finditer(rb'@SFV', d)]
print(f"@SFV 出现 {len(offs)} 次")

def chain(start, endian, steps=12):
    q=start; n=0
    for _ in range(steps):
        if q+8 > len(d): break
        if d[q:q+1] != b'@': break
        sz = struct.unpack_from(endian+'I', d, q+4)[0]
        if sz < 0x20 or sz > 8*1024*1024: break
        q += sz; n += 1
    return n, q

best=None
for o in offs:
    for endian in ('>','<'):
        n,q = chain(o, endian)
        if n >= 8:
            if best is None or n > best[0]:
                best = (n, o, endian, q)
print("最佳链:", best)

if best:
    n,o,endian,end = best
    print(f"\n起点 0x{o:X}  {endian}  连续 {n} 块")
    # 统计整条链
    q=o; blocks=[]
    while q+8 <= len(d) and d[q:q+1]==b'@':
        sig=d[q:q+4]
        sz=struct.unpack_from(endian+'I',d,q+4)[0]
        if sz<0x20 or sz>8*1024*1024: break
        blocks.append((q,sig,sz)); q+=sz
    print(f"整链 {len(blocks)} 块, 覆盖到 0x{q:X}")
    from collections import Counter
    print("类型分布:", Counter(b[1].decode('latin1') for b in blocks))
    print("前 3 块:", [(hex(b[0]), b[1], b[2]) for b in blocks[:3]])
