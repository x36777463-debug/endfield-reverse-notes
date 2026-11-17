import glob, struct, os
fs = glob.glob(r"F:\ek_dump\extracted_text\**\StringPool*.byte", recursive=True)
print(f"找到 {len(fs)} 个 StringPool 文件\n")
for f in fs[:2]:
    d = open(f,'rb').read()
    print(f"=== {os.path.basename(f)}  {len(d):,} B ===")
    print(f"  头 32: {d[:32].hex(' ')}")
    magic = d[:4]
    print(f"  magic = {magic}")
    if magic == b'USPC':
        v = struct.unpack_from('<I', d, 4)[0]
        n = struct.unpack_from('<I', d, 8)[0]
        print(f"  u32@4 = {v}   u32@8 = {n}")
    # 找可读字符串（UTF-16 和 UTF-8）
    import re
    u16 = re.findall(rb'(?:[\x20-\x7e]\x00){4,}', d[:200000])
    u8  = re.findall(rb'[\x20-\x7e]{6,}', d[:200000])
    print(f"  UTF-16 串 {len(u16)} 个, UTF-8 串 {len(u8)} 个")
    for s in (u16[:3] + u8[:3]):
        print("    ", s[:60])
    # 中文（UTF-16LE 中日韩）
    cjk = re.findall(rb'(?:[\x00-\xff][\x4e-\x9f]){2,}', d[:400000])
    print(f"  疑似 UTF-16 中文串: {len(cjk)} 个")
    for s in cjk[:5]:
        try: print("    ", s.decode('utf-16-le','ignore')[:40])
        except Exception: pass
    print()
