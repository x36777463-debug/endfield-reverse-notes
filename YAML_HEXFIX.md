# YAML 直读路径：顶点/索引全错的根因与修复（实测）

> 2026/11/18 02:0x，Blender 5.3 + RuriRipperImporter，asset-folder 模式读
> `yaml\out\chr_0036_jsspsi`（56 cab）。

## 1. 现象

`D:\ef\render_yaml2.png` 全灰（900×1200 纯背景色）。

实测 Blender 场景（`ruri.load(seeds=prefab/gacha_char_jsspsi.prefab)`）：

```
24 object(s) placed  x0: bundles=1 meshes=0 bones=0
ARMATURE gacha_char_jsspsi  bones=860
23 × MESH  v=5553/28195/17162/2596…（数量对）  mats=0  vg=0
包围盒 min=(-3.37e38, -3.37e38, -3.37e38) max=(3.41e38, …)  SIZE=(inf, inf, inf)
```

顶点坐标是 `3.4e38` ≈ FLT_MAX，即**读到的是垃圾字节**，全部几何落在相机视锥外 →
渲染出来只有背景。`STATUS_YAML.md` 里「Unity 导入成功、v=5553」只验了顶点**数量**，
没验坐标值，所以是假阳性。

## 2. 根因（两个，都在 `BlenderBridge/YamlAsset.cs`）

**R1 —— `_typelessdata` 被当成 base64 解，实际是连续 HEX**

```csharp
// 旧：Convert.FromBase64String(b64)
```

Unity YAML 的 `m_VertexData._typelessdata` 是 hex 串。实测 body_01：

| 量 | 值 |
|---|---|
| `m_VertexCount` | 5553 |
| `m_DataSize` | 288756 → stride **52** |
| `_typelessdata` 文本长度 | 577531（= 2×288756 + 前缀） |
| `FromBase64String` 解出 | 433134 字节（= 1.5×288756，全垃圾，且不抛异常因为 hex 字符合法 base64）|

hex 首 4 字节 `a1 d4 c5 be` → float `-0.387…`，正是 body_01 第一个顶点的 X。

**R2 —— `m_IndexBuffer` 按空格切 token，切出 0 个**

旧代码 `hex.Split(' ','\t')` 后 `byte.TryParse(tok, HexNumber)`。实测该行是**无空格连续 hex**
（长度 109889），每个 token 都是 8 字符以上的整块 → 全部解析失败 → 索引数组长度 0。

## 3. 顺带修掉的四个「静默空值」

| 项 | 旧行为 | 新行为 |
|---|---|---|
| `m_Channels` 语义 | 按 entries 顺序猜 position/normal/uv | 按 Unity 固定通道号 0=pos 1=nor 4=uv0，且跳过 `dimension: 0` |
| stride | `m_DataSize / VertexCount` | 只累计 **stream 0** 的 `offset + 通道字节数`（format 6 = UNorm8x4 只占 4 字节，不是 dim×4） |
| `m_Skin` | 空实现（`m.Skin` 永远空 → Blender `vg=0`） | 每顶点 32 字节：4×float 权重 + 4×int32 骨槽（`Kernel/statement.py:289` 的契约） |
| `m_BindPose` | 只取第一个矩阵，且带 `- e00:` 前缀时一行读不到 | 全量 16 float/骨 |
| `m_SubMeshes` | 恒为空 | `(first index, index count, material slot)` 三连 int32 |

## 4. 修复后实测（同一 prefab、同一 Blender 会话）

```
S_actor_jsspsi_body_01_lod0   v=5553  uv=1  polys=9156   v0=(-0.3864, 0.0213, 0.9898)
S_actor_jsspsi_cloth_01_lod0  v=28195 uv=1  polys=29550
S_actor_jsspsi_hair_01_lod0   v=17162 uv=1
S_actor_jsspsi_face_01_lod0   v=2596  uv=1
TOTAL min (-0.819, -0.237, 0.000) max (0.819, 1.042, 1.809)   SIZE 1.638 × 1.279 × 1.809
```

- `body_01` 的 `v0 = (-0.3864, 0.0213, 0.9898)` 与 `HANDOFF.md` 记录的官方 OBJ
  `0.38638785 0.021289833 0.98975575`（X 镜像）逐位一致 → 顶点链路已对齐。
- `polys=9156 = 27468/3`，与 `m_SubMeshes.indexCount` 相等 → 索引链路对齐。
- 高度轴在 **Z**（1.809），与 HANDOFF「模型是 Z-up」一致，Blender 里不需要额外旋转。
- 出图：`D:\ef\render_fix1.png`（相机 (0,-3.44,1.0)、lens 60、三向 SUN、EEVEE）。

## 5. 还没接上的（下一阶段）

| 缺项 | 原因 | 需要的解析 |
|---|---|---|
| `mats=0`（无材质/无贴图）| `YamlNodes.matA` 恒为 `""` | prefab class 137 `m_Materials` → mat 文件 `.meta` 的 guid → 材质名 |
| `vg=0`（不能蒙皮）| `YamlMesh.Bones` 恒空（skin 已按 32B/顶点就位）| prefab class 137 `m_Bones`（Transform fileID 列表）→ 那些 Transform 的 GameObject 名 |
| `bones=860`（不该是 860）| `YamlSkeletons()` 把整棵节点树当骨（且位置全 0、qw=1）| 只取 SMR 的 `m_Bones` 引用集；位置从 Transform 读 |
| 骨名对照 | `fbx_bones.json` 388 名是目标 rig 命名 | 与上一条的 m_Bones 名做一次交集统计 |
