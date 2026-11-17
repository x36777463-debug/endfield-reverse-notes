"""批量测试 enc=1 的解密方式，用 JSON 有效性做判据"""
import os, re, struct, sys, json

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

def decrypt_blc(path):
    d = open(path,'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]

def records(blc_path):
    pt = decrypt_blc(blc_path)
    out=[]; seen=set()
    for m in re.finditer(rb'Data/', pt):
        pos=m.start()
        if pos < 2: continue
        nlen=struct.unpack_from('<H',pt,pos-2)[0]
        if nlen<8 or nlen>400: continue
        name=pt[pos:pos+nlen]
        if len(name)!=nlen or any(c<0x20 for c in name): continue
        q=pos+nlen
        if q+58>len(pt): continue
        off=struct.unpack_from('<q',pt,q+40)[0]
        ln =struct.unpack_from('<q',pt,q+48)[0]
        bt=pt[q+56]; enc=pt[q+57]
        iv=0
        if enc==1 and q+62<=len(pt):
            iv=struct.unpack_from('<I',pt,q+58)[0]      # 按 32 位读
        key=(name,off,ln)
        if key in seen: continue
        seen.add(key)
        out.append(dict(name=name.decode('utf-8','replace'),off=off,len=ln,bt=bt,enc=enc,iv=iv,
                        chunk=pt[q+8:q+24].hex().upper()))
    return out

def chunk_map():
    m={}
    for root,dirs,fs in os.walk(BASE):
        for f in fs:
            if f.lower().endswith('.chk'):
                m[f.rsplit('.',1)[0].upper()]=os.path.join(root,f)
    return m

def variants(iv):
    ivb = struct.pack('<I', iv & 0xFFFFFFFF)
    return {
        'iv4+8z':      ivb + b'\x00'*8,
        'iv4+iv4+4z':  ivb + ivb + b'\x00'*4,
        '8z+iv4':      b'\x00'*8 + ivb,
        'iv4rev+8z':   ivb[::-1] + b'\x00'*8,
    }

def score(pt):
    h = pt[:2]
    if h in (b'{\n', b'{ ', b'{"', b'{\r'): return 100
    if pt[:1] in (b'{', b'[', b'-'): return 80
    try:
        pt[:128].decode('utf-8')
        s = 40
    except Exception:
        s = 0
    printable = sum(1 for c in pt[:128] if 9<=c<=126 or c>=0x80)/max(1,min(128,len(pt)))
    return s + int(printable*40)

def main():
    cm = chunk_map()
    # 收集 enc=1 的 json
    targets=[]
    for p in (os.path.join(r,f) for r,_,fs in os.walk(BASE) for f in fs):
        if not p.endswith('.blc'): continue
        for rec in records(p):
            if rec['enc']==1 and rec['name'].endswith('.json'):
                targets.append(rec)
        if len(targets) >= 200: break
    print(f"目标 json: {len(targets)} 个\n")

    from collections import Counter
    win = Counter()
    samples = []
    for rec in targets[:40]:
        p = cm.get(rec['chunk'])
        if not p: continue
        with open(p,'rb') as f:
            f.seek(rec['off']); data=f.read(rec['len'])
        if len(data) < 8: continue
        best=None
        for label, nonce in variants(rec['iv']).items():
            for ctr in (0,1):
                pt = chacha20(KEY, nonce, data, ctr)
                s = score(pt)
                if best is None or s>best[0]:
                    best=(s, f"{label} ctr={ctr}", pt)
        win[best[1]] += 1
        if best[0] >= 80:
            samples.append((rec['name'], best[1], best[2][:60]))

    print("=== 各变体胜出次数 ===")
    for k,v in win.most_common():
        print(f"  {k:24s} {v}")

    print(f"\n=== 成功样本（score>=80）: {len(samples)} ===")
    for name, label, head in samples[:8]:
        try: txt = head.decode('utf-8')
        except Exception: txt = head.decode('latin1')
        print(f"  [{label}] {os.path.basename(name)}")
        print(f"     {txt}")

if __name__ == '__main__':
    main()
