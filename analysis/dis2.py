import pefile, capstone, struct
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; base=0x400000
buf=data[text.PointerToRawData:]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
md.detail=True
def dis(a,b):
    off=a-(base+tva)
    for ins in md.disasm(buf[off:off+(b-a)], a):
        s=f"{ins.address:#08x}  {ins.bytes.hex():<18} {ins.mnemonic:<7} {ins.op_str}"
        # annotate refs
        print(s)
dis(0x401000,0x401400)
