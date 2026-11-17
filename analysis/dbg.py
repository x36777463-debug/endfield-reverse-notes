import json, glob, os
f = [p for p in glob.glob(r"G:\ef\gacha_cam\**\*.metadata.json", recursive=True) if "4726865234127063439" in p][0]
j = json.load(open(f, encoding="utf-8"))
print("顶层键:", list(j.keys()))
for k,v in j.items():
    if isinstance(v, list):
        print(f"  列表键 {k}: {len(v)} 项, 首项类型 {type(v[0]).__name__}")
        if v and isinstance(v[0], dict):
            print("    首项键:", list(v[0].keys())[:12])
