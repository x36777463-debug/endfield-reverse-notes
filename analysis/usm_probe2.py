import struct
p = r"F:\ek_dump\videos\Data\Video\PC\Narrative\Cutscene\cs_video_e1m10_2.usm"
d = open(p,'rb').read(2*1024*1024)
pos = d.find(b'@SFV')
print(f"首个 @SFV @0x{pos:X}")
print(f"周围: {d[pos:pos+32].hex(' ')}")
le = struct.unpack_from('<I', d, pos+4)[0]
be = struct.unpack_from('>I', d, pos+4)[0]
print(f"pos+4  LE={le}  BE={be}")

# 用 BE 走 5 步，看是否每步都落在 '@'
for endian, name in (('>','BE'), ('<','LE')):
    q = pos; ok = 0; total = 0
    for i in range(200):
        if d[q:q+1] != b'@': break
        sz = struct.unpack_from(endian+'I', d, q+4)[0]
        if sz < 0x20 or sz > 5*1024*1024: break
        ok += 1; total += sz
        q += sz
        if q >= len(d)-8: break
    print(f"  {name}: 连续 {ok} 块, 累计 {total} 字节, 停在 0x{q:X} sig={d[q:q+4]}")
