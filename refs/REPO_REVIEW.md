# 两个私有仓库看完了 —— 缺的那一项确认了，我把它补上

## 一、仓库里已经有的（我核对过，和资产数据一致）

| 你们的东西 | 我的资产侧核对结果 |
|---|---|
| `SampleSkinLut`：32×32×32 打包成 **1024×32 strip**，`bSlice*1/32`，`(r*31+0.5)/1024` | ✅ 我导出的 `T_actor_common_*_lut_D.png` 就是 **1024×32**（32 片 32×32），完全对得上 |
| `_SpecRampMap` 用 `float2(strand1, edgeFade²)` 取 2D UV | ✅ `T_actor_jsspsi_hair_01_RS.png` 是 **256×256**，RGB 双轴满变、**A 恒 255** —— 所以强度确实只能乘 `_Specular`，你们注释里那句是对的 |
| `_DiffRampMap` 当一维 `rampInput` 用 | ✅ `*_RD` 是 **256×1**，alpha 平滑 → 不可能产生硬边 |
| SDF：`sdfValue = s.x + s.y`、`s.z` 当方向法线 | ✅ `female_face_0X_SDF` 是 **1024² 单张连续图**（不是 tile 图集），4 通道全满变；**01/02/03 三张逐像素完全相同**，所以选哪张都一样 |
| `BaseShader.shader:56` 注释：*"ssShadowMask.y — per-object shadow atlas, an input we do not have"* | ✅ 这就是唯一真正缺的输入。资产包里没有（索引 0 命中），抓帧里 6144×4096 R16 容器**全 0**（角色阴影 pass 没在这些帧跑） |

`CP_PARAMS.md` 里 CP0~CP16 那 17 个 `_CharacterParams` 是材质侧真值，和阴影图集是两回事 —— 两套都要，不冲突。

## 二、我补上「那一项」：三样东西

### 1. 同机位的真值 mask（先用来验证）

```
F:\桌面\3\endfield-re\yaml\rdc_tex\ssmask_G.png     ← ssShadowMask 的 y 通道
```
17:42 那帧的角色阴影屏幕空间结果，**二值硬切**、黑区 1.03%。把它当 `_ShadowAtlasY`（贴图版）先跑一遍，能立刻验证你们 cel 项和 `shadowB = min(min(mask.y, baseAlpha), rampA)` 这条链路对不对。

### 2. 自烘图集的接口（`CharShadowAtlas.hlslinc`）

照游戏 t41 那段一比一移植：
```
_CharShadowAtlasParams  xy=tile 原点, zw=tile 尺寸
_CharShadowBiases       x=depth bias, y=normal bias
_CharShadowLightDir     xyz=指向灯
_CharShadowWorldToShadow
ndl = 1 - clamp(dot(N, L), 0, 0.9);  p = pos - L*(ndl*bias.x) + N*(ndl*bias.y);
uv = w2s(p) → tile 内；depth 比较 → 0/1
```
接进去就是替换 `_ShadowAtlasY` 那一个常数，`shadowA / shadowB` 公式不用改。

### 3. 烘图集的脚本（`CharShadowAtlasBaker.cs`）

正交相机按灯方向渲角色线性深度到 2048² 的 R16 图集（4×4 tile，512²/格），烘完自动 `SetTexture/SetMatrix` 给材质。约定写死在文件头：**R = 线性深度 0..1，0=near，1=far，背景=1**。

## 三、为什么必须自烘（再钉一次证据）

`rdc_scan9.py` 对三帧逐张取数据算非零比例：

```
6144x4096 R16_TYPELESS   nonZero 0.000 / 0.000 / 0.000
4096x2048 R16_TYPELESS   nonZero 0.000
```
容器分配了、内容全 0 —— 角色阴影 pass 在菜单/加载帧里不跑。要游戏原版图集只能**重抓一个「角色特写 + 阴影 pass」帧**；否则自烘（上面第 3 条）就行，反正接口一致，以后能换。

## 四、建议的落地顺序

1. 把 `ssmask_G.png` 当 `_ShadowAtlasY` 贴图跑一遍 → 确认硬边形状对不对
2. 换 `CharShadowAtlas.hlslinc` 的 `SampleCharShadowMask()` + `CharShadowAtlasBaker` 烘自己的一版 → 任意机位都有硬边
3. eyeshadow / hair spec ramp 按上一轮给的改（`_M` 只取 R、`_RS` 乘 `_Specular`）
4. 剩下的 `_ShadowLutTex` 用 `T_actor_common_{body,cloth,femaleskincolor0X}_lut_D`（1024×32，和你们 `SampleSkinLut` 一致）

## 五、文件

```
F:\桌面\3\endfield-re\refs\
  CharShadowAtlas.hlslinc      ← 直接 include 进 BaseShader.shader
  CharShadowAtlasBaker.cs      ← 挂 Unity 上烘图集
  cr-BaseShader.shader / cr-NPR_FaceShader.shader   （从仓库拉的原文，离线对照用）
  rev-CP_PARAMS.md / rev-Statement.cs / rev-STATEMENT_SCHEMA.txt / rev-README.md
```
