# 《明日方舟：终末地》开源本地服 / 生态调研总结

> 调研日期：`2026-12-24`  
> 数据来源：GitHub 公开仓库元数据（`gh api` / `gh search repos`）与对应仓库 README。  
> 用途：供公司侧继续调研与技术对接；**不包含、不建议混用**任何官方账号凭据或非授权客户端文件。

---

## 一、核心结论

与本家《明日方舟》已经相当成熟的 `OpenBachelorS + OpenBachelorC + Roguelike Enhanced`（[ArknightsCS](https://github.com/QWQcool/ArknightsCS)）相比，《明日方舟：终末地》的开源生态目前呈现明显分化：

1. **本地私服 / 服务端模拟器处于早期碎片化阶段**：Star 数普遍在个位数到数十之间，**强绑定特定客户端版本**（`1.0.14` / `1.6.3` / `1.7.2`），完成度有限，多需自行准备匹配版本的客户端或补丁，部分方案直接替换 `gfsdk.dll` 并关闭加密。
2. **离线数据研究工具安全性更高**：如 `Variante/endfield_research_kit`，无需修改客户端 DLL 或接入私服，即可本地浏览剧情与数据结构。
3. **周边效率工具与 Mod 生态非常活跃**：抽卡统计、自动化、基质筛选、互动地图、排轴工具与视觉/模型工具链已有数百 Star 且在 2026 年 12 月持续更新。

---

## 二、与 `ArknightsCS`（本家方舟）的对比

| 维度 | 本家方舟（`ArknightsCS`） | 终末地（现有开源私服方案） |
| :--- | :--- | :--- |
| 主流方案 | `OpenBachelorS`（Python/FastAPI）+ `OpenBachelorC`（Python + Frida Gadget） | 分散在 C#（.NET 8 / .NET 10）与 Zig 多个独立仓库 |
| 客户端接入 | 注入 `hgdownloadsdk.dll` 导入 `florida-17.9.1.dll` + 运行时 Frida Hook（官服/B 服通吃，含 `.bak` 还原） | 多为**直接替换 `gfsdk.dll`** 或补丁另行准备，版本强绑定 |
| 可玩度与维护 | 高（主线/肉鸽六主题增强、运行稳定、脚本完善） | 早期阶段（部分建角、开场剧情、场景/传送、队伍管理，商店/触发/完整剧情普遍欠缺） |
| 一键部署门槛 | 低（Python 虚拟环境 + `start-pc.bat` 自动识别与端口回退） | 较高（需 `.NET 8/10 SDK` 或 `Zig 0.16.0-dev`、匹配历史版本客户端、部分依赖 MongoDB） |

---

## 三、本地私服 / 服务端模拟器汇总

### 1. [MeChen618/Endfield](https://github.com/MeChen618/Endfield)（当前最活跃）
- **技术栈**：C#（x64 `.NET 8 SDK`）+ Protobuf + 便携版 MongoDB + PowerShell 脚本
- **活跃度**：`6⭐` · 最近推送 `2026-12-21`（`2026-12-20` 导入 `Campofinale 1.7.2 r18`）
- **目标版本**：终末地**国服 `1.7.2`**（Campofinale r18）
- **仓库内容**：包含 C# 服务端源码、Protobuf 协议定义、游戏数据表、便携 MongoDB 运行时及验证工具
- **已支持 / 未完成**：
  - 已支持：创建角色、部分开场剧情、队伍管理、部分活动与卡池功能
  - 未完成：剧情事件、触发区域的持久化计数、商店目录仍不完整
- **本地服务默认端口**：
  - `127.0.0.1:10001` — 调度服务与状态检查（`GET /serverStatus` 返回 `Online` 与 `1.7.2`）
  - `127.0.0.1:30080` — 游戏 TCP
  - `127.0.0.1:37017` — MongoDB
- **关键启动方式与备注**：
  - `dotnet build .\server\src\Campofinale.csproj -c Release`
  - `.\run\start-local.ps1 -NoBuild` / 停服：`.\run\stop-local.ps1`
  - 剧情测试档案 UID `172000001`，自动回归保留 UID `91721720000001000`
  - 默认游戏流量**未加密**；**不包含客户端本体及客户端补丁**，需另行准备
  - 备份关键路径：`run/mongodb-data/`、`run/server_config.json`（含自动生成的 `dispatchServer.aesKey`，勿提交 Git）

### 2. [JasmineLeaves/M0llyps](https://github.com/JasmineLeaves/M0llyps)（MollyPS）
- **技术栈**：C# 14（`.NET 10 SDK`）
- **许可证**：`PolyForm Noncommercial 1.0.0`
- **活跃度**：`7⭐` · 最近推送 `2026-10-17`
- **目标版本**：`OS_WIN_REL_1.6.3` Windows x64 客户端
- **已列功能**：Scenes（场景）、Teleportation（传送）、Team management（队伍管理）
- **客户端补丁**：仓库内包含 `Patch/gfsdk.dll`
- **备注**：README 克隆命令指向 `xibei1204/m0llyps.git`，使用时需注意仓库来源与文件一致性校验

### 3. [refield-industries/LR-S](https://github.com/refield-industries/LR-S) + [refield-industries/LR-C](https://github.com/refield-industries/LR-C)
- **技术栈**：Zig（`LR-S` 要求 `0.16.0-dev.2510`，`LR-C` 要求 `0.16.0-dev.2368`）
- **活跃度**：`LR-S` `27⭐`（`2026-02-08`），`LR-C` `11⭐`（`2026-02-07`）— 已数月未更新
- **上游镜像地址**：`https://git.xeondev.com/LR/S.git`、`https://git.xeondev.com/LR/C`
- **目标版本**：旧版客户端 **`1.0.14`**
- **工作原理**：
  - `LR-S` 拆分为 `confsv` 与 `gamesv` 两个服务进程，调试登录窗支持输入纯数字 UID 登录
  - `LR-C` 通过替换游戏目录中的 `gfsdk.dll` 实现：本地请求重定向、移除当前未实现的加密、禁用镜头视角透明化（审查）机制
- **局限**：版本较旧且停更，仅适合作为早期协议/逆向思路参考

### 4. 其他零星仓库（体量极小，仅作存档）
- [Personal-Stuffs-johnmart19/endfield-android-server](https://github.com/Personal-Stuffs-johnmart19/endfield-android-server)（Java，`0⭐`，`2026-12-01`）— Android 主机与本地连接诊断工具
- [Flexiboard64/EndFieldServer](https://github.com/Flexiboard64/EndFieldServer)（`0⭐`，`2026-10-02`）
- [Yoshino-Loli/CampofinalePsV2](https://github.com/Yoshino-Loli/CampofinalePsV2)（`0⭐`，`2025-03-23`）

---

## 四、离线数据研究工具（推荐优先切入）

| 项目 | 技术栈 / Star / 最近推送 | 说明 |
| :--- | :--- | :--- |
| [Variante/endfield_research_kit](https://github.com/Variante/endfield_research_kit) | Python · `45⭐` · `2026-12-20` | 终末地游戏数据解析与研究工具包，内置 WebUI，可浏览剧情与各类游戏数据；无需修改客户端或搭建私服 |

---

## 五、活跃周边工具 / Mod / UI 生态（非私服）

| 项目 | 技术栈 | Star | 最近推送 | 简介 |
| :--- | :--- | ---: | :--- | :--- |
| [AliceJump/ok-end-field](https://github.com/AliceJump/ok-end-field) | Python | 578 | `2026-12-17` | 基于 `ok-script` 开发的终末地自动化脚本 |
| [DDDuoDuo/EndfieldHUD](https://github.com/DDDuoDuo/EndfieldHUD) | C++ | 570 | `2026-12-23` | 终末地风格桌面 HUD 小组件 |
| [Logical-Byte/endfield-essence-recognizer](https://github.com/Logical-Byte/endfield-essence-recognizer) | Python | 488 | `2026-12-19` | 基质识别与留存筛选小助手（EER） |
| [Dr-hydra/Better-Endfield](https://github.com/Dr-hydra/Better-Endfield) | C++ | 402 | `2026-12-22` | 模块化 Windows/Android 工具箱（BEM 模型 Mod、原生插件、MMD、相机/UI、语音、标题界面自定义、PC 战斗/抽卡工具） |
| [wakka810/3dmigoto-arknights-endfield](https://github.com/wakka810/3dmigoto-arknights-endfield) | HLSL | 250 | `2026-12-18` | 终末地 3DMigoto 渲染 Mod 框架 |
| [OedoSoldier/Endfield-Poser](https://github.com/OedoSoldier/Endfield-Poser) | C++ | 235 | `2026-12-23` | 终末地姿态/模型相关工具 |
| [bhaoo/endfield-gacha](https://github.com/bhaoo/endfield-gacha) | Rust | 216 | `2026-12-22` | 寻访（抽卡）统计工具（官服/B 服/国际服） |
| [Terra-Online/Atlos](https://github.com/Terra-Online/Atlos) | TypeScript | 182 | `2026-12-22` | 社区共建互动地图 |
| [Lieyuan621/Endaxis](https://github.com/Lieyuan621/Endaxis) | TypeScript | 156 | `2026-12-22` | 排轴工具（Timeline Editor） |
| [sglkc/endfield-auto-daily](https://github.com/sglkc/endfield-auto-daily) | JavaScript | 17 | `2026-02-04` | 基于 GitHub Actions 的每日签到 |
| [3aKHP/Endfield-MCP](https://github.com/3aKHP/Endfield-MCP) | TypeScript / Bun | 7 | `2026-12-21` | 面向终末地同人创作的 MCP Server |
| [moton16/better-endfield-gacha](https://github.com/moton16/better-endfield-gacha) | TypeScript | 2 | `2026-12-01` | 本地抽卡记录管理与分析工具（B 服/官服/国际服） |

---

## 六、风险与合规边界

> [!WARNING]
> 1. **封号与反作弊风险**：`LR-C`、`M0llyps` 等替换 `gfsdk.dll`、关闭加密或绕过校验的做法，**严禁直接应用于登录过正式官服/B 服账号的游戏目录**，测试时务必使用独立副本与纯离线/测试环境。
> 2. **二进制来源安全**：来路不明的预编译 DLL（如第三方 `gfsdk.dll`）存在供应链与恶意代码风险；建议优先审阅源码或使用隔离虚拟机/沙盒评估。
> 3. **版权与协议**：各仓库仅用于个人技术研究与机制分析，禁止商用及对外分发游戏本体数据或客户端补丁。
> 4. **密钥与配置**：`MeChen618/Endfield` 生成的 `run/server_config.json`（含本地 `aesKey`）不应提交至 Git 仓库，且默认仅监听 `127.0.0.1` 无加密，请勿暴露至公网。

---

## 七、去公司继续对接的评估清单

- [ ] **明确目标场景**：
  - 若目标是**剧情/数据结构/资源研究** → 优先拉取并试用 `Variante/endfield_research_kit`（风险最低、无客户端改造需求）。
  - 若目标是**本地服务端协议与可玩性验证** → 重点跟进 `MeChen618/Endfield`（国服 `1.7.2`、更新最新、带 Protobuf 与便携 MongoDB），并辅以 `LR-S`/`LR-C`（Zig 架构与早期 `gfsdk.dll` 补丁思路）做对照。
  - 若目标是**客户端侧体验/视觉工具链** → 参考 `Dr-hydra/Better-Endfield` 与 `3dmigoto-arknights-endfield`。
- [ ] **准备对应开发环境**（当前家用机尚未安装 `.NET SDK` 与 `Zig`）：
  - `MeChen618/Endfield`：Windows x64 + `.NET 8 SDK` + 可访问 NuGet
  - `JasmineLeaves/M0llyps`：`.NET 10 SDK` + `OS_WIN_REL_1.6.3` 客户端
  - `LR-S` / `LR-C`：`Zig 0.16.0-dev.2510` / `0.16.0-dev.2368` + `1.0.14` 客户端
- [ ] **确认端口与本地隔离**：如同时跑本家方舟与终末地，确保端口不冲突（方舟默认 `8443` / 本机已自动回退 `18443`；Campofinale 使用 `10001`、`30080`、`37017`）。
- [ ] **评估是否复刻 `ArknightsCS` 的工程化模式**：若后续要搭建终末地研究工作区，可借鉴本仓库的 Git Submodule 管理 + 幂等补丁脚本 + `.bat`/`PowerShell` 一键启动与端口自动回退设计。
