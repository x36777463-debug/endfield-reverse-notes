# 复现指南（新环境从零开始）

> 本文档回答一个问题：**换一台机器 / 全新会话，照着这个仓库能不能一次跑通？**
> 答案是：**能跑通，但有 3 个外部依赖必须先准备好**（见第二节）。

---

## 一、硬性前提

| 项 | 要求 |
|---|---|
| 游戏 | 明日方舟：终末地 PC 版，**版本必须一致**（3.x） |
| 安装路径 | 记下来，所有脚本里的 `SA` 变量都指向 `<游戏目录>\Endfield_Data\StreamingAssets` |
| 系统 | Windows 10/11 x64 |
| 工具链 | MSVC 2022 BuildTools、.NET 9 SDK、Python 3.11+、Git |

---

## 二、必须先准备好的 3 个外部依赖

### 2.1 AnimeStudio.dll（**.ab 容器解析的唯一依赖**）

没有它，`.ab` → AnimationClip 这一步无法完成。

```
需要的文件：
  AnimeStudio.dll          (~877 KB)
  AnimeStudio.Endfield.dll

来源：EndfieldStudio / AnimeStudio 项目
放置：任意目录，然后改 tools/AnimExport/AnimExport.csproj 里的 <HintPath>
```

**为什么不能用别的替代**：`.ab` 容器是 3.x 自定义格式，标准 AssetStudio / AssetRipper 无法解析。
作者已验证 A2 文档（1.6.4 版）的头部自校验公式对 3.x **不成立**（8 个样本 × 偏移 0~200 全试，命中 0）。

### 2.2 ACL 2.1.0 源码

```powershell
git clone --depth 1 --branch v2.1.0 https://github.com/nfrechette/acl.git D:\ef\acl210
cd D:\ef\acl210
git submodule update --init --recursive --depth 1   # 拉 rtm 和 sjson-cpp
```

版本必须 **2.1.0**（压缩格式版本号 = 10，2.0 和 1.x 都不认）。

### 2.3 ffmpeg（仅视频管线需要）

```
下载便携版解压到 D:\ef\ffmpeg\，需要 ffmpeg.exe + ffprobe.exe
或改 analysis/usm2mp4.py 里的 FFMPEG 常量
```

---

## 三、路径约定（务必先改）

所有脚本里的路径都是写死的，**换机器必须全局替换**：

| 常量 | 出现在 | 说明 |
|---|---|---|
| `SA` / `BASE` | vfs_scan.py, vfs_extract.py, get_clips.py | `<游戏>\Endfield_Data\StreamingAssets` |
| `F:\ek_dump\` | 几乎所有 analysis 脚本 | 中间产物（索引、dump） |
| `G:\ef_anim\` | anim/* | 动画输出 |
| `D:\ef\` | tools/AnimExport, acl_decompress_all.cpp 的编译命令 | 工具目录 |

**建议先跑一遍全局替换**（把这三组路径改成你的）：

```powershell
Get-ChildItem .\analysis\*.py, .\anim\*.py | ForEach-Object {
    (Get-Content $_ -Raw) `
        -replace 'F:\\ek_dump', 'YOUR_DUMP' `
        -replace 'G:\\ef_anim', 'YOUR_ANIM' `
        -replace 'D:\\ef', 'YOUR_TOOLS' | Set-Content $_
}
```

---

## 四、完整复现顺序

### 阶段 1：环境探测（可选，但强烈建议）

```powershell
# 确认游戏路径、VFS 结构、分组数量
python analysis/cats.py
```

预期输出：`418,339` 个文件，`26` 个分组目录，`62.18 GB`。

### 阶段 2：建立 VFS 索引

```powershell
python analysis/vfs_scan.py
```

**预期输出**：
```
17 / 17 个 .blc 组解析成功
418,339 个文件
索引: <DUMP>\vfs_index\vfs_index.tsv  (52 MB)
```

**如果失败**，检查 `analysis/blc_chacha.py` 里的 KEY 和 nonce 参数：
```
nonce   = .blc[0:12]     ← 不是 [4:16]
counter = 1              ← 不是 0
```

### 阶段 3：过场视频

```powershell
python analysis/vfs_extract.py --extract "*.usm" <DUMP>\videos
python analysis/batch_usm.py
```

**预期**：687 个 `.usm`（6.86 GB）→ 106 个 MP4（4.78 GB）

**关键校验**：每个 MP4 的帧数必须等于 IVF 头的 `frame_count`
（例如 `cs_video_e1m10_2` = 9002 帧）。
帧数不符 = USM 块解析错了（见 README 第三节的坑）。

### 阶段 4：动画

**4.1 编译 ACL 解压器**

```bat
call vcvars64.bat
cl /nologo /O2 /MT /EHsc /std:c++17 /W0 ^
   /I <ACL>\includes /I <ACL>\external\rtm\includes ^
   tools\acl_decompress_all.cpp /Fe:acl_decompress_all.exe
```

**4.2 编译 AnimExport**

```powershell
# 先改 csproj 里的 AnimeStudio HintPath
dotnet build tools/AnimExport/AnimExport.csproj -c Release
```

**4.3 导出 + 解压**

```powershell
# 单个测试（先验证工具链）
.\AnimExport.exe <某个.ab> <输出目录>

# 全量（慢，建议开多窗口）
powershell -File anim/run_perfile.ps1 0
powershell -File anim/run_perfile.ps1 35000   # 第二个窗口
...

# 批量解压
python anim/batch_py.py
```

**预期**：462 个 clip，0.83 GB，`fail=0`

**4.4 骨骼映射**

```powershell
# 从 skin bin 提取 105 个哈希（SINK 格式）
python anim/extract_bones.py

# Blender 里导出骨骼路径 → bones.txt，然后匹配
python anim/match_bones.py <bones.txt>
```

**4.5 Unity 导入**

```
UnityAnimImporter.cs → Assets/Editor/
菜单 Tools → 终末地 → 导入 ACL 动画
拖骨架 → 选 values 目录 → 选 bone_map.txt → 点导入
```

---

## 五、不依赖本仓库就能做的事（备选路线）

如果 AnimeStudio.dll 拿不到，以下仍然可行：

| 目标 | 替代方案 |
|---|---|
| VFS 索引 | `vfs_scan.py`（本仓库，纯 Python，无外部依赖） |
| 过场视频 | `usm2mp4.py`（本仓库 + ffmpeg） |
| 光照数据 / 地形 / 文本池 | 用索引直接切（enc=0，无需解密） |
| `.ab` 内容 | **无法替代**，必须 AnimeStudio.dll 或等效的 3.x 容器解析器 |
| ACL 解压 | 本仓库 `acl_decompress_all.cpp` + 公开的 ACL 2.1.0 |

---

## 六、已知失败路线（别重复踩）

| 尝试 | 结果 |
|---|---|
| A2 文档的 `.ab` 头部自校验 `b == f(a)` | 8 个样本 × 偏移 0~200 全试 → **命中 0** |
| 变体常数 `K=1..31 × 4 个常数` | **命中 0** |
| `enc=1` 用 ChaCha20 各种 nonce 派生 | 4 种 nonce 构造 × counter 0/1 → 全是巧合的 `{` |
| 内存里 carve `UnityFS` | 扫 10 GB，`UnityFS`/`CAB-`/`Assets/` **命中 0** |
| 内核驱动 / kdmapper | BSOD `0x50` / 被 blocklist 拦截 |
| 进程内 patch `GameAssembly` | ACE ~19s 后杀进程 |
| 调 il2cpp API | `Fatal error in GC`（即使 thread_attach） |

详细的失败记录在 `analysis/` 下对应脚本的注释里。

---

## 七、成功率评估

| 阶段 | 一次跑通概率 | 卡点 |
|---|---|---|
| VFS 索引 | **95%** | 纯 Python，无外部依赖；只有路径要改 |
| 过场视频 | **90%** | 需要 ffmpeg；USM 解析参数已在 README 里写死 |
| ACL 解压 | **90%** | 需要 ACL 2.1.0；三个坑已在 README 写清 |
| `.ab` → ACL buffer | **50%** | **依赖 AnimeStudio.dll**，且 `LoadFiles` 不接受目录（要逐文件） |
| 骨骼映射 | **70%** | 依赖用户的骨骼命名规则；CRC32 后缀规则已实现 |
| Unity 导入 | **80%** | 依赖骨骼路径与场景层级一致 |

**综合估算：环境齐全时约 85%；缺 AnimeStudio.dll 时降到 55%**（拿不到动画和模型）。
