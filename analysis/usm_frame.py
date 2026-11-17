import struct
p = r"F:\ek_dump\videos\Data\Video\PC\Narrative\Cutscene\cs_video_e1m10_2.usm"
d=open(p,'rb').read(0x2000)
o=0x0F00
sz=struct.unpack_from('>I',d,o+4)[0]
print(f"块0 @0x{o:X} size=0x{sz:X} ({sz})")
nxt=o+sz
print(f"预测下一块 @0x{nxt:X}: {d[nxt:nxt+8].hex(' ')}  sig={d[nxt:nxt+4]}")
print(f"\n=== 0x0F40 (payload+32) ===")
for off in range(0x0F40, 0x0F60, 16):
    print(f"  {off:06X}  {d[off:off+16].hex(' ')}")
# 若 payload 里 [u32 size][u64 ts] 后是帧
fs=struct.unpack_from('<I',d,0x0F40)[0]
print(f"\n0x0F40 处 u32 = {fs} (0x{fs:X})")
print(f"0x0F44 处 u64 = {struct.unpack_from('<Q',d,0x0F44)[0]}")
print(f"frame 起点 0x0F4C, 结束 0x{0x0F4C+fs:X}, 块0结束 0x{nxt:X}")
print(f"  差值 = {0x0F4C+fs-nxt}")
print(f"\n=== 0x10B8 附近 ===")
for off in range(0x10B8, 0x10E0, 16):
    row=d[off:off+16]; asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
    print(f"  {off:06X}  {row.hex(' '):<48} {asc}")
