import pefile, struct, capstone
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; tsz=text.Misc_VirtualSize; base=0x400000
buf=data[text.PointerToRawData:text.PointerToRawData+tsz]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)

hits=[]
i=0
while i < len(buf)-4:
    v=struct.unpack_from("<I", buf, i)[0]
    if 0x47e000 <= v < 0x483000:
        hits.append((i,v)); i+=4
    else:
        i+=1
print("hits:",len(hits))
for i,v in hits:
    va=base+tva+i
    print(f"{va:#08x}  imm={v:#08x}")
    # disassemble 3 instrs before to see context
    start=max(0,i-16)
    for ins in md.disasm(buf[start:i+8], base+tva+start):
        mark="  <<<" if ins.address==va-0 and False else ""
        print(f"    {ins.address:#08x} {ins.bytes.hex():<16} {ins.mnemonic} {ins.op_str}")
    print()
