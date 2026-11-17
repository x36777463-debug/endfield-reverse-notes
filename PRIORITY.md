# 优先级与"先不弄"清单（2026/11/18 03:xx）

> 用户指示：**特效与特殊物体已隐藏，这些先不着急弄，只要角色本体。**
> 会话快照：`D:\ef\work_char_only.blend`

---

## 一、现在可见的（= 角色本体，16 件，全部 LOD0）

```
S_actor_jsspsi_body_01_lod0        S_actor_jsspsi_face_01_lod0
S_actor_jsspsi_brow_01_lod0        S_actor_jsspsi_hair_01_lod0
S_actor_jsspsi_iris_01_lod0        S_actor_jsspsi_eyeshadow_01_lod0
S_actor_jsspsi_hairshadow_01_lod0
S_actor_jsspsi_cloth_01_lod0 … _09_lod0    （9 件布料）
```

配套状态：

| 项 | 值 |
|---|---|
| 骨架 | 505 骨（各 SMR `m_Bones` 并集），rest 由 bindpose 反算，pose 可用 |
| 顶点组 | body 105 / cloth_01 159 / hair 37 / face 61 / brow 36 |
| 材质槽 | 每个 LOD0 都有材质，贴图按材质自带 guid 解析 |
| 贴图目录 | 150 PNG + 150 meta |
| 灯光 | Unity `备份.unity` 真值：方向光 (1,0.95,1)×0.6 + 环境 0.15 灰 |
| ramp 采样 | Point / Clamp / Non-Color（`_DiffRampMap` `_SpecRampMap` `_ShadowLutTex`） |

---

## 二、已隐藏、先不弄的（35 件）

| 组 | 数量 | 说明 |
|---|---|---|
| `S_actor_jsspsi_vfxpart_01…07_lod0` | 7 | 角色身上的特效片（`M_fx_jsspsi_toppotential_01_1…12`） |
| `S_item_effect_inkbiter_01/02_lod0…3` | 8 | 墨鬼特效（`M_item_effect_inkbiter_01/02/03`） |
| `S_item_widget_inkbrush_01/02_lod0…3` | 8 | 画笔挂件 |
| `S_item_widget_jsspsi_lod0…3` + `_vfxpart_01_lod0…3` | 8 | 画卷道具 |
| `S_item_widget_jsspsi_03_lod0…3` | 4 | 另一件挂件 |

以及**所有 LOD1–3**（21 件，和 LOD0 重叠，不参与出图）。

**这些的贴图/材质是齐的**（fx 图集 17 张 + 道具 4 张 + 材质已解），只是模板把 VFX 当成 `CharacterNPR` 处理（`M_fx_*` 的 `_MainTex`/`_MaskTex` 槽模板不认），所以显示成白块。
真要修得单独走 `ruri_effect_uber_endfield` 模板——**等你说了再做**。

---

## 三、当前真实缺口（按优先级）

### P0 — 阴影硬边色阶（验收第 4 条）

现状：平滑。两个原因都是数据/契约层面的：

1. **CP0~CP16 进不去模板**
   我把抓帧真值注进了 `YamlNodes` 的 `object_parameters`，导入日志明确回：
   ```
   per-draw value no shading stack reads x51: CP0
   per-draw value no shading stack reads x51: CP1
   ```
   模板的 per-draw 属性名是 `punity_Float4x5_ParamN` 那一套，没有 `CP0..CP16`。

2. **`ssShadowMask.y`（角色阴影图集）资产层不存在** —— 运行时 RT，只能抓帧或自烘。

**方案 B（建议）**：给角色 10 个材质自己搭 `NPR_ShadowStep` 节点组，按 GLSL 1595–1620 逐行：
```
nprNdotL  = saturate(dot(n, CP6.xyz) + CP7.x) * CP7.y + CP7.z
shadAmb   = nprNdotL * (shadowStr*(1-ambCol) + ambCol)
darkBright= lerp(min(lerp(0.65,1,ambInt),1.5), clamp(ambInt,1.25,1.75), CP1.x)
combWeight= saturate(shadowA + rampA)      ← rampA = _DiffRampMap.a
rampTinted= shadowBlended * (rampCol*chroma + chromaInv)
```
不依赖模板，量化档位用 ColorRamp CONSTANT。

### P1 — 描边（验收第 5 条）

材质里 `_EnableOutline: 1`、`_OutlineWidth`（body 0.441 / face 0.5 / cloth 0.5）、`_OutlineMask` 都齐。
模板有没有独立描边 pass 还没验（`Shader关系全图.md` 说描边是"材质级 + `_OutlineMask` 遮罩"，不是删掉）。

### P2 — 脸 SDF

`female_face_01/02/03_SDF` 已进 texture（150 张里），GLSL 1835 行的 `sdfS` 公式已抄。
但需要 `faceRight/faceUp/faceForward` 三个脸部轴，得从脸的 UV/切线推。工作量中等。

### P3 — 以上之外都不做

- fx/道具的 VFX 模板
- LOD1–3
- 后处理（Bloom → Tonemap → Sharpen）
- 自动曝光

---

## 四、下次接手的起手动作

```powershell
# 1. 起 Blender + socket 桥
Start-Process 'G:\blednder5.3\blender.exe' -ArgumentList '--python','D:\ef\ruri_bridge.py'
# 2. 直接发脚本（bcli 是 socket 客户端）
python D:\ef\bcli.py -f <你的脚本>.py
```

工程侧：

```
hook 源码   F:\桌面\3\endfield-re\hook\Ruri.RipperHook\BlenderBridge\
            已改：YamlAsset.cs（hex/索引/通道/skin/bindpose/sections/SMR/贴图）
                  Statement.cs（YamlSkeletons 用 bindpose、YamlMeshes sections、YamlTextures、CP 注入）
            备份：*.bak_beforehexfix / *.bak_beforeskeleton
部署目标    D:\RuriHookBin\Ruri.RipperHook.dll（改完必须重启 Blender 才生效）
产物        F:\桌面\3\endfield-re\yaml\out\chr_0036_jsspsi（6 prefab / 397 mesh / 424 mat / 150 texture）
```
