import pefile, re, struct
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(path,"rb").read()
print("=== region 0x150e800-0x150ec00 ===")
seg=d[0x150e800:0x150ec00]
print(seg.decode('latin1'))
print("\n=== protector markers ===")
for k in [b"VMProtect",b"Themida",b"Oreans",b"SecureEngine",b"WinLicense",b"TMD",b"Enigma",b"obsidium",b"ASPack",b"UPX",b"PECompact",b"tvm",b"TVMP"]:
    idxs=[m.start() for m in re.finditer(re.escape(k), d)]
    print(f"{k!r:18s} count={len(idxs)} first={[hex(i) for i in idxs[:6]]}")
print("\n=== around 0x150e943 ===")
print(d[0x150e920:0x150e990].hex(" "))
