# 还缺什么（YAML 直读线 · 2026/11/18 02:xx 实测）

> 数据来源：`yaml\out\chr_0036_jsspsi`（56 → 71 cab）＋ `F:\ef_all\Char\{jsspsi,jsspsi_tex,common_tex}`。
> 全部结论来自逐个 SMR / 逐条 m_TexEnvs 的实测，无推测。

## 0. 已经不再缺的（本轮补完）

| 项 | 做法 | 结果 |
|---|---|---|
| 顶点/法线/UV/索引 | `_typelessdata` 是 **HEX** 不是 base64；`m_IndexBuffer` 是连续 hex | 23/23 网格坐标正确，`v0=(-0.3864,0.0213,0.9898)` 与官方 OBJ 一致 |
| 材质绑定 | prefab class 137 `m_Materials` → `.mat.meta` 的 guid | 11 个材质槽建起来，`shader/part` 自动判成 Skin/Hair/Eye/Standard |
| 骨名 + 蒙皮 | `m_Bones`(Transform fileID) → `m_GameObject` 名 | `vg=105/159/36/34…`，23 件全部挂上 ARMATURE modifier |
| 贴图 | **guid = md5("hygbridge|"+kind+"|"+名字)**（`HygBridge/YamlExport.cs:24`）——用它反查名字 | 24/24 命中：`_D→_BaseMap` `_N→_BumpMap` `_P→_MetallicGlossMap` `_ST→_OutlineMask` `_RS→_SpecRampMap` `_HN→_SplitNormalMap` `_M→_ClearCoatMask` `_E→_EmissionMap` |

## 1. 缺「材质引用」——14 个 LOD0 SMR 的 `m_Materials` 就是 `{fileID: 0}`

prefab 原文（cloth_04 的 SMR）：

```
  m_Materials:
  - {fileID: 0}          ← 空引用，不是解析失败
  m_Mesh: {fileID: 4300000, guid: 815be606e80a0ed77c6424e9519b119b, type: 2}
```

所以这 14 件永远是白模，除非**按运行时命名规则**给它们指定材质：

| SMR | 推测材质名（同族已有先例） |
|---|---|
| cloth_04 / 05 / 06 / 08 / 09 | `m_fx_actor_jsspsi_cloth_0X_01.mat`（common_tex 里确有 `m_fx_actor_jsspsi_cloth_07_01`）|
| vfxpart_01 … 07 | `m_fx_actor_jsspsi_vfxpart_0X_01.mat` |
| eyeshadow_01 | `m_eyeshadow_common_0X.mat`（common_tex 有 01–05）|
| hairshadow_01 | `m_hairshadow_common_0X.mat`（common_tex 有 01–09）|

**要你定的**：这 14 件的材质是走 `m_fx_actor_jsspsi_*` 还是 `m_actor_jsspsi_*`？给我一条规则（或直接给材质名列表），我就把它们补成 .mat YAML。

## 2. 缺「LOD1–3 网格」——28 个 SMR 的 `m_Mesh = {fileID: 0}`

51 个 SMR 里只有 23 个（LOD0）有网格。要 LOD1–3 得让 HygBridge 把 `--lod 1/2/3` 也导一遍（现在只导了 `--lod 0`）。

## 3. 缺「ramp 的绑定规则」——17 个材质里 `_DiffRampMap` 全是 `{fileID: 0}`

```
  - _DiffRampMap:
      m_Texture: {fileID: 0}
```

游戏里 ramp 是运行时绑的，不在材质资产里。本地有现成的 1D ramp：

```
t_actor_common_face_01_rd / face_02_rd
t_actor_common_hair_01_rd / 02_rd / 03_rd / 04_rd
t_actor_common_cloth_01_rd … 05_rd / 07_rd
t_actor_common_body_01_rd / 02_rd
```

我已按 part 硬绑（Face→face_01、Hair→hair_01、cloth→cloth_01、body→body_01）出了一张，分层变化很小 —— 说明**具体哪张 ramp、走 `_DiffRampMap` 还是 `_ShadowLutTex`**，游戏里是另一套。要还原「硬边色阶」需要你给一句：每个 part 用哪张 ramp。

## 4. 骨架是「假骨」——860 个节点当骨，位置全 0

`Statement.cs:YamlSkeletons()` 直接把节点树当骨表：

```csharp
var par = a.Nodes.Select(x => (long)(x.parent == 0 ? -1 : ...));
b.Real("px", zeros);  b.Real("py", zeros);  b.Real("pz", zeros);
b.Real("qx", zeros);  b.Real("qy", zeros);  b.Real("qz", zeros);  b.Real("qw", qw);  // qw 全 1
```

后果：静止 pose 正确（bindpose 自洽），但**一摆姿势就散**、动画不能用。这一条我自己能修（从 Transform 的 local TRS 实读，只保留 SMR `m_Bones` 的 105 个真骨），不需要你给东西。

## 5. 缺「脸部 SDF / 高光 / decal」

材质里这些槽现在全喂 `RuriNeutral`：

```
_SDFLightmap(32) / _SDFMask(4) / _EmotionMap(4) / _HighlightMap(4) / _FaceDecalMap(4) / _LineMap(3)
```

`jsspsi_tex` 的 24 张里没有它们，`common_tex` 里也没搜到 jsspsi 专用版本。要「SDF 表情/眼神高光」得另找 bundle。

---

## 一句话总结给我自己

**几何、UV、索引、蒙皮权重、骨名、24 张材质贴图 —— 全部通了。**
剩下三件是**数据缺口**（14 个空材质引用、28 个 LOD mesh、ramp 绑定规则），一件是**我自己的活**（骨架位置）。
