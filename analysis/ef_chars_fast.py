#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
快速版：单遍扫描索引（不逐个角色做 LIKE 全表扫），
  1) 生成每个角色一份清单 G:\\ef_all\\_plans\\chars\\<code>.json
  2) 生成对账表 G:\\ef_all\\_plans\\reconcile.md
"""
import json, os, re, sqlite3
from collections import defaultdict

DB = r'G:\ef_all\_plans\ef_assets.db'
T = r'G:\ef_all\Dump\Table'
OUT = r'G:\ef_all\_plans'
CHARS_DIR = os.path.join(OUT, 'chars')
KEY_TYPES = ('Mesh', 'Avatar', 'AvatarMask', 'Material', 'Texture2D', 'SkinnedMeshRenderer', 'AnimatorController')

FAMILY_RULES = [
    ('actors',    re.compile(r'entity/actor/')),
    ('fx',        re.compile(r'effects/battle/character/')),
    ('cameratrack', re.compile(r'cameratracks/track_')),
    ('gacha',     re.compile(r'gameplay/gacha/')),
    ('ui_scene',  re.compile(r'ui/sceneassets/')),
    ('charinfo',  re.compile(r'charinfo')),
    ('cutscene',  re.compile(r'/cutscene/')),
    ('level',     re.compile(r'scenes/pc/')),
]


def load(name):
    p = os.path.join(T, name)
    return json.load(open(p, encoding='utf-8')) if os.path.exists(p) else {}


def main():
    con = sqlite3.connect(DB)
    con.execute('PRAGMA cache_size=-200000')
    q = con.execute

    chars = load('CharacterTable.json')
    codes = []
    for cid, row in chars.items():
        if isinstance(row, dict):
            codes.append((cid, cid.split('_')[-1]))
    code_rx = re.compile('/(' + '|'.join(sorted({c for _, c in codes}, key=len, reverse=True)) + r')/')

    # 单遍扫描
    per_code = defaultdict(lambda: {'n': 0, 'bytes': 0, 'bundles': set(), 'by_type': defaultdict(int),
                                    'paths': defaultdict(set), 'clips': []})
    fam = defaultdict(lambda: {'n': 0, 'bytes': 0, 'bundles': set()})

    total = 0
    for path, typ, size, bundle in q('select path,type,size,bundle from assets'):
        total += 1
        if total % 1000000 == 0:
            print('  scanned %d' % total, flush=True)
        for name, rx in FAMILY_RULES:
            if rx.search(path):
                f = fam[name]
                f['n'] += 1; f['bytes'] += size or 0
                if bundle: f['bundles'].add(bundle)
                break
        m = code_rx.search(path)
        if m:
            c = per_code[m.group(1)]
            c['n'] += 1; c['bytes'] += size or 0
            if bundle: c['bundles'].add(bundle)
            c['by_type'][typ] += 1
            if typ in KEY_TYPES and len(c['paths'][typ]) < 300:
                c['paths'][typ].add(path)
            if typ == 'AnimationClip' and len(c['clips']) < 300:
                c['clips'].append(path)

    # 落盘每角色
    os.makedirs(CHARS_DIR, exist_ok=True)
    gacha = load('GachaCharInfoTable.json')
    cn = load('I18nTextTable_CN.json')
    made = 0
    for cid, code in codes:
        row = chars.get(cid) or {}
        c = per_code.get(code)
        nm = row.get('name') or {}
        rec = {
            'charId': cid, 'code': code,
            'name_cn': cn.get(str(nm.get('id'))) or nm.get('text') or '',
            'engName': row.get('engName', ''), 'rarity': row.get('rarity'),
            'element': row.get('charTypeId'),
            'timelineAssetName': (gacha.get(cid) or {}).get('timelineAssetName', ''),
            'uiBgColor': (gacha.get(cid) or {}).get('uiBgColor', ''),
            'objects': (c or {}).get('n', 0),
            'bytes': (c or {}).get('bytes', 0),
            'bundles': len((c or {}).get('bundles', ())),
            'by_type': dict((c or {}).get('by_type', {})),
            'assets': {k: sorted(v) for k, v in ((c or {}).get('paths') or {}).items()},
            'animation_clips': (c or {}).get('clips', []),
            'source_dirs': {'raw': r'G:\ef_all\RawActors', 'lean': r'G:\ef_all\Bundle'},
        }
        json.dump(rec, open(os.path.join(CHARS_DIR, code + '.json'), 'w', encoding='utf-8'),
                  ensure_ascii=False, indent=1)
        made += 1
    print('per-character manifests:', made)

    # 对账表（落盘侧）
    def count_raw(root):
        nr = nj = 0; sz = 0
        if not os.path.isdir(root):
            return 0, 0, 0
        for dp, _, files in os.walk(root):
            for f in files:
                p = os.path.join(dp, f)
                try:
                    if f.endswith('.raw'):
                        nr += 1; sz += os.path.getsize(p)
                    elif f.endswith('.metadata.json'):
                        nj += 1
                except OSError:
                    pass
        return nr, nj, sz

    roots = {
        'actors': r'G:\ef_all\RawActors', 'fx': r'G:\ef_all\RawFx',
        'cameratrack+gacha+ui_scene': r'G:\ef_all\RawCamGacha',
        'charinfo': r'G:\ef_all\RawStage',
        'bundle_lean': r'G:\ef_all\Bundle',
    }
    md = ['# 对账：索引 ↔ 落盘', '',
          '| 家族 | 索引对象 | 索引裸字节 | 落盘 .raw | 落盘 metadata | 覆盖率 |', '|---|---|---|---|---|---|']
    for name, f in sorted(fam.items(), key=lambda kv: -kv[1]['bytes']):
        md.append('| %s | %d | %.2f MB | - | - | - |' % (name, f['n'], f['bytes'] / 1048576))
    md += ['', '## 落盘侧', '', '| 目录 | .raw | metadata | 体积 |', '|---|---|---|---|']
    for name, r in roots.items():
        nr, nj, sz = count_raw(r)
        md.append('| %s | %d | %d | %.1f MB |' % (name, nr, nj, sz / 1048576))
    open(os.path.join(OUT, 'reconcile.md'), 'w', encoding='utf-8').write('\n'.join(md))
    print('写出 reconcile.md, 扫描对象 %d' % total)


if __name__ == '__main__':
    main()
