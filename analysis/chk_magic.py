"""统计所有 .chk 的文件头魔数，看有多少是明文 UnityFS"""
import os, collections, struct

BASE = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS"

MAGICS = {
    b'UnityFS\x00': 'UnityFS (明文 bundle)',
    b'UnityWeb':    'UnityWeb',
    b'UnityRaw':    'UnityRaw',
    b'UnityArh':    'UnityArchive',
    b'CAB-':        'CAB (裸 SerializedFile)',
    b'\x1f\x8b':    'gzip',
    b'PK\x03\x04':  'zip',
    b'\x28\xb5\x2f\xfd': 'zstd',
    b'\x04\x22\x4d\x18': 'lz4 frame',
}

def magic_of(head: bytes) -> str:
    for m, name in MAGICS.items():
        if head.startswith(m):
            return name
    return "unknown/encrypted (head=%s)" % head[:8].hex(' ')

def main():
    stats = collections.Counter()
    examples = {}
    total = 0
    sizes = collections.Counter()
    for root, dirs, files in os.walk(BASE):
        for f in files:
            if not f.endswith('.chk'):
                continue
            p = os.path.join(root, f)
            total += 1
            try:
                with open(p, 'rb') as fh:
                    head = fh.read(16)
            except OSError:
                stats['<read error>'] += 1
                continue
            m = magic_of(head)
            # 归类 unknown 时按前 4 字节分组
            key = m if not m.startswith('unknown') else 'unknown:' + head[:4].hex()
            stats[key] += 1
            examples.setdefault(key, (f, os.path.getsize(p), head.hex(' ')))

    print(f"总共 {total} 个 .chk\n")
    print(f"{'类型':38s} {'数量':>6s}  例子")
    print("-" * 100)
    for k, c in stats.most_common(25):
        ex = examples.get(k)
        if ex:
            print(f"{k:38s} {c:6d}  {ex[0]}  {ex[1]/1048576:.1f}MB  head={ex[2]}")
        else:
            print(f"{k:38s} {c:6d}")

if __name__ == '__main__':
    main()
