import pefile, re, struct, os, collections

path = r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe = pefile.PE(path)
data = bytes(pe.__data__)
out = r"F:\桌面\3\ek_nk51\out"

# ---- embedded PE at 0x7e831 ----
o = 0x7e831
print("=== embedded candidate @0x7e831 ===")
print(data[o:o+0x200].hex(" ")[:400])
e = pefile.PE(data=data[o:], fast_load=True)
print("machine", hex(e.FILE_HEADER.Machine), "ts", e.FILE_HEADER.TimeDateStamp, "sections", len(e.sections))
for s in e.sections:
    print(" ", s.Name, hex(s.VirtualAddress), hex(s.Misc_VirtualSize), hex(s.PointerToRawData), hex(s.SizeOfRawData), hex(s.Characteristics))
print("ep", hex(e.OPTIONAL_HEADER.AddressOfEntryPoint), "sizeofimage", hex(e.OPTIONAL_HEADER.SizeOfImage), "subsys", e.OPTIONAL_HEADER.Subsystem)
print("dllchar", hex(e.OPTIONAL_HEADER.DllCharacteristics))
try:
    print("exports:", [(x.name, hex(x.address)) for x in e.DIRECTORY_ENTRY_EXPORT.symbols][:20])
except Exception as ex:
    print("no exports", ex)

# carve it out entirely
size_guess = max(s.PointerToRawData + s.SizeOfRawData for s in e.sections)
open(os.path.join(out,"embedded_0x7e831.dll"),"wb").write(data[o:o+size_guess])
print("carved", size_guess, "bytes")

# ---- CJK strings ----
cjk = collections.Counter()
pat = re.compile(rb"(?:[\x00-\xff][\x4e-\x9f]){2,}")
for m in pat.finditer(data):
    try:
        s = m.group().decode("utf-16le")
    except Exception:
        continue
    if re.search(r"[\u4e00-\u9fff]{2,}", s):
        cjk[s] += 1
print("\n=== unique CJK strings:", len(cjk))
with open(os.path.join(out,"cjk_unique.txt"),"w",encoding="utf-8") as f:
    for s,c in cjk.most_common():
        f.write(f"{c}\t{s}\n")
print("\ntop 60 longest:")
for s,c in sorted(cjk.items(), key=lambda kv:-len(kv[0]))[:60]:
    print(f"[{len(s)}] {s[:200]}")
