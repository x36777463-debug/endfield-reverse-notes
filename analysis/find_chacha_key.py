"""在 EndfieldBase.dll 里找引用 ChaCha20 sigma 的代码，并定位密钥"""
import struct
from capstone import *
from capstone.x86 import *

PATH = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\EndfieldBase.dll"
SIGMA_FILE_OFF = 0x74380

d = open(PATH, "rb").read()
print(f"文件 {len(d)/1048576:.1f} MB")

# ---- 解析 PE，拿 ImageBase / 段表 ----
lf = struct.unpack_from('<I', d, 0x3C)[0]
machine = struct.unpack_from('<H', d, lf+4)[0]
nsec    = struct.unpack_from('<H', d, lf+6)[0]
optsz   = struct.unpack_from('<H', d, lf+0x14)[0]
magic   = struct.unpack_from('<H', d, lf+0x18)[0]
imagebase = struct.unpack_from('<Q', d, lf+0x18+0x18)[0] if magic == 0x20b else struct.unpack_from('<I', d, lf+0x18+0x1C)[0]
print(f"machine=0x{machine:X} sections={nsec} imagebase=0x{imagebase:X}")

secs = []
so = lf + 0x18 + optsz
for i in range(nsec):
    b = so + i*40
    name = d[b:b+8].rstrip(b'\x00').decode('latin1', 'replace')
    vsize, va, rawsize, rawptr = struct.unpack_from('<IIII', d, b+8)
    secs.append((name, va, vsize, rawptr, rawsize))
    print(f"  {name:10s} VA=0x{va:08X} VSize=0x{vsize:08X} RawPtr=0x{rawptr:08X} RawSize=0x{rawsize:08X}")

def off2va(off):
    for name, va, vs, rp, rs in secs:
        if rp <= off < rp + rs:
            return va + (off - rp)
    return None

def va2off(va):
    for name, sva, vs, rp, rs in secs:
        if sva <= va < sva + max(vs, rs):
            return rp + (va - sva)
    return None

sigma_va = off2va(SIGMA_FILE_OFF)
print(f"\nsigma 文件偏移 0x{SIGMA_FILE_OFF:X} -> VA 0x{sigma_va:X}")

# ---- 扫 .text 找引用 sigma 的 lea ----
text = [s for s in secs if s[0] == '.text'][0]
tname, tva, tvs, trp, trs = text
code = d[trp:trp+trs]
md = Cs(CS_ARCH_X86, CS_MODE_64); md.detail = True

hits = []
for ins in md.disasm(code, imagebase + tva):
    if ins.mnemonic != 'lea' or len(ins.operands) != 2: continue
    src = ins.operands[1]
    if src.type != X86_OP_MEM or src.mem.base != X86_REG_RIP: continue
    tgt = ins.address + ins.size + src.mem.disp
    if abs(tgt - (imagebase + sigma_va)) < 0x40:
        hits.append(ins.address)

print(f"\n引用 sigma 的指令: {len(hits)}")
for h in hits[:5]:
    print(f"\n=== 反汇编 @ 0x{h:X} (RVA 0x{h-imagebase:X}) ===")
    off = va2off(h - imagebase)
    if off is None: continue
    start = max(0, off - 0x40)
    n = 0
    for ins in md.disasm(d[start:start+0x140], imagebase + (h - imagebase) - (off - start)):
        mark = ""
        if ins.mnemonic in ('lea','mov') and len(ins.operands) >= 2:
            op = ins.operands[-1]
            if op.type == X86_OP_MEM and op.mem.base == X86_REG_RIP:
                t = ins.address + ins.size + op.mem.disp
                mark = f"   ; -> RVA 0x{t-imagebase:X}"
                mark += f" (file 0x{va2off(t-imagebase):X})" if va2off(t-imagebase) is not None else ""
        print(f"  {ins.address-imagebase:#08X}  {ins.bytes.hex():<22} {ins.mnemonic} {ins.op_str}{mark}")
        n += 1
        if n > 40: break
