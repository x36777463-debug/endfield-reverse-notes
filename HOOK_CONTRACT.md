# RipperBlenderBridge 接口契约（从开源插件反推）

> 来源：`RuriRipperImporter/Kernel/bridge/pythonnet_bridge.py` + `column_table.py`
> 这份契约是**插件实际调用的全部**，照着实现就能替换掉闭源的 `Ruri.RipperHook`。

---

## 一、加载机制

```python
# pythonnet_bridge.py:319-352
clr.AddReference("Ruri.RipperHook.dll")
assembly = AppDomain.CurrentDomain.GetAssemblies() 里找 "Ruri.RipperHook"
bridge_type = assembly.GetType("Ruri.RipperHook.BlenderBridge.RipperBlenderBridge")

# 必须存在的静态成员：
bridge_type.LoadDeclaredModules()     # 加载 Modules/*.module
bridge_type.SetLocale(locale)
```

**关键要求**：

| 项 | 要求 |
|---|---|
| 程序集名 | **`Ruri.RipperHook`**（严格相等） |
| 类型全名 | **`Ruri.RipperHook.BlenderBridge.RipperBlenderBridge`** |
| 类型形态 | **静态类**（通过 `_StaticTypeProxy` 调静态方法） |
| 同目录文件 | `Ruri.RipperHook.runtimeconfig.json`（CoreCLR 启动必需） |
| DLL 依赖 | 同目录下所有依赖必须齐全，否则 `GetExportedTypes()` 静默失败 |

```python
# pythonnet_bridge.py:309-312
dll_dir, runtime_config = _runtime_config_path()
if not os.path.isfile(runtime_config):
    raise RuntimeError(f"Missing runtimeconfig.json next to the DLL: {runtime_config}")
```

---

## 二、全部方法签名

### 2.1 运行时 / 解码器

```csharp
static void   SetLocale(string locale);
static void   LoadDeclaredModules();
static string[] ListDecoders();
//   扁平数组，每 3 个一组：[product, version, engine_version, ...]
//   同一 product 内新版本在前
```

### 2.2 安装探测（无需 decoder）

```csharp
static string[] ReadInstall(string game_root);
//   扁平数组，每 7 个一组：
//   [data_folder, company, product, game_version, engine_version, engine, is_project]
//   is_project 为 "True"/"False"
```

### 2.3 会话 / 解码器激活

```csharp
static void Initialize(string decoder_id, string game_root);
//   ApplyHooks：对当前激活的 hook 集合做 diff，只开关差量（幂等、可重复调）
```

### 2.4 cabmap（核心）

```csharp
static int    BuildCabMap(string game_root, string out_path);
//   扫描 game_root 并写出 cabmap 文件，返回 0 表示成功

static CabMapHandle LoadCabMap(string cab_map_path);
//   加载已有 cabmap，返回不透明句柄（纯值对象，可同时持有多个）
```

### 2.5 多安装管理

```csharp
static void OpenInstall(string key, string root, string decoder, string[] options);
//   options 是扁平的 [k1,v1,k2,v2,...]
static void UseInstall(string key);
static void CloseInstall(string key);
static void RenameInstall(string old_key, string new_key);
static CabMapHandle GetInstallMap(string key);
static string[]      GetInstallOptions(string key);   // 扁平 [k,v,...]
static CabMapHandle  LoadInstallCabMap(string key, string cab_map_path);
```

### 2.6 表格 / 数据集

```csharp
static byte[] SearchDataTable(string handle, string query, string[] rules);
//   返回 int32 小端行号数组

static string OpenHostTable(string handle, string[] columns, int[] roles, string[] flat_rows);
//   把本侧组装的行发布成可搜表；返回 handle 字符串
//   flat_rows 是逐行逐列的扁平文本；列名带尾随 '#' 的解析回数字
//   roles 可为 null

static PinnedTable GameDataTable(CabMapHandle map, string dataset_id,
                                 string[] named_args, CancellationToken token);
//   named_args 是扁平的 [k1,v1,k2,v2,...]
//   返回 pinned 结构（见第三节）

static byte[] GameDataBlob(CabMapHandle map, string dataset_id,
                          string[] named_args, byte[] payload, CancellationToken token);

static View OpenView(string handle, string facet, string query, string[] rules,
                    string note, bool shipped_only, string sort_column,
                    int sort_direction, int window, bool ordered,
                    string label_column, string group_column);

static void ReleaseStatement(CabMapHandle map, string[] named_args);
```

---

## 三、PinnedTable（跨语言零拷贝表）

`column_table.ColumnTable.__init__` 逐字段读取，**字段名必须完全一致**：

```csharp
public sealed class PinnedTable : IDisposable
{
    public object   Handle    { get; }   // 任意对象，取其 ToString() 作表句柄
    public string   Name      { get; }   // 表名，错误信息里用
    public int      RowCount  { get; }

    public string[] Names     { get; }   // 列名
    public string[] Titles    { get; }   // 列显示标题
    public int[]    Roles     { get; }   // 列角色位掩码（见 3.1）
    public string[] Kinds     { get; }   // 列类型（见 3.2）

    // 每列 2 项：[数据地址, 偏移表地址]
    public IntPtr[] Addresses { get; }
    // 每列 2 项：[数据字节数, 偏移表字节数]
    public int[]    Lengths   { get; }

    public void Dispose();               // 解除 pin
}
```

### 3.1 ColumnRole 位掩码

```csharp
[Flags] public enum ColumnRole
{
    None    = 0,
    Label   = 1 << 0,   // 显示名
    Key     = 1 << 1,   // 唯一标识
    Detail  = 1 << 2,   // 详情
    Group   = 1 << 3,   // 分组表头
    Facet   = 1 << 4,   // 分面
    Named   = 1 << 5,   // 可作为命名参数
    Shipped = 1 << 6,   // 已发布标记
    Payload = 1 << 7,   // 载荷
}
```

### 3.2 列类型（Kinds）

| Kind 字符串 | 数据布局 | numpy 映射 |
|---|---|---|
| `"text"` | 分片 UTF-8：`(RowCount+1)` 个 int32 偏移 + 字节流 | 每 cell 切片解码 |
| `"blob"` | 同上，字节不解码 | 同上 |
| `"int"` | `RowCount` 个 int64 | `np.int64` |
| `"real"` | `RowCount` 个 float64 | `np.float64` |

偏移表（`Addresses[i*2+1]`）只对 `text` / `blob` 有意义，标量列的偏移表长度为 0。

**内存语义**：C# 侧必须用 `GCHandle.Alloc(array, GCHandleType.Pinned)` 固定数组，交出地址，**在 `Dispose()` 里 `Free()`**。Python 侧直接 `numpy.frombuffer(地址)` 映射，不拷贝。

---

## 四、数据集 ID（插件用到的）

### core.*（通用，约 33 个）

| ID | 说明 |
|---|---|
| `core.installs` | 已就绪安装列表（列：`key`, `root`, `decoder`） |
| `core.rows` | 当前 cabmap 的全部行 |
| `core.folders.children` | 虚拟文件夹的子文件夹 + 行数（参数 `folder`） |
| `core.folders.files` | 文件夹内的行号（**blob**，int32，参数 `folder`） |
| `core.folders.exists` | 文件夹是否存在（列 `exists`，参数 `folder`） |
| `core.folders.of` | 行的 (folder, leaf)（参数 `row`, `query`, `folder`） |
| `core.rows.order` | 给定行号子集排序（参数 `payload` blob、`column`、`direction`） |
| `core.select` | 按路径找 cab（参数 `query`，列 `cab`） |
| `core.deps` | 依赖闭包（参数 `query`, `direction`=forward/reverse, `depth`，列 `cab`） |
| `core.shaders` | 导出 shader 源码（参数 `seed` 列表、`output`） |
| `core.shaders.all` | 导出全部 shader（参数 `output`） |
| `core.datasets` | 本会话发布的所有数据集清单 |

### endfield.*

| ID | 说明 | 我们的状态 |
|---|---|---|
| `endfield.asset.model` | 模型资产 | ✅ Mesh 可导 |
| `endfield.asset.named` | 命名资产 | — |
| `endfield.asset.part` | 部件 | — |
| `endfield.character.animations` | 角色动画 | ✅ 462 clip 已解压 |
| `endfield.character.model_assets` | 模型+骨骼绑定 | ✅ SINK 已逆 |
| `endfield.roster.language` | 语言表 | ⚠️ StringPool (USPC) |

---

## 五、实现顺序（按难度/收益）

| 阶段 | 内容 | 难度 | 我们已有的 |
|---|---|---|---|
| 1 | `SetLocale` / `LoadDeclaredModules` / `ListDecoders` / `ReadInstall` | ★ | 游戏目录探测 |
| 2 | `Initialize` | ★ | — |
| 3 | `PinnedTable` + `OpenHostTable` + `SearchDataTable` | ★★ | — |
| 4 | `BuildCabMap` / `LoadCabMap` | ★★ | ✅ **vfs_index.tsv 418,339 条** |
| 5 | `GameDataTable("core.rows")` 等 core 数据集 | ★★★ | ✅ 索引可直接映射 |
| 6 | `.ab` → 资产（`endfield.asset.*`） | ★★★★★ | ⚠️ AnimeStudio.dll 或自研容器 |
| 7 | ACL → 动画（`endfield.character.animations`） | ★★ | ✅ ACL 2.1.0 |
| 8 | `endfield.roster.language` | ★★★ | ⚠️ USPC 未解 |

**最小可用 Hook** = 阶段 1~5。做完就能在 Blender 里浏览 418,339 个文件、按目录树展开、搜索 —— 只是导入模型时还没内容。

---

## 六、cabmap 文件格式（自定义，随便定）

插件只把 cabmap 当**不透明文件**：`BuildCabMap` 写、`LoadCabMap` 读，中间不给别人用。
所以**格式你自己定**，最省事的是直接存我们的索引：

```
magic "RCM1"
u32   version
u32   rowCount
u32   stringTableBytes
[字符串表: 全部 path 拼接]
[rowCount × { u32 nameOff; u32 nameLen; u64 offset; u64 length; u32 cabIndex; u8 flags; u8 pad[3] }]
[cab 表: u32 count + count × { u32 off; u32 len }]
```

我们的 `vfs_index.tsv` 有全部字段：`group / blc / name / chunk / off / len / enc / bt`。
其中 `cab` = `.ab` 文件名（哈希名），`offset`/`length` = 在 `.chk` 里的位置。

---

## 七、要特别注意的坑

1. **`GetExportedTypes()` 静默失败** = 依赖不全
   `pythonnet_bridge.py:333-340` 注释明说：某个类型解析不到自己的依赖，会导致整个程序集的 namespace 扫描为空。**所有依赖 DLL 必须放进同一目录**。

2. **`runtimeconfig.json` 必须存在**
   且要和 CoreCLR 版本匹配（`_claim_coreclr` 用它启动运行时）。

3. **单线程单会话**
   `RipperBridge` 文档明说：底层 C# 是 `GameFileLoader`/`GameBundleHook` **静态状态**，只能一个活跃会话，调用必须串行。

4. **`GameDataTable` 的 `CancellationToken`**
   Python 传的是 `System.Threading.CancellationToken`，C# 签名必须收这个类型（不能是 `System.Threading.CancellationToken?` 或别的）。

5. **`OpenView` 返回 `View` 对象**
   插件那边怎么用它需要再读 `view` 相关代码（本次未展开），实现时按需补。

6. **`Switch.Invoke` 的 String 转换**
   Python 侧到处 `str(...)` 每个返回值 —— 所以返回类型可以是任意能 `ToString()` 的对象，不必强求 string。
