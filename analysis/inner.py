# -*- coding: utf-8 -*-
import pefile, math, struct, re, io
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(path,"rb").read()
off=0x7e831
img=pefile.PE(data=d[off:], fast_load=False)
o=io.StringIO()
P=lambda *a: o.write(" ".join(str(x) for x in a)+"\n")
fh=img.FILE_HEADER
P("inner machine", hex(fh.Machine), "chars", hex(fh.Characteristics), "is_dll", bool(fh.Characteristics & 0x2000))
P("ts", fh.TimeDateStamp)
oh=img.OPTIONAL_HEADER
P("ep", hex(oh.AddressOfEntryPoint), "imagebase", hex(oh.ImageBase), "sizeofimage", hex(oh.SizeOfImage), "sizeofheaders", hex(oh.SizeOfHeaders), "subsys", oh.Subsystem, "dllchar", hex(oh.DllCharacteristics))
for s in img.sections:
    P(f"{s.Name.decode(errors='replace').rstrip(chr(0)):8s} va={s.VirtualAddress:#x} vs={s.Misc_VirtualSize:#x} rawptr={s.PointerToRawData:#x} rawsz={s.SizeOfRawData:#x} ch={s.Characteristics:#x}")
P("dirs:")
for i,name in enumerate(["EXPORT","IMPORT","RESOURCE","EXCEPTION","SECURITY","BASERELOC","DEBUG","ARCH","GLOBALPTR","TLS","LOADCFG","BOUND","IAT","DELAY","COM","RESERVED"]):
    dd=oh.DATA_DIRECTORY[i]
    if dd.VirtualAddress or dd.Size: P(f"  {name} va={dd.VirtualAddress:#x} size={dd.Size:#x}")
P("overlay/end of raw:", hex(max(s.PointerToRawData+s.SizeOfRawData for s in img.sections)))

# blob region start
blob_start = off + oh.SizeOfHeaders
P("blob starts at file off", hex(blob_start), "len", hex(len(d)-blob_start))
def ent(b):
    if not b: return 0.0
    c=[0]*256
    for x in b: c[x]+=1
    e=0.0
    for x in c:
        if x: p=x/len(b); e-=p*math.log2(p)
    return e
# entropy per 256KB
step=256*1024
P("entropy profile (256KB blocks):")
line=[]
for i in range(blob_start, len(d), step):
    line.append(f"{i:#x}:{ent(d[i:i+step]):.2f}")
P("; ".join(line))
# look for plaintext markers inside blob
for k in [b"MZ",b"PK\x03\x04",b"\x1f\x8b\x08",b"7z\xbc\xaf\x27\x1c",b"\xfd7zXZ",b"Unity",b"Endfield",b"il2cpp",b"GameAssembly",b".dll",b".sys",b"ACE",b"ACE-BASE",b"SGuard"]:
    idx=[m.start() for m in re.finditer(re.escape(k), d[blob_start:])]
    P(f"{k!r:16s} count={len(idx)} first={[hex(blob_start+i) for i in idx[:5]]}")
open(r"F:\桌面\3\ek_nk51\out\inner_pe.txt","w",encoding="utf-8").write(o.getvalue())
print(o.getvalue()[:4000])
