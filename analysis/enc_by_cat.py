import csv, collections
rows=list(csv.DictReader(open(r"F:\ek_dump\vfs_index\vfs_index.tsv",encoding="utf-8"),delimiter="\t"))
print(f"{'分类':<34} {'数量':>7} {'大小':>11} {'enc=0':>7} {'enc=1':>7}")
print("-"*72)
for cat in ["Data/IrradianceVolume/PC","Data/Terrain/PC","Data/Streaming/PC",
            "Data/Json/GameplayConfig","Data/Json/AnimationConfig","Data/Json/StringPool",
            "Data/Json/LevelScriptData","Data/LuaScripts","Data/DynamicStreaming/PC",
            "Data/Json/NavMesh","Data/Bundles/Windows","Data/Audio/PCK"]:
    sel=[r for r in rows if r["name"].startswith(cat)]
    if not sel: continue
    e0=sum(1 for r in sel if r["enc"]=="0"); e1=sum(1 for r in sel if r["enc"]=="1")
    sz=sum(int(r["len"]) for r in sel)
    print(f"{cat:<34} {len(sel):>7} {sz/1048576:>9.1f} MB {e0:>7} {e1:>7}")

# IrradianceVolume 具体文件名样例
print("\n=== IrradianceVolume 样例 ===")
ir=[r for r in rows if r["name"].startswith("Data/IrradianceVolume")]
for r in ir[:8]:
    print(f"  {int(r['len']):>10,}B enc={r['enc']}  {r['name']}")
print(f"  … 共 {len(ir)} 个")
# 按子目录
c=collections.Counter("/".join(r["name"].split("/")[:4]) for r in ir)
print("\n=== IrradianceVolume 子目录 ===")
for k,v in c.most_common(12): print(f"  {v:>4}  {k}")
