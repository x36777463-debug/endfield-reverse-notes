# Hook 实现进度

## 状态：浏览层 100% 可用

```
[RuriRipper] Endfield 1.6.3 · Unity 2021.3.34f5 · Endfield_1.6.3
[RuriRipper] Cabmap built: 418339 CABs.
```

目录树、文件列表、搜索、排序全部工作。

## 已实现的接口（22 个方法，全部对齐插件契约）

| 分类 | 方法 |
|---|---|
| 运行时 | `SetLocale` `LoadDeclaredModules` `ListDecoders` |
| 探测 | `ReadInstall` `ResolveDecoder` `SetSourceOptions` |
| 会话 | `Initialize` `OpenInstall` `UseInstall` `CloseInstall` `RenameInstall` |
| cabmap | `BuildCabMap` `LoadCabMap` `LoadInstallCabMap` `GetInstallMap` `GetInstallOptions` |
| 表 | `GameDataTable` `GameDataBlob` `OpenHostTable` `SearchDataTable` `OpenView` `ReleaseStatement` |

## 已实现的数据集

| ID | 状态 |
|---|---|
| `core.rows`（11 列） | ✅ |
| `core.installs` / `core.datasets` | ✅ |
| `core.folders.children` / `.exists` / `.of` / `.files` | ✅ |
| `core.rows.order` / `core.select` | ✅ |
| 其余 | 返回空表（不崩） |

## 踩过的坑（全部来自读插件源码）

| 现象 | 真因 |
|---|---|
| `Ruri.RipperHook.CLI.runtimeconfig.json not found` | 插件用 **CLI 的** runtimeconfig 启动 CoreCLR，文件名写死（`pythonnet_bridge.py:80`） |
| `Decoder unknown` | 契约是 **22 个方法**不是 16 个，缺 `ResolveDecoder` / `SetSourceOptions` |
| `No install identity` | **`is_project` 必须返回 `"1"`**，插件用 `== "1"` 硬比较，`"True"` 不算（`pythonnet_bridge.py:405`） |
| `TypeError: integer expected` | `PinnedTable.Addresses` 必须是 **`long[]`**，`IntPtr[]` 到 Python 不是 int（`column_table.py:53`） |
| `KeyError: 'cab'` / `'container'` | `core.rows` 需要 **11 列**：name, path, folder, cab, source, type, container, type_names, deps, size, shaded |
| `dataset not implemented: core.folders.of` | 目录树需要 4 个 folders 数据集 |

**核心教训**：闭源 Hook 的契约里，字符串字面值也是契约的一部分。

## 剩余工作

### 需要实现的 endfield 数据集：59 个

主要分组：asset（模型）、character（角色/动画）、morph（表情）、roster（文本）、scene（场景）、story（剧情）、ui。

### 唯一的硬门槛：`.ab` 容器解析

| 数据集 | 依赖 | 难度 |
|---|---|---|
| `endfield.asset.model` / `.named` / `.part` | `.ab` 容器 | ★★★★★ |
| `endfield.character.animations` | `.ab` + ACL | ★★（ACL 2.1.0 算法已验证：462 clip 解压成功） |
| `endfield.character.model_assets` | `.ab` + SINK 骨架 | ★★★ |
| `endfield.roster.language` | USPC 字符串池 | ★★★ |

### 两条路

**A. 把 AnimeStudio 包进 Hook**
```csharp
var mgr = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), Silent = true };
mgr.LoadFiles(bundlePath);
foreach (var info in sf.m_Objects)
    if (info.classID == (int)ClassIDType.AnimationClip) { ... }
```
- 优点：立刻可用，AnimeStudio 已验证能解析终末地 bundle
- 代价：Hook 目标框架要从 net8.0 升到 **net9.0**（AnimeStudio.dll 是 net9.0）
- 依赖：`AnimeStudio.dll` + `AnimeStudio.Endfield.dll`（877 KB）

**B. 自己逆 `.ab` 3.x 容器**
- 已失败过一次：A2 文档自校验公式（1.6.4）对 1.6.3 不成立，8 样本 × 偏移 0~200 全试 + 变体常数 K=1..31 全试，命中 0
- 优点：完全独立
- 代价：工期不确定

## 结论

浏览层已完成，可以当作"资源浏览器"用。
模型/动画导入需要先解决 `.ab` 容器 —— 推荐方案 A。