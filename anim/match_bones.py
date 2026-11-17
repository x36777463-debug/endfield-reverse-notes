"""
骨骼哈希 → 骨骼路径 匹配器
用法:
  python match_bones.py <骨骼路径列表.txt> [输出.txt]

骨骼路径列表格式：一行一条，例如
  Root/Bip001/Bip001_Pelvis/Bip001_Spine/Bip001_Spine1
  Bip001/Bip001_Pelvis
  Bip001_Pelvis            ← 后缀也会自动试

原理：对每条路径的**每个层级后缀**算 crc32(zlib)，和 bone_map.txt 里的 105 个哈希比对。
"""
import sys, zlib, os

MAP = r"G:\ef_anim\bone_map.txt"

def load_targets():
    t = {}
    for line in open(MAP, encoding="utf-8"):
        line = line.strip()
        if not line or line.startswith("#"): continue
        parts = line.split(",")
        if len(parts) < 2: continue
        try:
            ti = int(parts[0]); h = int(parts[1], 16)
        except ValueError:
            continue
        t[h] = ti
    return t

def main():
    if len(sys.argv) < 2:
        print(__doc__); return
    src = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else r"G:\ef_anim\bone_map_final.txt"

    targets = load_targets()
    print(f"[*] 目标哈希 {len(targets)} 个（来自 {MAP}）")

    paths = [l.strip() for l in open(src, encoding="utf-8") if l.strip()]
    print(f"[*] 骨骼路径 {len(paths)} 条")

    result = {}
    unmatched_paths = []
    for p in paths:
        norm = p.replace("\\", "/")
        parts = norm.split("/")
        hit = None
        for i in range(len(parts)):
            suf = "/".join(parts[i:])
            h = zlib.crc32(suf.encode("utf-8")) & 0xFFFFFFFF
            if h in targets:
                hit = (targets[h], suf)
                break
        if hit:
            result[hit[0]] = (norm, hit[1])
        else:
            unmatched_paths.append(norm)

    with open(out, "w", encoding="utf-8") as f:
        f.write("# trackIndex,bonePath  (匹配后缀)\n")
        for ti in sorted(result):
            full, suf = result[ti]
            f.write(f"{ti},{full}\n")

    print(f"\n[OK] 匹配上 {len(result)} / {len(targets)}")
    for ti in sorted(result)[:15]:
        full, suf = result[ti]
        print(f"  track {ti:3d}  {full}")
    if len(result) < len(targets):
        missing = sorted(set(targets.values()) - set(result))
        print(f"\n[!] 未匹配 {len(missing)} 个 track: {missing[:20]}")
        print(f"    （这些可能在你的骨骼列表里没有，或是非骨骼轨道）")
    print(f"\n输出: {out}")

if __name__ == "__main__":
    main()
