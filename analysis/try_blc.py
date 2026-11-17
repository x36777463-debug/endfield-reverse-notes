"""试解密 .blc 索引文件（ChaCha20，key 来自公开文章）"""
import sys, os, re, struct

KEY = bytes.fromhex(
    'E95B317AC4F828569D23A86BF271DCB5'
    '3E846FA75C924D671DBA8E38F4CA52E1'
)

def strings(data, minlen=6):
    out = []
    for m in re.finditer(rb'[\x20-\x7e]{%d,}' % minlen, data):
        out.append(m.group().decode('latin1'))
    return out

def try_chacha(data, counter_skip, key=KEY):
    try:
        from Crypto.Cipher import ChaCha20
    except ImportError:
        return None, "no pycryptodome"
    nonce = data[4:16]
    ct = data[16:]
    c = ChaCha20.new(key=key, nonce=nonce)
    if counter_skip:
        c.seek(counter_skip)
    return c.decrypt(ct), None

def analyze(path):
    d = open(path, 'rb').read()
    print(f"=== {os.path.basename(path)}  {len(d)} bytes ===")
    print("  head16:", d[:16].hex(' '))
    for skip, label in [(64, 'counter=1 (seek 64)'), (0, 'counter=0')]:
        out, err = try_chacha(d, skip)
        if err:
            print("  [!]", err); return
        head = out[:8]
        printable = sum(1 for b in out[:4096] if 32 <= b < 127)
        ratio = printable / min(4096, max(1, len(out)))
        strs = strings(out, 6)
        print(f"\n  --- {label} ---")
        print(f"    head8      : {head.hex(' ')}")
        print(f"    printable %: {ratio*100:.1f}")
        print(f"    strings(>=6): {len(strs)}")
        for s in strs[:12]:
            print(f"      {s[:100]}")
        if b'UnityFS' in out[:200000]:
            print("    *** 找到 UnityFS！***")

if __name__ == '__main__':
    base = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
    # 挑几个不同目录的 .blc
    targets = []
    for root, dirs, files in os.walk(base):
        for f in files:
            if f.endswith('.blc'):
                targets.append(os.path.join(root, f))
        if len(targets) >= 3:
            break
    for t in targets[:3]:
        analyze(t)
        print()
