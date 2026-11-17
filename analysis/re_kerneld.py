import pefile, capstone, re, struct, io, sys

path = r"D:\新建文件夹\图吧工具箱202507\tools\综合检测\AIDA64\kerneld-x64.sys"
d = open(path, "rb").read()
pe = pefile.PE(path)
out = io.StringIO()
P = lambda *a: out.write(" ".join(str(x) for x in a) + "\n")

P("== 基本信息 ==")
P("size", len(d), "machine", hex(pe.FILE_HEADER.Machine), "ep", hex(pe.OPTIONAL_HEADER.AddressOfEntryPoint),
  "imagebase", hex(pe.OPTIONAL_HEADER.ImageBase))
for s in pe.sections:
    P(f"  {s.Name.decode(errors='replace').rstrip(chr(0)):10s} va={s.VirtualAddress:#x} vs={s.Misc_VirtualSize:#x} raw={s.SizeOfRawData:#x}")
P("timestamp", pe.FILE_HEADER.TimeDateStamp)

P("\n== 导入 ==")
if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
    for m in pe.DIRECTORY_ENTRY_IMPORT:
        P(f"[{m.dll.decode()}] " + ", ".join(i.name.decode() for i in m.imports if i.name))

P("\n== 字符串（ASCII/UTF16，长度>=4，含 Io/Device/IOCTL 关键字优先）==")
segs = [(s.PointerToRawData, s.PointerToRawData + s.SizeOfRawData) for s in pe.sections]
seen = set()
for a, b in segs:
    seg = d[a:b]
    for m in re.finditer(rb"[\x20-\x7e]{4,}", seg):
        t = m.group().decode("latin1")
        if t not in seen and re.search(r"Device|Io|IOCTL|AIDA|\\\?|Kernel|Phys|Mem", t, re.I):
            seen.add(t); P(f"  A {a+m.start():#08x} {t!r}")
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", seg):
        t = m.group().decode("utf-16le", "replace")
        if t not in seen and re.search(r"Device|Io|IOCTL|AIDA|\\\\|Kernel|Phys|Mem", t, re.I):
            seen.add(t); P(f"  W {a+m.start():#08x} {t!r}")

# 反汇编，找 DriverEntry 和 IOCTL 分发表
text = [s for s in pe.sections if s.Name.startswith(b".text")][0]
base_va = pe.OPTIONAL_HEADER.ImageBase + text.VirtualAddress
buf = d[text.PointerToRawData:text.PointerToRawData + text.Misc_VirtualSize]
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.detail = True

# 1) DriverEntry 里给 MajorFunction 赋值的位置 -> 找 0x0e (IRP_MJ_DEVICE_CONTROL)
P("\n== DriverEntry 里的 MajorFunction 赋值 ==")
entry = pe.OPTIONAL_HEADER.AddressOfEntryPoint
start = entry - text.VirtualAddress
insns = list(md.disasm(buf[start:start+0x600], pe.OPTIONAL_HEADER.ImageBase + entry))
for i, ins in enumerate(insns):
    if ins.mnemonic == "mov" and "+ 0x70]" in ins.op_str or (ins.mnemonic == "mov" and "0x70" in ins.op_str and "rip" in ins.op_str):
        P(f"  {ins.address:#x} {ins.mnemonic} {ins.op_str}")
    # mov [rax + 0x70], rdx 之类（DeviceControl 是 index 0x0e -> offset 0x70）
    if ins.mnemonic == "lea" and "0x70" in ins.op_str:
        P(f"  {ins.address:#x} lea {ins.op_str}   (可能是 &MajorFunction[0x0e])")
    if ins.mnemonic == "mov" and re.search(r"\[r\w \+ 0x(70|68|78)\]", ins.op_str):
        P(f"  {ins.address:#x} mov {ins.op_str}")

# 2) 全 text 扫 IOCTL 常量（cmp reg, imm32，imm 形如 0x8000xxxx / 0x9c40xxxx / 0x22xxxx）
P("\n== 疑似 IOCTL 常量（cmp 立即数）==")
codes = {}
for ins in md.disasm(buf, base_va):
    if ins.mnemonic in ("cmp", "sub") and len(ins.operands) == 2:
        op = ins.operands[1]
        if op.type == capstone.x86.X86_OP_IMM:
            v = op.imm & 0xFFFFFFFF
            if 0x80000000 <= v <= 0x8000FFFF or 0x9C400000 <= v <= 0x9C40FFFF or 0x220000 <= v <= 0x22FFFF \
               or 0x90000000 <= v <= 0x9000FFFF or 0x8 << 28 <= v < (0x10 << 28):
                codes.setdefault(v, []).append(ins.address)
for v, addrs in sorted(codes.items()):
    P(f"  0x{v:08X}  x{len(addrs)}  @ {', '.join(hex(x) for x in addrs[:4])}")

# 3) 找 IOCTL 分发函数（一堆 cmp + je 的连续区域）
P("\n== 分发特征（连续 cmp 三元组）==")
seq = []
prev = None
for v, addrs in sorted(codes.items(), key=lambda kv: kv[1][0]):
    for a in addrs:
        if prev is not None and 0 < a - prev < 0x400:
            seq.append(v)
        prev = a
P("  连续出现的 code 数:", len(seq), [hex(x) for x in seq[:20]])

open(r"F:\桌面\3\ek_nk51\out\kerneld_analysis.txt", "w", encoding="utf-8").write(out.getvalue())
print(out.getvalue()[:6000])
