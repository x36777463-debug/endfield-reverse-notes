import struct, sys

MEM = r"F:\ek_dump\GameAssembly_mem.bin"
BASE = 0x7FF894750000
SIZE = 0x1349D000
END = BASE + SIZE

d = open(MEM, "rb").read()
print(f"dump {len(d)/1048576:.0f} MB, module range {BASE:#x}..{END:#x}")

def inmod(p):
    return BASE <= p < END

def q(off):
    return struct.unpack_from("<Q", d, off)[0]

def i32(off):
    return struct.unpack_from("<i", d, off)[0]

# Il2CppMetadataRegistration 布局（v29）：
#  0x00 int32 genericClassesCount ; 0x08 ptr genericClasses
#  0x10 int32 genericInstsCount  ; 0x18 ptr genericInsts
#  0x20 int32 genericMethodTableCount ; 0x28 ptr genericMethodTable
#  0x30 int32 typesCount         ; 0x38 ptr types
#  0x40 int32 methodSpecsCount   ; 0x48 ptr methodSpecs
#  0x50 int32 fieldOffsetsCount  ; 0x58 ptr fieldOffsets
#  0x60 int32 typeDefinitionsSizesCount ; 0x68 ptr typeDefinitionsSizes
#  0x70 uint64 metadataUsagesCount ; 0x78 ptr metadataUsages

cands = []
STEP = 8
# 只在 .data / .rdata 里扫（结构在数据段）
ranges = [(0x105bd000, 0x105bd000 + 0x11c73f8), (0x0d9fc000, 0x0d9fc000 + 0x2bc08c6)]
for (a, b) in ranges:
    b = min(b, len(d))
    print(f"scan {a:#x}..{b:#x} ({(b-a)/1048576:.0f} MB)")
    for off in range(a, b - 0x80, STEP):
        c0 = i32(off)
        if not (0 < c0 < 5000): continue
        p0 = q(off + 8)
        if not inmod(p0): continue
        c1 = i32(off + 0x10)
        if not (0 <= c1 < 200000): continue
        p1 = q(off + 0x18)
        if not inmod(p1): continue
        c3 = i32(off + 0x30)
        if not (1000 < c3 < 3000000): continue          # typesCount 一般几万
        p3 = q(off + 0x38)
        if not inmod(p3): continue
        c4 = i32(off + 0x40)
        if not (0 <= c4 < 10_000_000): continue
        p4 = q(off + 0x48)
        if p4 and not inmod(p4): continue
        c5 = i32(off + 0x50)
        p5 = q(off + 0x58)
        if p5 and not inmod(p5): continue
        # types 数组前几项应当是模块内指针
        oktypes = 0
        for k in range(4):
            t = q(p3 - BASE + k * 8) if (p3 - BASE + k * 8 + 8) < len(d) else 0
            if inmod(t): oktypes += 1
        if oktypes < 3: continue
        cands.append((off, c0, c1, c3, c4, c5, p3))

print(f"\n候选数: {len(cands)}")
for (off, c0, c1, c3, c4, c5, p3) in cands[:20]:
    rva = off
    print(f"  rva=0x{rva:X}  genericClasses={c0} genericInsts={c1} types={c3} methodSpecs={c4} fieldOffsets={c5} typesPtr=0x{p3:X}")

if cands:
    best = max(cands, key=lambda c: c[3])
    print(f"\n>>> 最像的: RVA 0x{best[0]:X}  typesCount={best[3]}")
    print(f"    其中 typesCount 应与 metadata 的 type 数量吻合")
