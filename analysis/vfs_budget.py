#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按顶层/二级路径汇总 vfs_index.tsv 的体积与文件数，用来定"全部资源"的磁盘预算。"""
import sys, csv
from collections import defaultdict

t = sys.argv[1] if len(sys.argv) > 1 else r'F:\ek_dump\vfs_index\vfs_index.tsv'

top = defaultdict(lambda: [0, 0])      # 二级前缀 -> [bytes, count]
top1 = defaultdict(lambda: [0, 0])     # 一级前缀
ext = defaultdict(lambda: [0, 0])      # 扩展名
enc = defaultdict(lambda: [0, 0])      # enc
tot = [0, 0]

with open(t, 'r', encoding='utf-8', errors='replace') as f:
    r = csv.DictReader(f, delimiter='\t')
    for row in r:
        name = row.get('name') or ''
        try:
            n = int(row.get('len') or 0)
        except ValueError:
            n = 0
        tot[0] += n; tot[1] += 1
        parts = name.split('/')
        p1 = parts[0] if parts else ''
        p2 = '/'.join(parts[:2]) if len(parts) > 1 else p1
        top[p2][0] += n; top[p2][1] += 1
        top1[p1][0] += n; top1[p1][1] += 1
        base = parts[-1]
        e = ('.' + base.rsplit('.', 1)[1].lower()) if '.' in base else '(none)'
        ext[e][0] += n; ext[e][1] += 1
        k = row.get('enc') or '?'
        enc[k][0] += n; enc[k][1] += 1

def show(title, d, limit=30):
    print('\n== %s ==' % title)
    print('%-58s %10s %8s' % ('key', 'MB', 'files'))
    for k, v in sorted(d.items(), key=lambda kv: -kv[1][0])[:limit]:
        print('%-58s %10.1f %8d' % (k[:58], v[0] / 1048576, v[1]))

print('TOTAL: %.2f GB / %d files' % (tot[0] / 1073741824, tot[1]))
show('一级前缀', top1)
show('二级前缀 top30', top)
show('扩展名 top30', ext)
show('enc', enc)
