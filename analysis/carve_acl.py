import struct, os
p = r"D:\ef\clips\2bdc7a3b317ce91d33f50d2a.ab"
d = open(p,'rb').read()
print(f"bundle {len(d):,} B")
MAGIC = b'\x11\xac\x11\xac'
offs = []
i = 0
while True:
    j = d.find(MAGIC, i)
    if j < 0: break
    offs.append(j); i = j+4
print(f"ACL magic 命中 {len(offs)} 处")
out = r"D:\ef\aclout2"
os.makedirs(out, exist_ok=True)
n = 0
for j in offs:
    if j < 12: continue
    size = struct.unpack_from('<I', d, j-8)[0]
    if size < 1000 or size > 4*1024*1024: 
        print(f"  0x{j:X}: size={size} 不合理，跳过"); continue
    start = j-8
    if start + size > len(d): 
        print(f"  0x{j:X}: 越界 size={size}"); continue
    blob = d[start:start+size]
    ver = struct.unpack_from('<I', blob, 0x0C)[0] & 0xFFFF
    ntr = struct.unpack_from('<I', blob, 0x10)[0]
    ns  = struct.unpack_from('<I', blob, 0x14)[0]
    rate= struct.unpack_from('<f', blob, 0x18)[0]
    print(f"  @0x{j:X} size={size:,} ver={ver} tracks={ntr} samples={ns} rate={rate:.1f}")
    if ver == 10 and 0 < ntr < 5000 and 0 < ns < 10000:
        fn = os.path.join(out, f"clip_{n}_t{ntr}_s{ns}.transform.bin")
        open(fn,"wb").write(blob)
        print(f"     -> {fn}")
        n += 1
print(f"\n共导出 {n} 个 ACL blob")
