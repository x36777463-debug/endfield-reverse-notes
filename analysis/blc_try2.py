"""按 A3 文档修正参数，重试 .blc 解密"""
import os, re, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, strings, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def variants(d):
    """返回 (label, nonce, body, ctr) 组合"""
    out = []
    if len(d) > 16:
        out.append(("nonce=[0:12] body=[12:-4] ctr=1", d[0:12], d[12:-4], 1))
        out.append(("nonce=[0:12] body=[12:]    ctr=1", d[0:12], d[12:],   1))
        out.append(("nonce=[4:16] body=[16:]    ctr=1", d[4:16], d[16:],   1))
        out.append(("nonce=[0:12] body=[12:-4] ctr=0", d[0:12], d[12:-4], 0))
    return out

def try_file(path):
    d = open(path, 'rb').read()
    print(f"\n{'='*90}\n{os.path.basename(path)}  {len(d)} bytes  head={d[:16].hex(' ')}")
    best = None
    for label, nonce, body, ctr in variants(d):
        pt = chacha20(KEY, nonce, body, ctr)
        ss = strings(pt, 8)
        # 评分：可读字符串数量 + 是否出现常见标记
        score = len(ss)
        bonus = 0
        if b'.ab' in pt or b'bundle' in pt.lower(): bonus += 50
        if b'Assets/' in pt: bonus += 100
        if b'assets/' in pt: bonus += 20
        printable = sum(1 for b in pt[:512] if 32 <= b < 127) / max(1, min(512, len(pt)))
        print(f"  {label:38s} strings={len(ss):4d}  printable={printable*100:5.1f}%  bonus={bonus}")
        if ss:
            for s in ss[:4]:
                print(f"        {s[:80]}")
        if best is None or (score + bonus) > best[0]:
            best = (score + bonus, label, pt)
    if best and best[0] > 5:
        print(f"\n  >>> 最佳: {best[1]}  (score={best[0]})")
        out = path + ".dec"
        open(out, 'wb').write(best[2])
        print(f"  >>> 已写出 {out}  ({len(best[2])} bytes)")
        # 打印前 256 字节 hex
        for i in range(0, min(256, len(best[2])), 16):
            row = best[2][i:i+16]
            asc = ''.join(chr(b) if 32 <= b < 127 else '.' for b in row)
            print(f"      {i:04X}  {row.hex(' '):<48}  {asc}")

def main():
    targets = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'):
                targets.append(os.path.join(root, f))
        if len(targets) >= 2:
            break
    for t in targets[:2]:
        try_file(t)

if __name__ == '__main__':
    main()
