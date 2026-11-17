#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
EF 资产索引 → SQLite（一次性，之后「选角色」就是一条 SQL，秒级）
表：assets(path, type, bundle, offset, size)
  path   = parent_asset_path（对象所属资产路径）
  bundle = Data/Bundles/Windows/main/<hash>.ab 里的 <hash>
用法：
  python ef_index.py build                 # 建库（约 5~10 分钟，读 5.2 GB）
  python ef_index.py stat  jsspsi          # 按关键字统计体积/对象数/bundle 数
  python ef_index.py bundles jsspsi        # 输出 bundle 哈希清单（给 endfield-dump --bundle-name）
"""
import os, re, sys, sqlite3, time

IDX = [r'D:\ef\p0\_index.jsonl', r'D:\ef\p1\_index.jsonl',
       r'D:\ef\p2\_index.jsonl', r'D:\ef\p3\_index.jsonl']
DB = r'G:\ef_all\_plans\ef_assets.db'

RE_PATH = re.compile(r'"parent_asset_path":"([^"]*)"')
RE_BUNDLE = re.compile(r'"source_path":"[^"]*/([0-9a-f]{20,32})\.ab"')
RE_TYPE = re.compile(r'"type":"([^"]+)"')
RE_SIZE = re.compile(r'"source_size":(\d+)')
RE_BLOCK = re.compile(r'"block":"([^"]+)"')


def build():
    if os.path.exists(DB):
        os.remove(DB)
    os.makedirs(os.path.dirname(DB), exist_ok=True)
    con = sqlite3.connect(DB)
    con.execute('PRAGMA journal_mode=OFF')
    con.execute('PRAGMA synchronous=OFF')
    con.execute('CREATE TABLE assets(path TEXT, type TEXT, bundle TEXT, size INTEGER)')
    rows, n, t0 = [], 0, time.time()
    for p in IDX:
        if not os.path.exists(p):
            print('skip', p, flush=True); continue
        with open(p, 'r', encoding='utf-8', errors='replace') as f:
            for line in f:
                if '"block":"Bundle"' not in line:
                    continue
                mp, mb, mt, ms = RE_PATH.search(line), RE_BUNDLE.search(line), RE_TYPE.search(line), RE_SIZE.search(line)
                if not mp:
                    continue
                rows.append((mp.group(1),
                             mt.group(1) if mt else '?',
                             mb.group(1) if mb else '',
                             int(ms.group(1)) if ms else 0))
                n += 1
                if len(rows) >= 20000:
                    con.executemany('INSERT INTO assets VALUES (?,?,?,?)', rows)
                    rows.clear()
                    print('  %d rows  %.0fs' % (n, time.time() - t0), flush=True)
    if rows:
        con.executemany('INSERT INTO assets VALUES (?,?,?,?)', rows)
    con.execute('CREATE INDEX i_path ON assets(path)')
    con.execute('CREATE INDEX i_bundle ON assets(bundle)')
    con.commit()
    con.close()
    print('done: %d rows, %.0fs, %.1f MB' % (n, time.time() - t0, os.path.getsize(DB) / 1048576))


def _con():
    if not os.path.exists(DB):
        sys.exit('先 build：python ef_index.py build')
    return sqlite3.connect(DB)


def stat(kw):
    con = _con()
    like = '%' + kw + '%'
    cur = con.execute('SELECT COUNT(*), COALESCE(SUM(size),0), COUNT(DISTINCT bundle) FROM assets WHERE path LIKE ?', (like,))
    n, sz, nb = cur.fetchone()
    print('关键字 %r : %d 个对象, %.1f MB 原始字节, %d 个 bundle' % (kw, n, sz / 1048576, nb))
    print('\n按类型：')
    for t, c, s in con.execute('SELECT type, COUNT(*), SUM(size) FROM assets WHERE path LIKE ? GROUP BY type ORDER BY SUM(size) DESC LIMIT 12', (like,)):
        print('  %-18s %8d 个  %9.2f MB' % (t, c, s / 1048576))
    print('\n样本路径：')
    for (p,) in con.execute('SELECT DISTINCT path FROM assets WHERE path LIKE ? LIMIT 8', (like,)):
        print('  ' + p)
    con.close()


def bundles(kw):
    con = _con()
    hs = [r[0] for r in con.execute('SELECT DISTINCT bundle FROM assets WHERE path LIKE ? AND bundle<>""', ('%' + kw + '%',))]
    con.close()
    print('|'.join(sorted(hs)))


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else 'build'
    if cmd == 'build':
        build()
    elif cmd == 'stat':
        stat(sys.argv[2])
    elif cmd == 'bundles':
        bundles(sys.argv[2])
