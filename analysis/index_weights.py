#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
索引侧体积测算：不落盘，只算「如果导出会有多大」。
- source_size：每个对象的原始序列化字节数（--raw 的体积上限）
- 同时给出元数据侧车（.metadata.json）的估算：每对象约 4~12 KB（实测 gacha_cam 样本反推）
用法：python index_weights.py
"""
import os, re, json
from collections import defaultdict

IDX = [r'D:\ef\p0\_index.jsonl', r'D:\ef\p1\_index.jsonl',
       r'D:\ef\p2\_index.jsonl', r'D:\ef\p3\_index.jsonl']

FAMILIES = [
    ('cameratrack',   re.compile(r'cameratracks/track_', re.I)),
    ('gacha',         re.compile(r'gameplay/gacha/', re.I)),
    ('actor_girl',    re.compile(r'entity/actor/girl/', re.I)),
    ('actor_boy',     re.compile(r'entity/actor/boy/', re.I)),
    ('battle_fx',     re.compile(r'effects/battle/character/', re.I)),
    ('ui_scene',      re.compile(r'ui/sceneassets/', re.I)),
    ('skybox',        re.compile(r'skybox|sky/', re.I)),
]
TYPE_W = [('Texture2D', re.compile(r'^Texture2D$')), ('Mesh', re.compile(r'^Mesh$')),
          ('Material', re.compile(r'^Material$')), ('AnimationClip', re.compile(r'^AnimationClip$')),
          ('Shader', re.compile(r'^Shader$'))]

fam = defaultdict(lambda: [0, 0])     # [bytes, count]
typ = defaultdict(lambda: [0, 0])
tot = [0, 0]

for p in IDX:
    if not os.path.exists(p):
        continue
    with open(p, 'r', encoding='utf-8', errors='replace') as f:
        for line in f:
            m = re.search(r'"source_size":(\d+)', line)
            if not m:
                continue
            n = int(m.group(1))
            tot[0] += n; tot[1] += 1
            t = re.search(r'"type":"([^"]+)"', line)
            t = t.group(1) if t else '?'
            for name, rx in TYPE_W:
                if rx.match(t):
                    typ[name][0] += n; typ[name][1] += 1
                    break
            pa = re.search(r'"parent_asset_path":"([^"]*)"', line)
            pth = pa.group(1) if pa else ''
            for name, rx in FAMILIES:
                if rx.search(pth):
                    fam[name][0] += n; fam[name][1] += 1
                    break

def mb(x): return x / 1048576

print('全部对象原始字节合计: %.2f GB / %d 个对象' % (tot[0] / 1073741824, tot[1]))
print('  → 若全部 --raw，光裸数据就 %.1f GB；再加每个对象的 metadata json（按 6 KB/个估）约 %.1f GB'
      % (mb(tot[0]) / 1024, mb(tot[1] * 6 * 1024) / 1024))
print()
print('== 按家族（原始字节 / 对象数）==')
for k, v in sorted(fam.items(), key=lambda kv: -kv[1][0]):
    print('  %-14s %10.1f MB  %9d 个' % (k, mb(v[0]), v[1]))
print()
print('== 按类型 ==')
for k, v in sorted(typ.items(), key=lambda kv: -kv[1][0]):
    print('  %-14s %10.1f MB  %9d 个' % (k, mb(v[0]), v[1]))
