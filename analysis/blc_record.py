"""精确 dump 一条 .blc 记录，定位字段"""
import os, re, struct, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]

def main():
    cands=[]
    for root,dirs,fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'): cands.append(os.path.join(root,f))
    cands.sort(key=os.path.getsize, reverse=True)
    p = cands[0]
    pt = decrypt_blc(p)
    print(f"{os.path.basename(p)}  {len(pt)} bytes\n")

    # 文件头
    print("--- 文件头 64 字节 ---")
    for i in range(0,64,16):
        row=pt[i:i+16]; asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
        print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")

    # 找第一个 'Data/' 出现位置
    first = pt.find(b'Data/')
    print(f"\n第一个 'Data/' @0x{first:X}")

    # 记录起点：往前找 0x6B 附近的边界。按间距 121 反推
    # 记录 0 的路径起点 = first，记录结束 = 下一条路径起点 - 固定头
    m1 = pt.find(b'Data/', first+1)
    print(f"第二个 'Data/' @0x{m1:X}   间距={m1-first}")

    rec_start = first - 40  # 从前面 40 字节开始看
    print(f"\n--- 记录 0 全量：0x{rec_start:X} .. 0x{m1+60:X} ---")
    for i in range(rec_start, min(m1+70, len(pt)), 16):
        row=pt[i:i+16]; asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
        print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")

    print(f"\n--- 记录 1 全量 ---")
    for i in range(m1-40, min(m1+130, len(pt)), 16):
        row=pt[i:i+16]; asc=''.join(chr(b) if 32<=b<127 else '.' for b in row)
        print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")

    # 尝试：路径前面是不是 u32 长度
    for off in (first-4, first-2, first-1):
        if off >= 0:
            print(f"\n  0x{off:X} 处的 u32 = {struct.unpack_from('<I', pt, off)[0]}  (u16={struct.unpack_from('<H', pt, off)[0]})")

if __name__ == '__main__':
    main()
