"""解析解密后的 .blc，还原 (路径, 大小, chk 归属, 偏移) 记录"""
import os, re, struct, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path, 'rb').read()
    nonce = d[0:12]
    body = d[12:-4]
    return d[:12] + chacha20(KEY, nonce, body, 1) + d[-4:]

def dump_structure(path):
    pt = decrypt_blc(path)
    print(f"{'='*100}\n{os.path.basename(path)}  解密后 {len(pt)} 字节")
    print(f"头部 12 字节: {pt[:12].hex(' ')}   尾部 4 字节: {pt[-4:].hex(' ')}")
    print(f"\n--- 前 96 字节 ---")
    for i in range(0, 96, 16):
        row = pt[i:i+16]
        asc = ''.join(chr(b) if 32 <= b < 127 else '.' for b in row)
        print(f"  {i:04X}  {row.hex(' '):<48}  {asc}")

    # 找所有 "LEN + 可打印字符串" 的位置（长度前缀）
    print(f"\n--- 所有长度前缀字符串（前 40 个）---")
    found = 0
    i = 0
    while i < len(pt) - 1 and found < 40:
        n = pt[i]
        if 3 <= n <= 250 and i + 1 + n <= len(pt):
            s = pt[i+1:i+1+n]
            if all(32 <= b < 127 for b in s) and (b'/' in s or b'.' in s):
                # 看前面的 32 字节上下文
                ctx = pt[max(0,i-32):i]
                print(f"  @0x{i:06X} len={n:3d}  {s.decode('latin1')[:90]}")
                print(f"          前32字节: {ctx.hex(' ')}")
                found += 1
                i += 1 + n
                continue
        i += 1

if __name__ == '__main__':
    targets = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'):
                targets.append(os.path.join(root, f))
        if len(targets) >= 1:
            break
    # 用最大的那个 blc，记录更全
    targets.sort(key=os.path.getsize, reverse=True)
    dump_structure(targets[0])
