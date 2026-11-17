# -*- coding: utf-8 -*-
import pefile, re, collections, io
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); d=bytes(pe.__data__)
iat={}
for mod in pe.DIRECTORY_ENTRY_IMPORT:
    for i in mod.imports:
        if i.name: iat[i.address]=mod.dll.decode()+"!"+i.name.decode()
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
buf=d[text.PointerToRawData:text.PointerToRawData+text.SizeOfRawData]
base=0x400000+text.VirtualAddress
cnt=collections.Counter(); loc=collections.defaultdict(list)
n=0
for m in re.finditer(rb"\xff\x15(.{4})", buf, re.S):
    a=int.from_bytes(m.group(1),"little")
    nm=iat.get(a)
    if nm:
        cnt[nm]+=1; loc[nm].append(base+m.start()); n+=1
print("total IAT calls found:", n)
for k,v in cnt.most_common(60):
    print(f"{v:4d}  {k}")
print("\n--- security-relevant ---")
for k in sorted(cnt):
    if any(s in k.lower() for s in ["virtual","process","thread","memory","file","reg","token","privilege","toolhelp","inject","remote","module","section","map","protect"]):
        print(f"{cnt[k]:4d}  {k}  {[hex(x) for x in loc[k][:6]]}")
