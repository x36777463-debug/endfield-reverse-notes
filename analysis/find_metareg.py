import struct
d=open(r"F:\ek_dump\GameAssembly_mem.bin","rb").read()
base=0x140000000  # 内存镜像的 ImageBase
rva_cr=0xDA5F330
off=rva_cr
print("=== 0x%X 附近 256 字节 ===" % rva_cr)
seg=d[off:off+256]
for i in range(0,256,16):
    row=seg[i:i+16]
    q=[struct.unpack_from('<Q',row,j)[0] for j in (0,8)]
    print(f"  +{i:03X}  {row.hex(' ')}  q={q[0]:#018x} {q[1]:#018x}")
print()
# Il2CppCodeRegistration 前几个字段通常是数量(小整数) 或 指针
# 找附近的 Il2CppMetadataRegistration：结构开头是 genericClassesCount(qword, 常见 0~几百)
print("=== 在 ±0x4000 范围内找'像 MetadataRegistration'的位置 ===")
start=max(0,off-0x4000); end=off+0x4000
for p in range(start,end,8):
    v=struct.unpack_from('<Q',d,p)[0]
    if 0 < v < 5000:   # genericClassesCount 通常几百
        nxt=struct.unpack_from('<Q',d,p+8)[0]
        if (0x140000000 <= nxt < 0x140000000+len(d)) or nxt==0:
            print(f"  +0x{p-off:+X} (abs rva 0x{p:X})  count={v}  ptr={nxt:#x}")
