# -*- coding: utf-8 -*-
import pefile, re, io
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
secs={s.Name.decode(errors='replace').rstrip('\0'):(s.PointerToRawData, s.PointerToRawData+s.SizeOfRawData) for s in pe.sections}
print(secs)
out=io.StringIO()
def gbk_strings(a,b,minlen=2):
    seg=data[a:b]
    # try decode runs of GBK: bytes >=0x81 lead
    i=0
    cur=b""
    res=[]
    for m in re.finditer(rb"(?:[\x81-\xfe][\x40-\xfe]|[\x20-\x7e]){2,}", seg):
        raw=m.group()
        try:
            s=raw.decode("gbk")
        except Exception:
            continue
        if re.search(r"[\u4e00-\u9fff]", s) and len(s)>=minlen:
            res.append((a+m.start(), s))
    return res
def utf16_cjk(a,b,minlen=2):
    seg=data[a:b]
    res=[]
    for m in re.finditer(rb"(?:[^\x00]\x00){2,}", seg):
        pass
    # better: scan for utf16 sequences with CJK
    i=0
    n=len(seg)
    while i < n-1:
        # try start
        j=i; chars=[]
        while j+1 < n:
            ch=seg[j] | (seg[j+1]<<8)
            if ch==0: break
            if 0x20 <= ch <= 0x7e or 0x4e00 <= ch <= 0x9fff or ch in (0xff08,0xff09,0xff1a,0xff1f,0xb7,0x3001,0x3002,0xff01,0x2018,0x2019,0x201c,0x201d):
                chars.append(chr(ch)); j+=2
            else:
                break
        if len(chars)>=minlen and any('\u4e00'<=c<='\u9fff' for c in chars):
            s="".join(chars)
            res.append((a+i, s))
            i=j
        else:
            i+=2 if (i%2==0) else 1
    return res
for name in (".text",".data",".rdata"):
    a,b=secs[name]
    if name==".rdata":  # only the non-blob head/tail
        ranges=[(a,0x82000),(0x150c000,min(b,0x15213e0))]
    else:
        ranges=[(a,b)]
    for (x,y) in ranges:
        g=gbk_strings(x,y)
        u=utf16_cjk(x,y)
        out.write(f"\n===== {name} {x:#x}-{y:#x} : gbk={len(g)} utf16={len(u)} =====\n")
        for off,s in g: out.write(f"GBK  {off:#09x} {s}\n")
        for off,s in u: out.write(f"U16  {off:#09x} {s}\n")
open(r"F:\桌面\3\ek_nk51\out\outer_strings.txt","w",encoding="utf-8").write(out.getvalue())
print("bytes", len(out.getvalue()))
