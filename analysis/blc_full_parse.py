"""
VFS .blc 解析器（按 EFML4A A1 文档）
自动判定 file entry 前的 tag 是 4 字节还是 8 字节，用末尾 CRC32 验证。
"""
import os, re, struct, sys, zlib, json

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"


def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]


class Reader:
    def __init__(self, b, pos=0):
        self.b = b
        self.p = pos
    def u8(self):
        v = self.b[self.p]; self.p += 1; return v
    def u16(self):
        v = struct.unpack_from('<H', self.b, self.p)[0]; self.p += 2; return v
    def u32(self):
        v = struct.unpack_from('<I', self.b, self.p)[0]; self.p += 4; return v
    def u64(self):
        v = struct.unpack_from('<Q', self.b, self.p)[0]; self.p += 8; return v
    def i64(self):
        v = struct.unpack_from('<q', self.b, self.p)[0]; self.p += 8; return v
    def raw(self, n):
        v = self.b[self.p:self.p+n]; self.p += n; return v


def parse(pt, tag_bytes):
    """按给定 tag 长度解析，返回 (ok, result)"""
    r = Reader(pt)
    try:
        version   = r.u32()
        unk       = r.u32()
        strLen    = r.u16()
        groupStr  = r.raw(strLen)
        groupHash = r.u64()
        fileNum   = r.u32()
        chunksLen = r.u64()
        blockType = r.u8()
        chunkCount= r.u32()

        chunks = []
        for i in range(chunkCount):
            md5Name    = r.raw(16)
            contentMD5 = r.raw(16)
            off        = r.u64()
            length     = r.u64()
            bt         = r.u8()
            enc        = r.u8()
            chunks.append((md5Name.hex().upper(), off, length, bt, enc))

        files = []
        for i in range(fileNum):
            if tag_bytes:
                r.raw(tag_bytes)
            nameLen = r.u16()
            name    = r.raw(nameLen).decode('utf-8', 'replace')
            nameHash= r.raw(8).hex().upper()
            chunkNm = r.raw(16).hex().upper()
            dataMd5 = r.raw(16).hex().upper()
            off     = r.i64()
            length  = r.i64()
            bt      = r.u8()
            enc     = r.u8()
            iv      = r.i64() if enc else 0
            files.append(dict(name=name, hash=nameHash, chunk=chunkNm, md5=dataMd5,
                              off=off, len=length, bt=bt, enc=enc, iv=iv))
        rest = len(pt) - r.p
        ok = (rest == 4)
        return ok, dict(version=version, unk=unk, group=groupStr.decode('utf-8','replace'),
                        groupHash=groupHash, fileNum=fileNum, chunksLen=chunksLen,
                        blockType=blockType, chunkCount=chunkCount,
                        chunks=chunks, files=files, rest=rest, consumed=r.p)
    except Exception as e:
        return False, dict(error=str(e), consumed=r.p)


def crc_check(pt):
    body = pt[:-4]
    stored = struct.unpack_from('<I', pt, len(pt)-4)[0]
    calc = zlib.crc32(body) & 0xFFFFFFFF
    return stored, calc, stored == calc


def main():
    cands=[]
    for root,dirs,fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'): cands.append(os.path.join(root,f))
    cands.sort(key=os.path.getsize, reverse=True)

    for p in cands[:3]:
        pt = decrypt_blc(p)
        stored, calc, crcok = crc_check(pt)
        print(f"\n{'='*90}\n{os.path.basename(p)}  解密后 {len(pt)} bytes   CRC stored=0x{stored:08X} calc=0x{calc:08X} {'✓' if crcok else '✗'}")
        for tag in (8, 4, 0):
            ok, res = parse(pt, tag)
            if 'error' in res:
                print(f"  tag={tag}: 解析异常 {res['error']} @ {res['consumed']}")
                continue
            print(f"  tag={tag}: rest={res['rest']:>4}  group={res['group']:<12} fileNum={res['fileNum']:>7} chunks={res['chunkCount']:<3} {'★正好'if res['rest']==0 else ''}")
            if ok:
                print(f"     ✓ 完美对齐！group={res['group']} fileNum={res['fileNum']} chunkCount={res['chunkCount']}")
                print(f"     chunks[0] = {res['chunks'][0] if res['chunks'] else None}")
                for f in res['files'][:3]:
                    print(f"       {f['name']}  off={f['off']} len={f['len']} chunk={f['chunk'][:8]}...")
                # 保存
                out = p + ".parsed.json"
                meta = {k: v for k, v in res.items() if k != 'files'}
                with open(out, 'w', encoding='utf-8') as fh:
                    json.dump(meta, fh, ensure_ascii=False, indent=1)
                    fh.write("\n---FILES---\n")
                    for f in res['files']:
                        fh.write(json.dumps(f, ensure_ascii=False) + "\n")
                print(f"     -> {out}")
                return

if __name__ == '__main__':
    main()
