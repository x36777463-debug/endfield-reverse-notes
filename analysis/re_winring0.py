import pefile, capstone, sys, re
path = sys.argv[1]
d=open(path,"rb").read(); pe=pefile.PE(path); ib=pe.OPTIONAL_HEADER.ImageBase
t=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=ib+t.VirtualAddress; buf=d[t.PointerToRawData:t.PointerToRawData+t.Misc_VirtualSize]
iat={}
for m in pe.DIRECTORY_ENTRY_IMPORT:
    for i in m.imports:
        if i.name: iat[i.address]=i.name.decode()
print("导入:", sorted(set(iat.values())))
md=capstone.Cs(capstone.CS_ARCH_X86,capstone.CS_MODE_64); md.detail=True
codes={}
for ins in md.disasm(buf, tva):
    if ins.mnemonic=="cmp" and len(ins.operands)==2:
        o0,o1=ins.operands
        if o1.type==capstone.x86.X86_OP_IMM:
            v=o1.imm & 0xFFFFFFFF
            if 0x9C400000 <= v <= 0x9C40FFFF or 0x80000000 <= v <= 0x8000FFFF:
                codes.setdefault(v,[]).append(ins.address)
print("IOCTL:", [hex(k) for k in sorted(codes)])
print("MmMapIoSpace 调用:", [hex(ins.address) for ins in md.disasm(buf,tva)
      if ins.mnemonic=="call" and any(op.type==capstone.x86.X86_OP_MEM and op.mem.base==capstone.x86.X86_REG_RIP
          and iat.get(ins.address+ins.size+op.mem.disp)=="MmMapIoSpace" for op in ins.operands)])
# 设备名
for m in re.finditer(rb"(?:[\\A-Za-z0-9_.]\x00){6,}", d):
    s=m.group().decode("utf-16le","replace")
    if "WinRing" in s or "Device" in s: print("设备名:", repr(s))
