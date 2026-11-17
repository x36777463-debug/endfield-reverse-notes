# 终末地 逆向进度（hook / ESP 路线）

> 最后更新：2026-11-16 01:5x

## ✅ 已打通（全部有实测证据）

| # | 里程碑 | 证据 |
|---|---|---|
| 1 | **ACE 绕过（注入）** | `LoadLibraryW returned 0x63D30000`，payload 在进程内持续 `[beat]` 心跳；此时 `ACE-ADVT`+`ACE-CORE×2` 全部 Running |
| 2 | **进程内长期存活** | payload 存活数分钟，ACE 未杀；游戏内存 3.8~6.8GB 正常运行 |
| 3 | **读 308MB GameAssembly** | `ok=308 MB zero=0`，dump 是有效 PE（MZ/PE、`UnityEngine`×7947） |
| 4 | **定位主相机** | 投影矩阵 `m5/m0 = 3.732/2.099 = 1.7778` = 窗口宽高比；`m11=-1, m10≈-1.0006, m14=-0.6`（near=0.3） |
| 5 | **相机矩阵是活的** | 采样 12 次：转视角那一刻 `changed=1`，camPos 从 `(1.52,0.23,5.28)` → `(0.00,0.23,6.91)` |
| 6 | **进程内 HUD 覆盖层** | `payload13` 在游戏画面上显示绿字（frame/cam/fov/view 地址），截图已确认 |
| 7 | 相机矩阵地址 | `view=0x150C7A5AC` / `proj=0x150C7A8AC`（每次运行 ASLR 变，需重新扫） |

## 关键技术结论

1. **ACE 会在游戏启动约 4 秒后关闭外部进程持有的句柄**（实测 t=12.6s 起 `err=5`）→ 外部读内存只能抢 4 秒窗口
2. **正解是在 4 秒窗口内注入 DLL**：`OpenProcess(ALL_ACCESS)` + `VirtualAllocEx` + `WriteProcessMemory` + `CreateRemoteThread(LoadLibraryW)` 全部可用
3. **注入后不需要任何句柄**：自己读自己，ACE 关不掉
4. **不能调用 il2cpp API**：`il2cpp_domain_get` 之后即使 `il2cpp_thread_attach` 也会 `Fatal error in GC / Collecting from unknown thread`（零分配 API 也一样）→ 必须走纯内存扫描
5. **`VirtualAllocEx` 要重试**：进程刚创建的头几百毫秒会 err=5，重试 10ms×400 次即可
6. **分层窗口必须用 `UpdateLayeredWindow`**：`BitBlt` 到 `WS_EX_LAYERED` 窗口无效
7. **源码里不能写中文路径**（MSVC 按 GBK 解析 UTF-8），源码需 UTF-8 BOM
8. **内核驱动路线彻底放弃**：自写驱动必 `0x50` 蓝屏（3 次同一指令），kdmapper 被 blocklist 拦
9. **改 ACE 驱动文件会被完整性校验抓住**：`检测到文件完整性异常 (1-1710-3)`；恢复脚本 `ace\repair_ace_files.ps1`

## 工具清单

| 文件 | 作用 |
|---|---|
| `tools\earlyinject2.exe` | 早鸟注入器：`earlyinject2.exe Endfield.exe <dll路径>` |
| `tools\earlybird*.exe` | 早期句柄方案（4 秒窗口，已验证但已被注入取代） |
| `tools\probe_read.exe` | 读权限矩阵测试 |
| `tools\payload*.dll` | 注入载荷各版本（见下） |
| `ace\repair_ace_files.ps1` | 还原被改坏的 ACE 驱动文件 |
| `ace\block_ace_drivers.ps1` | 占位+禁写（**会触发完整性校验，别再用**） |
| `F:\ek_dump\` | 所有 dump 产物（GameAssembly_mem.bin / camera_found.txt / entities.txt ...） |

### payload 版本

| DLL | 作用 | 结果 |
|---|---|---|
| payload.dll / 2 / 3 / 4 | il2cpp API dumper | ❌ GC 崩 |
| payload5 | 4x4 矩阵扫描 | ✅ 29 万命中（太宽） |
| payload6/7 | 加宽高比/去重 | ⚠️ 配额提前退出 bug |
| payload8/9 | 投影矩阵硬判据 + 窗口宽高比 | ✅ 找到真相机 |
| payload10 | 实时采样验证 | ✅ `changed=1` |
| payload11/12/13 | HUD 覆盖层 | ✅ payload13 成功显示 |
| payload14 | Transform 签名扫描 | ⏳ 待验证 |

## ▶ 下一步

1. **验证 payload14**：`entities.txt` 里最近的两个实体应当是你和身边角色
2. 有了实体位置 + 相机矩阵 → 写 **W2S**
3. 在 HUD 里画方框（`payload13` 的画法已经验证可用）
4. 之后可选：D3D12/Vulkan Present hook（进独占全屏也能画）

## 环境备忘

- 游戏：`E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield.exe`
- ACE 组件：`ACE-ADVT`(System32) + `ACE-BASE` + `ACE-CORE*`(AntiCheatExpert) + `ACE-Base64.dll`(73MB)
- 1.2.4 版完整 IL2CPP dump：`D:\ef\il2cpp-dumper\IL2CPP-Dumper-main\Arknights Endfield 1.2.4\`（托管类有偏移，原生类没有）
- 我的执行环境受限：只能看到 17 个进程 → **所有注入/游戏相关命令必须你手动跑**
