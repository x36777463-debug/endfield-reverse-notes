import struct, math, re
mem=r"F:\ek_dump\GameAssembly_mem.bin"
d=open(mem,'rb').read()
print("size", len(d), hex(len(d)))
print("first16", d[:16].hex())
lf=struct.unpack_from('<I',d,0x3c)[0] if len(d)>0x40 else 0
print("e_lfanew", hex(lf), "PE sig", d[lf:lf+4] if 0<lf<0x1000 else "N/A")
def ent(b):
    if not b: return 0
    c=[0]*256
    for x in b: c[x]+=1
    e=0.0
    for x in c:
        if x:
            p=x/len(b); e-=p*math.log2(p)
    return e
# 看几个关键 VA 是否有内容
for name,va in [(".text",0x1000),("il2cpp",0x11bf000),(".rdata",0xd9fc000),(".data",0x105bd000),(".pdata",0x11785000),(".reloc",0x120ed000)]:
    ch=d[va:va+4096]
    print(f"  {name:8s} VA={va:#010x} ent={ent(ch):.2f} head={ch[:8].hex()}")
print("=== 字符串特征 ===")
for kw in [b"il2cpp", b"UnityEngine", b"m_GameObject", b"Player", b"get_transform", b"Camera"]:
    print(" ", kw, d.count(kw))
