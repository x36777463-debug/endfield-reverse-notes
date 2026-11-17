# 终末地（Arknights: Endfield）逆向与资源管线 — 项目总结

> 目标：绕过 ACE 反作弊的进程保护、重建 VFS 资源索引、解出过场视频与角色动画姿势数据。
> 环境：Windows 10/11，游戏版本 PC 3.x（`Endfield.exe` + `UnityPlayer.dll` + `GameAssembly.dll` + `EndfieldBase.dll`）

---

## 一、ACE 反作弊：实测结论

### 1.1 ACE 组件清单

| 组件 | 位置 | 作用 |
|---|---|---|
| `ACE-ADVT.sys` | `System32\drivers` | 内核态反作弊主驱动 |
| `ACE-BASE.sys` | `Program Files\AntiCheatExpert` | 基础保护 |
| `ACE-CORE106010071` / `ACE-CORE206010071` | 用户态服务 | 心跳、扫描 |
| `ACE-Base64.dll`（73 MB） | 游戏目录 | 用户态 API hook + `ObRegisterCallbacks` 句柄剥离 |

### 1.2 关键发现：外部句柄只有 4 秒窗口

实测时间线（`OpenProcess(PROCESS_ALL_ACCESS)` 轮询）：

```
t = 0.0s   启动游戏
t = 8.5s   OpenProcess 成功 ✅
t = 12.6s  仍成功
t = 12.6s+ err = 5（拒绝访问）从此永久失败
```

**ACE 不是"剥离句柄权限"，而是在 ~12.6s 时直接关闭外部句柄。** 窗口约 4 秒。

### 1.3 可行的注入方案

在被关闭之前完成注入即可，注入后的代码在进程内存中**永久存活**，ACE 不再干预：

```c
// 4 秒窗口内完成
HANDLE h = OpenProcess(PROCESS_ALL_ACCESS, FALSE, pid);
void* p = VirtualAllocEx(h, NULL, size, MEM_COMMIT, PAGE_READWRITE);
WriteProcessMemory(h, p, dllPath, pathLen, NULL);
CreateRemoteThread(h, NULL, 0, (LPTHREAD_START_ROUTINE)LoadLibraryW, p, 0, NULL);
```

配套实现：`tools/earlyinject.c`（Early Bird，在 `VirtualAllocEx` 上重试 10ms × 400 次）、
`tools/autoinject.c`（常驻监视 50ms 轮询 `Endfield.exe`，自动注入 `loader.dll`）、
`tools/loader.c`（常驻，轮询 `cmd.txt` 热加载新 payload，无需重启游戏）。

### 1.4 已证伪的路线（勿重试）

| 路线 | 结果 |
|---|---|
| 内核驱动（自写） | 3 次 BSOD `0x50` |
| kdmapper 映射 | 被 blocklist + Defender 拦截 |
| 驱动文件置零 | ACE 完整性校验 `1-1710-3`，需修复文件 |
| **进程内 patch `GameAssembly`** | **ACE 在 ~19s 后杀进程**（`0xc0000005` 报在 `ntdll`） |
| 调用 il2cpp API | `Fatal error in GC / Collecting from unknown thread`（即使 `il2cpp_thread_attach`） |
| 内存里 carve `UnityFS` | 扫描 10 GB，`UnityFS`/`CAB-`/`Assets/` 命中 0 —— 游戏不产生中间序列化态 |

### 1.5 可靠的进程内技术

- **逐页 `ReadProcessMemory`**：1 MB 整块读会因单页不可读而整体失败，必须 4 KB 分页 + 接受部分读（`rd > 0`）
- **SEH 保护的区域扫描**：`__try/__except` 包住每个内存区域，`faults=0` 稳定
- **被动线程栈遍历**：`SuspendThread` → `GetThreadContext` → 扫栈，比 hook 安全
- **摄像头矩阵识别**：投影矩阵 `m5/m0` = 窗口宽高比（实测 `3.732051/2.099278 = 1.7778`）
- **Unity Transform 扫描**：归一化四元数 + Vector3 位置 + scale≈1 的特征

---

## 二、VFS 资源系统：完整解析

### 2.1 存储结构

```
Endfield_Data/StreamingAssets/
├── index_initial.json / index_main.json
└── VFS/
    ├── <GROUP_HASH>/          ← 26 个分组目录
    │   ├── <HASH>.blc         ← 索引文件（加密）
    │   └── <MD5>.chk          ← 数据块（明文！）
```

`.blc` = 12 字节 nonce + ChaCha20 密文 + 4 字节 CRC32。

### 2.2 关键参数（自己逆出来的）

```
nonce   = .blc[0:12]        ← 不是 [4:16]（公开 Android 分析文章写错了）
body    = .blc[12:-4]
counter = 1                 ← 不是 0
KEY     = E95B317AC4F828569D23A86BF271DCB5
          3E846FA75C924D671DBA8E38F4CA52E1
```

`.blc` 明文布局：

```
@0x00 u32 version = 3
@0x04 u32 unk1
@0x08 u32 unk2
@0x0C u32 codeVersion = 5
@0x10 u32 magic = 0x0198A899
@0x14 u16 strLen
@0x16 str groupStr
     + u64 groupHash
     + u32 fileNum
     + u64 chunksLen
     + u8  blockType
     + u32 chunkCount
后接 chunk 表 + 文件记录表
```

文件记录（scan 式解析最可靠）：

```
[8 字节 tag] [u16 nameLen] [name] [hash 8] [chunkName 16] [dataMd5 16]
[offset i64] [len i64] [blockType u8] [encrypt u8] [+ ivSeed if enc==1]
```

### 2.3 成果

```
17 / 17 个 .blc 组全部解析成功
418,339 个文件   62.18 GB
索引: F:\ek_dump\vfs_index\vfs_index.tsv (52 MB)
```

分类统计：

| 分类 | 数量 | 大小 | 加密 |
|---|---|---|---|
| `Data/Bundles/Windows` (.ab) | 273,596 | 44.2 GB | enc=0 |
| `Data/Terrain/PC` | 58,322 | 1.25 GB | enc=0 |
| `Data/Streaming/PC` | 57,087 | 748 MB | enc=0 |
| `Data/Json/*` | 23,356 | ~150 MB | 多数 enc=1 |
| `Data/LuaScripts` | 1,463 | 23 MB | 多数 enc=1 |
| `Data/Video/PC` (.usm) | 687 | 7.0 GB | **明文** |
| `Data/IrradianceVolume/PC` | 276 | 4.79 GB | enc=0 |
| `Data/Audio/PCK` | 9 | 5.04 GB | enc=0 |
| `Data/DynamicStreaming/PC` | 2,769 | 60.6 MB | enc=0 |

---

## 三、过场视频：687 个全部提取并转码

### 3.1 USM 结构（自己逆出来的）

```
USM = "CRID" 头 + 元数据段（以 "#METADATA END" 结束）+ 数据块
数据块：u8 '@' + sig(3) + u32 BE total_size + 0x18 字节头 + payload
  @SFV → 视频：payload = [DKIF 32B IVF头(仅首块)] + [u32 frame_size][u64 ts][VP9 帧]
  @SFA → 音频：ADX/HCA（未解）
```

**关键坑**：
- 块大小是大端（BE）
- 块 size 是近似的，**帧自己的 size 字段才准**（首块会相差 6 字节）
- 数据块从 `#METADATA END` 之后才开始，前面的 `@SFV` 是元数据标签

### 3.2 成果

```
提取: 687 个 .usm  6.86 GB
转码: 106 个剧情过场 → 4.78 GB MP4（VP9 2340×1080 → H.264）
      输出 G:\ef_dump\mp4_all\
      帧数校验：每片 9002 / 11050 / 13469 帧，与 IVF 头完全一致
```

---

## 四、角色动画（ACL）：完整解出

### 4.1 数据在哪

```
.ab bundle → SerializedFile → AnimationClip
  └── m_AclCompressedBuffer (AnimClipAclCompressedBuffer)
        ├── TransformBufferData   ← 姿势主体（qvv 轨道）
        ├── RootMotionBufferData
        ├── FloatBufferData       ← float 曲线
        ├── TransformSubTrackMasks
        ├── OutputTrackCount / RootTrackCount / FloatCurveCount
        └── m_ConstantIndexs / m_ConstantValues
```

### 4.2 ACL 版本 = 2.1.0（硬证据）

```cpp
// acl/core/compressed_tracks_version.h
v02_01_99_2 = 10,   // ACL v2.1.0-wip
v02_01_00   = 10,   // ACL v2.1.0   ← 游戏数据就是这个
```

### 4.3 实测头部布局

```
+0x00  133,855       buffer 大小
+0x04  0x9882AAC7    hash
+0x08  0xAC11AC11    ACL magic
+0x0C  0x0C00000A    version（低 16 位 = 10）
+0x10  458           num_tracks
+0x14  181           num_samples
+0x18  60.0f         sample_rate
+0x1C  575           header size
+0x20  11            num_segments
```

### 4.4 三个必须踩对的坑

1. **`make_compressed_tracks` 传 `data + 0`（不是 +4）**
   游戏 buffer 是 `[size][hash][magic]`，ACL 期望 `[hash][magic]`；
   但实测直接传 `data+0` 才能成功（传 +4 报 `Invalid alignment`）。
2. **ACL 2.x 用 writer 模式**，不是裸指针数组：
   ```cpp
   struct qvv_writer final : public acl::track_writer {
       rtm::qvvf* out;
       void RTM_SIMD_CALL write_rotation(uint32_t i, rtm::quatf_arg0 v){ out[i].rotation = v; }
       void RTM_SIMD_CALL write_translation(uint32_t i, rtm::vector4f_arg0 v){ out[i].translation = v; }
       void RTM_SIMD_CALL write_scale(uint32_t i, rtm::vector4f_arg0 v){ out[i].scale = v; }
   };
   ```
3. **访问 RTM 向量要用 `vector_get_x()`**，不能 `.x`（`__m128` 没有成员）

### 4.5 成果

```
462 个动画 clip 全部解压   0.83 GB
  endminf 60 / jsspsi 52 / gentleman 48 / endminm 47 / minghe 41
  monster 34 / boy 25 / npc 19 / lady 18 / pelica 15 / ...
质量：四元数模长异常 0 / 每 clip 全部轨道；fail 0 / 461
输出：G:\ef_anim\values\<clip>\values.f32 (帧×轨×10) + times.f32
```

### 4.6 骨骼映射

`S_actor_jsspsi_body_01_lod0.bin`（362,580 B）格式（自己逆出来的）：

```
+0x00000  "SINK" + version + 顶点数据
+0x56C70  6,720 B = 105 × 64B   bindpose 矩阵
+0x586B0  420 B   = 105 × 4B    骨骼哈希表（105 个全部唯一）← 文件末尾
```

匹配规则：**骨骼路径任意层级后缀的 crc32(zlib)** 与哈希表比对。

---

## 五、工具清单（本仓库）

| 文件 | 语言 | 作用 |
|---|---|---|
| `tools/autoinject.c` | C | 常驻监视进程，自动注入 loader |
| `tools/loader.c` | C | 常驻，轮询 `cmd.txt` 热加载 payload |
| `tools/earlyinject.c` | C | Early Bird 注入（重试分配） |
| `analysis/blc_chacha.py` | Python | 纯 Python ChaCha20（RFC7539） |
| `analysis/vfs_scan.py` | Python | 扫描式解析全部 `.blc` → 索引 |
| `analysis/vfs_extract.py` | Python | 按名字/扩展名提取文件 |
| `analysis/usm2mp4.py` | Python | USM → IVF → MP4 |
| `analysis/batch_usm.py` | Python | 批量转码全部过场 |
| `analysis/check_ab_inner.py` | Python | `.ab` 内部签名探测 |
| `analysis/find_sbox.py` | Python | 二进制里找 256 字节置换表 |
| `G:\ef_anim\match_bones.py` | Python | 骨骼哈希 → 骨骼路径匹配 |
| `G:\ef_anim\UnityAnimImporter.cs` | C# | Unity 编辑器窗口（values.f32 → AnimationClip） |
| `tools/AnimExport/` | C# | `.ab` → ACL buffer + Mesh/Avatar 元数据（基于 AnimeStudio.dll） |
| `acl_decompress_all.cpp` | C++ | ACL v10 全量解压 → `values.f32` |

---

## 六、注意事项（重要）

### 6.1 做不了的事

| 目标 | 原因 |
|---|---|
| `enc=1` 文件（13,000 个配置表） | per-file 加密，ChaCha20 各种 nonce 派生全部试过不成立 |
| `.ab` 容器 3.x 解析 | A2 文档的自校验公式在本版本**不通过**（8 个样本 × 偏移 0~200 全试，命中 0）；变体常数 K=1..31 × 4 常数也不成立 |
| 屏幕空间阴影遮罩 | 渲染管线的一部分，没有资产可导，只能重建 |
| 环境反射 cubemap | 运行时 GPU 生成（`IrradianceVolume` 是烘焙数据，可拿） |
| 角色语音/剧情音频 | 只在热更新包里，基础安装包没有 |
| Blender/Unity 里 1:1 还原渲染 | 引擎不同 + shader 是字节码 + 后处理链部分无资产 |

### 6.2 环境注意

- **所有游戏/注入步骤必须由人工执行**：受限上下文里的进程只能看到 17 个进程，看不到游戏
- `cmd.txt` 必须 **无 BOM 的 UTF-8**（`Set-Content -Encoding UTF8` 会加 BOM 导致路径解析失败）
- 所有输出路径用 **ASCII**（中文路径在 MSVC 下会因 GBK 源码编码被破坏）
- C 源文件若含中文注释需存成 **UTF-8 with BOM**
- 链接报 `LNK1104` 是 exe/DLL 被占用，改名重编

### 6.3 风险提示

- ACE 会在检测到 `GameAssembly` 被 patch 后 ~19 秒杀进程
- 文件完整性校验（`1-1710-3`）在驱动被改动后触发，需从 `.bak` 或游戏目录恢复
- 本项目所有实验均在**单机离线环境**完成，仅用于资源提取与渲染研究

---

## 七、复现步骤

```powershell
# 1. 建立 VFS 索引
python analysis/vfs_scan.py

# 2. 提取过场视频
python analysis/vfs_extract.py --extract "*.usm" G:\ef_dump\videos
python analysis/batch_usm.py

# 3. 解压动画
#    a) 用 AnimExport.exe 从 .ab 取 ACL buffer
#    b) 用 acl_decompress_all.exe 解成 values.f32
python G:\ef_anim\batch_py.py

# 4. Unity 导入
#    把 UnityAnimImporter.cs 放到 Assets/Editor/
#    菜单 Tools → 终末地 → 导入 ACL 动画
```

---

## 八、致谢与参考

- [nfrechette/acl](https://github.com/nfrechette/acl) — Animation Compression Library 2.1.0
- [nfrechette/rtm](https://github.com/nfrechette/rtm) — Real Time Math
- EFML4A 文档（`.blc` / `.ab` / 加密方案，版本 1.6.4，与 3.x 部分不符）
- AnimeStudio / EndfieldStudio — `.ab` 容器解析能力
