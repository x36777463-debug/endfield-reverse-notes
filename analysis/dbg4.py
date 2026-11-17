import json, glob
f = [p for p in glob.glob(r"G:\ef\gacha_cam\**\*.metadata.json", recursive=True) if "4726865234127063439" in p][0]
j = json.load(open(f, encoding="utf-8"))
mt = j["serialized_type"]["m_Type"]
print("键:", list(mt.keys()))
for k,v in mt.items():
    print(f"  {k}: {type(v).__name__}", (len(v) if hasattr(v,'__len__') else ''))
    if isinstance(v, list) and v and isinstance(v[0], dict):
        print("     首项键:", list(v[0].keys()))
