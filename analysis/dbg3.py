import json, glob
f = [p for p in glob.glob(r"G:\ef\gacha_cam\**\*.metadata.json", recursive=True) if "4726865234127063439" in p][0]
j = json.load(open(f, encoding="utf-8"))
mt = j["serialized_type"]["m_Type"]
print("m_Type 类型:", type(mt).__name__, "长度:", len(mt) if hasattr(mt,'__len__') else '-')
if isinstance(mt, list) and mt:
    print("首项:", mt[0])
