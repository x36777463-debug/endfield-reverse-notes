"""
全量动画导出流水线
  ① 按索引从 .chk 切出 .ab（分批）
  ② 调 AnimExport.exe 解出 ACL buffer
  ③ 删掉这批 .ab
  → 之后跑 run_batch.ps1 解压成 values.f32

用法: python pipeline.py [批次大小] [起始偏移]
"""
import os, csv, subprocess, sys, time, glob, shutil

BASE  = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
TSV   = r"F:\ek_dump\vfs_index\vfs_index.tsv"
EXE   = r"D:\ef\tools\AnimExport\bin\Release\net9.0\AnimExport.exe"
OUT   = r"G:\ef_anim\acl_raw"
BATCH = r"G:\ef_anim\_batch"

BATCH_SIZE = int(sys.argv[1]) if len(sys.argv) > 1 else 3000
START      = int(sys.argv[2]) if len(sys.argv) > 2 else 0

def chunk_map():
    m = {}
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.lower().endswith('.chk'):
                m[f.rsplit('.', 1)[0].upper()] = os.path.join(root, f)
    return m

def main():
    print(f"[*] 读索引 {TSV}")
    rows = [r for r in csv.DictReader(open(TSV, encoding='utf-8'), delimiter='\t')
            if r['name'].endswith('.ab')]
    print(f"[*] .ab 总数 {len(rows)}")
    cm = chunk_map()
    print(f"[*] chunk {len(cm)} 个")

    os.makedirs(OUT, exist_ok=True)
    os.makedirs(BATCH, exist_ok=True)

    done = 0
    n_batch = (len(rows) - START + BATCH_SIZE - 1) // BATCH_SIZE
    for bi in range(n_batch):
        lo = START + bi * BATCH_SIZE
        hi = min(lo + BATCH_SIZE, len(rows))
        t0 = time.time()

        # ① 切出这一批
        got = 0
        for r in rows[lo:hi]:
            p = cm.get(r['chunk'].upper())
            if not p:
                continue
            dst = os.path.join(BATCH, os.path.basename(r['name']))
            if os.path.exists(dst):
                got += 1
                continue
            try:
                with open(p, 'rb') as f:
                    f.seek(int(r['off']))
                    data = f.read(int(r['len']))
                open(dst, 'wb').write(data)
                got += 1
            except Exception:
                pass
        t_slice = time.time() - t0

        # ② 导出 ACL
        t1 = time.time()
        r = subprocess.run([EXE, BATCH, OUT], capture_output=True, text=True, errors='replace')
        t_export = time.time() - t1
        tail = (r.stdout or '').strip().splitlines()[-1:] or ['']
        if r.returncode != 0:
            tail.append((r.stderr or '')[:200])

        # ③ 清理
        for f in glob.glob(os.path.join(BATCH, '*.ab')):
            try:
                os.remove(f)
            except OSError:
                pass

        done = hi
        print(f"[{bi+1}/{n_batch}] {lo}~{hi} 切{got}个 {t_slice:.0f}s | 导出 {t_export:.0f}s | {tail[0] if tail else ''}")
        if len(tail) > 1:
            print(f"    stderr: {tail[1]}")

    print(f"\n[OK] 处理完 {done} / {len(rows)}")
    print(f"     ACL buffer -> {OUT}")
    print(f"     下一步: powershell -File G:\\ef_anim\\run_batch.ps1")

if __name__ == '__main__':
    main()
