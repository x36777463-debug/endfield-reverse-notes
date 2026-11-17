import pefile, math, sys, datetime, os, struct

path = r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe = pefile.PE(path, fast_load=False)

print("=== FILE ===")
print("size", os.path.getsize(path))
print("machine", hex(pe.FILE_HEADER.Machine))
print("chars", hex(pe.FILE_HEADER.Characteristics))
print("ts", datetime.datetime.utcfromtimestamp(pe.FILE_HEADER.TimeDateStamp))
print("subsystem", pe.OPTIONAL_HEADER.Subsystem, "dllchar", hex(pe.OPTIONAL_HEADER.DllCharacteristics))
print("ep", hex(pe.OPTIONAL_HEADER.AddressOfEntryPoint), "imagebase", hex(pe.OPTIONAL_HEADER.ImageBase))
print("checksum ok?", pe.OPTIONAL_HEADER.CheckSum, pe.generate_checksum())

def ent(b):
    if not b: return 0.0
    c=[0]*256
    for x in b: c[x]+=1
    e=0.0
    for x in c:
        if x:
            p=x/len(b); e-=p*math.log2(p)
    return e

print("\n=== SECTIONS ===")
for s in pe.sections:
    d=s.get_data()
    print(f"{s.Name.decode(errors='replace').rstrip(chr(0)):10s} va={s.VirtualAddress:#010x} vs={s.Misc_VirtualSize:#010x} raw={s.SizeOfRawData:#010x} ptr={s.PointerToRawData:#010x} ent={ent(d):.2f} ch={s.Characteristics:#010x}")

print("\n=== IMPORTS ===")
if hasattr(pe,'DIRECTORY_ENTRY_IMPORT'):
    for d in pe.DIRECTORY_ENTRY_IMPORT:
        names=[(i.name.decode() if i.name else f"ord{i.ordinal}") for i in d.imports]
        print(d.dll.decode(), "->", len(names))
        print("   ", ", ".join(names[:40]))
else:
    print("no imports")

print("\n=== EXPORTS ===")
if hasattr(pe,'DIRECTORY_ENTRY_EXPORT'):
    for e in pe.DIRECTORY_ENTRY_EXPORT.symbols[:50]:
        print(hex(e.address), e.name, e.ordinal)

print("\n=== RESOURCES ===")
if hasattr(pe,'DIRECTORY_ENTRY_RESOURCE'):
    for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
        tid = pefile.RESOURCE_TYPE.get(t.struct.Id, t.struct.Id)
        for i in t.directory.entries:
            for l in i.directory.entries:
                d=pe.get_data(l.data.struct.OffsetToData, l.data.struct.Size)
                print(f"type={tid}({t.name}) id={i.id} lang={l.id} size={l.data.struct.Size} ent={ent(d):.2f} head={d[:16].hex()}")
else:
    print("none")

print("\n=== DEBUG/OVERLAY ===")
d=pe.get_overlay_data_start_offset()
print("overlay offset", hex(d) if d else None, "size", len(pe.__data__)-d if d else 0)
if hasattr(pe,'DIRECTORY_ENTRY_DEBUG'):
    for dbg in pe.DIRECTORY_ENTRY_DEBUG:
        print("dbg type", dbg.struct.Type, "size", dbg.struct.SizeOfData, "pdb", getattr(dbg.entry,'PdbFileName',None))

print("\n=== VERSION/PDB strings ===")
data=pe.__data__
for pat in [b"VMP", b".vmp", b"Themida", b"Enigma", b"ASProtect", b"krnln", b"eAPI", b"E-language", b"Borland", b"Delphi", b"PyInstaller", b"_MEIPASS", b"python3", b"NK", b".NET", b"mscoree", b"WinLicense", b"obsidium", b"VMProtect"]:
    idx=data.find(pat)
    print(f"{pat!r:20s} first_at={hex(idx) if idx>=0 else None} count={data.count(pat)}")
