import pefile, capstone, re, io, sys

path = r"D:\新建文件夹\图吧工具箱202507\tools\综合检测\AIDA64\kerneld-x64.sys"
d = open(path, "rb").read()
pe = pefile.PE(path)
imgbase = pe.OPTIONAL_HEADER.ImageBase
text = [s for s in pe.sections if s.Name.startswith(b".text")][0]
tva = imgbase + text.VirtualAddress
buf = d[text.PointerToRawData:text.PointerToRawData + text.Misc_VirtualSize]

# IAT 名称映射
iat = {}
if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
    for m in pe.DIRECTORY_ENTRY_IMPORT:
        for i in m.imports:
            if i.name:
                iat[i.address] = i.name.decode()

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.detail = True
out = io.StringIO()
P = lambda *a: out.write(" ".join(str(x) for x in a) + "\n")

# ---- 1) 找所有 cmp dword ptr [reg+0x18], imm  —— IOCTL 分发特征 ----
P("== IOCTL 分发点（cmp [reg+0x18], imm32）==")
disp = []
for ins in md.disasm(buf, tva):
    if ins.mnemonic == "cmp" and len(ins.operands) == 2:
        o0, o1 = ins.operands
        if o0.type == capstone.x86.X86_OP_MEM and o1.type == capstone.x86.X86_OP_IMM:
            if o0.mem.disp == 0x18:
                v = o1.imm & 0xFFFFFFFF
                disp.append((ins.address, v))
for a, v in disp:
    P(f"  {a:#x}  cmp ..., 0x{v:08X}")
P(f"  共 {len(disp)} 处")

# ---- 2) 以第一处为中心，反汇编所在函数，标注 API 调用 ----
if disp:
    center = disp[0][0]
    # 往前找函数头（int3 之后 或 push rbp/sub rsp）
    start = center
    lo = center - 0x1200
    off_lo = lo - tva
    # 从 center 往前扫，找连续的 cc 或 55 8b ec / 48 89 5c 24
    for back in range(0, 0x1200):
        p = center - back
        o = p - tva
        if o <= 0 or o + 4 >= len(buf):
            break
        if buf[o - 1] == 0xCC and buf[o] == 0x55:      # int3; push rbp
            start = p
            break
        if buf[o:o+3] == b"\x48\x89\x5c" and back > 0x40:
            start = p
            break
    P(f"\n== 分发函数反汇编（从 {start:#x} 开始，取 260 条）==")
    o = start - tva
    count = 0
    for ins in md.disasm(buf[o:o + 0x1800], start):
        ann = ""
        # 解析 call [rip+x] 到导入名
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                target = ins.address + ins.size + op.mem.disp
                if target in iat:
                    ann = "   ; -> " + iat[target]
        P(f"  {ins.address:#08x} {ins.mnemonic:<7} {ins.op_str}{ann}")
        count += 1
        if count >= 260:
            break

# ---- 3) 直接引用 MmMapIoSpace / 相关 API 的位置 ----
P("\n== 调用 MmMapIoSpace 的位置（物理内存映射的关键点）==")
for ins in md.disasm(buf, tva):
    if ins.mnemonic == "call":
        for op in ins.operands:
            if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                target = ins.address + ins.size + op.mem.disp
                nm = iat.get(target, "")
                if nm in ("MmMapIoSpace", "MmUnmapIoSpace", "HalGetBusDataByOffset", "HalSetBusDataByOffset"):
                    P(f"  {ins.address:#x}  call {nm}")

open(r"F:\桌面\3\ek_nk51\out\kerneld_dispatch.txt", "w", encoding="utf-8").write(out.getvalue())
print(out.getvalue()[:7000])
