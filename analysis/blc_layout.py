"""分析 .blc 记录布局：找所有路径字符串，看记录间距和字段"""
import os, re, struct, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]

def find_paths(pt):
    """找 'Data/...' 这类路径（长度前缀）"""
    out = []
    for m in re.finditer(rb'(Data/[\x20-\x7e]{4,200})', pt):
        s = m.group(1)
        # 截断到 '.ab' / '.pck' 等结尾
        cut = len(s)
        for ext in (b'.ab', b'.pck', b'.bytes', b'.dat', b'.usm', b'.ivf', b'.hgmmap', b'.json'):
            k = s.find(ext)
            if 0 <= k < cut:
                cut = k + len(ext)
        s = s[:cut]
        start = m.start(1) - 1
        out.append((start, s))
    return out

def main():
    cands = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'):
                cands.append(os.path.join(root, f))
    cands.sort(key=os.path.getsize, reverse=True)
    p = cands[0]
    pt = decrypt_blc(p)
    print(f"{os.path.basename(p)}  解密后 {len(pt)} 字节")

    paths = find_paths(pt)
    print(f"找到路径字符串: {len(paths)}\n")

    if len(paths) >= 3:
        print("--- 前 6 条记录（含前面的字段）---")
        for idx, (off, s) in enumerate(paths[:6]):
            print(f"\n[{idx}] path @0x{off:06X}  len_byte={pt[off]:3d}   '{s.decode('latin1')[:80]}'")
            # 前面的 40 字节
            st = max(0, off - 40)
            ctx = pt[st:off]
            print(f"     前40字节 @0x{st:06X}: {ctx.hex(' ')}")
            # 解释为 qword / dword
            vals_q = [struct.unpack_from('<Q', pt, st+i)[0] for i in range(0, len(ctx)-7, 8)]
            vals_d = [struct.unpack_from('<I', pt, st+i)[0] for i in range(0, len(ctx)-3, 4)]
            print(f"     qwords: " + ", ".join(f"0x{v:X}" for v in vals_q))
            print(f"     dwords: " + ", ".join(f"0x{v:X}" for v in vals_d))

        print("\n--- 记录间距统计 ---")
        deltas = [paths[i+1][0] - paths[i][0] for i in range(min(400, len(paths)-1))]
        from collections import Counter
        c = Counter(deltas)
        for d, n in c.most_common(8):
            print(f"   间距 {d:5d} 字节 : {n} 次")

    # 也统计一下路径的类型分布
    from collections import Counter
    types = Counter()
    for _, s in paths:
        ext = s.rsplit(b'.', 1)[-1][:10] if b'.' in s else b'?'
        types[ext] += 1
    print("\n--- 扩展名分布 ---")
    for t, n in types.most_common(15):
        print(f"   .{t.decode('latin1'):12s} {n}")

if __name__ == '__main__':
    main()
