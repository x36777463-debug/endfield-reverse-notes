"""用 A2 文档的自校验关系，扫描 .chk 找出真正的 bundle 起点"""
import os, struct

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def ror32(x, n): x &= 0xFFFFFFFF; return ((x >> n) | (x << (32-n))) & 0xFFFFFFFF

def check(a: int, b: int) -> bool:
    """A2 文档：b == ((4*(a ^ 0x4A92F0CD)) & 0xFFFF0000) ^ ror32(a ^ 0x4A92F0CD, 14) ^ 0xD8B1E637"""
    x = a ^ 0x4A92F0CD
    pred = ((4 * x) & 0xFFFF0000) ^ ror32(x, 14) ^ 0xD8B1E637
    return (pred & 0xFFFFFFFF) == (b & 0xFFFFFFFF)

def main():
    files = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.chk'):
                files.append(os.path.join(root, f))
    print(f"共 {len(files)} 个 .chk，检查前 48 字节的自校验……\n")

    ok = []
    for p in files:
        try:
            with open(p, 'rb') as fh:
                h = fh.read(48)
        except OSError:
            continue
        if len(h) < 48:
            continue
        a, b = struct.unpack_from('<II', h, 0)
        if check(a, b):
            ok.append((p, h))

    print(f"通过自校验的文件: {len(ok)}\n")
    for p, h in ok[:15]:
        a, b = struct.unpack_from('<II', h, 0)
        print(f"  {os.path.relpath(p, BASE)}  {os.path.getsize(p)/1048576:.2f}MB")
        print(f"     head48 = {h.hex(' ')}")
    if ok:
        # 拿第一个详细解析
        p, h = ok[0]
        print(f"\n=== 详细解析 {os.path.basename(p)} ===")
        cBI2   = struct.unpack_from('>H', h, 8+0)[0]
        flags2 = struct.unpack_from('<H', h, 8+2)[0]
        encF   = struct.unpack_from('<H', h, 8+4)[0]
        size2  = struct.unpack_from('<H', h, 8+6)[0]
        flags1 = struct.unpack_from('<H', h, 8+14)[0]
        uBI1   = struct.unpack_from('<H', h, 8+16)[0]
        uBI2   = struct.unpack_from('<H', h, 8+24)[0]
        size1  = struct.unpack_from('<H', h, 8+32)[0]
        cBI1   = struct.unpack_from('>H', h, 8+38)[0]
        print(f"  cBI1=0x{cBI1:04X} cBI2=0x{cBI2:04X} uBI1=0x{uBI1:04X} uBI2=0x{uBI2:04X}")
        print(f"  size1=0x{size1:04X} size2=0x{size2:04X} flags1=0x{flags1:04X} flags2=0x{flags2:04X} encF=0x{encF:04X}")
        compBI   = ror32((((cBI1 ^ cBI2 ^ 0xA121) << 16) | cBI2) & 0xFFFFFFFF, 18) ^ 0xF74324EE
        uncompBI = ror32((((uBI1 ^ uBI2 ^ 0xA121) << 16) | uBI2) & 0xFFFFFFFF, 18) ^ 0xF74324EE
        print(f"  => compBI={compBI}  uncompBI={uncompBI}  dataStart={48 + ((compBI+15)//16*16)}")
        print(f"     文件大小={os.path.getsize(p)}")

if __name__ == '__main__':
    main()
