# ArknightsEndifieldCS

面向 **Windows PC** 的《明日方舟：终末地》开源本地服务端与研究工作区（**方案 3：自建 `.NET 9 (C#)` 统一单进程服务端 + 复用开源 `LR/C` 客户端补丁与协议资产**），同时保留 `server/` Zig `Endfield-LR-S` 参考子模块随时回退对比。

```text
ArknightsEndifieldCS/
├── ef-server/                      # 自建 .NET 9 单进程服务端（M0 + M1 + M2）
│   ├── ArknightsEndfield.sln       # Endfield.Proto / Endfield.Server / Endfield.Tests
│   ├── scripts/
│   │   ├── sync-assets.py          # 同步 endfield.proto 与静态配置（支持 --from-client 离线解包）
│   │   ├── normalize_proto.py      # 构建期规范化 proto3 顶层枚举命名冲突（100% 线协议兼容）
│   │   ├── inspect-client.py       # 客户端版本嗅探 + 5 项 LR/C 与 VFS 兼容性体检
│   │   ├── extract-client-tables.py# 离线净室解包核心 21 + 扩展 133 张真实表与快照 diff
│   │   └── extract-il2cpp-diff.py  # 离线 IL2CPP Protobuf / 玩法枚举提取、diff 与 Day-0 proto 导出
│   ├── docs/
│   │   └── box-import.example.json # 官服阵容/练度离线 Box 导入模板
│   ├── src/
│   │   ├── Endfield.Proto/         # Grpc.Tools 自动生成 17,072 行 Protobuf + MessageRegistry
│   │   └── Endfield.Server/        # 单进程三端口（HTTP :10001 / TCP :30000 / Web GM :10080）
│   └── tests/Endfield.Tests/       # 25 项无头 TCP Protobuf + HTTP + 跨进程重启持久化测试
├── server/                         # submodule -> QWQcool/Endfield-LR-S（Zig 参考实现，-Server Legacy）
├── client/                         # submodule -> LR/C（Zig 0.17.0 开源客户端补丁，零黑盒）
├── patches/apply_patches.py        # 3 项幂等国服补丁（HgSdkLogOutAndRemove + beyond.hycdn.cn + 安全日志）
├── start-pc.bat / restore-pc.bat   # 一键双击启动 / 还原客户端补丁
├── scripts/                        # setup.ps1 / start-pc.ps1 / start-server.ps1 / test-server.ps1 / clone-client.ps1 / upgrade-version.ps1
└── endfield_ecosystem_summary.md   # 生态调研总结文档
```

> 本仓库**不包含、不分发**任何游戏客户端本体、版权数据或闭源预编译 DLL；`ef-server/assets/` 与 `ef-server/store/` 均已 `.gitignore`，运行时表数据由 `sync-assets.py` 与离线净室脚本 `extract-client-tables.py` 在本机生成。

## 核心特性（M0 + M1 + M2）

- **M0 基线全对齐**：
  - 单进程承载 HTTP 配置服（`127.0.0.1:10001`，含国服 `appId=3` & 国际服 `appId=1003` AES-128-CBC 加密）与 TCP 游戏服（`127.0.0.1:30000`，CRC32 校验、`CS_MERGE_MSG` 解包）。
  - 完整登录 16 系统同步、进场景/移动/传送/遣返、7 编队管理（含中文 UTF-8 15 字节安全截断）、`1.7.2` 21 干员池 + 25 武器池保底抽卡与 `GachaConfig.json` 热重载。
  - Schema v2 可读 JSON 持久化（`ef-server/store/players/<uid>.json`，原子替换写入，兼容 v1 存档自动迁移）。
- **M1 可玩性工具化**：
  - **本地 Web GM 控制台（`http://127.0.0.1:10080`）**：与 `:10001` 端口隔离、100% 离线暗黑工业风单页应用；支持在线会话实时推包、GM 命令终端、道具/干员/武器目录检索、完整存档导入/导出、`GachaConfig.json` 在线编辑热重载。
  - **离线 Box 导入/导出器**：基于 [box-import.example.json](ef-server/docs/box-import.example.json) 一键映射干员、等级、突破、潜能、技能、武器精炼与 7 支编队（纯离线 JSON，不接触官服账号凭据与目录）。
  - **干员/武器养成 + 背包/钱包 + 真实 1.7.2 商店**：支持干员升级/突破/天赋/潜能/技能、武器经验/突破/精炼/换装/锁星/分解、体力药/自选箱/仓库互转，以及基于 1.7.2 `ShopTable`（37 商店 / 1,133 商品）的限购购买、货币兑换与手动刷新。
- **M2 核心玩法扩展与离线解包**：
  - **净室离线解包**：`python ef-server\scripts\extract-client-tables.py --client "D:\ArknightsEndifieldClient_1.7.2"` 约 2 秒从隔离副本离线提取 **110 张真实 1.7.2 JSON 表**（3,334 道具、1,133 商品、591 任务 / 5,314 子目标、481 副本、8,692 奖励、136 工厂建筑、91 科技树节点等；内置路径守卫严禁读取 `Hypergryph Launcher` 官服目录）。
  - **战斗结算与副本生命周期**：`CS_BATTLE_OP` 血量/技力同步、击杀怪物掉落与拾取、阵亡复活/营地休整，以及 481 个真实副本的进入、挑战开始/完成结算、倍率领奖（扣体力、发首通/常规奖励与冒险经验）、重开与离开。
  - **任务/剧情/对话状态机**：基于真实 591 任务与 5,314 子目标的接取、追踪、目标推进与自动链式推进/完成发奖、对话结束（含道具提交）、引导组、Bitset 与客户端 GameVar 持久化。
  - **基建/工厂 AIC 模拟**：基于 136 建筑与 91 科技树节点的 `CS_FACTORY_OP` 建筑放置/移动/拆解/开关/配方切换/连线/缓存互转、电力网络动态计算（发电/耗电/断电停机与备用电源）、产线模拟（`TickProductionAsync`）、手搓与枢纽工坊制造、快捷栏/图钉/统计。

> [!WARNING]
> 1. **时间窗口提醒**：当前 `1.7` 版本周期预计持续至 `2027-01-07`；留存一份 `1.7.2` 冷备副本可保证后续官服升级到新大版本后仍能随时回测当前基线。

## 快速开始

### 1. 环境要求
- Windows 10 / 11（x64）
- **.NET 9 SDK**（主服务端与无头测试）
- **Python 3.12+**（补丁管理、Proto 规范化与离线 1.7.2 表提取）
- **Zig 0.17.0**（自动下载至 `tools/`，仅用于编译 `client/` 开源 `LR/C` 补丁及可选 `Legacy` 服务端）

### 2. 初始化、同步与离线提取 1.7.2 扩展表

```powershell
# 编译 .NET 9 服务端 + 开源 LR/C 补丁 DLL（默认 -Server New；需要对比旧版可加 -Server Both）
.\scripts\setup.ps1

# （推荐）从隔离客户端副本离线提取全部核心 + 扩展真实数据表（严禁指向官服目录）
python ef-server\scripts\extract-client-tables.py --client-dir "D:\ArknightsEndifieldClient_1.7.2" --include-core
```

### 3. 全链路无头测试与冒烟验收（无需拉起客户端）

```powershell
# 运行 31 项 xUnit 无头测试 + 新服务端 3 端口冒烟 + 端口隔离检查 + gfsdk.dll 导出校验
.\scripts\test-server.ps1

# 同时验收新 .NET 9 服务端与旧 Zig LR/S
.\scripts\test-server.ps1 -Server Both
```

### 4. 一键启动游玩 / 仅起服

```powershell
# 双击或命令行启动（默认使用 .NET 9 统一服务端 + Web GM 控制台 http://127.0.0.1:10080）
.\start-pc.bat

# 仅起服不拉起游戏（适合调试 Web GM 控制台与无头测试）
.\scripts\start-server.ps1

# 如需临时回退旧版 Zig LR/S 对比
.\start-pc.bat -Server Legacy
```

## 版本升级工具链（Version Upgrade Toolchain）

面向后续客户端大/小版本更新（如 `1.7.2` → `1.8.0`），仓库内置一键化离线升级流水线：全程仅以**只读模式**访问隔离客户端副本（内置硬性路径守卫，严禁读取或修改 `Hypergryph Launcher` 官服目录），自动完成兼容性体检、全量表提取、IL2CPP 协议差异分析、快照归档与 Release 门禁测试，并输出统一升级报告 `ef-server/.upgrade/upgrade-report-<ver>.md`。

### 一键升级命令

```powershell
# 针对已隔离的新版客户端目录执行完整 5 阶段升级流水线（自动对比上个版本快照）
.\scripts\upgrade-version.ps1 -ClientDir D:\ArknightsEndifieldClient_1.8.0

# 先通过 NTFS Junction (<1 GB) 从官服目录安全克隆隔离副本，再直接执行升级（绝不修改官服目录）
.\scripts\upgrade-version.ps1 -CloneFromOfficial

# Day-0 协议变更时启用 -EmitProto：先备份 endfield.proto，再从新版 IL2CPP 重建 proto3 并触发 MSBuild + normalize_proto.py 重新生成 C# 绑定
.\scripts\upgrade-version.ps1 -ClientDir D:\ArknightsEndifieldClient_1.8.0 -EmitProto
```

### 工具链组件说明

| 组件 | 作用 |
| :--- | :--- |
| `ef-server/scripts/inspect-client.py` | 只读嗅探客户端版本号、`resVersion`、区域/`appId`，执行 **5 项 LR/C 与 VFS 兼容性预检**（SDK PE 导出对齐、`OneChannelLC.dll` 序号 Hook、`GameAssembly.dll` 34 个 `il2cpp_*` 导出、`global-metadata.dat` 12 个托管 Hook、VFS ChaCha20 BLC 探测），并安全更新 `ClientVersion.json`。 |
| `ef-server/scripts/extract-client-tables.py --include-core` | 从 VFS (`42A8FCA6` / `775A31D1`) 净室离线解包 **全部核心 21 份表/配置**（`assets/tables/` & `configs/`）与 **扩展 133 份玩法表**（`assets/extracted/`），同时生成确定性版本快照与跨版本 ID 增删 Diff。 |
| `ef-server/scripts/extract-il2cpp-diff.py` | 解析 `global-metadata.dat` + `GameAssembly.dll`，完整提取全部 2,277+ Protobuf 消息/枚举与关键玩法枚举（`UnlockSystemType`、`BitsetType`、工厂/任务枚举等），对比现有 `endfield.proto` 与历史快照，并支持 `--emit-proto` Day-0 导出。 |
| `ef-server/assets/configs/ClientVersion.json` | ConfSv 统一客户端版本与资源版本配置，由 `inspect-client.py --write-config` 自动更新确定性版本字段（保留 `domain` / `canaryKeys` 等运行参数）。 |
| `AssetContractTests`（`Endfield.Tests`） | 升级后自动执行的资产契约门禁测试，校验全部离线解包表、配置与服务加载逻辑的结构完整性，配合全量 xUnit E2E 测试在 `upgrade-version.ps1` 第 5 阶段自动把关。 |

### 子目录定位说明

- **`ef-server/`**：**主服务端（自包含 `.NET 9` 单进程）**，已彻底解耦对 `server/assets/` 的运行时与表提取依赖，所有游戏表与配置均可通过 `extract-client-tables.py --include-core` 直接从隔离客户端离线生成。
- **`client/`（`LR/C`）**：**必需组件**，用于开源编译 `gfsdk.dll` / `hgsdk.dll` 客户端代理补丁，负责将隔离客户端流量重定向至本地并处理通信解密。
- **`server/`（`Endfield-LR-S`）**：**只读上游参考子模块**，保留用于协议对照与旧版 `-Server Legacy` 临时回退对比，不再作为 `ef-server/` 的运行时数据来源。

## 独立 ImGui 悬浮修改器（Endfield.Overlay）

- **架构设计**：
  - **独立悬浮窗（`Endfield.Overlay.exe`）**：基于 `.NET 9`（`net9.0-windows`）+ DX11 透明置顶 ImGui 窗口（支持鼠标穿透，**零注入、零游戏 DX11 Hook**）。
  - **服务端权威联动（`ef-server`）**：通过 `http://127.0.0.1:10080/api/admin/trainer/*` 与本地服务端同步状态并下发操作。
  - **可选零偏移 `LR/C` 桥接**：按需连接 `127.0.0.1:10081` 并读取共享内存快照 `Local\EndfieldBridgeSnapV1`，以零硬编码偏移的 IL2CPP 反射方式提供客户端侧辅助能力（未启用桥接时仍可正常使用服务端权威功能）。
- **启动方式**：

```powershell
# 单独启动悬浮修改器（缺失 exe 时自动 Release 构建；支持 -Rebuild / -SelfTest）
.\start-overlay.bat

# 一键启动服务端 + 游戏客户端 + 悬浮修改器（Ctrl+C 随主进程自动退出）
.\start-pc.bat -Overlay

# 仅起服并联动悬浮修改器（不启动游戏客户端）
.\scripts\start-server.ps1 -Overlay
```

- **全局热键与分页**：
  - `Insert` / `F1`：显示或隐藏菜单
  - `F2`：开关自由飞行（需可选 `LR/C` 桥接）
  - `F3`：周围清怪
  - `F4`：跳过当前任务
  - **5 个功能分页**：战斗（无敌/一击必杀/伤害倍率/无限终结技/全队回血/周围清怪）、玩家与移动（自由飞行与位移辅助）、视觉与 ESP（实体投影与筛选）、传送与世界（传送点跳转与任务跳过）、物品与设置（掉落倍率/自动拾取/道具不消耗/接口与桥接状态）。

> [!CAUTION]
> **仅限隔离本地私服副本使用**：`Endfield.Overlay` 与可选 `LR/C` 桥接严格限定于本机隔离测试副本（配合 `ef-server` 本地私服），**严禁用于正式官服/B 服账号或 `Hypergryph Launcher` 原目录**。

## 端口与多项目隔离

| 服务 | 默认端口 | 说明 |
| :--- | :--- | :--- |
| `Endfield.Server` HTTP ConfSv | `127.0.0.1:10001` | 配置/调度/资源版本 HTTP（与 `LR/C` 一致，拒绝 `/api/admin/*`） |
| `Endfield.Server` TCP GameSv | `127.0.0.1:30000` | 游戏主 TCP 协议服务 |
| `Endfield.Server` Web Admin | `127.0.0.1:10080` | 本地 GM 控制台 / Trainer API / Box 导入 / 存档导入导出（可 `-NoAdmin` 关闭） |
| `LR/C` IL2CPP 反射桥接（可选） | `127.0.0.1:10081` | 配合 `Endfield.Overlay` 与 `Local\EndfieldBridgeSnapV1` 共享快照使用 |
| 本家 `ArknightsCS` | `127.0.0.1:8443` / `18443` | 完全隔离，互不冲突 |

> [!WARNING]
> **严禁直接修改登录正式官服/B 服账号的 `Hypergryph Launcher` 目录**。始终在隔离副本（如 `D:\ArknightsEndifieldClient_1.7.2` 或 `-Junction` 联接副本）上运行补丁、离线提取与本地私服；切回官服前如有直改请先执行 `restore-pc.bat`。
