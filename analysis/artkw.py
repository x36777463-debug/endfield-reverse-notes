import csv, collections
rows=list(csv.DictReader(open(r"F:\ek_dump\vfs_index\vfs_index.tsv",encoding="utf-8"),delimiter="\t"))
kw = {
 "UI/图标":["UI/","Icon","icon"],
 "立绘/头像":["Portrait","portrait","HalfBody","Avatar","avatar","CharIcon"],
 "特效":["VFX","Effect","effect","Fx/"],
 "天空盒":["Sky","sky","Skybox"],
 "光照贴图":["Lightmap","lightmap","LightMap"],
 "地形贴图":["Terrain","terrain","splat","Splat"],
 "字体":["Font","font","TextMesh"],
 "场景/关卡":["Level","Scene","scene"],
 "预制体":["Prefab","prefab"],
 "过场/演出":["Cutscene","Timeline","Perform"],
 "音频":["Audio","audio","Wwise"],
}
print(f"{'类别':<14}{'命中':>8}   样例")
print("-"*76)
for name, keys in kw.items():
    sel=[r for r in rows if any(k in r["name"] for k in keys)]
    if not sel: continue
    ex = sel[0]["name"][:52]
    print(f"{name:<14}{len(sel):>8}   {ex}")
