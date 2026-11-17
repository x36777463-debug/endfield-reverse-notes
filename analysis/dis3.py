import pefile, capstone, sys
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); d=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
base=0x400000+text.VirtualAddress
buf=d[text.PointerToRawData:text.PointerToRawData+text.SizeOfRawData]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
def dis(a,b):
    off=a-base
    for ins in md.disasm(buf[off:off+(b-a)], a):
        print(f"{ins.address:#08x}  {ins.bytes.hex():<18} {ins.mnemonic:<7} {ins.op_str}")
a,b=int(sys.argv[1],16),int(sys.argv[2],16)
dis(a,b)
