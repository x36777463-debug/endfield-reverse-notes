import pefile, struct, capstone
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; tsz=text.Misc_VirtualSize
base=0x400000
buf=data[text.PointerToRawData:text.PointerToRawData+tsz]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
md.detail=True

def dis(va, count=60):
    off=va-(base+tva)
    print(f"--- disasm @ {va:#x} (.text+{off:#x}) ---")
    for ins in md.disasm(buf[off:off+8*count], va):
        print(f"{ins.address:#08x}  {ins.bytes.hex():<20} {ins.mnemonic} {ins.op_str}")

import sys
what=sys.argv[1] if len(sys.argv)>1 else "ep"
if what=="ep":
    dis(0x400000+pe.OPTIONAL_HEADER.AddressOfEntryPoint, 80)
elif what=="xrefs":
    targets=[0x47e9a9,0x47eb10,0x47e831,0x47ea21,0x47e569]
    for t in targets:
        pat=struct.pack("<I",t)
        for i in range(len(buf)-4):
            if buf[i:i+4]==pat:
                print(f"ref to {t:#x} at {base+tva+i:#x}")
