#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
enc=1 原样留存：把 VFS 索引里 enc=1 的文件按原始字节切出来（不解密，保真留档）。
输出：G:\\ef_all\\enc1_raw\\<原始路径>
依据：F:\\ek_dump\\vfs_index\\vfs_index.tsv（group/blc/name/chunk/off/len/enc/bt）
注意：.chk 是已解 VFS 层的容器；enc=1 是文件级加密层，所以切出来的是密文，正是要留的东西。
"""
import os, csv, shutil

TSV = r'F:\ek_dump\vfs_index\vfs_index.tsv'
VFS = r'E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS'
OUT = r'G:\ef_all\enc1_raw'


def chunk_map():
    m = {}
    for root, _, files in os.walk(VFS):
        for f in files:
            if f.lower().endswith('.chk'):
                m[f.rsplit('.', 1)[0].upper()] = os.path.join(root, f)
    return m


def main():
    os.makedirs(OUT, exist_ok=True)
    cm = chunk_map()
    print('chunks:', len(cm))
    ok = fail = skipped = 0
    total = 0
    with open(TSV, encoding='utf-8', errors='replace') as f:
        for row in csv.DictReader(f, delimiter='\t'):
            if row.get('enc') != '1':
                continue
            name = row['name']
            dst = os.path.join(OUT, name.replace('/', '\\'))
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            chunk = cm.get(row['chunk'].upper())
            if not chunk:
                fail += 1
                continue
            off, ln = int(row['off']), int(row['len'])
            with open(chunk, 'rb') as src:
                src.seek(off)
                data = src.read(ln)
            with open(dst, 'wb') as g:
                g.write(data)
            ok += 1
            total += ln
            if ok % 2000 == 0:
                print('  %d ... %.1f MB' % (ok, total / 1048576), flush=True)
    print('enc=1 留存: ok=%d fail=%d 共 %.1f MB' % (ok, fail, total / 1048576))


if __name__ == '__main__':
    main()
