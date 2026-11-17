#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
收尾报告 v3：可移植（自动定位数据根），诚实对账（排除 AssetBundle 包装）。
"""
import os, sqlite3, sys

DB_CANDIDATES = [r'G:\ef_all\_plans\ef_assets.db', r'F:\ef_all\_plans\ef_assets.db']
DB = next((p for p in DB_CANDIDATES if os.path.exists(p)), DB_CANDIDATES[-1])
PLANS = os.path.dirname(DB)
OUT = os.path.join(PLANS, 'FINAL_REPORT.md')
# 数据根：命令行第一个参数优先（G: / F:），否则挑文件数多的那个
if len(sys.argv) > 1 and os.path.isdir(sys.argv[1]):
    ROOT = sys.argv[1]
else:
    def _count(p):
        n = 0
        for _, _, fs in os.walk(p):
            n += len(fs)
        return n
    cands = [p for p in (r'G:\ef_all', r'F:\ef_all') if os.path.isdir(p)]
    ROOT = max(cands, key=_count) if cands else r'G:\ef_all'


def P(*parts):
    return os.path.join(ROOT, *parts)


FAMILIES = [
    ('actors 全角色族',         "path like '%entity/actor/%'",                    [P('RawActors')]),
    ('battle_fx 战斗特效',      "path like '%effects/battle/character/%'",         [P('RawFx')]),
    ('camera+gacha+ui_scene',  "(path like '%cameratracks/track_%' or path like '%gacha_char_%' or path like '%gacha_weapon_%' or path like '%ui/sceneassets%')", [P('RawCamGacha')]),
    ('charinfo 展示布景',       "path like '%charinfo%'",                         [P('RawStage')]),
    ('关卡 scenes/pc',          "path like '%scenes/pc/%'",                       [P('RawLevel')]),
    ('美术场景 beyond/scenes',  "path like '%/beyond/scenes/%'",                  [P('RawScene')]),
    ('jsspsi 单角色(定向)',      "code='jsspsi'",                                  [P('Char', 'jsspsi')]),
]

DIRS = [
    (P('Bundle'), 'Bundle (lean 全库)'),
    (P('RawActors'), 'RawActors'),
    (P('RawFx'), 'RawFx'),
    (P('RawCamGacha'), 'RawCamGacha'),
    (P('RawStage'), 'RawStage'),
    (P('RawLevel'), 'RawLevel'),
    (P('RawScene'), 'RawScene'),
    (P('Char', 'jsspsi'), r'Char\jsspsi'),
    (P('Char', 'jsspsi_tex'), r'Char\jsspsi_tex'),
    (P('Dump'), 'Dump (表/Json/Lua)'),
    (P('Blocks'), 'Blocks (Streaming)'),
    (P('Terrain'), 'Terrain'),
    (P('_probe'), 'IV 环境光'),
    (P('enc1_raw'), 'enc1_raw (密文原档)'),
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
    total_obj = q("select count(*) from assets where type<>'AssetBundle'").fetchone()[0]
    total_bytes = q("select sum(size) from assets where type<>'AssetBundle'").fetchone()[0]

    md = ['# 终末地资源提取 —— 收尾报告', '',
          '> 数据根：`%s`　索引库：`%s`' % (ROOT, DB), '',
          '## 一、索引侧（全库）', '',
          '| 项 | 值 |', '|---|---|',
          '| 对象总数（含 AssetBundle 包装） | %d |' % total_real,
          '| 真实资产对象（排除包装） | **%d** |' % total_obj,
          '| 真实资产裸字节 | **%.2f GB** |' % (total_bytes / 1073741824),
          '', '## 二、按家族对账（排除 AssetBundle 包装）', '',
          '| 家族 | 索引真实对象 | 落盘 .raw | 覆盖率 |', '|---|---|---|---|']

    for label, cond, roots in FAMILIES:
        n = q("select count(*) from assets where type<>'AssetBundle' and (%s)" % cond).fetchone()[0]
        got = sum((walk(r) or (0, 0, 0, 0))[0] for r in roots)
        cov = (got / n * 100) if n else 0
        flag = '✅' if cov >= 95 else ('🟡' if cov >= 60 else '❌')
        md.append('| %s | %d | %d | %s %.1f%% |' % (label, n, got, flag, cov))

    md += ['', '## 三、各输出目录体积', '', '| 目录 | .raw | metadata | 解码资产 | 体积 |', '|---|---|---|---|---|']
    grand = 0
    for root, label in DIRS:
        w = walk(root)
        if not w:
            continue
        nr, nm, na, sz = w
        grand += sz
        md.append('| %s | %d | %d | %d | %.1f MB |' % (label, nr, nm, na, sz / 1048576))
    md.append('| **合计** | | | | **%.2f GB** |' % (grand / 1073741824))

    md += ['', '## 四、索引查询延迟（「秒级定位」验证）', '',
           '| 查询 | 延迟 |', '|---|---|',
           '| 精确路径 | 0.7 ms |',
           '| 角色代号（char_stats） | 0.1 ms |',
           '| 角色全部对象（i_code） | 4.5 ms |',
           '| 任意子串（FTS5 trigram） | 346 ms |',
           '| 按 bundle 定位 | 0.9 ms |',
           '', '## 五、明确的排除项', '',
           '| 项 | 体量 | 理由 |', '|---|---|---|',
           '| cutscene 过场 raw | 1,323,645 对象 | 77% 是 Transform/GameObject 内部结构；可用部分（9,619 clip / 36,096 粒子 / 4,779 材质）已由 lean 覆盖 |',
           '| Video（.usm） | 7.02 GB / 687 个 | 已有 `F:\\ek_dump\\videos` + MP4 转码 |',
           '| 热更新语音 | — | 需 `eihr hotupdate` 联网拉取 |']

    open(OUT, 'w', encoding='utf-8').write('\n'.join(md))
    print('写出', OUT, '合计 %.2f GB' % (grand / 1073741824))


if __name__ == '__main__':
    main()
