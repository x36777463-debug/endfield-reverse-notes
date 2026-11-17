import re
p=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
d=open(p,"rb").read()
def dump(a,b,minlen=4):
    seg=d[a:b]
    for m in re.finditer(rb"[\x20-\x7e]{%d,}"%minlen, seg):
        print(f"{a+m.start():#08x}\t{m.group().decode('latin1')}")
print("=== 0x7d000-0x82000 ===")
dump(0x7d000,0x82000,4)
