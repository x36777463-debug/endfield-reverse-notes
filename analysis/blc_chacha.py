"""纯 Python ChaCha20 (RFC7539) + .blc 解密尝试"""
import os, re, struct

KEY = bytes.fromhex(
    'E95B317AC4F828569D23A86BF271DCB5'
    '3E846FA75C924D671DBA8E38F4CA52E1'
)

MASK = 0xffffffff

def _qr(s, a, b, c, d):
    s[a] = (s[a] + s[b]) & MASK; s[d] ^= s[a]; s[d] = ((s[d] << 16) | (s[d] >> 16)) & MASK
    s[c] = (s[c] + s[d]) & MASK; s[b] ^= s[c]; s[b] = ((s[b] << 12) | (s[b] >> 20)) & MASK
    s[a] = (s[a] + s[b]) & MASK; s[d] ^= s[a]; s[d] = ((s[d] << 8)  | (s[d] >> 24)) & MASK
    s[c] = (s[c] + s[d]) & MASK; s[b] ^= s[c]; s[b] = ((s[b] << 7)  | (s[b] >> 25)) & MASK

def chacha_block(key, counter, nonce):
    const = b'expand 32-byte k'
    s = list(struct.unpack('<4I', const)) + list(struct.unpack('<8I', key)) + [counter] + list(struct.unpack('<3I', nonce))
    w = s[:]
    for _ in range(10):
        _qr(w, 0, 4, 8, 12);  _qr(w, 1, 5, 9, 13);  _qr(w, 2, 6, 10, 14); _qr(w, 3, 7, 11, 15)
        _qr(w, 0, 5, 10, 15); _qr(w, 1, 6, 11, 12); _qr(w, 2, 7, 8, 13);  _qr(w, 3, 4, 9, 14)
    out = [(w[i] + s[i]) & MASK for i in range(16)]
    return struct.pack('<16I', *out)

def chacha20(key, nonce, data, counter_start=0):
    out = bytearray()
    ctr = counter_start
    for i in range(0, len(data), 64):
        ks = chacha_block(key, ctr & MASK, nonce)
        chunk = data[i:i+64]
        out += bytes(a ^ b for a, b in zip(chunk, ks))
        ctr += 1
    return bytes(out)

def strings(data, minlen=6):
    return [m.group().decode('latin1') for m in re.finditer(rb'[\x20-\x7e]{%d,}' % minlen, data)]

def analyze(path, key=KEY):
    d = open(path, 'rb').read()
    print(f"=== {os.path.basename(path)}  {len(d)} bytes ===")
    print("  head16:", d[:16].hex(' '))
    nonce = d[4:16]
    ct = d[16:]
    for ctr, label in [(0, 'counter=0'), (1, 'counter=1')]:
        out = chacha20(key, nonce, ct, ctr)
        printable = sum(1 for b in out[:2048] if 32 <= b < 127) / min(2048, max(1, len(out)))
        ss = strings(out, 6)
        print(f"\n  --- {label} ---")
        print(f"    head8      : {out[:8].hex(' ')}")
        print(f"    printable  : {printable*100:.1f}%")
        print(f"    strings>=6 : {len(ss)}")
        for s in ss[:10]:
            print(f"      {s[:90]}")
        if b'UnityFS' in out[:300000]:
            print("    *** UnityFS FOUND ***")
        if b'.ab' in out or b'.pck' in out:
            print("    *** 出现 .ab / .pck 路径 ***")

if __name__ == '__main__':
    base = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
    targets = []
    for root, dirs, files in os.walk(base):
        for f in files:
            if f.endswith('.blc'):
                targets.append(os.path.join(root, f))
        if len(targets) >= 2:
            break
    for t in targets[:2]:
        analyze(t)
        print()
