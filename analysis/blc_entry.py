"""精确拆一条 file entry：先找到名字，再往回/往前读字段"""
import os, re, struct, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]

def main():
    target = None
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f == 'C3442D43.blc':
                target = os.path.join(root, f)
    if not target:
        # 退而求其次
        cands=[]
        for root,dirs,fs in os.walk(BASE):
            for f in fs:
                if f.endswith('.blc'): cands.append(os.path.join(root,f))
        cands.sort(key=lambda p: os.path.getsize(p))
        target = cands[len(cands)//2]

    pt = decrypt_blc(target)
    print(f"{os.path.basename(target)}  {len(pt)} bytes\n")

    # 找连续 3 个 'Data/...bytes' 的位置
    ms = [m.start() for m in re.finditer(rb'Data/Streaming/PC/[^\x00]{10,150}?\.bytes', pt)]
    print(f"找到 {len(ms)} 个 .bytes 路径")
    if len(ms) < 3:
        return

    # 第一条记录的完整上下文
    p1, p2, p3 = ms[0], ms[1], ms[2]
    print(f"\n路径起点: 0x{p1:X}, 0x{p2:X}, 0x{p3:X}   间距: {p2-p1}, {p3-p2}")

    name1 = re.match(rb'Data/Streaming/PC/[^\x00]{10,150}?\.bytes', pt[p1:]).group()
    print(f"名字长度 = {len(name1)}")
    print(f"名字前 1 字节 @0x{p1-1:X} = 0x{pt[p1-1]:02X}  ({pt[p1-1]})")
    print(f"名字前 2 字节 @0x{p1-2:X} = 0x{pt[p1-2]:02X}  ({pt[p1-2]})")

    print(f"\n--- 记录 1 全量 0x{p1-24:X} .. 0x{p1+len(name1)+56:X} ---")
    for i in range(p1-24, min(p1+len(name1)+56, len(pt)), 16):
        row = pt[i:i+16]
        asc = ''.join(chr(b) if 32 <= b < 127 else '.' for b in row)
        mark = " <-- name" if i <= p1 < i+16 else ""
        print(f"  {i:06X}  {row.hex(' '):<48}  {asc}{mark}")

    # 名字之后按文档假设解析
    q = p1 + len(name1)
    print(f"\n名字结束 @0x{q:X}")
    print(f"  8 字节 nameHash  = {pt[q:q+8].hex(' ')}")
    print(f" 16 字节 chunkName = {pt[q+8:q+24].hex(' ')}")
    print(f" 16 字节 dataMd5   = {pt[q+24:q+40].hex(' ')}")
    off = struct.unpack_from('<q', pt, q+40)[0]
    ln  = struct.unpack_from('<q', pt, q+48)[0]
    bt  = pt[q+56]; enc = pt[q+57]
    print(f"  i64 offset = {off}")
    print(f"  i64 len    = {ln}")
    print(f"  u8 blockType = {bt}   u8 encrypt = {enc}")
    nxt = ms[1]
    print(f"\n  解析到 0x{q+58:X}，下一条记录名在 0x{nxt:X}，差 {nxt-(q+58)} 字节")
    print(f"  这 {nxt-(q+58)} 字节: {pt[q+58:nxt].hex(' ')}")

if __name__ == '__main__':
    main()
