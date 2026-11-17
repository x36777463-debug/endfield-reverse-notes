# Arknights: Endfield — 角色渲染还原

把《明日方舟：终末地》的角色（祀 / `chr_0036_jsspsi`）在 Unity URP 里还原到接近游戏的效果。

![status](https://img.shields.io/badge/status-WIP-orange)

## 这个仓库是什么

不是工具，是**一份可复现的记录**：解包流程、抓帧取参数、着色器移植、材质配置，以及一路踩过的坑。

适合想了解「游戏角色渲染怎么还原」的人，也适合以后的自己回来看。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/项目总览.md](docs/项目总览.md) | 整体脉络：做了什么、得到什么结论、踩了哪些坑 |
| [docs/终末地角色渲染还原.md](docs/终末地角色渲染还原.md) | 技术细节：CP 参数、着色器结构、纹理编码、复现步骤 |

## 快速了解几个关键点

**1. 光照方向不是场景光**

```glsl
adjustedLightDir = lerp(mainLightDir, CharacterLightVector(), CP1.w);
```

`CP1.w = 1` 时场景主光被完全忽略——角色永远用「角色光」，所以转场景灯没反应。

**2. 法线贴图不是 Unity 的编码**

```hlsl
x = R * A * 2 - 1;
y = G * 2 - 1;
```

必须把 Texture Type 设成 **Default** 并关闭 sRGB，否则 Unity 会做 DXT5nm 重编码，把数据破坏掉。

**3. 头发法线是双法线**

```
RG → 常规法线（块面状，发尾用）
BA → 球形法线（平滑，让高光连成"天使环"）
```

同样需要 Default 导入，否则 BA 通道会被丢弃。

**4. 反作弊拦内存，但不拦 GPU**

ACE 会挡 `ReadProcessMemory`，但 RenderDoc 拦的是图形 API 调用，走 D3D11 后端可以正常抓帧。

## 环境

```
Unity           2022.3.62f3c1（游戏是 2021.3，重建时版本不同）
管线             URP 14（自定义 ScriptableRendererFeature 做后处理）
抓帧             RenderDoc + BreadMCP（stdio JSON-RPC）
解包             VFS (ChaCha20) → bundle → 序列化对象
```

## 使用前提

仓库**只含源码**（着色器、材质、脚本、场景、文档）。

clone 之后需要自己准备：

```
Assets/FBX/          角色 FBX（带骨骼）
Assets/other tex/    贴图
```

否则场景里所有模型和贴图引用都会显示 `missing`。

## 当前进度

| 部分 | 状态 |
|---|---|
| 骨骼 / 蒙皮 | ✅ 原始 FBX |
| 材质分流 `_CharaPartID` | ✅ |
| 角色参数 CP0~CP16（68 个 float） | ✅ 抓帧真值 |
| 光照 / SDF / SSS / 清漆 / 描边 | ✅ |
| Kajiya-Kay 各向异性 | ✅ |
| 环境反射 | ⚠️ 用游戏天空贴图烘焙近似 |
| 后处理 | ⚠️ 3 项，游戏是 25 组件链 |
| VFX 分支 | ❌ 未移植 |

整体观感约到游戏的 85%。

## 版权

代码与文档采用 MIT。**游戏原始资产（模型、贴图、着色器二进制、抓帧文件）版权归原厂商所有，不在本仓库中，也不应分发。**
