#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
从 Dump/Table 里生成「角色代号 → 中文名」表。
依据：CharacterTable.json 的 name.id + I18nTextTable_CN.json 的 id→文本映射。
输出：G:\\ef_all\\_plans\\character_names_cn.csv（UTF-8 BOM，Excel 可直接开）
"""
import json, os, csv

T = r'G:\ef_all\Dump\Table'
OUT = r'G:\ef_all\_plans\character_names_cn.csv'

def load(name):
    p = os.path.join(T, name)
    if not os.path.exists(p):
        print('missing', p); return {}
    return json.load(open(p, encoding='utf-8'))

def main():
    chars = load('CharacterTable.json')
    cn = load('I18nTextTable_CN.json')
    print('角色条目 %d，中文表 %d' % (len(chars), len(cn)))

    def text_of(v):
        """name 字段可能是 {'id':..,'text':..} 或纯字符串"""
        if isinstance(v, dict):
            if v.get('text'):
                return v['text']
            i = v.get('id')
            if i is None:
                return ''
            return cn.get(str(i)) or cn.get(str(i).lstrip('-')) or ''
        if isinstance(v, str):
            return cn.get(v, v)
        return ''

    rows = []
    for cid, row in chars.items():
        if not isinstance(row, dict):
            continue
        rows.append([
            cid,
            row.get('engName', '') or '',
            text_of(row.get('name')),
            text_of(row.get('cvName')),
            row.get('charTypeId', ''),
            row.get('department', ''),
            row.get('profession', ''),
            row.get('rarity', ''),
        ])
    rows.sort(key=lambda r: r[0])

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['charId', 'engName', '中文名', 'CV', 'charTypeId', 'department', 'profession', 'rarity'])
        w.writerows(rows)
    print('写出', OUT, len(rows), '行')
    for r in rows[:8]:
        print('  ', r[0], '|', r[1], '|', r[2])

if __name__ == '__main__':
    main()
