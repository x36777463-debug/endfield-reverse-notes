import struct, math
d=open(r"D:\ef\acl_csv\values.f32","rb").read()
n=len(d)//4
vals=struct.unpack("<%df"%n, d)
NT, NS = 458, 181
print(f"floats={n}  ({NS} x {NT} x 10 = {NS*NT*10})\n")
# 第 0 帧
f0 = vals[0:NT*10]
ident=0; has_pos=[]; has_scale=[]
for i in range(NT):
    b=f0[i*10:(i+1)*10]
    qx,qy,qz,qw,px,py,pz,sx,sy,sz = b
    if abs(qx)<1e-4 and abs(qy)<1e-4 and abs(qz)<1e-4 and abs(abs(qw)-1)<1e-3: ident+=1
    if abs(px)+abs(py)+abs(pz) > 1e-3: has_pos.append((i,round(px,3),round(py,3),round(pz,3)))
    if abs(sx-1)+abs(sy-1)+abs(sz-1) > 1e-3: has_scale.append(i)
print(f"第0帧恒等四元数: {ident} / {NT}")
print(f"有位移的轨道  : {len(has_pos)}  前10: {has_pos[:10]}")
print(f"非单位缩放    : {len(has_scale)}  前10: {has_scale[:10]}")
print("\n=== 前 6 条轨道 ===")
for i in range(6):
    b=f0[i*10:(i+1)*10]
    print(f"  track {i}: rot=({b[0]:.4f},{b[1]:.4f},{b[2]:.4f},{b[3]:.4f}) pos=({b[4]:.4f},{b[5]:.4f},{b[6]:.4f}) scl=({b[7]:.3f},{b[8]:.3f},{b[9]:.3f})")
