# -*- coding: utf-8 -*-
import pefile, hashlib, math, datetime, io, re
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(path,"rb").read()
pe=pefile.PE(path)
o=io.StringIO(); P=lambda *a: o.write(" ".join(str(x) for x in a)+"\n")
P("SHA256", hashlib.sha256(d).hexdigest().upper())
P("MD5", hashlib.md5(d).hexdigest().upper())
P("SHA1", hashlib.sha1(d).hexdigest().upper())
P("size", len(d))
P("imphash", pe.get_imphash())
P("timestamp", datetime.datetime.utcfromtimestamp(pe.FILE_HEADER.TimeDateStamp).isoformat())
def ent(b):
    c=[0]*256
    for x in b: c[x]+=1
    e=0.0
    for x in c:
        if x: p=x/len(b); e-=p*math.log2(p)
    return e
P("file entropy", round(ent(d),3))
for s in pe.sections:
    nm=s.Name.decode(errors='replace').rstrip('\0')
    P(f"sec {nm} va={s.VirtualAddress:#x} vs={s.Misc_VirtualSize:#x} raw={s.SizeOfRawData:#x} ptr={s.PointerToRawData:#x} ent={round(ent(s.get_data()),3)} ch={s.Characteristics:#x}")
# manifest
for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
    if pefile.RESOURCE_TYPE.get(t.struct.Id,t.struct.Id)=="RT_MANIFEST":
        for e in t.directory.entries:
            for l in e.directory.entries:
                b=pe.get_data(l.data.struct.OffsetToData,l.data.struct.Size)
                P("\n=== OUTER MANIFEST ===")
                P(b.decode("utf-8","replace"))
# gbk string in key table
seg=d[0x150f8a0:0x150f8c0]
P("\nkey-table gbk:", seg.decode('gbk','replace'), seg.hex(' '))
# count strings in key table region
P("\n=== key/string table 0x150f7b0-0x150f910 ===")
i=0x150f7b0
while i<0x150f910:
    m=re.match(rb"[\x20-\x7e\x80-\xfe]{3,}", d[i:i+64])
    if m:
        raw=m.group()
        try: s=raw.decode('gbk')
        except: s=raw.decode('latin1')
        P(f"{i:#x} len={len(raw)} {s!r}")
        i+=len(raw)
    else:
        i+=1
print(o.getvalue())
open(r"F:\桌面\3\ek_nk51\out\facts.txt","w",encoding="utf-8").write(o.getvalue())
