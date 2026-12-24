# ArknightsEndifieldCS

面向 **Windows PC** 的《明日方舟：终末地》开源本地服务端与研究工作区（**路线 B**），工程结构复刻 [ArknightsCS](https://github.com/QWQcool/ArknightsCS)，通过 **Git Submodules** 引用零黑盒的 GPL 开源上游 `LR/S` 与 `LR/C`：

```text
ArknightsEndifieldCS/
├── server/                         # submodule -> https://github.com/QWQcool/Endfield-LR-S.git（cn-enhanced，基于 LR/S Fork，含 7 编队 + 1.7.2 干员/武器抽卡）
├── client/                         # submodule -> https://git.xeondev.com/LR/C.git（Zig 0.17.0 开源客户端补丁）
├── start-pc.bat                    # 一键双击启动：自动编译 -> 引导冷备/补丁 -> 起双服 -> 拉起 Endfield.exe
├── restore-pc.bat                  # 一键双击还原：从 .bak 校验 SHA256 并还原客户端 DLL
├── patches/
│   └── apply_patches.py            # 幂等补丁管理（国服 HgSdkLogOutAndRemove + beyond.hycdn.cn CDN 放行）
├── scripts/
│   ├── common.ps1                  # 公共工具：便携 Zig 0.17.0 下载校验、端口检测、SDK DLL 识别
│   ├── setup.ps1                   # 初始化子模块、应用补丁、准备 Zig 0.17.0 并编译 server 与 client
│   ├── update.ps1                  # 重置补丁 -> 拉取上游更新 -> 重打补丁 -> 重新编译
│   ├── test-server.ps1             # 本地冒烟测试（HTTP/国服 appId=3 加密配置、gamesv TCP、DLL 导出表）
│   ├── start-pc.ps1                # start-pc.bat 后端：自动编译、官服目录防误改、补丁校验、起服并自动拉起客户端
│   ├── start-server.ps1            # 仅启动本地 confsv + gamesv（支持 -SeparateWindows，Ctrl+C 双停）
│   ├── clone-client.ps1            # 冷备克隆官服客户端到隔离目录（robocopy 多线程）
│   ├── setup-pc.ps1                # 向隔离副本部署自编译开源 LR/C（国服 hgsdk.dll / 国际服 gfsdk.dll，备份 .bak）
│   └── restore-pc.ps1              # 从 .bak 校验 SHA256 并干净还原客户端 DLL
├── tools/                          # （已 gitignore）便携版 Zig 0.17.0 目录
├── .local/                         # （已 gitignore）运行日志、client_state.json
└── endfield_ecosystem_summary.md   # 生态调研总结文档
```

> 本仓库**不包含、不分发**任何游戏客户端本体、版权数据或闭源预编译 DLL；`server/` 与 `client/` 均通过 Git Submodules 直接拉取开源上游并在本机用 Zig `0.17.0` 源码编译。

## 一键双击启动（推荐）

换新电脑（如回家）后的完整流程：

1. **带子模块克隆本仓库**：
   ```powershell
   git clone --recursive https://github.com/QWQcool/ArknightsEndifieldCS.git
   ```
2. **下载官方国服 `1.7.2` 客户端并下完游戏内资源**。
3. **直接双击根目录的 `start-pc.bat`**，脚本会自动完成：
   - 若尚未编译：自动初始化子模块、应用国服补丁、下载便携版 Zig `0.17.0` 并编译 `lr-confsv.exe`、`lr-gamesv.exe`、`gfsdk.dll`
   - 若首次选择客户端：弹窗让你选择 `Endfield.exe`；若选到 `Hypergryph Launcher\games\...` 正式目录，会给出三个选项：
     - **`[J]` 零空间轻量联接模式（硬盘紧推荐，额外 `<1 GB`）**：只复制程序/DLL，通过 NTFS Junction 共享 `Endfield_Data` 与 `CefView` 到 `<盘符>:\ArknightsEndifieldClient_Junction`，官服 `hgsdk.dll` 一字节不动（注：官服后续大更会同步更新共享资源）
     - **`[F]` 完整冷备克隆（额外 `~71 GB`）**：独立复制到 `<盘符>:\ArknightsEndifieldClient_1.7.2`，可锁版本不受后续官服大更影响
     - **`[D]` 原地直改（额外 `0 GB`）**：直接给选中目录打补丁（切回官服前务必先双击 `restore-pc.bat`）
   - 自动检查并部署最新编译的开源 `LR/C`（国服自动备份 `hgsdk.dll -> hgsdk.dll.bak`）
   - 启动 `confsv`（`127.0.0.1:10001`）与 `gamesv`（`127.0.0.1:30000`），待端口就绪后自动拉起隔离副本 `Endfield.exe`
   - 看到 ASCII art 控制台弹出后，在调试登录窗口把随机字符改成**纯数字 UID** 即可进入测试
   - 退出游玩后在 `start-pc.bat` 窗口按 `Ctrl+C` 会同时停止 `gamesv` 与 `confsv`

> [!WARNING]
> 1. **严禁直接修改登录正式官服/B 服账号的游戏目录**。始终在隔离冷备副本上运行补丁与私服。
> 2. **时间窗口提醒**：当前 `1.7` 版本周期预计持续至 `2027-01-07`；留存一份 `1.7.2` 冷备副本可保证后续官服升级到新大版本后仍能随时回测当前基线。

## 环境要求

- Windows 10 / 11（x64）
- Git
- Python **3.12+**（已加入 `PATH`，用于补丁管理脚本与 PE 导出表自检）
- **Zig `0.17.0`**（无需手动安装：`setup.ps1` / `start-pc.bat` 会自动下载便携版到 `tools/zig-x86_64-windows-0.17.0/`）
- 官方《明日方舟：终末地》Windows PC 客户端（当前对接国服 `1.7.2`）

## 分步命令说明（可选）

### 1. 仅初始化与编译

```powershell
.\scripts\setup.ps1
```

### 2. 本地冒烟测试（无需客户端）

```powershell
.\scripts\test-server.ps1
```

自动校验：
- `lr-confsv.exe` 监听 `127.0.0.1:10001` 并正常返回 `/get_server_list`、`/api/game/get_latest`（`1.7.2`）、`/api/game/get_latest_resources`（`12641590-7`）
- 国服 `appId=3` 加密配置接口 `/api/remote_config/v2/canary?appId=3&configName=game_config|network_config` 返回合法 Base64 载荷
- `lr-gamesv.exe` 正确加载 `assets/` 并监听 `127.0.0.1:30000`
- 自编译 `client\zig-out\bin\gfsdk.dll` 的 PE 导出表同时包含国服 `HgSdkInit`、`HgSdkLogOutAndRemove` 与国际服 `GFSdkInit`
- 测试结束后清理进程并确认端口释放

### 3. 手动冷备克隆 / 轻量联接隔离副本

```powershell
# 完整冷备克隆（~71 GB，锁死 1.7.2 版本不受后续官服大更影响）
.\scripts\clone-client.ps1 -SourceDir "D:\Hypergryph Launcher\games\Arknights Endfield" -TargetDir "D:\ArknightsEndifieldClient_1.7.2"

# 零空间轻量联接模式（<1 GB，通过 NTFS Junction 共享 Endfield_Data 与 CefView，官服 DLL 完全纯净）
.\scripts\clone-client.ps1 -SourceDir "D:\Hypergryph Launcher\games\Arknights Endfield" -TargetDir "D:\ArknightsEndifieldClient_Junction" -Junction
```

> **安全删除轻量联接目录提示**：以后如果要删除 `-Junction` 创建的目录，请先用 `rmdir "D:\ArknightsEndifieldClient_Junction\Endfield_Data"` 与 `rmdir "D:\ArknightsEndifieldClient_Junction\CefView"` 解除联接（或直接用资源管理器删除），**不要**在 PowerShell 5.1 中对父目录执行 `Remove-Item -Recurse`。

### 4. 手动部署 / 还原客户端补丁

```powershell
# 部署到隔离副本（重复运行不会覆盖已有的 .bak 备份）
.\scripts\setup-pc.ps1 -ExePath "D:\ArknightsEndifieldClient_1.7.2\Endfield.exe"

# 还原（或直接双击 restore-pc.bat）
.\scripts\restore-pc.ps1
```

### 5. 仅启动服务端（不自动拉起客户端）

```powershell
.\scripts\start-server.ps1
# 或拆成两个独立窗口方便看实时日志
.\scripts\start-server.ps1 -SeparateWindows
# 或通过一键启动器只起服
.\start-pc.bat -NoLaunch
```

## 已整合增强特性（`QWQcool/Endfield-LR-S` `cn-enhanced`）

`server/` 子模块默认跟踪自建 Fork [QWQcool/Endfield-LR-S](https://github.com/QWQcool/Endfield-LR-S) 的 `cn-enhanced` 分支（并保留独立干净分支 `feat/team-management`、`feat/gacha-1.7`，方便实机验证后分别向 `https://git.xeondev.com/LR/S` 提 PR）：

1. **完整 7 编队管理（`feat/team-management`）**：
   - 新建存档默认创建 `01`~`07` 共 7 支编队（`01` 为默认 4 人队，`02`~`07` 为空队）；老存档自动补齐至 7 队。
   - 完整支持配置成员（`CS_CHAR_BAG_SET_TEAM`）、切换队长并刷新场景（`CS_CHAR_BAG_SET_TEAM_LEADER`）、切换当前出战编队（`CS_CHAR_BAG_SET_CURR_TEAM_INDEX`）、UTF-8 安全编队改名（`CS_CHAR_BAG_SET_TEAM_NAME`）及持久化保存。
2. **`1.7.2` 干员 + 武器抽卡模拟器（`feat/gacha-1.7`）**：
   - 内置 `1.7.2` 全部 **21 个干员池**（含 `special_1_7_1` 等）与 **25 个武器池**（含 `weaponbox_1_7_1` 与常驻池），登录动态同步全套抽卡券、嵌晶玉与武库配额。
   - 干员/武器独立概率与保底计数（默认干员 80 软/硬保底 + 120 大保底，武器 40 保底 + 80 大保底），抽到武器自动写入背包并下发 `SC_ITEM_BAG_SCOPE_MODIFY`，抽卡记录持久化至 `server/store/player/<uid>/gacha`。
   - **可选配置开关**：编辑 `server/assets/configs/GachaConfig.json`：
     - `"unlock_all_chars": true`（默认）：新 UID 全图鉴 38 干员 90 级满潜，抽卡走模拟器重复转化看演出与保底；
     - `"unlock_all_chars": false`：新 UID 仅携带 `starter_char_ids` 开局 4 人，抽卡可真正解锁新干员（`SC_CHAR_BAG_ADD_CHAR`）并提升潜能。

## 补丁管理、同步上游与开源贡献

`patches/apply_patches.py` 当前内置三项幂等国服兼容补丁（均作用于 `client/`，不污染上游历史）：
1. **`cn_hgsdk_logout_and_remove`**：在 `client/src/proxy_exports.zig` 补齐国服 `1.7.2` 原版 `hgsdk.dll` 存在但上游 `LR/C` 缺失的导出函数 `HgSdkLogOutAndRemove`。
2. **`cn_cdn_passthrough`**：在 `client/src/root.zig` 的 `WebRequestPatch` CDN 白名单中补齐国服资源域名 `beyond.hycdn.cn`（上游仅放行国际服 `beyond.hg-cdn.com`）。
3. **`lrc_file_log_and_safe_init`**：将 `LR/C` 初始化步骤与日志同步写入游戏目录 `lrc.log` 方便排障，并将各 IL2CPP Hook 改为非 panic 的错误返回（避免早期启动阶段单例尚未构造时触发 `ReleaseSafe` 崩溃）。

```powershell
# 检查当前本地补丁状态
python patches/apply_patches.py --check

# 重置补丁 / 手动应用补丁
python patches/apply_patches.py --reset
python patches/apply_patches.py

# 一键拉取 LR/S & LR/C 最新提交、重打补丁并重新编译
.\scripts\update.ps1
```

- **贡献上游 PR 建议**：临时国服兼容修复先放在 `patches/apply_patches.py` 的 `PATCHES` 注册表中；验证稳定后在干净的 `server/` 或 `client/` 分支上提交至 `https://git.xeondev.com/LR/S` 或 `https://git.xeondev.com/LR/C`。
- **净室实现原则**：若对照社区其他实现梳理协议字段，提交到开源上游的代码须自行独立编写并经实机抓包/资源表验证，不混入任何闭源 DLL 或无明确授权代码。

## 端口与多项目隔离

| 项目 | 端口 | 说明 |
| :--- | :--- | :--- |
| 本仓库 `lr-confsv` | `127.0.0.1:10001` | 配置/调度/资源版本 HTTP（与上游 `LR/C` 硬编码目标一致） |
| 本仓库 `lr-gamesv` | `127.0.0.1:30000` | 游戏主 TCP 服务（与上游 `/get_server_list` 返回一致） |
| 本家 `ArknightsCS` | `127.0.0.1:8443`（或 `18443`） | 互不冲突，可同时运行 |

## 后续可选扩展

- **离线资源与剧情研究**：可按需添加子模块 [Variante/endfield_research_kit](https://github.com/Variante/endfield_research_kit)，零侵入解析本地客户端剧情、数值表与地图资源，配合新版本 `LR/S` 表更新与 PR 开发。
- **生态全景参考**：见 [endfield_ecosystem_summary.md](endfield_ecosystem_summary.md)（注：真实活跃的 `LR/S` 与 `LR/C` 上游位于 `https://git.xeondev.com/LR/`，GitHub 上的 `refield-industries` 为历史旧镜像）。
