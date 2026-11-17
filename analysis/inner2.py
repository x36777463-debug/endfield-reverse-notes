# -*- coding: utf-8 -*-
import pefile, struct, io
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(path,"rb").read()
off=0x7e831
img=d[off:]
pe=pefile.PE(data=img, fast_load=False)
o=io.StringIO(); P=lambda *a: o.write(" ".join(str(x) for x in a)+"\n")

P("== inner imports ==")
for m in pe.DIRECTORY_ENTRY_IMPORT:
    P(f"[{m.dll.decode()}]")
    for i in m.imports:
        P("   ", i.name.decode() if i.name else f"ord {i.ordinal}")
P("\n== inner resources ==")
try:
    for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
        tn=pefile.RESOURCE_TYPE.get(t.struct.Id,t.struct.Id)
        for e in t.directory.entries:
            for l in e.directory.entries:
                b=pe.get_data(l.data.struct.OffsetToData,l.data.struct.Size)
                P(f"  {tn} id={e.id} size={l.data.struct.Size}")
                if tn=="RT_MANIFEST": P("   ", b.decode("utf-8","replace")[:800])
except Exception as ex:
    P("res err", ex)
P("\n== .tvmp2 raw (0x80) ==")
s=[x for x in pe.sections if x.Name.startswith(b".tvmp2")][0]
b=pe.get_data(s.PointerToRawData, 0x80)
P(b.hex(" "))
P(repr(b))
P("\n== first 0x200 of .tvmp3 ==")
s3=[x for x in pe.sections if x.Name.startswith(b".tvmp3")][0]
P(pe.get_data(s3.PointerToRawData,0x100).hex(" "))
P("\n== inner header raw 0x200 at start ==")
P(img[:0x200].hex(" "))
print(o.getvalue())
open(r"F:\桌面\3\ek_nk51\out\inner_detail.txt","w",encoding="utf-8").write(o.getvalue())
