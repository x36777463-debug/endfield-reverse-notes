#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""索引延迟复测：验证「任一资产秒级定位」。"""
import sqlite3, time

DB = r'G:\ef_all\_plans\ef_assets.db'
con = sqlite3.connect(DB)
q = con.execute


def t(label, sql, args=()):
    t0 = time.perf_counter()
    r = q(sql, args).fetchall()
    print('%-46s %8.1f ms  → %d 行' % (label, (time.perf_counter() - t0) * 1000, len(r)))
    return r


t('精确路径', "select type,size,bundle from assets where path=?",
  ('assets/beyond/arts/entity/actor/girl/jsspsi/models/s_actor_jsspsi_cloth_01_lod0.asset',))
t('角色代号 char_stats（等值）', "select * from char_stats where code='jsspsi'")
t('角色代号 对象枚举（走 i_code）', "select type,path from assets where code='jsspsi' limit 500")
t('子串搜索（走 FTS5 trigram）', "select a.path from assets_fts f join assets a on a.rowid=f.rowid where f.path like '%t_actor_jsspsi_hair_01_d%' limit 20")
t('类型 + 限制', "select path from assets where type='AnimationClip' limit 100")
t('bundle 定位', "select type,path from assets where bundle=? limit 100", ('045e98a007628724f2042387',))
t('计数', "select count(*) from assets")
