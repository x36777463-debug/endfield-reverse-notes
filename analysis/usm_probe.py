import re, struct, os
p = r"F:\ek_dump\extract_test\sketch_guide_video_battle_enemy_break_poise_1_ct.usm"
d = open(p,'rb').read()
print(f"文件 {len(d)} 字节")
print(f"头 32: {d[:32].hex(' ')}")

# USM 里的 chunk 签名
for sig in (b'@SFV', b'@SFA', b'@ALP', b'@SBT', b'@CUE', b'@SQT'):
    n = d.count(sig)
    if n:
        first = d.find(sig)
        print(f"  {sig.decode()}  {n} 个, 首个 @0x{first:X}")

# IVF / 视频编码标识
for sig, name in ((b'DKIF','IVF容器'), (b'IVF','IVF'), (b'\x00\x00\x01','H264 NAL'),
                  (b'\x82\x49\x83\x42','VP9帧头'), (b'HCA','HCA音频'), (b'\x80\x00','ADX')):
    n = d.count(sig)
    if n:
        print(f"  {name}  {n} 处, 首个 @0x{d.find(sig):X}")

# 看第一个 @SFV 附近的头
i = d.find(b'@SFV')
if i > 0:
    print(f"\n=== @SFV 前 64 字节 (0x{i-32:X}..) ===")
    for off in range(max(0,i-32), min(i+64, len(d)), 16):
        row=d[off:off+16]
        asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
        print(f"  {off:06X}  {row.hex(' '):<48} {asc}")
