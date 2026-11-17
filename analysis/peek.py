import os, glob, struct
# StringPool 里找一个明文的
for f in glob.glob(r"F:\ek_dump\extracted_text\**\*.json", recursive=True):
    d=open(f,'rb').read(200)
    if d[:1] in (b'{', b'['):
        print(f"【明文文本池】{os.path.basename(f)}  {os.path.getsize(f)/1024:.0f} KB")
        print("   ", d[:180].decode('utf-8','replace').replace("\n"," ")[:170])
        break
# IrradianceVolume 结构
f = r"F:\ek_dump\extracted_lighting\Data\IrradianceVolume\PC\gacha\v3\regionIv_room_a_1_1.bytes"
if os.path.exists(f):
    d=open(f,'rb').read(64)
    print(f"\n【光照体积】{os.path.basename(f)}")
    print("  head64:", d.hex(' '))
    print("  按 u32:", [struct.unpack_from('<I',d,i)[0] for i in range(0,32,4)])
