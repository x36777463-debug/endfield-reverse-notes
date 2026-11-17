#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把「祀(chr_0036_jsspsi)」的全部语音条目整理成一张表：
  AudioDialog（167 条：路径 + 时长）
    ↕ 用 .wem 基名 == DialogTextTable.audioOverride 关联
  DialogTextTable（dialogText.id）
    ↕ 用 id 查
  I18nTextTable_CN（中文台词）

输出：F:\\ef_all\\_plans\\si_voice_lines.csv
"""
import json, os, csv
from collections import defaultdict

T = r'F:\ef_all\Dump\Table'
OUT = r'F:\ef_all\_plans\si_voice_lines.csv'
CODE = 'chr_0036_jsspsi'


def load(n):
    p = os.path.join(T, n)
    return json.load(open(p, encoding='utf-8')) if os.path.exists(p) else {}


def main():
    audio = load('AudioDialog.json')
    dtext = load('DialogTextTable.json')
    cn = load('I18nTextTable_CN.json')

    def cntext(v):
        if isinstance(v, dict):
            if v.get('text'):
                return v['text']
            return cn.get(str(v.get('id')), '')
        if isinstance(v, str):
            return cn.get(v, v)
        return ''

    # audioOverride -> 台词
    by_override = defaultdict(list)
    for k, v in dtext.items():
        if not isinstance(v, dict):
            continue
        ov = (v.get('audioOverride') or '').strip()
        if ov:
            by_override[ov].append(v)

    rows = []
    for k, v in audio.items():
        if not isinstance(v, dict):
            continue
        blob = json.dumps(v, ensure_ascii=False)
        if CODE not in blob:
            continue
        path = (v.get('path') or '').strip()
        base = os.path.basename(path).replace('.wem', '')
        text = ''
        scene = ''
        for cand in by_override.get(base, []):
            t = cntext(cand.get('dialogText'))
            if t:
                text = t
                scene = cand.get('dialogGroupId') or cand.get('chapterId') or ''
                break
        rows.append([
            k,                                   # dialogId
            v.get('voType'),                     # 语音类型
            '文件' if path.endswith('.wem') else '事件',
            path or base,
            round(v.get('wavDuration', 0), 2),   # 中文时长
            round(v.get('wavDurationJP', 0), 2),  # 日文时长
            text,
            scene,
        ])

    rows.sort(key=lambda r: (r[2], r[3]))
    with open(OUT, 'w', newline='', encoding='utf-8-sig') as f:
        w = csv.writer(f)
        w.writerow(['dialogId', 'voType', '形态', 'wem路径/事件名', '时长CN(s)', '时长JP(s)', '中文台词', '场景'])
        w.writerows(rows)

    n_text = sum(1 for r in rows if r[6])
    print('总条目 %d：文件型 %d / 事件型 %d；匹配到台词 %d 条；总时长 %.0f 秒'
          % (len(rows), sum(1 for r in rows if r[2] == '文件'), sum(1 for r in rows if r[2] == '事件'),
             n_text, sum(r[4] for r in rows)))
    print('写出', OUT)
    for r in rows[:10]:
        print('  %-60s %5.2fs  %s' % (os.path.basename(r[3])[:60], r[4], r[6][:40]))


if __name__ == '__main__':
    main()
