#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把「高频使用」的产物从 G:(USB) 复制到 F:(内置 NVMe)。
用线程池代替 robocopy —— 实测 robocopy /MOVE /MT 在这块 USB 盘上会退化成 1.9 文件/s。
用法：python ef_copy_hot.py [组名...]
  组名：plans iv jsspsi dump actors camgacha level stage scene
不传则跑默认组（plans iv jsspsi dump actors）。
"""
import os, shutil, sys, time
from concurrent.futures import ThreadPoolExecutor

SRC = r'G:\ef_all'
DST = r'F:\ef_all'
GROUPS = {
    'plans':    [r'_plans'],
    'iv':       [r'_probe'],
    'jsspsi':   [r'Char\jsspsi', r'Char\jsspsi_tex'],
    'dump':     [r'Dump'],
    'actors':   [r'RawActors'],
    'camgacha': [r'RawCamGacha'],
    'level':    [r'RawLevel'],
    'stage':    [r'RawStage'],
    'scene':    [r'RawScene'],
    'blocks':   [r'Blocks'],
    'terrain':  [r'Terrain'],
    'enc1':     [r'enc1_raw'],
}
DEFAULT = ['plans', 'iv', 'jsspsi', 'dump', 'actors']


def copy_one(args):
    s, d = args
    try:
        os.makedirs(os.path.dirname(d), exist_ok=True)
        shutil.copy2(s, d)
        return 1, os.path.getsize(s)
    except Exception as e:
        return 0, 0


def main():
    which = sys.argv[1:] or DEFAULT
    for g in which:
        rels = GROUPS.get(g)
        if not rels:
            print('unknown group', g); continue
        for rel in rels:
            src = os.path.join(SRC, rel)
            dst = os.path.join(DST, rel)
            if not os.path.isdir(src):
                print('[skip] %s 不存在' % src); continue
            files = []
            for dp, _, fs in os.walk(src):
                for f in fs:
                    p = os.path.join(dp, f)
                    files.append((p, os.path.join(dst, os.path.relpath(p, src))))
            t0 = time.time()
            ok = 0
            total = 0
            with ThreadPoolExecutor(max_workers=24) as ex:
                for i, (n, sz) in enumerate(ex.map(copy_one, files), 1):
                    ok += n
                    total += sz
                    if i % 20000 == 0:
                        el = time.time() - t0
                        print('  %s: %d/%d  %.0f files/s  %.1f MB/s' %
                              (rel, i, len(files), i / el, total / 1048576 / el), flush=True)
            el = time.time() - t0
            print('[%s] %d 文件 / %.1f MB  用时 %.0fs  (%.0f files/s, %.1f MB/s)' %
                  (rel, ok, total / 1048576, el, ok / max(el, 0.001), total / 1048576 / max(el, 0.001)))


if __name__ == '__main__':
    main()
