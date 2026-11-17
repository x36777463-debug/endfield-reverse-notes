#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
HGRP cbuffer 布局还原器
=======================
输入：反编译出来的 shader 变体 hlsl（.shader 里 #include 的那些 Sub*_*.hlsl）
输出：
  1) cbuffer 定义表（名字 / 寄存器 / 空间 / 字节大小 / 字段名 -> 字节偏移）
  2) 可直接粘进 Unity 工程的 C# 常量类（字段偏移 + buffer 大小）
     —— 有了它就能从 C# 侧把 ShaderVariablesGlobal / LightDataBuffer 等
        按寄存器精确填满，这是"在别的管线里复现 HGRP 效果"的接口层。

用法：
  python hrp_cbuffer.py --src "D:\\ef\\endfield_shaders\\extract\\Assets\\packages\\com.hg.render-pipelines\\runtime\\shaders\\materials" --out "D:\\ef\\hrp_bridge"
"""
import argparse
import os
import re
import json
from collections import OrderedDict

CBUF_RE = re.compile(r'^cbuffer\s+(\w+)\s*:\s*register\(\s*b(\d+)\s*,\s*space(\d+)\s*\)')
FIELD_RE = re.compile(
    r'^\s*(?:column_major\s+|row_major\s+)?([A-Za-z_]\w*)\s+(\w+)\s*(?:\[(\d+)\])?\s*:\s*packoffset\(\s*c(\d+)(?:\.([xyzw]))?\s*\)')
STRIPPED_RE = re.compile(r'_Stripped_(\d+)$')
COMP = {'x': 0, 'y': 1, 'z': 2, 'w': 3}


def type_size(t, arr):
    n = int(arr) if arr else 1
    tl = t.lower()
    if 'x' in tl and tl.startswith(('float', 'uint', 'int')):  # float4x4 / float3x3 ...
        dims = tl.lstrip('floatuint').split('x') if not tl.startswith('float') else tl[5:].split('x')
        try:
            r, c = int(dims[0]), int(dims[1])
            return r * c * 4 * n
        except Exception:
            return 16 * n
    if tl.startswith(('float4', 'uint4', 'int4')):
        return 16 * n
    if tl.startswith(('float3', 'uint3', 'int3')):
        return 12 * n
    if tl.startswith(('float2', 'uint2', 'int2')):
        return 8 * n
    return 4 * n  # float / uint / int / bool / dword


def parse_file(path, store):
    with open(path, 'r', encoding='utf-8', errors='replace') as f:
        lines = f.readlines()
    cur = None
    depth = 0
    for ln in lines:
        if cur is None:
            m = CBUF_RE.match(ln)
            if m:
                name, reg, space = m.group(1), int(m.group(2)), int(m.group(3))
                cur = {'name': name, 'register': reg, 'space': space, 'fields': OrderedDict()}
                depth = 0
                if ln.count('{') > 0:
                    depth = ln.count('{') - ln.count('}')
                continue
        else:
            depth += ln.count('{') - ln.count('}')
            fm = FIELD_RE.match(ln)
            if fm:
                ftype, fname, arrsz, base, comp = fm.group(1), fm.group(2), fm.group(3), int(fm.group(4)), fm.group(5)
                off = base * 16 + (COMP.get(comp, 0) if comp else 0) * 4
                size = type_size(ftype, arrsz)
                sm = STRIPPED_RE.search(fname)
                if sm:  # 反编译器把"无名成员"写成 _<Cbuffer>_Stripped_<byteOffset>，名字里就带真实字节偏移
                    off = int(sm.group(1))
                f = cur['fields'].get(fname)
                if f is None or off < f['offset']:
                    cur['fields'][fname] = {
                        'type': ftype,
                        'array': int(arrsz) if arrsz else 1,
                        'offset': off,
                        'size': size,
                        'comp': comp or '',
                        'packoffset': 'c%d%s' % (base, ('.' + comp) if comp else ''),
                        'stripped': bool(sm),
                    }
            if depth <= 0 and '}' in ln:
                key = (cur['space'], cur['register'], cur['name'])
                prev = store.get(key)
                if prev is None or len(cur['fields']) > len(prev['fields']):
                    store[key] = cur
                cur = None
    return store


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--src', required=True)
    ap.add_argument('--out', required=True)
    a = ap.parse_args()

    store = {}
    n_files = 0
    for root, _, files in os.walk(a.src):
        for fn in files:
            if fn.lower().endswith('.hlsl'):
                n_files += 1
                try:
                    parse_file(os.path.join(root, fn), store)
                except Exception:
                    pass

    os.makedirs(a.out, exist_ok=True)
    bufs = sorted(store.values(), key=lambda b: (b['space'], b['register']))

    # 计算大小（按 16 字节对齐）
    for b in bufs:
        hi = 0
        for f in b['fields'].values():
            hi = max(hi, f['offset'] + f['size'])
        b['size'] = (hi + 15) // 16 * 16

    # ---------- 1) 表 ----------
    report = ['# HGRP cbuffer 布局（自动从反编译变体 hlsl 还原）', '',
              '扫描 hlsl：%d 个；唯一 cbuffer：%d 个' % (n_files, len(bufs)), '',
              '| space | bN | 名字 | 字节 | 字段 |', '|---|---|---|---|---|']
    for b in bufs:
        report.append('| %d | b%d | `%s` | %d | %d |' % (b['space'], b['register'], b['name'], b['size'], len(b['fields'])))

    report.append('')
    for b in bufs:
        report.append('## `%s`  (space%d, b%d, %d bytes)' % (b['name'], b['space'], b['register'], b['size']))
        report.append('')
        report.append('| 字节 | packoffset | 类型 | 字段 |')
        report.append('|---|---|---|---|')
        for fname, f in sorted(b['fields'].items(), key=lambda kv: kv[1]['offset']):
            report.append('| %d | %s | %s%s | `%s` |' % (
                f['offset'], f['packoffset'], f['type'], ('[%d]' % f['array']) if f['array'] > 1 else '', fname))
        report.append('')
    with open(os.path.join(a.out, 'cbuffer_report.md'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(report))

    with open(os.path.join(a.out, 'cbuffer_layout.json'), 'w', encoding='utf-8') as f:
        json.dump([{k: (v if k != 'fields' else v) for k, v in b.items()} for b in bufs], f, ensure_ascii=False, indent=1)

    # ---------- 2) C# ----------
    cs = ['// <auto-generated> HGRP cbuffer 布局 —— 由 hrp_cbuffer.py 从反编译变体 hlsl 生成',
          '// 用途：在自建 SRP / URP 里按寄存器号精确填充 HGRP 的引擎级常量缓冲。',
          '// 偏移单位：字节。字段顺序与 packoffset 完全一致。',
          'using UnityEngine;', '',
          'namespace HGRP.Bridge', '{']
    base_names = {}
    for b in bufs:
        n = b['name'][5:] if b['name'].startswith('type_') else b['name']
        base_names[n] = base_names.get(n, 0) + 1

    for b in bufs:
        cls = b['name']
        if cls.startswith('type_'):
            cls = cls[5:]
        if base_names.get(cls, 0) > 1:
            cls = '%s_s%d_b%d' % (cls, b['space'], b['register'])
        cs.append('    /// <summary>space%d, b%d, %d bytes, %d fields</summary>' % (b['space'], b['register'], b['size'], len(b['fields'])))
        cs.append('    public static class %s' % cls)
        cs.append('    {')
        cs.append('        public const int Space = %d;' % b['space'])
        cs.append('        public const int Register = %d;' % b['register'])
        cs.append('        public const int Size = %d;' % b['size'])
        for fname, f in sorted(b['fields'].items(), key=lambda kv: kv[1]['offset']):
            cs.append('        public const int %s = %d; // %s %s' % (fname, f['offset'], f['type'], f['packoffset']))
        cs.append('    }')
        cs.append('')
    cs.append('}')
    with open(os.path.join(a.out, 'HGRPConstantBuffers.cs'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(cs))

    print('hlsl scanned : %d' % n_files)
    print('cbuffers     : %d' % len(bufs))
    for b in bufs:
        print('  space%d b%-2d %-42s %5d B  %3d fields' % (b['space'], b['register'], b['name'], b['size'], len(b['fields'])))
    print('out          : %s' % a.out)


if __name__ == '__main__':
    main()
