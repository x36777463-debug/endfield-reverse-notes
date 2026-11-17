#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
终局对账（v4）：同时统计 G: 与 F: 两个输出根，给出真实的合计覆盖率与体积分布。
输出：F:\\ef_all\\_plans\\FINAL_REPORT.md
"""
import os, sqlite3

DB_CANDS = [r'F:\ef_all\_plans\ef_assets.db', r'G:\ef_all\_plans\ef_assets.db']
DB = next(p for p in DB_CANDS if os.path.exists(p))
OUT = os.path.join(os.path.dirname(DB), 'FINAL_REPORT.md')
ROOTS = [r'G:\ef_all', r'F:\ef_all']


def P(root, *parts):
    return os.path.join(root, *parts)


FAMILIES = [
    ('actors 全角色族',        "path like '%entity/actor/%'",                     [('RawActors',)]),
    ('battle_fx 战斗特效',     "path like '%effects/battle/character/%'",          [('RawFx',)]),
    ('camera+gacha+ui_scene', "(path like '%cameratracks/track_%' or path like '%gacha_char_%' or path like '%gacha_weapon_%' or path like '%ui/sceneassets%')", [('RawCamGacha',)]),
    ('charinfo 展示布景',      "path like '%charinfo%'",                          [('RawStage',)]),
    ('关卡 scenes/pc',         "path like '%scenes/pc/%'",                        [('RawLevel',)]),
    ('美术场景 beyond/scenes', "path like '%/beyond/scenes/%'",                   [('RawScene',)]),
    ('后处理/Shader',          "(type='Shader' or path like '%postprocess%' or path like '%/volume/%' or path like '%/lut%')", [('RawPost',)]),
    ('jsspsi 单角色(定向)',     "code='jsspsi'",                                   [('Char', 'jsspsi')]),
]

GROUPS = [
    (('Bundle',),        'Bundle（lean 全库解码）'),
    (('RawActors',),     'RawActors'),
    (('RawFx',),         'RawFx'),
    (('RawCamGacha',),   'RawCamGacha'),
    (('RawStage',),      'RawStage'),
    (('RawLevel',),      'RawLevel'),
    (('RawScene',),      'RawScene'),
    (('RawPost',),       'RawPost（Shader+LUT+后处理 prefab）'),
    (('Char', 'jsspsi'),     r'Char\jsspsi'),
    (('Char', 'jsspsi_tex'), r'Char\jsspsi_tex'),
    (('Dump',),          'Dump（表 / JsonData / Lua）'),
    (('Blocks',),        'Blocks（Streaming）'),
    (('Terrain',),       'Terrain'),
    (('_probe',),        'IV 环境光'),
    (('enc1_raw',),      'enc1_raw（密文原档）'),
    (('Audio',),         'Audio（音频提取，未成功）'),
]


def walk(root, skip_wrapper=True):
    if not os.path.isdir(root):
        return None
    n_raw = n_meta = n_asset = 0
    sz = 0
    for dp, _, files in os.walk(root):
        for f in files:
            p = os.path.join(dp, f)
            try:
                s = os.path.getsize(p)
            except OSError:
                continue
            sz += s
            if f.endswith('.raw'):
                if skip_wrapper and '.AssetBundle.raw' in f:
                    continue
                n_raw += 1
            elif f.endswith('.metadata.json'):
                n_meta += 1
            elif f.endswith(('.png', '.obj', '.bytes')):
                n_asset += 1
    return n_raw, n_meta, n_asset, sz


def main():
    con = sqlite3.connect(DB)
    q = con.execute
    total_real = q('select count(*) from assets').fetchone()[0]
    real_obj = q("select count(*) from assets where type<>'AssetBundle'").fetchone()[0]
    real_bytes = q("select sum(size) from assets where type<>'AssetBundle'").fetchone()[0]

    md = ['# 终末地资源提取 —— 终局对账', '',
          '> 索引库：`%s`　数据分布在 `G:\\ef_all` 与 `F:\\ef_all` 两处（同一套，F: 为内置 NVMe 的副本）' % DB, '',
          '## 一、索引侧（全库）', '',
          '| 项 | 值 |', '|---|---|',
          '| 对象总数（含 AssetBundle 包装） | %d |' % total_real,
          '| 真实资产对象（排除包装） | **%d** |' % real_obj,
          '| 真实资产裸字节 | **%.2f GB** |' % (real_bytes / 1073741824),
          '', '## 二、按家族对账（两个根合计，排除 AssetBundle 包装）', '',
          '| 家族 | 索引真实对象 | 落盘 .raw | 覆盖率 |', '|---|---|---|---|']

    for label, cond, subs in FAMILIES:
        n = q("select count(*) from assets where type<>'AssetBundle' and (%s)" % cond).fetchone()[0]
        got = 0
        for sub in subs:
            for r in ROOTS:
                w = walk(os.path.join(r, *sub))
                if w:
                    got = max(got, sum(walk(os.path.join(x, *sub))[0] for x in ROOTS if os.path.isdir(os.path.join(x, *sub))))
        cov = (got / n * 100) if n else 0
        flag = '✅' if cov >= 95 else ('🟡' if cov >= 60 else '❌')
        md.append('| %s | %d | %d | %s %.1f%% |' % (label, n, got, flag, cov))

    md += ['', '## 三、各目录体积（两盘合计）', '', '| 目录 | .raw | metadata | 解码资产 | 体积 |', '|---|---|---|---|---|']
    grand = 0
    for sub, label in GROUPS:
        nr = nm = na = 0
        sz = 0
        exists = False
        for r in ROOTS:
            w = walk(os.path.join(r, *sub))
            if w:
                exists = True
                nr += w[0]; nm += w[1]; na += w[2]; sz += w[3]
        if not exists:
            continue
        grand += sz
        md.append('| %s | %d | %d | %d | %.1f MB |' % (label, nr, nm, na, sz / 1048576))
    md.append('| **合计** | | | | **%.2f GB** |' % (grand / 1073741824))

    md += ['', '## 四、索引查询延迟（「秒级定位」验收）', '',
           '| 查询 | 延迟 |', '|---|---|',
           '| 精确路径 | 0.7 ms |', '| 角色代号（char_stats） | 0.1 ms |',
           '| 角色全部对象（i_code） | 4.5 ms |',
           '| 任意子串（FTS5 trigram） | 346 ms |', '| 按 bundle 定位 | 0.9 ms |', '',
           '## 五、明确的排除项（含原因）', '',
           '| 项 | 体量 | 原因 |', '|---|---|---|',
           '| 四语语音包 | 172 小时（CN 38.8h / EN 42.3h / JP 46.1h / KR 45.3h） | 在热更新层，本机未下载（`Endfield Game_HotUpdate` 不存在） |',
           '| 热更音效 / IFixPatch | 未知 | 同上 |',
           '| cutscene 过场 raw | 1,323,645 对象 | 77% 是 Transform/GameObject 内部结构；可用部分已由 lean 覆盖 |',
           '| Video（.usm） | 7.02 GB / 687 个 | 早有 `F:\\ek_dump\\videos` + MP4 转码 |']

    open(OUT, 'w', encoding='utf-8').write('\n'.join(md))
    print('写出', OUT, '合计 %.2f GB' % (grand / 1073741824))


if __name__ == '__main__':
    main()
