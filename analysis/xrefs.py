import pefile, struct, re, capstone, sys
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; tsz=text.Misc_VirtualSize
base=0x400000
buf=data[text.PointerToRawData:text.PointerToRawData+tsz]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
md.detail=True

# find imm32 refs into 0x47d000-0x480000 (inner payload area) inside .text
hits=[]
for m in re.finditer(rb"[\x00-\xff]{4}", b""): pass
for i in range(0, len(buf)-4):
    v=struct.unpack_from("<I", buf, i)[0]
    if 0x47d000 <= v < 0x482000:
        hits.append((i, v))
print("imm refs into payload area:", len(hits))
for i,v in hits[:80]:
    print(f"  .text+{i:#x} (va {base+tva+i:#x}) -> {v:#x}")
