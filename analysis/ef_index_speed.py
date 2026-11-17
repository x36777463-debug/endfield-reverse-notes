#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
给资产索引加速：
  1) 建 char_code 列 + 索引（角色代号直接等值查，替代 LIKE '%/code/%'）
  2) 建 FTS5 trigram 索引（让任意子串搜索也能走索引，替代全表 LIKE）
  3) 建 char_stats 汇总表（每角色的对象数/字节/bundle 数，一条 SQL 出结果）

跑完后再用 `python ef_index_bench.py` 复测延迟。
"""
import os, re, sqlite3, time

DB = r'G:\ef_all\_plans\ef_assets.db'
CODE_RE = re.compile(r'entity/actor/([^/]+)/([^/]+)/')


def main():
    con = sqlite3.connect(DB)
    con.execute('PRAGMA journal_mode=OFF')
    con.execute('PRAGMA synchronous=OFF')
    con.execute('PRAGMA cache_size=-500000')
    cur = con.cursor()

    t0 = time.time()
    # 1) 加列（幂等）
    cols = [r[1] for r in cur.execute('PRAGMA table_info(assets)')]
    if 'code' not in cols:
        cur.execute('ALTER TABLE assets ADD COLUMN code TEXT')
        print('加列 code')
    if 'category' not in cols:
        cur.execute('ALTER TABLE assets ADD COLUMN category TEXT')
        print('加列 category')

    # 2) 只回填角色类路径（约 2 万行，快）
    rows = cur.execute("select rowid,path from assets where path like '%entity/actor/%'").fetchall()
    upd = []
    for rid, p in rows:
        m = CODE_RE.search(p)
        if m:
            upd.append((m.group(2), m.group(1), rid))
    if upd:
        cur.executemany('UPDATE assets SET code=?, category=? WHERE rowid=?', upd)
        print('回填角色行 %d，用时 %.0fs' % (len(upd), time.time() - t0))

    cur.execute('CREATE INDEX IF NOT EXISTS i_code ON assets(code)')
    cur.execute('CREATE INDEX IF NOT EXISTS i_type ON assets(type)')
    con.commit()
    print('索引 i_code / i_type 就绪 %.0fs' % (time.time() - t0))

    # 3) FTS5 trigram（子串搜索走索引）
    exists = cur.execute("select count(*) from sqlite_master where type='table' and name='assets_fts'").fetchone()[0]
    if not exists:
        cur.execute("CREATE VIRTUAL TABLE assets_fts USING fts5(path, tokenize=trigram)")
        print('建 FTS5 ...')
        cur.execute('INSERT INTO assets_fts(rowid, path) SELECT rowid, path FROM assets')
        con.commit()
        print('FTS5 填充完成 %.0fs' % (time.time() - t0))

    # 4) char_stats 汇总
    cur.execute('DROP TABLE IF EXISTS char_stats')
    cur.execute('''CREATE TABLE char_stats AS
        SELECT code, category,
               count(*) AS objects,
               sum(size) AS bytes,
               count(DISTINCT bundle) AS bundles
        FROM assets WHERE code IS NOT NULL GROUP BY code, category''')
    cur.execute('CREATE INDEX IF NOT EXISTS i_stats ON char_stats(code)')
    con.commit()
    n = cur.execute('select count(*) from char_stats').fetchone()[0]
    print('char_stats: %d 行' % n)
    con.execute('PRAGMA optimize')
    con.close()
    print('done %.0fs, db %.1f MB' % (time.time() - t0, os.path.getsize(DB) / 1048576))


if __name__ == '__main__':
    main()
