import struct
from capstone import *
from capstone.x86 import *

MEM = r"F:\ek_dump\GameAssembly_mem.bin"
BASE = 0x7FF894750000          # 运行时基址
CR_RVA = 0xDA5F330             # Cpp2IL 找到的 codereg
d = open(MEM, "rb").read()

text_va, text_size = 0x1000, 0x11bd271
text = d[text_va:text_va + text_size]

md = Cs(CS_ARCH_X86, CS_MODE_64)
md.detail = True
target = CR_RVA  # 我们按 RVA 比较：指令里 lea 的目标（RVA）== CR_RVA

hits = []
for ins in md.disasm(text, text_va):
    if ins.mnemonic != "lea":
        continue
    if len(ins.operands) != 2:
        continue
    dst, src = ins.operands
    if src.type != X86_OP_MEM or src.mem.base != X86_REG_RIP:
        continue
    tgt = ins.address + ins.size + src.mem.disp
    if abs(tgt - target) < 0x20:
        hits.append((ins.address, tgt))

print(f"引用 codereg(RVA 0x{CR_RVA:X}) 附近的 lea: {len(hits)}")
for a, t in hits[:10]:
    print(f"  text+0x{a:X} -> 0x{t:X}")

# 对每个命中，把它附近 40 条指令打出来，找第二个 lea（metareg）
if hits:
    a0 = hits[0][0]
    start = max(text_va, a0 - 0x40)
    print(f"\n=== 反汇编 0x{a0:X} 附近 ===")
    n = 0
    for ins in md.disasm(d[start:start + 0x120], start):
        mark = ""
        if ins.mnemonic == "lea":
            for op in ins.operands:
                if op.type == X86_OP_MEM and op.mem.base == X86_REG_RIP:
                    t = ins.address + ins.size + op.mem.disp
                    mark = f"   ; -> RVA 0x{t:X}"
        print(f"  {ins.address:#08X} {ins.mnemonic:<7} {ins.op_str}{mark}")
        n += 1
        if n > 45:
            break
