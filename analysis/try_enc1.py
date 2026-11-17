"""
测试 enc=1 文件的加密方式
已知明文攻击：.json 解出来必须以 { 开头
"""
import os, re, struct, sys, json

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path,'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]

def records_with_iv(blc_path):
    """扫描式解析，保留 iv"""
    pt = decrypt_blc(blc_path)
    out = []
    seen = set()
    for m in re.finditer(rb'Data/', pt):
        pos = m.start()
        if pos < 2: continue
        nlen = struct.unpack_from('<H', pt, pos-2)[0]
        if nlen < 8 or nlen > 400: continue
        name = pt[pos:pos+nlen]
        if len(name) != nlen or any(c < 0x20 for c in name): continue
        q = pos + nlen
        if q + 58 > len(pt): continue
        off = struct.unpack_from('<q', pt, q+40)[0]
        ln  = struct.unpack_from('<q', pt, q+48)[0]
        bt  = pt[q+56]; enc = pt[q+57]
        iv = 0
        if enc == 1 and q + 66 <= len(pt):
            iv = struct.unpack_from('<q', pt, q+58)[0]
        key = (name, off, ln)
        if key in seen: continue
        seen.add(key)
        out.append(dict(name=name.decode('utf-8','replace'), off=off, len=ln,
                        bt=bt, enc=enc, iv=iv, chunk=pt[q+8:q+24].hex().upper()))
    return out

def chunk_map():
    m={}
    for root,dirs,fs in os.walk(BASE):
        for f in fs:
            if f.lower().endswith('.chk'):
                m[f.rsplit('.',1)[0].upper()] = os.path.join(root,f)
    return m

def raw_slice(rec, cm):
    p = cm.get(rec['chunk'])
    if not p: return None
    with open(p,'rb') as f:
        f.seek(rec['off']); return f.read(rec['len'])

def try_decrypt(rec, data, out_dir):
    """尝试多种解密方式，返回可能有结果的列表"""
    iv = rec['iv'] & 0xFFFFFFFFFFFFFFFF
    ivb = struct.pack('<Q', iv)
    results = []

    def score(b):
        """看解出来的样子：JSON/文本 得分高"""
        if not b: return -1
        head = b[:64]
        s = 0
        if head[:1] in (b'{', b'['): s += 100
        try:
            head.decode('utf-8'); s += 20
        except Exception: pass
        printable = sum(1 for c in b[:256] if 9 <= c <= 126 or c >= 0x80) / max(1,min(256,len(b)))
        s += int(printable*50)
        return s

    candidates = []
    # 1) ChaCha20，nonce 由 iv 派生（12 字节）
    nonces = {
        'iv8+0000 (12B)': ivb + b'\x00'*4,
        '0000+iv8 (12B)': b'\x00'*4 + ivb,
        'iv8+iv8lo (12B)': ivb + ivb[:4],
    }
    for label, nonce in nonces.items():
        if len(nonce) != 12: continue
        for ctr in (0, 1):
            try:
                pt = chacha20(KEY, nonce, data, ctr)
                candidates.append((f"ChaCha20 {label} ctr={ctr}", pt))
            except Exception: pass
    # 2) 原版 ChaCha20 8 字节 nonce（RFC 全 8 字节）
    #    用 12 字节 nonce 时前 4 字节当 counter -> 等价于 ctr 值
    for ctr in (0,1):
        try:
            pt = chacha20(KEY, (ivb[:4] + b'\x00'*8)[:12], data, ctr)
            candidates.append((f"ChaCha20 88 ctr={ctr}", pt))
        except Exception: pass
    # 3) 直接把 iv 当 nonce 前 8 字节 + 文件序号
    # 4) XOR 简单验证：数据开头与 { 异或得到 keystream 头
    xork = bytes([data[0] ^ 0x7B]) if data else b''

    best = None
    for label, pt in candidates:
        s = score(pt)
        results.append((s, label, pt))
        if best is None or s > best[0]:
            best = (s, label, pt)

    if best:
        os.makedirs(out_dir, exist_ok=True)
        fn = os.path.join(out_dir, os.path.basename(rec['name']))
        open(fn+'.try','wb').write(best[2])
    return results, xork

def main():
    cm = chunk_map()
    # 目标：几个 enc=1 的 json / lua
    targets = []
    for blc in [p for p in (os.path.join(r,f) for r,_,fs in os.walk(BASE) for f in fs) if p.endswith('.blc')]:
        recs = records_with_iv(blc)
        for r in recs:
            if r['enc']==1 and (r['name'].endswith('.json') or r['name'].endswith('.lua')) and r['len']<200000:
                targets.append(r)
        if len(targets) >= 3: break

    print(f"找到 {len(targets)} 个 enc=1 的 json/lua 目标\n")
    for rec in targets[:3]:
        data = raw_slice(rec, cm)
        if not data: continue
        print(f"=== {rec['name']}")
        print(f"  off={rec['off']} len={rec['len']} bt={rec['bt']} enc={rec['enc']} iv=0x{rec['iv']:016X}")
        print(f"  密文头: {data[:16].hex(' ')}")
        res, xk = try_decrypt(rec, data, r"F:\ek_dump\dec_try")
        res.sort(reverse=True, key=lambda x: x[0])
        for s, label, pt in res[:4]:
            head = pt[:48]
            asc = ''.join(chr(b) if 32<=b<127 else '.' for b in head)
            print(f"    score={s:3d}  {label:34s}  {asc}")
        print(f"    首个字节异或: {xk.hex()} （若是 {data[0]:02X}^7B）\n")

if __name__ == '__main__':
    main()
