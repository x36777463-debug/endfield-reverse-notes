import json, glob
f = [p for p in glob.glob(r"G:\ef\gacha_cam\**\*.metadata.json", recursive=True) if "4726865234127063439" in p][0]
j = json.load(open(f, encoding="utf-8"))
st = j["serialized_type"]
print("serialized_type 键:", list(st.keys()) if isinstance(st, dict) else type(st))
if isinstance(st, dict):
    for k,v in st.items():
        if isinstance(v, list):
            print(f"  {k}: {len(v)} 项")
            if v and isinstance(v[0], dict): print("     首项:", {kk:v[0][kk] for kk in list(v[0])[:6]})
print("\ndetails:", type(j.get("details")), (list(j["details"].keys()) if isinstance(j.get("details"),dict) else ''))
print("raw_path:", j.get("raw_path"))
