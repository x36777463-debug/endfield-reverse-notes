#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
生成 Unity 导入器可直接消费的清单：
  G:\\ef_all\\_plans\\ef_unity_manifest.json   机读总清单
  G:\\ef_all\\_plans\\UNITY_IMPORT_SPEC.md     人读规格（贴图规则/轴修正/材质布局）

数据来源：
  G:\\ef_all\\_plans\\ef_assets.db            （770 万对象索引）
  G:\\ef_all\\Dump\\Table\\*.json              （明文配置表）
"""
import json, os, sqlite3
from collections import defaultdict

DB = r'G:\ef_all\_plans\ef_assets.db'
T = r'G:\ef_all\Dump\Table'
OUT_DIR = r'G:\ef_all\_plans'

# 贴图后缀 → 导入规则（CharacterNPR 的槽）
TEXTURE_RULES = {
    '_d':  {'slot': '_BaseMap',        'sRGB': True,  'mip': True,  'type': 'Default'},
    '_n':  {'slot': '_BumpMap',        'sRGB': False, 'mip': True,  'type': 'NormalMap'},
    '_hn': {'slot': '_BumpMap',        'sRGB': False, 'mip': True,  'type': 'NormalMap'},
    '_p':  {'slot': '_MetallicGlossMap','sRGB': False,'mip': True,  'type': 'Default'},
    '_e':  {'slot': '_EmissionMap',    'sRGB': True,  'mip': True,  'type': 'Default'},
    '_st': {'slot': '_ShadowLutTex',   'sRGB': False, 'mip': False, 'type': 'Default'},
    '_rs': {'slot': '_SpecRampMap',    'sRGB': False, 'mip': False, 'type': 'Default'},
    '_m':  {'slot': '_MetallicGlossMap','sRGB': False,'mip': True,  'type': 'Default'},
}

AXIS_FIX = {
    'source': 'endfield-dump OBJ 头注释',
    'note': 'Unity X axis mirrored, triangle winding reversed; skeleton data in .Mesh.json sidecar',
    'obj_fix': {'scale_x': -1.0, 'reverse_winding': True},
    'skinning': '权重/骨骼/bindpose 在 <mesh>.Mesh.json 侧车，不在 OBJ 里',
}


def main():
    con = sqlite3.connect(DB)
    q = con.execute

    def load(name):
        p = os.path.join(T, name)
        return json.load(open(p, encoding='utf-8')) if os.path.exists(p) else {}

    chars = load('CharacterTable.json')
    gacha = load('GachaCharInfoTable.json')
    cn = load('I18nTextTable_CN.json')

    def cn_of(v):
        if isinstance(v, dict):
            if v.get('text'):
                return v['text']
            return cn.get(str(v.get('id')), '')
        return ''

    # 每个角色的对象统计 + 关键路径
    KEY_TYPES = ('Mesh', 'Avatar', 'AvatarMask', 'Material', 'Texture2D', 'Shader',
                 'AnimatorController', 'SkinnedMeshRenderer')
    characters = []
    for cid, row in sorted(chars.items()):
        if not isinstance(row, dict):
            continue
        code = cid.split('_')[-1]
        like = '%/' + code + '/%'
        n, s, nb = q('select count(*),coalesce(sum(size),0),count(distinct bundle) from assets where path like ?', (like,)).fetchone()
        types = dict(q('select type,count(*) from assets where path like ? group by type', (like,)).fetchall())
        key_paths = defaultdict(list)
        for t, p in q('select type,path from assets where path like ? and type in (%s) group by type,path'
                      % ','.join("'%s'" % t for t in KEY_TYPES), (like,)):
            key_paths[t].append(p)
        clips = [p for (p,) in q("select path from assets where path like ? and type='AnimationClip' limit 400", (like,))]
        g = gacha.get(cid, {})
        characters.append({
            'charId': cid,
            'code': code,
            'name_cn': cn_of(row.get('name')),
            'engName': row.get('engName', ''),
            'rarity': row.get('rarity'),
            'element': row.get('charTypeId'),
            'timelineAssetName': g.get('timelineAssetName', ''),
            'uiBgColor': g.get('uiBgColor', ''),
            'stats': {'objects': n, 'bytes': s or 0, 'bundles': nb, 'by_type': types},
            'assets': {k: v for k, v in key_paths.items()},
            'animation_clips_sample': clips,
        })

    doc = {
        'game': {'name': 'Arknights: Endfield', 'unity_version': '2021.3.34f5', 'platform': 'Windows'},
        'index': {
            'db': DB, 'objects': q('select count(*) from assets').fetchone()[0],
            'bundles': q('select count(distinct bundle) from assets').fetchone()[0],
            'bare_bytes': q('select sum(size) from assets').fetchone()[0],
        },
        'output_roots': {
            'bundle_lean': r'G:\ef_all\Bundle',
            'actor_raw': r'G:\ef_all\RawActors',
            'fx_raw': r'G:\ef_all\RawFx',
            'camera_gacha_raw': r'G:\ef_all\RawCamGacha',
            'stage_raw': r'G:\ef_all\RawStage',
            'level_raw': r'G:\ef_all\RawLevel',
            'art_scene_raw': r'F:\ef_all\RawScene',
            'post_and_shader_raw': r'F:\ef_all\RawPost',
            'audio_pck': r'F:\ef_all\Dump\Data\Audio\PCK\Windows',
            'audio_wem': r'G:\ef_all\Audio',
            'enc1_ciphertext': r'G:\ef_all\enc1_raw',
            'jsspsi_raw': r'G:\ef_all\Char\jsspsi',
            'jsspsi_tex': r'G:\ef_all\Char\jsspsi_tex',
            'tables': T,
            'blocks': r'G:\ef_all\Blocks',
            'terrain': r'G:\ef_all\Terrain',
            'iv': r'G:\ef_all\_probe',
        },
        'texture_rules': TEXTURE_RULES,
        'axis_fix': AXIS_FIX,
        'material_layout': {
            'cbuffer': 'UnityPerMaterial',
            'variants': {'s1_b0': 736, 's1_b1': 640, 's1_b2': 688, 's1_b3': 416},
            'offsets_cs': r'D:\ef\hrp_bridge\HGRPConstantBuffers.cs',
            'offsets_report': r'D:\ef\hrp_bridge\cbuffer_report.md',
            'shader': 'HGRP/CharacterNPR（7 Pass / 34 keyword）',
        },
        'lighting': {
            'weapon_rigs': ['claym', 'funnel', 'lance', 'pistol', 'sword'],
            'irradiance_volumes': 276,
            'iv_root': r'G:\ef_all\_probe',
        },
        'camera': {
            'cameratracks': 34,
            'camera_clips_total': q("select count(*) from assets where type='AnimationClip' and path like '%_cam_%'").fetchone()[0],
            'gacha_cam_clips': q("select count(*) from assets where type='AnimationClip' and path like '%/animations/cam/%'").fetchone()[0],
            'note': 'cameratracks/track_*.prefab 只存 rig，关键帧在 AnimationClip',
        },
        'characters': characters,
    }

    p = os.path.join(OUT_DIR, 'ef_unity_manifest.json')
    json.dump(doc, open(p, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print('写出', p, '%.1f KB' % (os.path.getsize(p) / 1024))
    print('角色条目', len(characters))

    # 人读规格
    md = ['# Unity 导入规格（自动生成）', '',
          '## 1. 资产根目录', '']
    for k, v in doc['output_roots'].items():
        md.append('- `%s` → `%s`' % (k, v))
    md += ['', '## 2. 贴图导入规则（写死，不许猜）', '',
           '| 后缀 | 绑定槽 | sRGB | mip | 类型 |', '|---|---|---|---|---|']
    for suf, r in TEXTURE_RULES.items():
        md.append('| `%s` | `%s` | %s | %s | %s |' % (suf, r['slot'], r['sRGB'], r['mip'], r['type']))
    md += ['', '## 3. 轴与蒙皮', '',
           '- OBJ 来自 endfield-dump：**X 轴镜像、三角形绕序反转**，导入时 `scale.x = -1` 且反转 winding',
           '- 权重 / 骨骼 / bindpose 在 `<mesh>.Mesh.json` 侧车里，不在 OBJ',
           '', '## 4. 材质', '',
           '- 目标 shader：`HGRP/CharacterNPR`（7 Pass，34 个 keyword）',
           '- 常量缓冲：`UnityPerMaterial`（b0~b3，416~736 字节）',
           '- 字段偏移：`D:\\ef\\hrp_bridge\\HGRPConstantBuffers.cs`',
           '', '## 5. 相机', '',
           '- `cameratracks/track_*.prefab`（34 个）= 机位 rig，内含 0 个 clip',
           '- 真镜头在 AnimationClip：全库 %d 个 `_cam_`，其中 `animations/cam/` 下 %d 个'
           % (doc['camera']['camera_clips_total'], doc['camera']['gacha_cam_clips']),
           '', '## 6. 角色表', '',
           '| charId | 中文名 | 星级 | 展示时间轴 | 对象 | 体积 |', '|---|---|---|---|---|---|']
    for c in sorted(characters, key=lambda x: -(x['stats']['bytes'] or 0)):
        md.append('| %s | %s | %s | %s | %d | %.1f MB |' % (
            c['charId'], c['name_cn'], c['rarity'], c['timelineAssetName'] or '-',
            c['stats']['objects'], (c['stats']['bytes'] or 0) / 1048576))
    pp = os.path.join(OUT_DIR, 'UNITY_IMPORT_SPEC.md')
    open(pp, 'w', encoding='utf-8').write('\n'.join(md))
    print('写出', pp)


if __name__ == '__main__':
    main()
