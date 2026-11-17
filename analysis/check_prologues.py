from capstone import *
d = open(r"F:\ek_dump\GameAssembly_mem.bin","rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_64)
cands = [0x05AEBB80, 0x05AEB5D0, 0x06B8A4D0, 0x05885A30, 0x05AEB655, 0x06B8A4DB, 0x070E1762, 0x05AEBA80, 0x06B8A52E]
for rva in cands:
    code = d[rva:rva+48]
    print(f"=== RVA 0x{rva:08X} ===")
    total = 0
    for ins in md.disasm(code, rva):
        print(f"  0x{ins.address:08X}  {ins.bytes.hex():<20} {ins.mnemonic} {ins.op_str}")
        total += len(ins.bytes)
        if total >= 24: break
    print()
