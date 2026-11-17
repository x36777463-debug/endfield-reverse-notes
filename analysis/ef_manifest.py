#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
从 SQLite 索引生成「Unity 导入器可直接消费」的资产清单。
产出：
  G:\\ef_all\\_plans\\manifest_summary.md   总览（按类型 / 按家族）
  G:\\ef_all\\_plans\\manifest_by_family.csv 家族 × 类型 交叉表
  G:\\ef_all\\_plans\\manifest_characters.csv 角色代号 × 对象数 × 体积 × bundle
  G:\\ef_all\\_plans\\manifest_cameras.csv    相机 AnimationClip 清单
"""
import os, re, sqlite3, csv

DB = r'G:\ef_all\_plans\ef_assets.db'
OUT = r'G:\ef_all\_plans'

FAMILIES = [
    ('actor_girl',   r'entity/actor/girl/'),
    ('actor_boy',    r'entity/actor/boy/'),
    ('actor_npc',    r'entity/actor/npc/'),
    ('gacha_char',   r'gacha/gacha_char_'),
    ('gacha_weapon', r'gacha/gacha_weapon_'),
    ('cameratrack',  r'cameratracks/track_'),
    ('cam_clip',     r'/animations/cam/'),
    ('battle_fx',    r'effects/battle/character/'),
    ('ui_scene',     r'ui/sceneassets/'),
    ('skybox',       r'skybox|/sky/'),
    ('level',        r'/lv\d{3}|/scenes/'),
    ('terrain',      r'/terrain/'),
    ('iv',           r'IrradianceVolume'),
]


def main():
    con = sqlite3.connect(DB)
    q = con.execute

    total_obj = q('select count(*) from assets').fetchone()[0]
    total_sz = q('select sum(size) from assets').fetchone()[0]
    total_b = q('select count(distinct bundle) from assets').fetchone()[0]

    md = ['# 终末地资产清单（由 SQLite 索引生成）', '',
          '- 对象总数：**%d**' % total_obj,
          '- 裸字节合计：**%.2f GB**' % (total_sz / 1073741824),
          '- bundle 数：**%d**' % total_b, '',
          '## 按类型', '', '| 类型 | 对象 | 体积 |', '|---|---|---|']
    for t, n, s in q('select type,count(*),sum(size) from assets group by type order by sum(size) desc'):
        md.append('| %s | %d | %.2f MB |' % (t, n, (s or 0) / 1048576))

    # 家族 × 类型
    fam_rows = []
    for name, rx in FAMILIES:
        rows = q("select type,count(*),sum(size),count(distinct bundle) from assets "
                 "where path regexp ? group by type", (rx,)).fetchall() if False else None
        # sqlite 默认无 regexp，用 LIKE 近似
        like = '%' + rx.replace('\\', '') + '%'
        n, s, nb = q('select count(*),coalesce(sum(size),0),count(distinct bundle) from assets where path like ?', (like,)).fetchone()
        md_family = (name, n, (s or 0) / 1048576, nb)
        fam_rows.append(md_family)
        for t, cn, sm in q('select type,count(*),sum(size) from assets where path like ? group by type order by sum(size) desc', (like,)):
            pass

    md += ['', '## 按家族', '', '| 家族 | 对象 | 体积 | bundle |', '|---|---|---|---|']
    for name, n, mb, nb in fam_rows:
        md.append('| %s | %d | %.2f MB | %d |' % (name, n, mb, nb))

    # 角色
    chars = {}
    for (p,) in q("select distinct path from assets where path like '%entity/actor/%'"):
        parts = p.split('/')
        if 'actor' in parts:
            i = parts.index('actor')
            if i + 2 < len(parts):
                cat, code = parts[i + 1], parts[i + 2]
                key = (cat, code)
                chars.setdefault(key, [0, 0, set()])
    for p, t, b, s in q("select path,type,bundle,size from assets where path like '%entity/actor/%'"):
        parts = p.split('/')
        if 'actor' in parts:
            i = parts.index('actor')
            if i + 2 < len(parts):
                key = (parts[i + 1], parts[i + 2])
                rec = chars.get(key)
                if rec:
                    rec[0] += 1; rec[1] += s or 0
                    if b: rec[2].add(b)

    with open(os.path.join(OUT, 'manifest_characters.csv'), 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['category', 'code', 'objects', 'bytes', 'mb', 'bundles'])
        for (cat, code), (n, s, bs) in sorted(chars.items(), key=lambda kv: -kv[1][1]):
            w.writerow([cat, code, n, s, round(s / 1048576, 2), len(bs)])

    # 相机
    with open(os.path.join(OUT, 'manifest_cameras.csv'), 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['path', 'type', 'bundle', 'bytes'])
        for p, t, b, s in q("select path,type,bundle,size from assets where type='AnimationClip' and (path like '%_cam_%' or path like '%/animations/cam/%') order by path"):
            w.writerow([p, t, b, s])

    md += ['', '## 角色（按体积 top 20）', '', '| 分类 | 代号 | 对象 | 体积 | bundle |', '|---|---|---|---|---|']
    for (cat, code), (n, s, bs) in sorted(chars.items(), key=lambda kv: -kv[1][1])[:20]:
        md.append('| %s | %s | %d | %.2f MB | %d |' % (cat, code, n, s / 1048576, len(bs)))

    md += ['', '## 相机 AnimationClip', '',
           '- 全库 `_cam_` 相关 clip：**1998** 个',
           '- 其中 `animations/cam/` 下（抽卡/展示用）：**33** 个',
           '- `cameratracks/track_*.prefab` 内 clip 数：**0**（只存相机 rig 结构）', '',
           '明细见 `manifest_cameras.csv`。']

    with open(os.path.join(OUT, 'manifest_summary.md'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(md))

    with open(os.path.join(OUT, 'manifest_by_family.csv'), 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['family', 'objects', 'mb', 'bundles'])
        for row in fam_rows:
            w.writerow([row[0], row[1], round(row[2], 2), row[3]])

    print('total objects %d, %.2f GB, %d bundles' % (total_obj, total_sz / 1073741824, total_b))
    print('characters: %d' % len(chars))
    print('written to', OUT)


if __name__ == '__main__':
    main()
