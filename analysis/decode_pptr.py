#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
用 metadata.json 里的 type tree 解一个 .raw 对象，找出它引用的 PPtr（m_FileID / m_PathID）。
用途：确认「相机关键帧到底存在哪个 AnimationClip 里」这类引用链问题。
用法：python decode_pptr.py <某个 .metadata.json> [字段名]
"""
import json, os, struct, sys, glob

def walk(nodes):
    """按 Unity type tree 的顺序累加偏移，返回 [(name, type, offset, size)]"""
    out, off = [], 0
    for n in nodes:
        lvl, name, typ, size = n['m_Level'], n['m_Name'], n['m_Type'], n['m_ByteSize']
        out.append((lvl, name, typ, off, size))
        if size is None or size < 0:
            # 变长类型（string / vector）：交给调用方处理，偏移先记下
            pass
        else:
            off += size
    return out

def main():
    mj = sys.argv[1]
    want = sys.argv[2] if len(sys.argv) > 2 else None
    j = json.load(open(mj, 'r', encoding='utf-8'))
    nodes = j['serialized_type']['m_Type']['m_Nodes']
    raw_path = mj.replace('.metadata.json', '').replace('.json', '') + ''
    cand = glob.glob(os.path.dirname(mj) + '/' + os.path.basename(mj).replace('.metadata.json', '.raw'))
    if not cand:
        print('找不到 raw:', mj); return
    data = open(cand[0], 'rb').read()
    print('class=%s  script=%s  raw=%d bytes' % (j.get('type'), j['serialized_type'].get('m_ScriptID'), len(data)))

    # 逐层累加：Unity 的 type tree 偏移是"同层顺序累加、子节点已含在父的 size 里"
    offsets = {}
    stack = []          # [(level, cumulative_offset)]
    for n in nodes:
        lvl, name, typ, size = n['m_Level'], n['m_Name'], n['m_Type'], n['m_ByteSize']
        while stack and stack[-1][0] >= lvl:
            stack.pop()
        base = stack[-1][1] if stack else 0
        offsets.setdefault(name + '@' + str(lvl), (typ, base, size))
        if size and size > 0:
            stack.append((lvl, base + size))
        else:
            stack.append((lvl, base))   # 变长，偏移不可靠

    for n in nodes:
        if n['m_Level'] > 3:
            continue
        key = n['m_Name']
        if want and want not in key:
            continue
        if 'PPtr' in (n['m_Type'] or '') or key in ('m_Animation', 'm_Clip'):
            typ, off, size = offsets.get(key + '@' + str(n['m_Level']), (None, None, None))
            if off is None or off + 12 > len(data):
                continue
            fid, pid = struct.unpack_from('<iq', data, off)
            print('  字段 %-18s 类型 %-28s offset=%-4d  m_FileID=%-3d  m_PathID=%d' % (key, n['m_Type'], off, fid, pid))
            print('      → 找文件：unnamed_%d.*' % pid)

if __name__ == '__main__':
    main()
