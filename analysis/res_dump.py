import pefile, struct, sys, io
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path)
out=sys.stdout
def w(s):
    out.write(s+"\n")

# RT_STRING decode
for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
    name = pefile.RESOURCE_TYPE.get(t.struct.Id, t.struct.Id)
    if name != "RT_STRING": continue
    for e in t.directory.entries:
        base = (e.id-1)*16
        for l in e.directory.entries:
            b=pe.get_data(l.data.struct.OffsetToData, l.data.struct.Size)
            i=0; n=0
            while i+2<=len(b):
                ln=struct.unpack_from("<H",b,i)[0]; i+=2
                if ln:
                    s=b[i:i+ln*2].decode("utf-16le",errors="replace"); i+=ln*2
                    w(f"STR[{base+n}] {s!r}")
                n+=1

# dialogs: parse DLGTEMPLATEEX roughly
w("\n=== DIALOGS ===")
def rd_sz(b,i):
    # zero-terminated utf16 string
    s=i
    while i+1<len(b) and b[i:i+2]!=b"\x00\x00": i+=2
    return b[s:i].decode("utf-16le",errors="replace"), i+2

for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
    name = pefile.RESOURCE_TYPE.get(t.struct.Id, t.struct.Id)
    if name != "RT_DIALOG": continue
    for e in t.directory.entries:
        for l in e.directory.entries:
            b=pe.get_data(l.data.struct.OffsetToData, l.data.struct.Size)
            w(f"\n--- DIALOG {e.id} size={len(b)} ---")
            # try both ANSI and EX
            try:
                if struct.unpack_from("<I",b,0)[0]==1 and struct.unpack_from("<H",b,4)[0]==0xFFFF:
                    ver,sig=struct.unpack_from("<IH",b,0)
                    i=4; helpid,exstyle,style=struct.unpack_from("<III",b,i); i+=12
                    nctrl=struct.unpack_from("<H",b,i)[0]; i+=2
                    # 0xFFFF + ord for 0xFFFF+ type
                    # skip menu/class/title
                    def skip_ord(b,i):
                        v=struct.unpack_from("<H",b,i)[0]
                        if v==0: return i+2
                        if v==0xFFFF: return i+4
                        _,i2=rd_sz(b,i); return i2
                    i=skip_ord(b,i); i=skip_ord(b,i)
                    title,i=rd_sz(b,i)
                    if style & 0x40:  # DS_SETFONT
                        pts=struct.unpack_from("<H",b,i)[0]; i+=2
                        weight,italic,charset=struct.unpack_from("<BB",b,i); i+=3
                        font,i=rd_sz(b,i)
                    else: font=""
                    w(f"title={title!r} style={style:#x} exstyle={exstyle:#x} font={font!r} pts? nctrl={nctrl}")
                    for c in range(nctrl):
                        a=struct.unpack_from("<I",b,i)[0]; i+=4
                        ex,st,=struct.unpack_from("<II",b,i); i+=8
                        cls,i=skip_ord(b,i); txt,i=rd_sz(b,i)
                        cx,cy,cw,ch,id=struct.unpack_from("<hhHHH",b,i); i+=10
                        if ex & 0xFFFF0000:
                            i+=2
                            if ex>>16: i+=8
                        w(f"   ctrl id={id} cls={cls!r} text={txt!r} style={st:#x}")
                else:
                    style,exstyle=struct.unpack_from("<II",b,0); i=8
                    nctrl=struct.unpack_from("<H",b,i)[0]; i+=2
                    def skip_ord_a(b,i):
                        v=struct.unpack_from("<H",b,i)[0]
                        if v==0: return i+2
                        if v==0xFFFF: return i+4
                        s=i
                        while i<len(b) and b[i]!=0: i+=1
                        return i+1
                    i=skip_ord_a(b,i); i=skip_ord_a(b,i)
                    s=i
                    while i<len(b) and b[i]!=0: i+=1
                    title=b[s:i].decode('gbk','replace'); i+=1
                    if style & 0x40:
                        pts=struct.unpack_from("<H",b,i)[0]; i+=2
                        s=i
                        while i<len(b) and b[i]!=0: i+=1
                        font=b[s:i].decode('gbk','replace'); i+=1
                    else: font=""
                    w(f"title={title!r} style={style:#x} nctrl={nctrl}")
                    for c in range(nctrl):
                        st,ex=struct.unpack_from("<II",b,i); i+=8
                        s=i
                        while i<len(b) and b[i]!=0: i+=1
                        cls=b[s:i].decode('gbk','replace'); i+=1
                        s=i
                        while i<len(b) and b[i]!=0: i+=1
                        txt=b[s:i].decode('gbk','replace'); i+=1
                        cx,cy,cw,ch,id=struct.unpack_from("<hhHHH",b,i); i+=10
                        w(f"   ctrl id={id} cls={cls!r} text={txt!r} style={st:#x}")
            except Exception as ex:
                w(f"  [parse fail {ex}]")
