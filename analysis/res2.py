# -*- coding: utf-8 -*-
import pefile, struct, io, sys

path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path)
out=io.StringIO()
P=lambda *a: out.write(" ".join(str(x) for x in a)+"\n")

def rd_str(b,i):
    if i+2>len(b): return "", i
    v=struct.unpack_from("<H",b,i)[0]
    if v==0: return "", i+2
    if v==0xFFFF:
        o=struct.unpack_from("<H",b,i+2)[0] if i+4<=len(b) else 0
        return f"#{o}", i+4
    s=i
    while i+1<len(b):
        if b[i:i+2]==b"\x00\x00":
            return b[s:i].decode("utf-16le","replace"), i+2
        i+=2
    return b[s:i].decode("utf-16le","replace"), i

def parse_dlg(b):
    dlgVer,sig=struct.unpack_from("<HH",b,0)
    i=4
    if dlgVer==1 and sig==0xFFFF:
        helpid,exstyle,style=struct.unpack_from("<III",b,i); i+=12
        n=struct.unpack_from("<H",b,i)[0]; i+=2
        x,y,cx,cy=struct.unpack_from("<hhhh",b,i); i+=8
        menu,i=rd_str(b,i); cls,i=rd_str(b,i); title,i=rd_str(b,i)
        font=""
        if style & 0x40:
            pts,weight,italic,charset=struct.unpack_from("<HHBB",b,i); i+=6
            font,i=rd_str(b,i)
            font=f"{font} {pts}pt"
        P(f"  title={title!r} style={style:#x} exstyle={exstyle:#x} items={n} geometry=({x},{y},{cx},{cy}) font={font!r}")
        for k in range(n):
            hid,ex,st=struct.unpack_from("<III",b,i); i+=12
            ix,iy,icx,icy=struct.unpack_from("<hhhh",b,i); i+=8
            cid=struct.unpack_from("<I",b,i)[0]; i+=4
            c,i=rd_str(b,i); t,i=rd_str(b,i)
            extra=struct.unpack_from("<H",b,i)[0]; i+=2+extra
            P(f"    [{k}] id={cid} class={c!r} text={t!r} style={st:#x} ex={ex:#x}")
    else:
        style,exstyle=struct.unpack_from("<II",b,0); i=8
        n=struct.unpack_from("<H",b,i)[0]; i+=2
        x,y,cx,cy=struct.unpack_from("<hhhh",b,i); i+=8
        # ANSI strings
        def rda(b,i):
            if i>=len(b): return "",i
            if b[i]==0: return "",i+1
            s=i
            while i<len(b) and b[i]!=0: i+=1
            return b[s:i].decode("gbk","replace"), i+1
        menu,i=rda(b,i); cls,i=rda(b,i); title,i=rda(b,i)
        P(f"  ANSI title={title!r} style={style:#x} items={n}")
        for k in range(n):
            st,ex=struct.unpack_from("<II",b,i); i+=8
            ix,iy,icx,icy=struct.unpack_from("<hhhh",b,i); i+=8
            cid=struct.unpack_from("<H",b,i)[0]; i+=2
            c,i=rda(b,i); t,i=rda(b,i)
            extra=struct.unpack_from("<H",b,i)[0] if i+2<=len(b) else 0; i+=2+extra
            P(f"    [{k}] id={cid} class={c!r} text={t!r}")

for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
    tn=pefile.RESOURCE_TYPE.get(t.struct.Id,t.struct.Id)
    if tn not in ("RT_DIALOG","RT_MENU","RT_STRING"): continue
    for e in t.directory.entries:
        for l in e.directory.entries:
            b=pe.get_data(l.data.struct.OffsetToData,l.data.struct.Size)
            P(f"\n===== {tn} id={e.id} size={len(b)} =====")
            if tn=="RT_DIALOG":
                try: parse_dlg(b)
                except Exception as ex: P("  parse error:",ex, b[:32].hex())
            elif tn=="RT_MENU":
                i=0
                ver,hsz=struct.unpack_from("<HH",b,0); i=4
                while i+2<=len(b):
                    flags=struct.unpack_from("<H",b,i)[0]; i+=2
                    if flags==0 and i>=len(b)-1: break
                    if flags & 0x10:  # POPUP
                        name,i=rd_str(b,i)
                        if flags & 0x10:
                            P(f"  POPUP {flags:#x} {name!r}")
                    else:
                        mid=struct.unpack_from("<H",b,i)[0]; i+=2
                        name,i=rd_str(b,i)
                        P(f"  ITEM {flags:#x} id={mid} {name!r}")
            else:
                # string table
                base=(e.id-1)*16; i=0; n=0
                while i+2<=len(b):
                    ln=struct.unpack_from("<H",b,i)[0]; i+=2
                    if ln:
                        s=b[i:i+ln*2].decode("utf-16le","replace"); i+=ln*2
                        P(f"  STR[{base+n}] {s!r}")
                    n+=1
open(r"F:\桌面\3\ek_nk51\out\resources.txt","w",encoding="utf-8").write(out.getvalue())
print("written", len(out.getvalue()))
