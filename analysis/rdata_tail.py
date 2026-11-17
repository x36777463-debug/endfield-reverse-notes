import re, io
p=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(p,"rb").read()
def dump(a,b,minlen=4,out=None):
    seg=d[a:b]
    for m in re.finditer(rb"[\x20-\x7e]{%d,}"%minlen, seg):
        out.write(f"{a+m.start():#09x}\t{m.group().decode('latin1')}\n")
for (a,b,name) in [(0x150f000,0x1511000,"rdata_150f"),(0x151f000,0x1521400,"rdata_tail")]:
    o=io.StringIO()
    dump(a,b,4,o)
    open(rf"F:\桌面\3\ek_nk51\out\{name}.txt","w",encoding="utf-8").write(o.getvalue())
    print(name, len(o.getvalue()))
