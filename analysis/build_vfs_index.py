"""解析所有 .blc，生成完整的 VFS 文件索引"""
import os, struct, sys, json

sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from vfs_parser import parse_group, BASE

OUT_DIR = r"F:\ek_dump\vfs_index"
os.makedirs(OUT_DIR, exist_ok=True)

def main():
    cands = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.blc'):
                cands.append(os.path.join(root, f))
    cands.sort()
    print(f"共 {len(cands)} 个 .blc\n")

    all_rows = []
    summary = []
    for p in cands:
        r = parse_group(p, verbose=False)
        if not r:
            print(f"  [!] {os.path.basename(p)} 解析失败")
            continue
        n = len(r['files'])
        tot = sum(f['len'] for f in r['files'])
        enc_n = sum(1 for f in r['files'] if f['enc'])
        summary.append((os.path.basename(p), r['group'], n, r['fileNum'], tot, enc_n))
        print(f"  {os.path.basename(p):16s} {r['group']:<22s} 记录={n:>7}/{r['fileNum']:<7} "
              f"{tot/1048576:>9.1f} MB  enc={enc_n:<7} {'✓' if n==r['fileNum'] else '✗'}")
        for f in r['files']:
            all_rows.append((r['group'], os.path.basename(p), f))

    print(f"\n总文件数: {len(all_rows)}")
    total_size = sum(f[2]['len'] for f in all_rows)
    print(f"总大小  : {total_size/1024**3:.2f} GB")

    # 写 TSV
    tsv = os.path.join(OUT_DIR, "vfs_index.tsv")
    with open(tsv, 'w', encoding='utf-8') as fh:
        fh.write("group\tblc\tname\tchunk\toff\tlen\tenc\tbt\n")
        for g, b, f in all_rows:
            fh.write(f"{g}\t{b}\t{f['name']}\t{f['chunk']}\t{f['off']}\t{f['len']}\t{f['enc']}\t{f['bt']}\n")
    print(f"\n索引已写出: {tsv}  ({os.path.getsize(tsv)/1048576:.1f} MB)")

    # 扩展名统计 + 关键类型
    from collections import Counter
    ext = Counter()
    for g, b, f in all_rows:
        n = f['name']
        e = n.rsplit('.', 1)[-1].lower() if '.' in n else '(none)'
        ext[e] += 1
    print("\n=== 扩展名分布（前 20）===")
    for e, c in ext.most_common(20):
        sz = sum(f['len'] for g,b,f in all_rows if (f['name'].rsplit('.',1)[-1].lower() if '.' in f['name'] else '(none)')==e)
        print(f"  .{e:<12} {c:>7} 个   {sz/1048576:>10.1f} MB")

    # 找角色相关
    print("\n=== 角色/模型/贴图/音频 相关路径抽样 ===")
    keys = ['/Character/', '/character/', 'Avatar', 'Mesh', 'Texture', 'Audio', 'Animation', 'Shader']
    for k in keys:
        hits = [f['name'] for g,b,f in all_rows if k in f['name']]
        if hits:
            print(f"\n  [{k}] {len(hits)} 个，例如:")
            for h in hits[:4]:
                print(f"     {h}")

if __name__ == '__main__':
    main()
