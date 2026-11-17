#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""离线复现 Unity 侧的类型树走位逻辑，定位 Mesh 解码为何越界。"""
import json, struct, sys, os

ALIGN = 0x4000


class R:
    def __init__(self, data, nodes):
        self.d = data
        self.n = nodes
        self.p = 0
        self.log = []

    def need(self, k):
        if self.p + k > len(self.d):
            raise EOFError('越界: pos=%d need=%d len=%d' % (self.p, k, len(self.d)))

    def i32(self):
        self.need(4); v = struct.unpack_from('<i', self.d, self.p)[0]; self.p += 4; return v

    def u32(self):
        self.need(4); v = struct.unpack_from('<I', self.d, self.p)[0]; self.p += 4; return v

    def f32(self):
        self.need(4); v = struct.unpack_from('<f', self.d, self.p)[0]; self.p += 4; return v

    def b1(self):
        self.need(1); v = self.d[self.p]; self.p += 1; return v

    def align4(self):
        self.p = (self.p + 3) & ~3

    def string(self):
        n = self.i32()
        if n < 0 or self.p + n > len(self.d):
            raise EOFError('字符串长度非法 n=%d pos=%d' % (n, self.p))
        s = self.d[self.p:self.p + n].decode('utf-8', 'replace')
        self.p += n
        self.align4()
        return s


def child_start(nodes, idx):
    lvl = nodes[idx]['m_Level']
    want = lvl + 1
    for i in range(idx + 1, len(nodes)):
        if nodes[i]['m_Level'] <= lvl:
            return -1
        if nodes[i]['m_Level'] == want:
            return i
    return -1


def next_sibling(nodes, idx):
    lvl = nodes[idx]['m_Level']
    for k in range(idx + 1, len(nodes)):
        if nodes[k]['m_Level'] < lvl:
            return -1
        if nodes[k]['m_Level'] == lvl:
            return k
    return -1


def find_size_data(r, node_i):
    """在 node_i 的子树里找 size / data 节点（深度最多 +2）"""
    nodes = r.n
    base = nodes[node_i]['m_Level']
    size_i = data_i = -1
    k = node_i + 1
    while k < len(nodes) and nodes[k]['m_Level'] > base:
        if nodes[k]['m_Level'] <= base + 2:
            if nodes[k]['m_Name'] == 'size' and size_i < 0:
                size_i = k
            elif nodes[k]['m_Name'] == 'data' and data_i < 0:
                data_i = k
        k += 1
    return size_i, data_i


def skip_value(r, i):
    nodes = r.n
    n = nodes[i]
    t = n['m_Type'] or ''
    if t == 'string':
        s = r.string()
        r.log.append(('string', n['m_Name'], s[:24]))
        return
    if t in ('vector', 'Array', 'TypelessData'):
        size_i, data_i = find_size_data(r, i)
        if size_i < 0:
            c = child_start(nodes, i)
            if c >= 0:
                skip_value(r, c)
            return
        cnt = r.i32()
        r.log.append(('array', n['m_Name'], cnt, r.p))
        if cnt <= 0:
            return
        if data_i >= 0:
            dn = nodes[data_i]
            fixed = dn['m_ByteSize'] > 0 and child_start(nodes, data_i) < 0
            if fixed:
                r.need(dn['m_ByteSize'] * cnt)
                r.p += dn['m_ByteSize'] * cnt
                if (dn['m_MetaFlag'] & ALIGN) or dn['m_ByteSize'] % 4:
                    r.align4()
            else:
                for _ in range(cnt):
                    skip_value(r, data_i)
        return
    if n['m_ByteSize'] > 0:
        r.need(n['m_ByteSize'])
        r.p += n['m_ByteSize']
        if n['m_MetaFlag'] & ALIGN:
            r.align4()
        return
    c = child_start(nodes, i)
    if c >= 0:
        k = c
        while k >= 0:
            skip_value(r, k)
            k = next_sibling(nodes, k)


def skip_array(r, node_i, first_child):
    nodes = r.n
    # first_child 是 Array 节点；size/data 是它的子节点（再下一层）
    lvl = nodes[first_child]['m_Level'] + 1
    size_i = data_i = -1
    k = first_child + 1
    while k < len(nodes) and nodes[k]['m_Level'] >= lvl:
        if nodes[k]['m_Level'] == lvl:
            if nodes[k]['m_Name'] == 'size':
                size_i = k
            elif nodes[k]['m_Name'] == 'data':
                data_i = k
        k += 1
    if size_i < 0:
        return
    cnt = r.i32()
    r.log.append(('array', nodes[node_i]['m_Name'], cnt, r.p))
    if cnt <= 0:
        return
    if data_i >= 0:
        dn = nodes[data_i]
        fixed = dn['m_ByteSize'] > 0 and child_start(nodes, data_i) < 0
        if fixed:
            r.need(dn['m_ByteSize'] * cnt)
            r.p += dn['m_ByteSize'] * cnt
            if (dn['m_MetaFlag'] & ALIGN) or dn['m_ByteSize'] % 4:
                r.align4()
        else:
            for _ in range(cnt):
                skip_value(r, data_i)


def main():
    raw = sys.argv[1]
    mj = raw.replace('.raw', '.metadata.json')
    data = open(raw, 'rb').read()
    meta = json.load(open(mj, encoding='utf-8'))
    nodes = meta['serialized_type']['m_Type']['m_Nodes']
    r = R(data, nodes)
    print('raw %d bytes, nodes %d' % (len(data), len(nodes)))
    try:
        for i in range(1, len(nodes)):
            if nodes[i]['m_Level'] != 1:
                continue
            start = r.p
            name = nodes[i]['m_Name']
            print('  字段 %-24s 起始 %6d 类型 %-22s size=%s' % (name, start, nodes[i]['m_Type'], nodes[i]['m_ByteSize']))
            skip_value(r, i)
            print('      跳过到 %6d' % r.p)
            if r.p > len(data):
                print('      !! 越界')
                break
    except Exception as e:
        print('异常:', e)
        print('最后日志:', r.log[-6:])


if __name__ == '__main__':
    main()
