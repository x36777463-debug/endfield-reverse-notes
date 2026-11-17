# 终末地角色渲染还原笔记（祀 / chr_0036_jsspsi）

> 记录一次完整的「游戏内角色 → Unity 可渲染资产」的还原过程：解包、抓帧、着色器移植、材质对齐、踩坑。
> 目标不是做工具，而是把**每一步为什么这么做**留下来，方便以后复用。

---

## 0. 最终成果

| 项 | 状态 |
|---|---|
| 模型 / 骨骼 / 蒙皮 | ✅ 原始 FBX，每部件骨骼数对齐（105 / 159 / 32 / 31 …） |
| 材质分流 | ✅ `_CharaPartID` 五类与游戏一致 |
| 角色参数 `CP0~CP16`（68 个 float） | ✅ 从抓帧取得真值 |
| 着色模型 | ✅ Kajiya-Kay 各向异性 / SDF 脸 / SSS / 清漆 / 描边 |
| 环境反射 | ⚠️ 用游戏天空贴图烘焙 cubemap（非探针原值） |
| 后处理 | ⚠️ Bloom → Tonemap → Sharpen 三项近似（游戏是 25 组件链） |

---

## 1. 目标与约束

**目标**：把游戏里的角色在 Unity 里渲染到「接近游戏」的程度，用于离线出图 / 训练素材。

**约束**（决定了后面的技术选型）：

1. 游戏是 Unity 2021.3 + 自定义 HGRP 管线，着色器是**单个 uber shader**，靠 `_CharaPartID` 分流
2. 有 ACE 反作弊：**读写进程内存被拦**（`ReadProcessMemory` 直接失败），连命令行和模块列表都拿不到
3. 因此「运行时拦参数」这条路走不通 → 必须从**离线资产 + GPU 抓帧**两条路取数据

---

## 2. 数据来源：VFS 解包

### 2.1 数据目录结构

```
<游戏目录>/Endfield_Data/StreamingAssets/VFS
```

VFS 是分块加密容器，用 ChaCha20 加密，需要先解出 bundle（`.ab`），再解析 bundle 里的 Unity 序列化对象。

### 2.2 解包产物

```
D:\ef\
  acl_ui\            动画：track2bone.json / track2path / values.f32 / times.f32
  jsspsi\...\models\ 网格：*.Mesh.json（含 m_BindPose / m_Skin / m_BoneNameHashes）
  dxbc4\s1..s6.named.hlsl  着色器反汇编
  initial_orig\...\characternpr\*.shader.raw   原始 shader 文本
  ruri_repo\...\Ruri_Endfield_Uber.glsl        社区移植的 GLSL 版（关键参考资料）
```

### 2.3 一个容易踩的点

`m_BindPose` 的矩阵字段命名是**列主序**：

```
M30 / M31 / M32 存平移
M03 / M13 / M23 全是 0
```

所以构造矩阵后必须转置，否则骨骼位置全错。验证方法：转置后髋骨 z≈0.946、头 z≈1.470、脚 z≈0.039，构成一个正常人形。

---

## 3. ACE 与 GPU 抓帧

### 3.1 为什么不能读内存

ACE 会拦：

- `ReadProcessMemory` / `WriteProcessMemory`
- 进程模块枚举
- 命令行读取

所以「挂个 DLL 读 cbuffer」这条路不可行。

### 3.2 可行的路：GPU 抓帧

用 RenderDoc（**必须 D3D11 后端**，Vulkan 层会被 ACE 拦）：

```
抓帧产物：F:\ef_capture\rdc\*.rdc   （GraphicsAPI = D3D11）
```

抓帧能拿到：

- 每个 draw call 的 shader 与 cbuffer 常量
- 绑定的纹理与采样器
- 完整管线状态

通过 MCP（BreadMCP）以 stdio JSON-RPC 方式访问正在运行的 RenderDoc GUI，避免 `renderdoc.pyd` 的 Python ABI 不匹配问题（它编译给 Python 3.6，用 3.12 导入会静默崩溃）。

### 3.3 抓帧里踩过的坑

| 现象 | 原因 |
|---|---|
| `open_capture` 超时 | GUI 的 Bread AI 桥接没启动，需手动点 Tools → Bread AI |
| `get_event_buffer_data` 报 `Input should be a valid string` | `resource_id` 必须传**字符串**，传 int 会校验失败 |
| 过滤 `actionKind == "draw"` 什么都拿不到 | 实际值是 `"graphics"` |
| `get_bound_textures` 返回空 | 部分事件的绑定信息未被完整记录 |
| 171 张纹理里 0 个 cubemap | `unity_SpecCube0` 是引擎内部资源，未进入捕获列表 |

---

## 4. 角色参数 CP0~CP16（68 个 float）

### 4.1 是什么

uber shader 里 17 个 `float4` 常量，游戏**每帧写入**，携带角色光照、肤色、边缘光、脸 SDF 等全部运行时配置。

### 4.2 怎么定位

三条独立证据互相印证：

1. **类型树**：材质里有 `_CharacterParams0..16` 共 17 个 vec4
2. **魔数 `4.371139e-08`**：这是 `sin(π)` 的浮点残差，游戏用四元数算光照方向时会出现，可作为定位特征
3. **DXBC 反汇编**：`_CharacterParams` 的访问索引为 `0,1,2,5,6,7,8,9,10,11,12,13,15`

### 4.3 提取结果（五帧特征一致）

```
CP0  (1, 1.1, 0.5, 1)
CP1  (0, 1, 0, 1)
CP2  (0.849, 0.896, 1.151, 1)
CP3  (1.260, 0.740, 0.740, 1)
CP4  (1, ~0.9, ~0.9, 1)        ← 会变
CP5  (1, 1, 1, 1)
CP6  (0, 1, 4.371139e-08, 0)
CP7  (0.15, 1.5, 0.5, 0)
CP8  (0, 0, 0, 1)
CP9  (0, −1, 0, 0.4)
CP10 (0, 0, 2.25, −100)
CP11 (−0.353, 0.423, 0.835, −0.1)  ← 会变
CP12 (1, 1, 1, 0)
CP13 (0, 0, 0, 1)
CP14 (0, 0, 0, 1)
CP15 (0, 0.001, −1, 0)
CP16 (0, 1, 0, 0)
```

抓帧里 CP 起始于 **float4 索引 110**（`c110 + i`）。

### 4.4 提取脚本

`tools/extract_cp_from_rdc.py`

```bash
python extract_cp_from_rdc.py <capture.rdc> [--eid N] [--scan N] [--out DIR]
```

原理：在常量缓冲区里搜索魔数 `4.371139e-08`，命中点向前回溯定位 CP0。

---

## 5. 着色器结构

### 5.1 单一 uber shader，九个分支

```
_CharaPartID
  0  Standard   布料、配件、金属
  1  Face       脸（SDF 光照 + 椭圆高光）
  2  Eyes       眼（matcap + 视差）
  3  Hair       头发（Kajiya-Kay）
  4  Fur        毛皮（壳层）
  5  Brow       眉
  6  VFX        特效
  7  OverlayShadow
  8  LiquidAg
```

### 5.2 关键：光照方向不是场景光

```glsl
// src 1369
adjustedLightDir = lerp(mainLightDir, CharacterLightVector(), _CharacterParams1.w);
```

`CP1.w = 1` 时**完全使用角色光方向**，场景主光怎么转都不影响角色 —— 这是「角色永远打得好光」的机制。

```glsl
// src 1353-1365
vec3 CharacterLightVector() {
    if (_RuriCharacterLightFollow.x < 0.5)
        return _CharacterParams11.xyz;          // 固定方向
    // 否则跟随相机：
    float pitch = max(_RuriCharacterLightFollow.y, -asin(forward.y) * 57.29578);
    float yaw   = atan2(forward.x, forward.z) * 57.29578 + _RuriCharacterLightFollow.z;
    ...
}
```

**推论**：调试时光转 Key Light 没用，要么改 CP11，要么把 `_RuriCharacterLightFollow.x` 设 1。

### 5.3 头发：Kajiya-Kay（天使环）

```glsl
float3 shiftedT = normalize(N * shift + bitangent);   // ShiftTangent：做 W 型高光
float3 H = normalize(L + V);
float sinTH = sqrt(1 - dot(shiftedT, H)²);
float dirAtten = smoothstep(-1, 0, dot(shiftedT, H));
spec = dirAtten * pow(sinTH, exponent);
```

**关键补充**：头发的法线贴图是**四通道双法线**：

```
RG → 常规法线（块面状，发尾/辫子用）
BA → 球形法线（平滑，让高光连成环 = 天使环）
```

> ⚠️ Unity 把这张图当 Normal map 导入时会做 DXT5nm 重编码（R 恒为 1，只保留 G/A），**球形法线在导入阶段就丢了**。
> 必须把 Texture Type 改成 **Default**（关 sRGB）才能拿到原始 RGBA。

### 5.4 发透（次表面散射）

```glsl
float brightT = saturate((0.1 - diffColorLum) * 16.666);
float brightnessGate = smoothstep(brightT);
```

**只有深色头发才透光**。浅色发代入后 `brightnessGate = 0`，效果恒为 0 —— 这是设计，不是 bug。

### 5.5 描边

用几何外扩 + `clip()` 二值裁剪。放大后必然有阶梯，改用 `AlphaToMask On` + 平滑 alpha 让 MSAA 做部分覆盖：

```hlsl
AlphaToMask On
float a = saturate((mask - threshold) * 8.0 + 0.5);
return half4(_OutlineColor.rgb, _OutlineColor.a * a);
```

---

## 6. 纹理编码（容易搞错的地方）

| 贴图 | 编码 |
|---|---|
| 法线 | **`x = R * A * 2 − 1`，`y = G * 2 − 1`**（不是 Unity 的 DXT5nm/AG） |
| `_MetallicGlossMap` | R = Metallic，G = SpecularLevel，B = Occlusion，A = Smoothness |
| 头发法线 | RG = 常规法线，BA = 球形法线（需 Default 导入） |

---

## 7. 材质与槽位

`_CharaPartID` 决定着色分支，必须逐材质设对：

| 材质 | `_CharaPartID` |
|---|---|
| SkinMat | 0 |
| FaceMat / Face / brow / eyeshadow | 1 |
| Eye | **2** |
| HairMat | **3** |
| Cloth1 / Cloth2 / Cloth1 Alpha | 0 |

**踩过的坑**：新建材质时 `_CharaPartID` 默认是 0，导致眼睛和脸走通用分支，虹膜变成红蓝色块。

---

## 8. 骨骼与蒙皮

### 8.1 从几何数据生成绑定姿势

```python
# tools/skin_bake.py
v_out = Σ w_i · (boneWorldPosed_i · bindpose_i) · v_in
```

`--bind` 只输出绑定姿势。

### 8.2 骨骼层级

`track2path` 给了 105 根骨骼的路径，可推出父子关系（单根 `Bip001_Pelvis`）。
`m_BoneNameHashes` 用标准哈希（crc32 / fnv1a / h = h*31 + c）**全部 0 命中**，无法反解成名字 —— 但也不需要，索引已用几何位置验证过。

### 8.3 更好的路：直接用 FBX

解包工具（AnimeStudio 等）能导出**带骨骼、蒙皮、层级、材质名**的 FBX。导入 Unity 后自动生成 SkinnedMeshRenderer + Avatar，上面所有手工步骤全部不需要。

**这是本项目最终采用的方式。**

---

## 9. 踩坑记录（按严重程度）

### 9.1 编辑器资源 ID 溢出（犯过 3 次）

```
Resource ID out of range in GetResource: 1063746 (max is 1048575)
```

Unity 编辑器的运行时资源 ID 是 20 位、单调递增、**同一会话内不回收**。
在编辑器里反复 `new GameObject()` / `new Mesh()` / `Instantiate()` 会耗尽它，表现为**场景视图黑屏 + 控制台刷屏**，只能重启。

**规则**：优先只读（读材质 / 读 bounds）；必须创建时一轮只建一次，建完 `DestroyImmediate`。

### 9.2 每帧重建 RenderTexture（后处理 feature）

```csharp
// 错误写法：尺寸差 1 像素就重建
if (rt == null || rt.width != w || rt.height != h) { rt.Release(); rt = new RenderTexture(...); }
```

开了 MSAA 后 descriptor 每帧抖动 → 每帧新建 RT → 资源 ID 泄漏。

**修法**：加尺寸阈值（>8 像素才重建），并在重建前 `DestroyImmediate`。

### 9.3 还原备份不验证内容（犯过 2 次）

用 `.bak`（两个月前）还原 → 退回旧的分体 shader 配置，`_AlbedoMap` 全空。
用 `.expbak`（中途快照）还原 → albedo 依然是空的。

**规则**：还原前先只读打印关键槽位（albedo / matcap / partID），确认非空再覆盖。

### 9.4 按名字猜映射（犯过 3 次）

- 猜 `M_fx_` 前缀 = 特效件 → 错
- 猜 `cloth_05~09` = 白色翅片 → 错
- 猜身体该用 `_CharaPartID = 1` → 错（实际是 0）

**规则**：先用只读数据列出实际情况（网格名 / 材质名 / 包围盒 / partID），再决定怎么改。

### 9.5 相机手填坐标（犯过 2 次）

拍到空地、拍到背面。

**规则**：必须用 `Renderer.bounds` 自动算机位。

### 9.6 判断「成功」不看具体部件

曾把「没有手臂」的图说成成功（手臂被衣服盖住）。

**规则**：逐件验证；先单独验证白模几何，再叠材质。

---

## 10. 复现步骤

```
1. 解包 VFS → 得到 bundle
2. 用 AnimeStudio（或同类工具）导出角色 FBX（--game ArknightsEndfieldCB3）
3. Unity 导入 FBX → 自动得到 SkinnedMeshRenderer + 骨骼
4. 只保留 lod0；关闭 shadowProxy / vfxpart / hairshadow / eyeshadow
5. 按材质名映射到自己的材质，逐个设对 _CharaPartID
6. 写入 CP0~CP16 真值
7. 绑定贴图（按槽位映射表）
8. 法线贴图 Texture Type 设 Default（关 sRGB），保持原始 RGBA
9. URP: MSAA 4x + SMAA High + HDR + Depth
10. 环境反射：用游戏天空贴图烘 cubemap 挂 RenderSettings.customReflectionTexture
```

---

## 11. 未完成 / 已知差距

| 项 | 说明 |
|---|---|
| 环境反射真值 | 抓帧里没有 cubemap（引擎内部资源），现用天空贴图烘焙近似 |
| 后处理链 | 只有 Bloom/Tonemap/Sharpen，游戏是 25 组件 |
| 屏幕空间阴影 | 用常量近似 |
| `Endfield_VFX` 分支 | 未移植，特效件只能关闭 |
| POM 视差 | 未做 |
| 表情 / 高光贴图 | 数据本身为空（高光贴图 99.99% 黑） |
| 眼影 | 游戏资产里没有对应材质 |

---

## 12. 参考

- `RuriRipperImporter` 的 `Ruri_Endfield_Uber.glsl`（社区移植版，3277 行，本项目的对照基准）
- Kajiya & Kay, *Rendering Fur with Three Dimensional Textures*, SIGGRAPH '89
- 终末地角色渲染分析（社区文章）：皮肤 / 脸部 SDF / 眼睛 / 头发 / 自阴影五部分

---

## 13. 版权与分发

本文档只记录**方法与结论**。游戏原始资产（模型、贴图、着色器二进制、抓帧文件）版权归原厂商所有，**不要随仓库分发**。
公开仓库建议只包含：着色器源码、工具脚本、参数表、文档。

