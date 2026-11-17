p = r"F:\ek_dump\videos\Data\Video\PC\Narrative\Cutscene\cs_video_e1m10_2.usm"
d = open(p,'rb').read(0x3000)
i = d.find(b'DKIF')
print(f"DKIF @0x{i:X}")
print("\n=== DKIF 前后 ===")
st=max(0,i-0x40)
for off in range(st, min(i+0x100, len(d)), 16):
    row=d[off:off+16]
    asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
    print(f"  {off:06X}  {row.hex(' '):<48} {asc}")
