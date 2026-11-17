import pefile, re, os, struct, math

path = r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe = pefile.PE(path)
data = pe.__data__

print("=== ALL IMPORTS (full) ===")
for d in pe.DIRECTORY_ENTRY_IMPORT:
    print(f"[{d.dll.decode()}] " + ", ".join((i.name.decode(errors='replace') if i.name else f"ord{i.ordinal}") for i in d.imports))
print("\nDelay imports:", hasattr(pe,'DIRECTORY_ENTRY_DELAY_IMPORT'))

# section map
secs=[]
for s in pe.sections:
    name=s.Name.decode(errors='replace').rstrip('\0')
    secs.append((name, s.PointerToRawData, s.PointerToRawData+s.SizeOfRawData, s.VirtualAddress, s.Misc_VirtualSize))

def sec_of(off):
    for n,a,b,va,vs in secs:
        if a<=off<b: return n, off-a+va
    return None,None

# find MZ / PE headers inside file
print("\n=== EMBEDDED PE CANDIDATES (MZ ... e_lfanew -> PE\\0\\0) ===")
cands=[]
for m in re.finditer(b"MZ", data):
    o=m.start()
    if o+0x40>len(data): continue
    e_lfanew=struct.unpack_from("<I", data, o+0x3c)[0]
    if 0<e_lfanew<0x1000 and o+e_lfanew+4<=len(data) and data[o+e_lfanew:o+e_lfanew+4]==b"PE\0\0":
        cands.append(o)
for o in cands:
    n,va=sec_of(o)
    print(f"off={o:#x} sec={n} va={va and hex(va)}")

# ---------- strings ----------
def ascii_strings(buf, minlen=5):
    for m in re.finditer(rb"[\x20-\x7e]{%d,}" % minlen, buf):
        yield m.start(), m.group().decode('latin1')

def utf16_strings(buf, minlen=4):
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){%d,}" % minlen, buf):
        yield m.start(), m.group().decode('utf-16le', errors='replace')

# Chinese UTF-16 strings
def cjk_utf16(buf, minlen=3):
    out=[]
    i=0
    cur=[]
    start=0
    for m in re.finditer(rb"(?:[\x00-\xff][\x4e-\x9f]){2,}(?:[\x00-\xff][\x00-\xff])?", buf):
        try:
            s=m.group().decode('utf-16le')
        except Exception:
            continue
        if re.search(r'[\u4e00-\u9fff]{2,}', s):
            out.append((m.start(), s))
    return out

os.makedirs(r"F:\桌面\3\ek_nk51\out", exist_ok=True)
with open(r"F:\桌面\3\ek_nk51\out\strings_ascii.txt","w",encoding="utf-8") as f:
    for off,s in ascii_strings(data,5):
        f.write(f"{off:#010x}\t{s}\n")
with open(r"F:\桌面\3\ek_nk51\out\strings_utf16.txt","w",encoding="utf-8") as f:
    for off,s in utf16_strings(data,4):
        f.write(f"{off:#010x}\t{s}\n")
with open(r"F:\桌面\3\ek_nk51\out\strings_cjk.txt","w",encoding="utf-8") as f:
    for off,s in cjk_utf16(data,3):
        f.write(f"{off:#010x}\t{s}\n")

print("\nstring counts:", sum(1 for _ in ascii_strings(data,5)), sum(1 for _ in utf16_strings(data,4)), len(cjk_utf16(data,3)))

# interesting keyword hits
kw = ["OpenProcess","ReadProcessMemory","WriteProcessMemory","CreateRemoteThread","VirtualProtect","Toolhelp","NtReadVirtualMemory","NtWriteVirtualMemory",
      "LoadLibrary","GetProcAddress","Zw","NtQuery","DeviceIoControl","CreateFile","\\\\\\\\.\\\\","SGuard","ACE","ace","anti","Anti","TenProtect",
      "Endfield","endfield","Client-Win64","Shipping","GameAssembly","il2cpp","UnityPlayer","driver",".sys","service","Service",
      "http","https","socket","connect","login","Login","card","Card","token","Token","md5","MD5","AES","aes","RC4","xor",
      "hwid","HWID","machine","Machine","secret","key=","api","Api","API","ver","Ver","update","Update","dll","DLL","inject","Inject"]
print("\n=== KEYWORD HITS (ascii) ===")
data_s=data.decode('latin1')
for k in kw:
    c=data_s.count(k)
    if c: print(f"{k:22s} {c}")
