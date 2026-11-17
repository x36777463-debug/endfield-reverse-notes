import pefile, math, re
disk = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\GameAssembly.dll"
mem  = r"F:\ek_dump\GameAssembly_mem.bin"
pe = pefile.PE(disk, fast_load=True)
print("=== 磁盘文件 PE 头 ===")
print("machine", hex(pe.FILE_HEADER.Machine), "sections", len(pe.sections),
      "ImageBase", hex(pe.OPTIONAL_HEADER.ImageBase), "SizeOfImage", hex(pe.OPTIONAL_HEADER.SizeOfImage))
d = open(mem,'rb').read()
print("mem size", len(d), hex(len(d)))
def ent(b):
    if not b: return 0
    c=[0]*256
    for x in b: c[x]+=1
    e=0.0
    for x in c:
        if x:
            p=x/len(b); e-=p*math.log2(p)
    return e
for s in pe.sections:
    name=s.Name.decode().rstrip('\x00')
    va=s.VirtualAddress
    chunk = d[va:va+4096] if va+4096 <= len(d) else b''
    print(f"  {name:8s} VA={va:#010x} VSize={s.Misc_VirtualSize:#010x} RawSize={s.SizeOfRawData:#010x}  mem_entropy={ent(chunk):.2f}  head={chunk[:8].hex()}")
# 在内存 dump 里找 il2cpp 特征字符串
for kw in [b"il2cpp", b"GameAssembly", b"UnityEngine", b"m_GameObject", b"Player"]:
    print(kw, d.count(kw))
