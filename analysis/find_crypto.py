"""在游戏二进制里找加密算法特征 + 可能的密钥"""
import os, re, struct, sys

GAME = r"E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game"

TARGETS = [
    ("Endfield.exe",           os.path.join(GAME, "Endfield.exe")),
    ("EndfieldBase.dll",       os.path.join(GAME, "EndfieldBase.dll")),
    ("HGP.dll",                os.path.join(GAME, "HGP.dll")),
    ("UnityPlayer.dll",        os.path.join(GAME, "UnityPlayer.dll")),
    ("GameAssembly.dll",       os.path.join(GAME, "GameAssembly.dll")),
]

SIGS = {
    "ChaCha20 sigma 'expand 32-byte k'": b"expand 32-byte k",
    "ChaCha20 sigma (partial)":          b"expand 32-by",
    "Salsa20 sigma":                     b"expand 16-byte k",
    "Blowfish P[0]=0x243F6A88":          bytes.fromhex("886a3f24"),
    "Blowfish P[1]=0x85A308D3":          bytes.fromhex("d308a385"),
    "AES SBox[0..7]":                    bytes.fromhex("637c777bf26b6fc5"),
    "XXTEA delta 0x9E3779B9":            bytes.fromhex("b979379e"),
    "TEA delta (BE) 0x9E3779B9":         bytes.fromhex("9e3779b9"),
    "MD5 init 0x67452301":               bytes.fromhex("01234567"),
    "SHA256 init 0x6a09e667":            bytes.fromhex("67e6096a"),
    "CRC32 poly 0xEDB88320":             bytes.fromhex("2083b8ed"),
    "LZ4 magic 0x184D2204":              bytes.fromhex("04224d18"),
    "UnityFS":                           b"UnityFS",
    "UnityWeb":                          b"UnityWeb",
    "UnityRaw":                          b"UnityRaw",
    "CAB-":                              b"CAB-",
}

def scan(name, path, sigs):
    if not os.path.exists(path):
        return
    size = os.path.getsize(path)
    print(f"\n=== {name}  ({size/1048576:.1f} MB) ===")
    hits = {k: [] for k in sigs}
    CH = 8 * 1024 * 1024
    with open(path, "rb") as f:
        off = 0
        prev = b""
        while True:
            buf = f.read(CH)
            if not buf: break
            data = prev + buf
            for k, s in sigs.items():
                if len(hits[k]) >= 3: continue
                start = 0
                while len(hits[k]) < 3:
                    i = data.find(s, start)
                    if i < 0: break
                    hits[k].append(off - len(prev) + i)
                    start = i + 1
            prev = buf[-64:]
            off += len(buf)
    for k in sigs:
        if hits[k]:
            print(f"  [HIT] {k:38s} @ " + ", ".join(f"0x{h:X}" for h in hits[k]))

for name, path in TARGETS:
    scan(name, path, SIGS)
