import struct
p = r"D:\ef\skin\S_actor_jsspsi_body_01_lod0.bin"
d = open(p,'rb').read()
n = len(d)
HASH_OFF = n - 420
MAT_OFF  = HASH_OFF - 6720
hs = struct.unpack_from("<105I", d, HASH_OFF)
print(f"哈希表 @0x{HASH_OFF:X}  唯一 {len(set(hs))}/105")
# 验证 bindpose 最后一行
ok = 0
for i in range(105):
    r = struct.unpack_from('<4f', d, MAT_OFF + i*64 + 48)
    if abs(r[3]-1) < 1e-4 and abs(r[0]) < 1e-3 and abs(r[1]) < 1e-3 and abs(r[2]) < 1e-3:
        ok += 1
print(f"bindpose 格式正常: {ok}/105  (最后一行 = 0,0,0,1)")
print(f"\n前 10 个哈希:")
for i in range(10):
    print(f"  bone[{i:3d}]  0x{hs[i]:08X}")

# 写映射表（track 从 28 开始，因为 RootTrackCount=28）
with open(r"G:\ef_anim\bone_map.txt","w",encoding="utf-8") as f:
    f.write("# trackIndex,hash,bonePath\n")
    f.write("# bonePath 需要你按 Unity 里的 Transform 层级填，hash 用于核对\n")
    for i,h in enumerate(hs):
        f.write(f"{28+i},{h:08X},Bone{i:03d}\n")
print(f"\n已写 G:\\ef_anim\\bone_map.txt  (105 行, track 28..132)")

# 顺手导出 bindpose 为 CSV，方便在 Unity 里复原 skeleton
with open(r"G:\ef_anim\bindpose.csv","w",encoding="utf-8") as f:
    f.write("bone,hash,m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33\n")
    for i in range(105):
        m = struct.unpack_from('<16f', d, MAT_OFF + i*64)
        f.write(f"{i},0x{hs[i]:08X}," + ",".join(f"{v:.6f}" for v in m) + "\n")
print("已写 G:\\ef_anim\\bindpose.csv")
