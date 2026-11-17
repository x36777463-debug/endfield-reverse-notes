"""在 .chk 里找 UnityFS 签名（不依赖 .blc 索引，直接扫描）"""
import os, sys, time

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"
SIG = b'UnityFS'
CHUNK = 8 * 1024 * 1024
KEEP = 64          # 保留重叠，避免签名跨块

def scan_file(path, max_seconds=None):
    hits = []
    size = os.path.getsize(path)
    with open(path, 'rb') as f:
        off = 0
        prev = b''
        while True:
            if max_seconds and time.time() - t0 > max_seconds:
                break
            buf = f.read(CHUNK)
            if not buf:
                break
            data = prev + buf
            base = off - len(prev)
            i = 0
            while True:
                j = data.find(SIG, i)
                if j < 0:
                    break
                hits.append(base + j)
                i = j + 1
            prev = buf[-KEEP:]
            off += len(buf)
    return hits, size

def main():
    global t0
    t0 = time.time()
    files = []
    for root, dirs, fs in os.walk(BASE):
        for f in fs:
            if f.endswith('.chk'):
                files.append(os.path.join(root, f))
    files.sort(key=lambda p: os.path.getsize(p))

    print(f"共 {len(files)} 个 .chk，开始扫描（找出前 40 个带 UnityFS 的文件）\n")
    found = 0
    total_scanned = 0
    bundle_hits = 0
    for p in files:
        if found >= 40 or time.time() - t0 > 180:
            break
        try:
            hits, size = scan_file(p, max_seconds=25)
        except OSError as e:
            print(f"  [!] {os.path.basename(p)}: {e}")
            continue
        total_scanned += size
        if hits:
            found += 1
            bundle_hits += len(hits)
            rel = os.path.relpath(p, BASE)
            print(f"  [HIT] {rel}  {size/1048576:.1f}MB  签名 {len(hits)} 处  首偏移 0x{hits[0]:X}")
            for h in hits[:3]:
                print(f"          offset=0x{h:X}")
    print(f"\n扫描 {total_scanned/1024**3:.1f} GB, 用时 {time.time()-t0:.0f}s")
    print(f"含 UnityFS 的文件: {found} 个, 签名总数: {bundle_hits}")

if __name__ == '__main__':
    main()
