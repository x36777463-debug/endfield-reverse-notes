#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
1) 对账：索引里的对象数 ↔ 已落盘的 .raw 文件数（按家族）
2) 每个角色单独出一份清单：G:\\ef_all\\_plans\\chars\\<code>.json
输出：G:\\ef_all\\_plans\\reconcile.md
"""
import json, os, sqlite3
from collections import defaultdict

DB = r'G:\ef_all\_plans\ef_assets.db'
T = r'G:\ef_all\Dump\Table'
OUT = r'G:\ef_all\_plans'
CHARS_DIR = os.path.join(OUT, 'chars')

# (家族名, 输出目录, 路径 like)
TARGETS = [
    ('actors',    r'G:\ef_all\RawActors',   '%entity/actor/%'),
    ('fx',        r'G:\ef_all\RawFx',       '%effects/battle/character/%'),
    ('cam_gacha', r'G:\ef_all\RawCamGacha', None),   # 多前缀，单独处理
    ('jsspsi',    r'G:\ef_all\Char\jsspsi', '%jsspsi%'),
]

CAM_PATS = ['%cameratracks/track_%', '%gacha_char_%', '%gacha_weapon_%', '%ui/sceneassets%']


def count_raw(root):
    """统计 .raw / .metadata.json 数量（受长路径影响，改用 os.walk 逐层累加）"""
    n_raw = n_json = 0
    size = 0
    for dirpath, _, files in os.walk(root):
        for f in files:
            if f.endswith('.raw'):
                n_raw += 1
                try:
                    size += os.path.getsize(os.path.join(dirpath, f))
                except OSError:
                    pass
            elif f.endswith('.metadata.json'):
                n_json += 1
    return n_raw, n_json, size


def main():
    con = sqlite3.connect(DB)
    q = con.execute
    os.makedirs(CHARS_DIR, exist_ok=True)

    md = ['# 对账：索引对象 ↔ 落盘文件', '',
          '| 家族 | 索引对象 | 索引裸字节 | 落盘 .raw | 落盘 .metadata.json | 覆盖率 |',
          '|---|---|---|---|---|---|']

    for name, root, like in TARGETS:
        if like:
            n, s = q('select count(*), coalesce(sum(size),0) from assets where path like ?', (like,)).fetchone()
        else:
            cond = ' or '.join(['path like ?'] * len(CAM_PATS))
            n, s = q('select count(*), coalesce(sum(size),0) from assets where ' + cond, CAM_PATS).fetchone()
        if not os.path.isdir(root):
            md.append('| %s | %d | %.1f MB | - | - | 目录缺失 |' % (name, n, s / 1048576))
            continue
        nr, nj, sz = count_raw(root)
        md.append('| %s | %d | %.2f MB | %d | %d | %.1f%% |' %
                  (name, n, s / 1048576, nr, nj, (nr / n * 100) if n else 0))
        print(name, n, nr)

    # 每角色清单
    chars = json.load(open(os.path.join(T, 'CharacterTable.json'), encoding='utf-8'))
    gacha = json.load(open(os.path.join(T, 'GachaCharInfoTable.json'), encoding='utf-8'))
    cn = json.load(open(os.path.join(T, 'I18nTextTable_CN.json'), encoding='utf-8'))
    KEY = ('Mesh', 'Avatar', 'AvatarMask', 'Material', 'Texture2D', 'SkinnedMeshRenderer')
    made = 0
    for cid, row in chars.items():
        if not isinstance(row, dict):
            continue
        code = cid.split('_')[-1]
        like = '%/' + code + '/%/'
        like2 = '%/' + code + '/%'
        n, s, nb = q('select count(*),coalesce(sum(size),0),count(distinct bundle) from assets where path like ?', (like2,)).fetchone()
        by_type = dict(q('select type,count(*) from assets where path like ? group by type', (like2,)).fetchall())
        assets = {}
        for t in KEY:
            assets[t] = [p for (p,) in q('select distinct path from assets where path like ? and type=?', (like2, t))]
        clips = [p for (p,) in q("select path from assets where path like ? and type='AnimationClip'", (like2,))]
        nm = row.get('name') or {}
        rec = {
            'charId': cid, 'code': code,
            'name_cn': cn.get(str(nm.get('id'))) or nm.get('text') or '',
            'engName': row.get('engName', ''), 'rarity': row.get('rarity'),
            'element': row.get('charTypeId'),
            'timelineAssetName': (gacha.get(cid) or {}).get('timelineAssetName', ''),
            'uiBgColor': (gacha.get(cid) or {}).get('uiBgColor', ''),
            'objects': n, 'bytes': s or 0, 'bundles': nb, 'by_type': by_type,
            'assets': assets,
            'animation_clips': clips,
            'source_dirs': {
                'raw': r'G:\ef_all\RawActors',
                'lean': r'G:\ef_all\Bundle',
                'texture_decode': r'G:\ef_all\Char\jsspsi_tex' if code == 'jsspsi' else None,
            },
        }
        json.dump(rec, open(os.path.join(CHARS_DIR, code + '.json'), 'w', encoding='utf-8'),
                  ensure_ascii=False, indent=1)
        made += 1
    print('per-character manifests:', made)

    open(os.path.join(OUT, 'reconcile.md'), 'w', encoding='utf-8').write('\n'.join(md))
    print('写出 reconcile.md')


if __name__ == '__main__':
    main()
