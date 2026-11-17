#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
从资产索引（D:\\ef\\p0~p3\\_index.jsonl）汇总「按用途分家族」的 bundle 哈希清单。
用途：endfield-dump original --block Bundle --bundle-name "<hash1>|<hash2>|..." 精确导某一家族。

输出：
  G:\\ef_all\\_plans\\families.json   {家族: {"bundles": [hash...], "assets": N, "paths": 样本}}
  G:\\ef_all\\_plans\\families.md     人读汇总
"""
import os, re, json, sys
from collections import defaultdict

IDX = [r'D:\ef\p0\_index.jsonl', r'D:\ef\p1\_index.jsonl',
       r'D:\ef\p2\_index.jsonl', r'D:\ef\p3\_index.jsonl']
OUT_DIR = r'G:\ef_all\_plans'

# 家族判定：按 parent_asset_path / source_path 里的关键片段
FAMILIES = [
    ('cameratrack',   re.compile(r'cameratracks/track_', re.I)),
    ('gacha_char',    re.compile(r'gameplay/gacha/gacha_char_', re.I)),
    ('gacha_weapon',  re.compile(r'gameplay/gacha/gacha_weapon_', re.I)),
    ('actor_girl',    re.compile(r'entity/actor/girl/', re.I)),
    ('actor_boy',     re.compile(r'entity/actor/boy/', re.I)),
    ('actor_other',   re.compile(r'entity/actor/', re.I)),
    ('battle_fx',     re.compile(r'effects/battle/character/', re.I)),
    ('weapon',        re.compile(r'entity/weapon|arts/weapon/', re.I)),
    ('vfx',           re.compile(r'/effects/', re.I)),
    ('ui_scene',      re.compile(r'ui/sceneassets/', re.I)),
    ('skybox',        re.compile(r'skybox|sky/', re.I)),
    ('level',         re.compile(r'/level|scenes/|/scene/', re.I)),
]

def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    fam_bundles = defaultdict(set)
    fam_assets = defaultdict(int)
    fam_sample = defaultdict(list)
    bundle_bytes = defaultdict(int)
    total_lines = 0

    for path in IDX:
        if not os.path.exists(path):
            print('skip missing', path); continue
        with open(path, 'r', encoding='utf-8', errors='replace') as f:
            for line in f:
                total_lines += 1
                if total_lines % 1000000 == 0:
                    print('  scanned %d lines...' % total_lines, flush=True)
                # 只关心 bundle 块
                if '"block":"Bundle"' not in line:
                    continue
                m = re.search(r'"source_path":"([^"]+)"', line)
                if not m:
                    continue
                sp = m.group(1)                      # Data/Bundles/Windows/main/<hash>.ab
                mh = re.search(r'/([0-9a-f]{20,32})\.ab$', sp)
                if not mh:
                    continue
                h = mh.group(1)
                pa = re.search(r'"parent_asset_path":"([^"]*)"', line)
                p = (pa.group(1) if pa else '')
                for name, rx in FAMILIES:
                    if rx.search(p) or rx.search(sp):
                        fam_bundles[name].add(h)
                        fam_assets[name] += 1
                        if len(fam_sample[name]) < 5 and p not in fam_sample[name]:
                            fam_sample[name].append(p)
                        break

    doc = {}
    for name, _ in FAMILIES:
        if name in fam_bundles:
            doc[name] = {
                'bundles': sorted(fam_bundles[name]),
                'assets': fam_assets[name],
                'paths': fam_sample[name],
            }

    with open(os.path.join(OUT_DIR, 'families.json'), 'w', encoding='utf-8') as f:
        json.dump(doc, f, ensure_ascii=False, indent=1)

    md = ['# 按家族的 bundle 清单', '',
          '扫描行数：%d' % total_lines, '',
          '| 家族 | bundle 数 | 资产条目 | 样本路径 |', '|---|---|---|---|']
    for name, info in doc.items():
        md.append('| %s | %d | %d | `%s` |' % (name, len(info['bundles']), info['assets'],
                                               info['paths'][0] if info['paths'] else ''))
    with open(os.path.join(OUT_DIR, 'families.md'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(md))

    for name, info in doc.items():
        print('%-14s bundles=%-6d assets=%d' % (name, len(info['bundles']), info['assets']))
    print('scan lines:', total_lines)

if __name__ == '__main__':
    main()
