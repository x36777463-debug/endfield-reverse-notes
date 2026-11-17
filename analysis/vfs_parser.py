"""
VFS .blc 完整解析器（自验证版）
记录布局：tag(8) + nameLen(u16) + name + hash(8) + chunkName(16) + dataMd5(16)
          + off(i64) + len(i64) + blockType(u8) + encrypt(u8) [+ ivSeed(i64) if encrypt]
"""
import os, struct, sys, json, zlib

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from blc_chacha import chacha20, KEY

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"


def decrypt_blc(path):
    d = open(path, 'rb').read()
    return d[:12] + chacha20(KEY, d[0:12], d[12:-4], 1) + d[-4:]


def parse_group(path, verbose=True):
    pt = decrypt_blc(path)
    # --- 头部 ---
    version   = struct.unpack_from('<I', pt, 0x00)[0]
    unk1      = struct.unpack_from('<I', pt, 0x04)[0]
    unk2      = struct.unpack_from('<I', pt, 0x08)[0]
    codeVer   = struct.unpack_from('<I', pt, 0x0C)[0]
    magic     = struct.unpack_from('<I', pt, 0x10)[0]
    strLen    = struct.unpack_from('<H', pt, 0x14)[0]
    groupStr  = pt[0x16:0x16+strLen].decode('utf-8', 'replace')
    p = 0x16 + strLen
    groupHash = struct.unpack_from('<Q', pt, p)[0]; p += 8
    fileNum   = struct.unpack_from('<I', pt, p)[0]; p += 4
    chunksLen = struct.unpack_from('<Q', pt, p)[0]; p += 8
    blockType = pt[p]; p += 1
    chunkCount= struct.unpack_from('<I', pt, p)[0]; p += 4

    # --- 找第一条记录（用第一个 "Data/" 反推）---
    firstPath = pt.find(b'Data/')
    if firstPath < 0:
        # 某些组可能是别的路径前缀
        m = None
        import re
        mm = re.search(rb'[A-Za-z][\x20-\x7e]{4,}?/', pt)
        firstPath = mm.start() if mm else -1
    if firstPath < 0:
        return None
    rec_start = firstPath - 2 - 8

    # --- 顺序解析 ---
    files = []
    q = rec_start
    bad = 0
    while q < len(pt) - 4 and len(files) < fileNum:
        try:
            q2 = q
            tag = pt[q2:q2+8]; q2 += 8
            nlen = struct.unpack_from('<H', pt, q2)[0]; q2 += 2
            if nlen == 0 or nlen > 512:
                bad += 1
                if bad > 3: break
                # 试着滑动寻找
                q += 1
                continue
            name = pt[q2:q2+nlen]
            # 允许 UTF-8（>=0x80），只排除控制字符
            if any(c < 0x20 for c in name):
                bad += 1
                if bad > 30: break
                q += 1
                continue
            q2 += nlen
            nhash = pt[q2:q2+8]; q2 += 8
            chunk = pt[q2:q2+16]; q2 += 16
            md5   = pt[q2:q2+16]; q2 += 16
            off   = struct.unpack_from('<q', pt, q2)[0]; q2 += 8
            ln    = struct.unpack_from('<q', pt, q2)[0]; q2 += 8
            bt    = pt[q2]; q2 += 1
            enc   = pt[q2]; q2 += 1
            iv = 0
            if enc == 1:
                iv = struct.unpack_from('<q', pt, q2)[0]; q2 += 8
            files.append(dict(name=name.decode('ascii','replace'), chunk=chunk.hex().upper(),
                              md5=md5.hex().upper(), nlen=nlen, off=off, len=ln, bt=bt, enc=enc, iv=iv))
            q = q2
        except Exception:
            break

    if verbose:
        print(f"\n=== {os.path.basename(path)} ===")
        print(f"  version={version} unk1=0x{unk1:X} unk2=0x{unk2:X} codeVer={codeVer} magic=0x{magic:08X}")
        print(f"  group='{groupStr}' hash=0x{groupHash:X} fileNum={fileNum} chunksLen={chunksLen:,} blockType={blockType} chunkCount={chunkCount}")
        print(f"  第一条记录 @0x{rec_start:X}   解析出 {len(files)} 条   {'✓ 数量一致' if len(files)==fileNum else '✗ 数量不符'}")
        tot = sum(f['len'] for f in files)
        print(f"  文件总大小 = {tot:,} bytes ({tot/1048576:.1f} MB)")
        for f in files[:3]:
            print(f"    {f['name']}")
            print(f"      off={f['off']:,} len={f['len']:,} enc={f['enc']} bt={f['bt']} chunk={f['chunk'][:8]}…")
        if files:
            print(f"  最后一条: {files[-1]['name']}")
    return dict(group=groupStr, fileNum=fileNum, chunkCount=chunkCount, files=files,
                chunksLen=chunksLen, path=path)


if __name__ == '__main__':
    cands = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'):
                cands.append(os.path.join(root, f))
    cands.sort(key=os.path.getsize)
    # 先试小的，再试中的
    order = [c for c in cands if os.path.getsize(c) < 200000] + \
            [c for c in cands if 200000 <= os.path.getsize(c) < 2000000]
    for p in order[:4]:
        r = parse_group(p)
