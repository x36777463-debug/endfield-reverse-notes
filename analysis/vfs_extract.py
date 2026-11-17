"""
VFS 通用提取器
用法:
  python vfs_extract.py --list "character"          # 按关键字搜路径
  python vfs_extract.py --extract "*.usm" out_dir   # 按扩展名提取
  python vfs_extract.py --extract-all out_dir       # 全提（62GB，慎用）
"""
import os, csv, sys, fnmatch, time

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV  = r"F:\ek_dump\vfs_index\vfs_index.tsv"

def load():
    rows = list(csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t'))
    return rows

def chunk_map():
    m = {}
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.lower().endswith('.chk'):
                m[f.rsplit('.',1)[0].upper()] = os.path.join(root, f)
    return m

def safe_name(name):
    return name.replace('/', '\\')

def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__); return

    rows = load()
    print(f"索引: {len(rows)} 条文件\n")

    if args[0] == '--list':
        kw = args[1].lower() if len(args) > 1 else ''
        hits = [r for r in rows if kw in r['name'].lower()]
        print(f"匹配 '{kw}': {len(hits)} 条")
        for r in hits[:60]:
            print(f"  {int(r['len']):>12,}  enc={r['enc']}  {r['name']}")
        if len(hits) > 60:
            print(f"  … 还有 {len(hits)-60} 条")
        return

    if args[0] == '--extract':
        pat = args[1] if len(args) > 1 else '*'
        out = args[2] if len(args) > 2 else r'F:\ek_dump\extracted'
        hits = [r for r in rows if fnmatch.fnmatch(os.path.basename(r['name']).lower(), pat.lower())]
        cm = chunk_map()
        print(f"匹配 {pat}: {len(hits)} 个文件, 共 {sum(int(r['len']) for r in hits)/1048576:.1f} MB")
        done = 0; fail = 0; t0 = time.time()
        for r in hits:
            p = cm.get(r['chunk'].upper())
            if not p: fail += 1; continue
            off, ln = int(r['off']), int(r['len'])
            target = os.path.join(out, safe_name(r['name']))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            try:
                with open(p,'rb') as f:
                    f.seek(off); data = f.read(ln)
                open(target,'wb').write(data)
                done += 1
                if done % 50 == 0:
                    print(f"  {done}/{len(hits)}  {time.time()-t0:.0f}s  {r['name']}")
            except Exception as e:
                fail += 1
        print(f"\n完成: 成功 {done}, 失败 {fail}, 用时 {time.time()-t0:.0f}s")
        print(f"输出目录: {out}")
        return

    print(__doc__)

if __name__ == '__main__':
    main()
