import pefile, re, struct, capstone
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; base=0x400000
buf=data[text.PointerToRawData:text.PointerToRawData+text.SizeOfRawData]
print("text raw size", hex(len(buf)))
# 1) call $+5 ; pop reg
print("=== call $+5 / pop ===")
for m in re.finditer(rb"\xE8\x00\x00\x00\x00[\x58\x59\x5a\x5b\x5e\x5f\x5d]", buf):
    print(hex(base+tva+m.start()))
# 2) pushad/pushfd
print("=== pushad (60) followed by typical packer ===")
c=0
for m in re.finditer(rb"\x60\x9c", buf):
    print(hex(base+tva+m.start())); c+=1
    if c>20: break
# 3) MZ / PE compares
print("=== imm 0x5A4D (MZ) ===")
for m in re.finditer(rb"\x4d\x5a", buf):
    pass
for m in re.finditer(rb"\x3d\x4d\x5a\x00\x00", buf):  # cmp eax,5A4D
    print("cmp eax,5A4D", hex(base+tva+m.start()))
for m in re.finditer(rb"\x66\x3d\x4d\x5a", buf):
    print("cmp ax,5A4D", hex(base+tva+m.start()))
for m in re.finditer(rb"\x3d\x50\x45\x00\x00", buf):
    print("cmp eax,'PE'", hex(base+tva+m.start()))
for m in re.finditer(rb"\x66\x81[\x00-\xff]{1}\x4d\x5a", buf):
    print("cmp word [reg],5A4D", hex(base+tva+m.start()))
# 4) big VirtualAlloc-ish constants 0x3000
print("=== push 0x3000 ===", [hex(base+tva+m.start()) for m in re.finditer(rb"\x68\x00\x30\x00\x00", buf)][:20])
print("=== push 0x40 (PAGE_EXECUTE_READWRITE) count ===", len(re.findall(rb"\x6a\x40", buf)))
