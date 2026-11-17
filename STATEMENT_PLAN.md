# 模型导入层（core.statement.*）实现路线

## 规模

`Kernel/statement.py` 定义了 **21 个数据集**，每个 20~40 列：

```
roots / nodes / meshes / morphs / colliders
skeletons / avatars / materials / textures
clips / audioclips / controllers / animators
timelines / cinemachine / scripts / report / scene_lighting
```

**总列数约 400~600**。这是完整的 AssetRipper 导出层。

## 迭代方式（已验证有效）

每张表按这个循环推进：

```
① 在插件源码里找该表的消费类（如 Node/Mesh/Skeleton/Root）
   → 类的 __init__ 里 row["xxx"] 就是列名和含义
② 在 Hook 里用 AnimeStudio 解析 bundle，构造该表
③ 重开 Blender，点加载看日志
④ KeyError 报缺哪列 → 补 → 重复
```

一轮约 2~5 分钟（含 Blender 重启）。

---

## 第一张表：`core.statement.nodes`

列定义来自 `statement.py:161 class Node`：

| 列 | 类型 | 含义 |
|---|---|---|
| `node` | int | 节点索引 |
| `parent` | int | 父节点索引（-1 = 根） |
| `name` | text | 对象名 |
| `path` | text | 层级路径 |
| `kind` | text | `empty` / `mesh` / `skinned` / `light` / `camera` |
| `active` | int | 是否激活 |
| `active_self` | int | 自身激活状态 |
| `component_enabled` | int | 组件是否启用 |
| `mesh` | text | 关联的 mesh key |
| `skeleton` | text | 关联的 skeleton key |
| `materials` | text | 材质 key，用 `;` 分隔 |
| `anchor` | text | 挂载的骨骼 |
| `px,py,pz` | real | 局部位置 |
| `qx,qy,qz,qw` | real | 局部旋转 |
| `sx,sy,sz` | real | 局部缩放 |
| `light_kind` | int | -1 = 不是灯 |
| `light_r,g,b` | real | 灯色（线性） |
| `light_intensity` | real | 强度 |
| `light_range` / `light_reach` | real | 范围 |
| `light_angle` / `light_inner_angle` | real | 锥角 |
| `tag` | text | Unity tag |
| `shadows` | int | ShadowCastingMode（-1 未声明） |
| `main_light_shadows` / `two_sided_shadows` | int | 阴影标志 |
| `object_parameters` | text | 材质属性覆盖 |
| `collection` | text | 所属集合 |
| `layer` | int | Unity layer |
| `avatar` | text | avatar key |
| `source_object` | text | 源对象标识 |

## 其余表的关键列（已知片段）

- `skeletons`：`key`、`bindposes`（矩阵串）、`bones`（骨骼名列表）
- `meshes`：`key`、`vertices`（float 串）、`normals`、`uv`、`indices`、`sections`、`skin`
- `materials`：`key`、`kind`（m/k/p/s/t/f/c/r/u/n）、`property`、`texture`、`value`
- `avatars`：`key`、`skeleton`、`humanoid`、`bones`
- `roots`：`node`、`name`、`active`

---

## 已具备的能力（基础已打好）

| 能力 | 位置 |
|---|---|
| `.ab` 解析（AnimeStudio 已接入 Hook） | `hook/Ruri.RipperHook` 引用了 AnimeStudio.dll |
| Mesh 顶点/法线/UV/索引/骨骼权重 | `AnimExport` 已验证能取 |
| Transform 层级 | `GameObject` / `Transform` 对象可读 |
| 骨骼哈希 + bindpose | `SINK` 格式已逆（105 骨） |
| ACL 动画 | 462 clip 已验证 |
| 材质/贴图 | `Material` / `Texture2D` 对象可读 |

**结论：数据都能拿到，只是要按插件的列定义逐表填。**

---

## 音频（用户提出的额外需求）

```
Data/Audio/PCK/      9 个 .pck   5.04 GB   enc=0
  init_banks.pck      11.5 MB   Wwise 初始化 bank
  init_stream.pck     10.0 MB
  default_banks.pck   ...       ← 实际音频在热更新包里
```

处理链：

```
.pck → Wwise bank 解析（wwiser / bnkextract）→ .wem/.bnk → vgmstream → .wav
```

缺少的：角色语音/剧情对话在热更新包里，需要 `eihr hotupdate` 下载。

---

## 优先级建议

| 顺序 | 目标 | 依赖 |
|---|---|---|
| 1 | `skeletons` + `roots` + `nodes` | 立刻可做（Transform 层级 + SINK bindpose） |
| 2 | `meshes` | Mesh 数据（AnimeStudio 已验证） |
| 3 | `avatars` | Avatar 对象 |
| 4 | `materials` + `textures` | Material/Texture2D |
| 5 | `clips` | ACL（已验证） |
| 6 | `report` + `scene_lighting` | 占位即可 |
| 7 | 音频链路 | Wwise 工具链 |

**做完 1~6，插件的一键导入就能出模型 + 材质 + 动画。**
