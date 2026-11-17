"""扫描式 VFS 解析器：不依赖顺序，逐个验证 'Data/' 记录"""
import os, re, struct, sys

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
OUT_DIR = r"F:\ek_dump\vfs_index"
os.makedirs(OUT_DIR, exist_ok=True)


def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]


def parse_by_scan(path):
    pt = decrypt_blc(path)
    version = struct.unpack_from('<I', pt, 0x00)[0]
    strLen  = struct.unpack_from('<H', pt, 0x14)[0]
    group   = pt[0x16:0x16+strLen].decode('utf-8', 'replace')
    p = 0x16 + strLen
    ghash = struct.unpack_from('<Q', pt, p)[0]; p += 8
    fileNum = struct.unpack_from('<I', pt, p)[0]; p += 4
    chunksLen = struct.unpack_from('<Q', pt, p)[0]; p += 8
    btype = pt[p]; p += 1
    ccount = struct.unpack_from('<I', pt, p)[0]; p += 4

    files = []
    seen = set()
    for m in re.finditer(rb'Data/', pt):
        pos = m.start()
        if pos < 2: continue
        nlen = struct.unpack_from('<H', pt, pos-2)[0]
        if nlen < 8 or nlen > 400: continue
        if not pt.startswith(b'Data/', pos): continue
        name = pt[pos:pos+nlen]
        if len(name) != nlen: continue
        if any(c < 0x20 for c in name): continue
        # 名字后面紧跟 hash(8) chunk(16) md5(16) off(8) len(8) bt(1) enc(1)
        q = pos + nlen
        if q + 8+16+16+8+8+1+1 > len(pt): continue
        try:
            off = struct.unpack_from('<q', pt, q+40)[0]
            ln  = struct.unpack_from('<q', pt, q+48)[0]
            bt  = pt[q+56]
            enc = pt[q+57]
        except Exception:
            continue
        # 合理性校验
        if off < 0 or ln < 0 or ln > 4*1024**3: continue
        if off + ln > chunksLen + 64*1024*1024: continue
        key = (name, off, ln)
        if key in seen: continue
        seen.add(key)
        chunk = pt[q+8:q+24].hex().upper()
        md5   = pt[q+24:q+40].hex().upper()
        files.append(dict(name=name.decode('utf-8','replace'), chunk=chunk, md5=md5,
                          off=off, len=ln, bt=bt, enc=enc))
    return dict(group=group, fileNum=fileNum, chunkCount=ccount, chunksLen=chunksLen,
                files=files, path=path, version=version)


def main():
    cands=[]
    for root,dirs,fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'): cands.append(os.path.join(root,f))
    cands.sort()
    print(f"共 {len(cands)} 个 .blc\n")

    rows = []
    ok = 0
    for p in cands:
        try:
            r = parse_by_scan(p)
        except Exception as e:
            print(f"  [!] {os.path.basename(p)}: {e}")
            continue
        n = len(r['files'])
        tot = sum(f['len'] for f in r['files'])
        flag = '✓' if n == r['fileNum'] else ('~' if n > r['fileNum']*0.9 else '✗')
        if n == r['fileNum']: ok += 1
        print(f"  {os.path.basename(p):16s} {r['group']:<20s} {n:>7}/{r['fileNum']:<7} {tot/1048576:>9.1f} MB {flag}")
        for f in r['files']:
            rows.append((r['group'], os.path.basename(p), f))

    print(f"\n完整解析: {ok}/{len(cands)} 组")
    print(f"总记录: {len(rows)}   总大小: {sum(f[2]['len'] for f in rows)/1024**3:.2f} GB")

    tsv = os.path.join(OUT_DIR, "vfs_index.tsv")
    with open(tsv,'w',encoding='utf-8') as fh:
        fh.write("group\tblc\tname\tchunk\toff\tlen\tenc\tbt\n")
        for g,b,f in rows:
            fh.write(f"{g}\t{b}\t{f['name']}\t{f['chunk']}\t{f['off']}\t{f['len']}\t{f['enc']}\t{f['bt']}\n")
    print(f"索引: {tsv}  ({os.path.getsize(tsv)/1048576:.1f} MB)")

    from collections import Counter
    ext = Counter()
    for g,b,f in rows:
        n=f['name']; e=n.rsplit('.',1)[-1].lower() if '.' in n else '(none)'
        ext[e]+=1
    print("\n=== 扩展名分布（前 20）===")
    for e,c in ext.most_common(20):
        sz=sum(f['len'] for g,b,f in rows if (f['name'].rsplit('.',1)[-1].lower() if '.' in f['name'] else '(none)')==e)
        print(f"  .{e:<12} {c:>8} 个  {sz/1048576:>10.1f} MB")

if __name__ == '__main__':
    main()
