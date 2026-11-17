# 终末地 资源提取进度

> 更新时间：2026-11-16

## ✅ 已打通：VFS 索引完全解析

```
17/17 个 .blc 组全部解析成功
418,339 个文件，62.18 GB，索引 52 MB
F:\ek_dump\vfs_index\vfs_index.tsv
```

| 类型 | 数量 | 大小 | 状态 |
|---|---|---|---|
| `.ab` | 273,595 | 44.1 GB | ✅ 可切片，⚠️ 容器格式待解 |
| `.bytes` | 119,224 | 7.1 GB | ✅ 可切片 |
| `.json` | 23,327 | 0.14 GB | ⚠️ enc=1 需解密 |
| `.lua` | 1,461 | 23 MB | ⚠️ enc=1 需解密 |
| `.usm` | 687 | 7.0 GB | ✅ **纯明文，直接可用** |
| `.pck` | 9 | 5.0 GB | ✅ 可切片，⚠️ 自定义容器 |
| `.hgmmap` | 1 | 52 MB | ⚠️ enc=1，是 bundle 清单 |

### 关键突破：`.blc` 解密参数

```
nonce   = .blc[0:12]          ← 不是 [4:16]
body    = .blc[12:-4]
counter = 1                   ← 不是 0
KEY     = E95B317AC4F828569D23A86BF271DCB5
          3E846FA75C924D671DBA8E38F4CA52E1
```

### `.blc` body 布局（本版本 version=3, codeVersion=5）

```
@0x00 u32 version = 3
@0x04 u32 unk1
@0x08 u32 unk2
@0x0C u32 codeVersion = 5
@0x10 u32 magic = 0x0198A899    ← 固定
@0x14 u16 strLen
@0x16 str groupStr
     + u64 groupHash
     + u32 fileNum
     + u64 chunksLen
     + u8  blockType
     + u32 chunkCount
后接 chunk 表 + 文件记录表
```

### 文件记录布局（scan 式解析，最可靠）

```
[8字节 tag] [u16 nameLen] [name] [hash 8] [chunkName 16] [dataMd5 16]
[offset i64] [len i64] [blockType u8] [encrypt u8] [+ivSeed i64 if enc==1]
```

## 工具

| 脚本 | 作用 |
|---|---|
| `analysis\blc_chacha.py` | 纯 Python ChaCha20（无依赖） |
| `analysis\vfs_scan.py` | 扫描式解析全部 .blc → 生成索引 |
| `analysis\vfs_extract.py` | 按名字/扩展名提取文件 |
| `analysis\test_extract.py` | 提取验证 |
| `F:\ek_dump\vfs_index\vfs_index.tsv` | **完整索引** |

### 用法

```bash
python vfs_extract.py --list "usm"                 # 搜索
python vfs_extract.py --extract "*.usm" F:\out     # 提取所有视频
```

## ⚠️ 剩余三层（要拿模型/贴图还差这些）

### 1. VFSAES（enc=1 文件解密）
- 参数（A3 文档）：Key=3AF18C47B2096DEE5124907C18D3A462，IV=C7125EA904DB3388F20E774965BA1C93，XORKey=0xF19AB7752CDD0196
- **自定义 SBox**（不是标准 AES），需从 `EndfieldBase.dll` 提取（0x3A440 处有 SBox 候选）
- 对合：E(E(x))==x
- 影响：`manifest.hgmmap`（bundle 清单）、所有 `.json`/`.lua`/`.bytes` 表

### 2. `.ab` 容器格式（3.x 与文档 1.6.4 不同）
- A2 文档的自校验公式 `b == f(a)` 在本版本**不通过**
- 需要重新逆：头部 48 字节 + 块表 + 节点表 + 数据块
- 数据块编码：VFSAES → LZ4Inv

### 3. LZ4Inv（自定义 LZ4 变体）
- A4 文档讲，需要单独实现

## 现状：能拿到什么

- ✅ **全部过场动画视频**（687 个 .usm，7GB）—— 明文 CRID，vgmstream/ffmpeg 可播
- ✅ 所有 `.ab` / `.bytes` / `.pck` 的**原始字节**（已按索引精确切出）
- ⚠️ `.ab` 内部内容需要容器解析（第 2 层）
- ⚠️ bundle → 资产的映射需要 `manifest.hgmmap`（第 1 层）

## 备选路径

用户自有的 Ruri.RipperHook 管线已能完成全流程（其 `Ruri.GameHook` 黑盒未开源）。
本仓库这套是**独立的第二实现**，价值在于不依赖闭源部分。
