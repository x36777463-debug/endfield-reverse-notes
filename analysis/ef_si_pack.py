#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
祀(chr_0036_jsspsi) 语音资料打包：
  1) 语音档案表（CharacterTable.profileVoice）→ 标题/描述中文
  2) 音频条目表（AudioDialog）→ 路径 + 时长 + 类型
  3) 角色档案表（CharacterTable.profileRecord）→ 档案标题/内容
输出到 F:\\ef_all\\_plans\\
"""
import json, os, csv

T = r'F:\ef_all\Dump\Table'
OUT = r'F:\ef_all\_plans'
CODE = 'chr_0036_jsspsi'


def load(n):
    p = os.path.join(T, n)
    return json.load(open(p, encoding='utf-8')) if os.path.exists(p) else {}


def main():
    ch = load('CharacterTable.json')
    cn = load('I18nTextTable_CN.json')
    au = load('AudioDialog.json')

    def txt(v):
        if isinstance(v, dict):
            if v.get('text'):
                return v['text']
            return cn.get(str(v.get('id')), '')
        if isinstance(v, str):
            return cn.get(v, v)
        return ''

    row = ch.get(CODE, {})

    # 1) 语音档案
    voices = row.get('profileVoice') or []
    p1 = os.path.join(OUT, 'si_voice_profile.csv')
    with open(p1, 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['序号', 'voId', '标题(中文)', '描述(中文)'])
        for i, v in enumerate(voices, 1):
            w.writerow([v.get('voiceIndex', i), v.get('voId', ''), txt(v.get('voiceTitle')), txt(v.get('voiceDesc'))])

    # 2) 音频条目
    entries = []
    for k, v in au.items():
        if isinstance(v, dict) and CODE in json.dumps(v, ensure_ascii=False):
            path = (v.get('path') or '').strip()
            entries.append([k, v.get('voType'), '文件' if path.endswith('.wem') else '事件',
                            path, round(v.get('wavDuration', 0), 2), round(v.get('wavDurationJP', 0), 2)])
    entries.sort(key=lambda r: r[3])
    p2 = os.path.join(OUT, 'si_audio_entries.csv')
    with open(p2, 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['dialogId', 'voType', '形态', 'wem路径/事件名', '时长CN(s)', '时长JP(s)'])
        w.writerows(entries)

    # 3) 档案
    recs = row.get('profileRecord') or []
    p3 = os.path.join(OUT, 'si_profile_records.csv')
    with open(p3, 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['序号', 'recordID', '标题(中文)', '内容(中文)'])
        for i, r in enumerate(recs, 1):
            w.writerow([r.get('recordIndex', i), r.get('recordID', ''), txt(r.get('recordTitle')), txt(r.get('recordDesc'))])

    print('语音档案 %d 条 → %s' % (len(voices), p1))
    print('音频条目 %d 条 → %s' % (len(entries), p2))
    print('角色档案 %d 条 → %s' % (len(recs), p3))
    print('\n语音档案前 8 条：')
    for v in voices[:8]:
        print('  %-40s %s' % (v.get('voId', '')[:40], (txt(v.get('voiceTitle')) or '')[:40]))


if __name__ == '__main__':
    main()
