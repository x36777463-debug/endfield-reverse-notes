import pefile, capstone
path = r"D:\新建文件夹\图吧工具箱202507\tools\综合检测\AIDA64\kerneld-x64.sys"
d=open(path,"rb").read(); pe=pefile.PE(path); ib=pe.OPTIONAL_HEADER.ImageBase
t=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=ib+t.VirtualAddress; buf=d[t.PointerToRawData:t.PointerToRawData+t.Misc_VirtualSize]
iat={}
for m in pe.DIRECTORY_ENTRY_IMPORT:
    for i in m.imports:
        if i.name: iat[i.address]=i.name.decode()
md=capstone.Cs(capstone.CS_ARCH_X86,capstone.CS_MODE_64); md.detail=True
def dis(a,n,tag):
    print(f"\n===== {tag} @ {a:#x} =====")
    o=a-tva
    for ins in md.disasm(buf[o:o+0x400],a):
        ann=""
        for op in ins.operands:
            if op.type==capstone.x86.X86_OP_MEM and op.mem.base==capstone.x86.X86_REG_RIP:
                tg=ins.address+ins.size+op.mem.disp
                if tg in iat: ann="   ; "+iat[tg]
        print(f"{ins.address:#08x} {ins.mnemonic:<7} {ins.op_str}{ann}")
        n-=1
        if n<=0: break
dis(0x13e87,22,"IOCTL 0x80112040")
dis(0x13de6,30,"IOCTL 0x8011204C")
dis(0x13d0c,30,"IOCTL 0x80112050")
