# ArknightsEndifieldCS

面向 **Windows PC** 的《明日方舟：终末地》开源本地服务端与研究工作区（**方案 3：自建 `.NET 9 (C#)` 统一单进程服务端 + 复用开源 `LR/C` 客户端补丁与协议资产**），同时保留 `server/` Zig `Endfield-LR-S` 参考子模块随时回退对比。

```text
ArknightsEndifieldCS/
├── ef-server/                      # 自建 .NET 9 单进程服务端（M0 + M1 + M2）
│   ├── ArknightsEndfield.sln       # Endfield.Proto / Endfield.Server / Endfield.Overlay / Endfield.Launcher / Endfield.Launcher.Bootstrap / Endfield.Tests
│   ├── scripts/
│   │   ├── sync-assets.py          # 同步 endfield.proto 与静态配置（默认保留已有 1.7.2 提取表，支持 --force 与 --from-client）
│   │   ├── normalize_proto.py      # 构建期规范化 proto3 顶层枚举命名冲突（100% 线协议兼容）
│   │   ├── inspect-client.py       # 客户端版本嗅探 + 5 项 LR/C 与 VFS 兼容性体检（含 trainer 19/19 与去虚化符号）
│   │   ├── extract-client-tables.py# 离线净室解包核心 25（15 表 + 10 配置）+ 扩展 142 份真实表（含 TimeRangeTable）与快照 diff
│   │   ├── extract-il2cpp-diff.py  # 离线 IL2CPP Protobuf / 玩法枚举提取、diff 与 Day-0 proto 导出
│   │   ├── extract-launcher-media.py# 离线提取 1.7.2 官方透明干员立绘、循环动态视频与 Wwise 中/日双语干员语音（支持 curated / all 与 --voice-langs）
│   │   └── generate-launcher-icon.py# 生成终末地工业多分辨率 Windows 图标（16–256px .ico，嵌入启动器与根目录可执行文件）
│   ├── docs/
│   │   └── box-import.example.json # 官服阵容/练度离线 Box 导入模板
│   ├── src/
│   │   ├── Endfield.Proto/         # Grpc.Tools 自动生成 17,072 行 Protobuf + MessageRegistry
│   │   ├── Endfield.Server/        # 单进程三端口（HTTP :10001 / TCP :30000 / Web GM :10088，456/473 CS_*）
│   │   ├── Endfield.Overlay/       # 独立 .NET 9 DX11 透明 ImGui 悬浮修改器（轻量化 3D ESP 引擎 + 实时去虚化开关 + UIPI/路径守卫）
│   │   ├── Endfield.Launcher/      # .NET 9 WPF + WebView2CompositionControl 无边框透明破框毛玻璃启动器 V2.1（官/私服双模护栏 / 中日双语语音 / 新人向导 / EFMI Mod 管理）
│   │   └── Endfield.Launcher.Bootstrap/ # 单文件根目录入口 ArknightsEndfieldCS.exe 源码（零黑框闪现 + 自动检测重编）
│   └── tests/Endfield.Tests/       # 101 项无头 TCP Protobuf + HTTP + 启动器/官服护栏与无损暂存 + 多客户端并发与重启持久化测试
├── docs/images/                    # 桌面启动器、Web GM 控制台与实机预览截图
├── prebuilt/                       # Git LFS 托管的开源预编译 gfsdk.dll + gfsdk.meta.json（免 Zig 零编译自动兜底，本地 client/zig-out 优先）
├── server/                         # submodule -> QWQcool/Endfield-LR-S（Zig 参考实现，-Server Legacy）
├── client/                         # submodule -> LR/C（Zig 0.17.0 开源客户端补丁源码，保持独立可随时自编译）
├── patches/apply_patches.py        # 8 项幂等补丁（国服适配 + 桥接 v3 完整去虚化 + EFMI d3d11 共存守卫 + RIP 重定位 + 自定义服地址）
├── ArknightsEndfieldCS.exe         # 推荐入口：自带终末地徽标图标的根目录单文件桌面启动器（双击即启，零黑框闪现）
├── start-launcher.bat / start-pc.bat / start-overlay.bat / restore-pc.bat  # 脚本兜底启动器 / CLI 一键启动 / 悬浮窗 / 还原补丁
├── scripts/                        # setup.ps1 / start-pc.ps1 / start-server.ps1 / start-overlay.ps1 / test-server.ps1 / clone-client.ps1 / upgrade-version.ps1
└── endfield_ecosystem_summary.md   # 生态调研总结文档
```

> 本仓库**不包含、不分发**任何游戏客户端本体、版权数据或闭源预编译 DLL（`prebuilt/gfsdk.dll` 为本仓库开源 `client/` + `patches/apply_patches.py` 透明编译产物，附 `prebuilt/gfsdk.meta.json` 完整 SHA256 与提交溯源）；1.7.2 运行时表/配置已通过离线净室脚本生成并入库方便多端同步，如需重新从本机隔离副本提取，执行 `python ef-server\scripts\extract-client-tables.py --client-dir "<隔离副本路径>" --include-core`。

## 界面预览（Screenshots）

### 实机游戏画面

| **实机大世界场景（本地私服直连 1ms）** | **游戏内活动签到界面（支持官服排期与按需开关）** |
| :---: | :---: |
| ![实机大世界场景](docs/images/ingame-world.jpg) | ![游戏内活动签到界面](docs/images/ingame-checkin.jpg) |

### 桌面启动器 `Endfield.Launcher` V2.1（`.NET 9` 无边框透明破框毛玻璃 · 100% 离线官方语音 / 渐进折叠控制台 / 纯净赏鉴模式）

双击根目录 **`ArknightsEndfieldCS.exe`**（自带终末地徽标图标，亦保留 `start-launcher.bat` 作为脚本兜底）即可无黑框闪现直接拉起 V2.1 桌面总控台（默认进入 **Tier 1 收缩纯净主页** 展示破框干员立绘与帝江号动态舞台；顶部一键滑出 **Tier 2 浮动控制台**、**`👁` / `H` Tier 0 纯净赏鉴全隐藏 UI 模式**，并内置 **1.7.2 官方干员语音播放、4 柱声波均衡器、点击戳一下浮动气泡** 与立绘直接拖拽/滚轮缩放微调）：

| **Tier 1 默认收缩纯净主页（破框立绘与动态舞台）** | **Tier 2 展开浮动控制台（快捷启停与自检面板）** |
| :---: | :---: |
| ![Tier 1 默认收缩纯净主页](docs/images/endfield-launcher-hero-v3.png) | ![Tier 2 展开浮动控制台](docs/images/endfield-launcher-console-v3.png) |
| **官方干员语音播放与戳一下互动气泡** | **Tier 0 纯净赏鉴全隐藏 UI 模式（`👁` / `H`）** |
| ![官方干员语音播放与戳一下互动气泡](docs/images/endfield-launcher-voice-v3.png) | ![Tier 0 纯净赏鉴全隐藏 UI 模式](docs/images/endfield-launcher-pure-v3.png) |

### 本地 Web GM 控制台 V2（默认简体中文 / 一键中英切换 · 日间工程纸 / 暗黑战术双主题）

以下为隔离演示存档（`demo01`）下的本地 Web GM 控制台 V2 实拍（`http://127.0.0.1:10088`）：

| **01 控制台与实时协议终端** | **05 活动排期与防卡死治理** |
| :---: | :---: |
| ![01 控制台与实时协议终端](docs/images/endfield-gm-console-v2.png) | ![05 活动排期与防卡死治理](docs/images/endfield-gm-activities-v2.png) |
| **02 干员与武器档案管理** | **04 1.7.2 卡池协议热重载** |
| ![02 干员与武器档案管理](docs/images/endfield-gm-roster-v2.png) | ![04 1.7.2 卡池协议热重载](docs/images/endfield-gm-gacha-v2.png) |
| **03 离线 Box 与存档快照 I/O** | **暗黑战术主题预览（Tactical Dark）** |
| ![03 离线 Box 与存档快照 I/O](docs/images/endfield-gm-box-v2.png) | ![暗黑战术主题预览](docs/images/endfield-gm-dark-v2.png) |

> *更多实机画面（`Endfield.Overlay` 悬浮窗同框、抽卡、协议通行证 `bp_08`、工厂 AIC、帝江号）将在下轮实机游玩后继续补入 `docs/images/`。*

## 核心特性（已覆盖 `456 / 473` 条 `CS_*` 协议，单人 + 多人可玩协议全覆盖）

- **M0 基线全对齐**：
  - 单进程承载 HTTP 配置服（`127.0.0.1:10001`，含国服 `appId=3` & 国际服 `appId=1003` AES-128-CBC 加密）与 TCP 游戏服（`127.0.0.1:30000`，CRC32 校验、`CS_MERGE_MSG` 解包）。
  - 完整登录系统同步、进场景/移动/传送/遣返、7 编队管理（含中文 UTF-8 15 字节安全截断、连携技顺序、编队记录与培养计划）、`1.7.2` 21 干员池 + 25 武器池保底抽卡与 `GachaConfig.json` 热重载。
  - Schema v3 可读 JSON 持久化（`ef-server/store/players/<uid>.json`，原子替换写入，兼容 v1/v2 存档无损自动升级）。
- **M1 可玩性工具化**：
  - **本地 Web GM 控制台（`http://127.0.0.1:10088`）**：与 `:10001` 端口隔离、100% 离线终末地协议终端风单页应用（V2 架构：**默认简体中文并支持一键中英双语切换**，默认**日间工程纸**工业白主题并支持一键切换**暗黑战术**主题，配备顶部存档切换弹层与右侧滑出目录抽屉）；`02 干员武器`（干员列表、已装备武器、武器库、装备者）、右侧滑出目录抽屉与 `04 卡池配置` 初始干员徽章均自动解析并展示**真实中英文干员/武器名称**（随中英切换联动，小字弱化保留模板 ID，支持按中英文名筛选与 `datalist` 自动补全添加）；支持在线会话实时推包、GM 命令终端、道具/干员/武器目录检索、完整存档导入/导出（`CopySaveDataIntoLive` 覆盖全部新系统字段）、**自定义邮件发送（在线实时推包）**、**未注册 `CS_*` 协议遥测面板**、`GachaConfig.json` 在线编辑热重载，以及 **`05 活动排期` 可视化热重载管理**（按 `official` 官服排期 / `version_1_7` 1.7 冻龄 / `custom` 自定义白名单与单活动覆写实时推送 `SC_ACTIVITY_SYNC`）。
  - **离线 Box 导入/导出器**：基于 [box-import.example.json](ef-server/docs/box-import.example.json) 一键映射干员、等级、突破、潜能、技能、武器精炼与 7 支编队（纯离线 JSON，不接触官服账号凭据与目录）。
  - **干员/武器/装备/基质养成 + 背包/钱包/商店**：完整支持干员升级/突破/天赋/潜能/技能、武器经验/突破/精炼/换装/锁星/分解、装备制作/穿脱/套装/强化/预设方案/回收/战术药品（13 条 `CS_EQUIP_*`）、武器基质重铸/强化/拆解/镶嵌/心愿单（`CS_GEM_*` + `CS_WEAPON_*`）、背包仓库互转/销毁/倒瓶/失物招领与真实 1.7.2 商店（37 商店 / 1,133 商品 + 地区渠道升级与潜能兑换）。
- **M2 核心玩法扩展与离线解包**：
  - **净室离线解包**：`python ef-server\scripts\extract-client-tables.py --client-dir "D:\ArknightsEndifieldClient_1.7.2" --include-core` 从隔离副本离线提取 **核心 25（15 表 + 10 配置，含热重载 `ActivityConfig.json`）+ 扩展 142 份真实 1.7.2 JSON 文件**（新增 `TimeRangeTable.json` 495 条官方活动排期，含 7 张真实 `BattlePass*` 表对齐 `bp_08`，支持直接只读访问本地客户端或隔离副本）。
  - **战斗结算、副本与能量淤积点**：`CS_BATTLE_OP` 血量/技力同步、击杀怪物掉落与拾取、阵亡复活/营地休整、481 个真实副本生命周期与倍率领奖，以及能量淤积点词条定制与真实基质掉落（`CS_WORLD_ENERGY_POINT_*`）。
  - **任务/剧情/对话与探索交互**：基于真实 591 任务与 5,314 子目标的任务状态机、对话/引导/Bitset/`PRTS` 档案（`CS_PRTS_*`）、地图动静态标点与追踪、环境监测站（`CS_KITE_STATION_*`）、地区仓库货运委托（`CS_DOMAIN_DEPOT_*`）、回收站（`CS_RECYCLE_BIN_*`）、据点委任与物资出售（`CS_SETTLEMENT_*`）、地区建设领奖（`CS_DOMAIN_DEVELOPMENT_*`）。
  - **基建/工厂 AIC 全量模拟（含进阶 26 条）**：建筑放置/移动/拆解/开关/配方/连线/缓存互转、电力网络动态计算、手搓与枢纽工坊制造，以及**蓝图系统（保存/编辑/分享码/导入/删除，无损 Protobuf 持久化）、农田种植/浇水/施肥/收获与自动农植机、枢纽跨区物流路线、面板商店（含区域扩大与公交上限副作用）、污水处理厂升级、奇观领奖、装饰获得与作用域选项**。
  - **帝江号基地（全量 51 条）与日常系统**：舱室建造/升级/拆除、干员排班与送礼收礼、制造站、培养舱、会客室线索/信息交流/音乐/展示、远征派遣、展示柜与一键收获；另含邮件（8 条）、红点消除（6 条）、通行证（4 条）、成就展示、签到与日历、冒险手册/活跃度领奖及生日设置。
  - **其余单人玩法与系统全补齐（新增 132 条）**：旅社经营全流程（`CS_INN_MANAGEMENT_*` 24 条）、牧场（6 条）、靶场（3 条）、周常突袭（9 条）、牌局战斗/副本（8 条）、竞速副本（3 条）、多阶段活动与抽奖/活动编队（17 条）、场景脚本/触发器/召唤/刷怪波次与副本扩展（专注模式/跑酷/危机合约/爬塔/饭盒存体力 33 条），以及个人名片与角色展示（9 条）、SNS 对话（4 条）、百科（2 条）、NPC 元数据（2 条）、客户端设置/统计/小游戏/拍照领奖/月卡/跳章等系统接口（12 条）。
  - **多人联机基建、社交闭环与 1.7 牌桌小游戏（新增 50 条）**：全局唯一 `RoleId`/`ShortId`、同 UID 重复登录自动存盘并顶号踢旧连接、`--public-host` 可路由 `/get_server_list`、**好友申请/列表/备注/黑名单/搜索/推荐 + 实时私聊（预设文本/表情/社交建筑/蓝图卡片/牌桌邀约，在线推包）+ 帝江号互访/外部角色移动广播/助力/赠线索/信息交流会 + 好友商店查价/地区仓库代运/好友排行**（34 条 + 5 个现有模块跨玩家真联动），以及**快速匹配/匹配房/游玩房与全 AI 补位（16 条），内置权威回合制斗地主（14 牌型 3 人）、1.7 特色 21 点（`BlackjackV1D7` 遗物/商店/HP）与 `DemoGame` 引擎**。剩余仅 17 条非可玩消息（付费、反作弊、平台、调试及框架内部包）。

### 稳定性与安全加固亮点（Batch 1–5 已落地）

- **登录、活动排期治理与协议对齐**：补发 `SC_SCENE_CLIENT_ID_INFO`（消除客户端 `Client ID is not initialized.` 刷屏）、管理员身份严格收敛为唯一 `chr_9000_endmin`、修正 `GameVarType.Client` 与 `map01_lv001_hasPower`（变量 `80`）、`SCD_ITEM_GRID.id` 模板填充、真实 `bp_08` 通行证与 `ReflowNew`/商店分组/仓库去重（Schema v3 保持不变）；引入 **`TimeRangeTable.json`（495 条官方活动排期）+ 热重载 `ActivityConfig.json`** 治理登录签到活动，默认按官服真实排期仅开启常驻 14 日 `activity_checkin_1`，并在服务端**硬拦截缺失客户端 Prefab 的 `activity_pristine_access_v1d2`**（根治进游戏弹窗加载崩溃导致无 HUD 卡死）。
- **并发与帧安全**：超大仓库/蓝图按 `<= 58 KB` 分片下发防 65KB 断线锁号；斗地主/21点/Demo 真人掉线自动转 NPC 托管完局；`SessionRegistry.Unregister` 原子注销与大小写无关 UID 统一；坏档唯一时间戳备份并保护 `story` 预设；`MutateTwoPlayersAsync` 跨玩家双锁防丢消息；邮件原子落盘与多人结算并发防重发（`InFlightRewardRoleIds`）；快速匹配枚举与 `RoomGameId` 正确双向映射。
- **经济与玩法一致性**：武器箱商店真实发武器、出售先扣后付、实例销毁按 `Depot`（`1/2/3`）严格分派、无副作用库存查询、签到防双发与日历每日门控、任务/活动状态枚举 `Completed=2 / Rewarded=3` 与手册阶段去重、装备公式/基质强化校验、跨玩家全局蓝图分享码索引（`store/share_codes.json`）、物流委托全局唯一 ID 与状态机、场景提交防白嫖、飞船建造/升级全额校验与拆房记录持久化、统一副本会话注册表（`SCENE_IMPL_DUNGEON`）、传送权威场景与 `NaN/Inf` 坐标拦截，以及商店周期限购、回收站日冷却、统计 `(Type, Param)`、旅店主题 ID/暂停扣时、赛季塔星级记录、工厂面板动作 `5114`、月卡确认校验与未实现 `CS_*` Warning 日志。
- **启动脚本、补丁与控制端防护**：`setup-pc.ps1` / `restore-pc.ps1` / `start-pc.ps1` 内置 Junction 逃逸硬拦截、源码变更自动检测重编 Release、锁进程 PID 提示、`.bak` 先验后原子恢复、区域+哈希刷新检测及通配监听地址探测映射（`ConvertTo-ProbeHost`）；`apply_patches.py` 补丁 #8 增加 QuickEdit 回读校验；多账号同时在线时写类 Trainer API 未指定 `uid` 返回 `409 Conflict`。

### 桌面启动器、完整去镜头虚化与轻量化 3D ESP 亮点

- **`.NET 9` 无边框透明破框毛玻璃桌面启动器（`Endfield.Launcher` V2.1 + 根目录 `ArknightsEndfieldCS.exe`）**：双击根目录自带终末地徽标图标的 **`ArknightsEndfieldCS.exe`**（或兜底脚本 `start-launcher.bat`）自动检测构建并无黑框拉起独立桌面总控台（100% 离线、中英双语、原生 `WebView2CompositionControl` + `AllowsTransparency="True"` 无边框逐像素透明渲染，任务栏与 Alt-Tab 同步显示终末地定制图标）：
  - **三档渐进折叠控制台与 `👁`/`H` 纯净赏鉴模式**：默认启动为 **Tier 1 收缩纯净主页**，释放 85%+ 破框看板干员与帝江号动态舞台，右下角仅保留紧凑 `悬浮窗`/`EFMI` 快捷胶囊与伏特黄主启动按钮；点击顶部 `☰ 控制台` 滑出 **Tier 2 浮动控制台抽屉**（2×2 环境自检、悬浮窗/EFMI 开关、Web GM / Mod / 单启 / 高级设置 / 日志 2×3 快捷工具，`Esc` 或点击外部即收起）；点击右上角 `👁` 或按快捷键 `H` 一键进入 **Tier 0 纯净赏鉴全隐藏 UI 模式**（淡出全部顶栏、铭牌、按钮、提示气泡与边缘暗角，仅留右上角微显恢复按钮，`H`/`Esc`/点击复原）；
  - **官方 1.7.2 干员语音互动与方案 A 舞台直操**：集成真实 `<audio>` 语音引擎，左下角精简铭牌条内置 **4 柱跳动声波均衡器播放键**、语种标识与静音切换，短按干员立绘（“戳一下”）触发弹性互动、伏特黄涟漪、真实干员语音及自动渐隐的 `● 戳一下` 中英浮动台词气泡（音量 `0–100%` 与静音/语种偏好自动持久化）；支持 **方案 A 舞台直操**——直接在干员立绘上**左键拖拽平移、滚轮缩放（`60%–160%`）、双击或按 `R` 一键复位**（配合自动渐隐坐标 HUD），并保留深空帝江号暗色/塔卫二浅霜明昼/场景自适应三玻璃态、3D 视差、60fps 粒子引擎与自定义图片/视频拖拽导入；
  - **官方 1.7.2 立绘、动态视频与中/日双语干员语音（Git LFS 托管 + 本地按需提取）**：仓库通过 **Git LFS** 内置 12 位官方透明干员立绘/头像、8 段干员展示循环、10 套场景（6 段 720p VP9 循环 `.webm` 动态视频 + 4 张 1080p 场景静图）及 **96 段官方 1.7.2 中/日双语干员语音（12 干员 × 4 条 × `cn`/`jp`，含 48 段中文 + 48 段日语 `.mp3`）** 开箱即用；中文界面下 `auto` 模式默认优先播报中文语音，点击启动器语音切换键实时循环 `中` / `日`；也可通过 `ef-server/scripts/extract-launcher-media.py`（支持 `--mode curated|all`、`--voice-langs cn,jp` 与自动探测 `.local/tools/vgmstream/`）离线提取全部 29 段 UI 视频、37 位干员立绘与多语种语音；
  - **官服 / 私服双模切换与可配置官服安全护栏**：主舞台启动区与浮动控制台新增 **`[私服 | 官服]`** 一键模式切换；切至官服模式时显示 **`[🛡 官服护栏 · ⚙]`**（直达 `设置 -> 官服启动与安全护栏`），支持配置启动目标（默认唤起鹰角官方 `Launcher.exe`，亦可切换直启 `Endfield.exe`）及单目录共用或双目录独立 `officialExePath`；点击启动官服前自动弹出安全预检确认卡（若检测到已打补丁/过期 SDK 且缺失 `.bak` 将**硬拦截**禁止误入官服），确认后按护栏策略自动还原原版 `hgsdk.dll`、停止 `Endfield.Overlay` / `Endfield.Server`、清理 `lrc.log` 并将 `lrc_server.txt` / 悬浮窗配置与 EFMI 文件（`d3d11.dll`、`d3dx.ini`，支持 `stash` 暂存 / `warn` 仅提示 / `keep` 不处理）**无损暂存至 `.local/official_stash/<hash>/`**，下次切回私服模式启动时**自动无损还原**；
  - **预编译 `prebuilt/gfsdk.dll`（免 Zig 零编译兜底）与新人向导 / 版本漂移体检**：仓库通过 Git LFS 提供开源预编译 `prebuilt/gfsdk.dll` 与 `prebuilt/gfsdk.meta.json`（本地编译的 `client/zig-out/bin/gfsdk.dll` 仍享有最高优先级，`client/` 子模块保持独立）；未安装 Zig 的终端用户无需任何 Zig 编译即可直接启动私服并反复在官服 ↔ 私服之间切换；同时内置非侵入式可折叠 **新人向导 / 环境体检卡**（一键自动探测官服 `Endfield.exe` 支持原地/Junction 克隆、检测 `git lfs pull` 与服务端构建状态）及 `ClientVersion` 版本漂移提醒横幅；
  - **苹果风多级抽屉与完整工具链**：顶部呼出右侧 `看板与场景工坊` 与苹果风二级滑入式 `设置与工具` 抽屉（分组收纳`启动与画面`、`客户端与补丁`、`皮肤与 Mod (EFMI)`、`联机与网络`、`维护与快捷目录`，底部按需展开多源实时日志抽屉），完整保留 NTFS Junction 一键克隆、SHA256 核对、`inspect-client.py` 5 项体检及 **EFMI / XXMI `Mods/` `DISABLED_` 安全开关**（自动追加 `-force-d3d11`）；
  - **UAC 提权启动修复**：`StartGameProcess` 与悬浮窗拉起改为 `UseShellExecute = true` 启动（配合 `requireAdministrator` 清单与 Win32 Error `740` `runas` 自动重试 / Error `1223` 取消授权友好提示），彻底修复部分环境下启动 `Endfield.exe` 报“请求的操作需要提升”的问题。
- **全链路 IL2CPP 去镜头虚化（`no_dither`）与 EFMI `d3d11.dll` 共存守卫**：`LR/C` 桥接（协议 `ver=3` / 256B `BridgeSnapshot` / `FLAG_NO_DITHER = 0x1000`）覆盖 7 处角色镜头虚化 Hook（俯仰角 `_ProcessDitherByPitch`、射线/碰撞追踪 `_SetEntityDitherAndSaveEntityInfo`、非 ECS 胶囊体 `_AddNonEcsCapsuleDitherRenderHelper`、编队虚化 `SquadDither._SetDitherAlpha` 及模型/武器/渲染助手虚化，保留建筑/墙体遮挡逻辑，默认开启并支持悬浮窗 `SET no_dither 0|1` 实时热切）；`inspect-client.py` 扩展校验全部 `19/19` trainer 符号；客户端目录检测到 EFMI/3DMigoto `d3d11.dll` 时，`gfsdk.dll` 自动跳过进程内 `ef-overlay.dll` 防止 DX11 Present 冲突，与进程外 `Endfield.Overlay.exe` 无缝共存（`start-pc.ps1` 亦同步支持自动附加 `-ForceD3D11`）。
- **`Endfield.Overlay` 5 项轻量化 3D ESP 引擎升级**：
  1. **类别查询缓存与关闭零开销**：7-bit 脏掩码缓存 `categories` 查询串，关闭 ESP 时彻底停止后台 HTTP 轮询与绘制开销；
  2. **单帧预乘 `VP = P × V` + `distSq` 前置剔除**：每帧只预乘一次视图投影矩阵，超距实体在投影和 `MathF.Sqrt` 前直接剔除；
  3. **2-pass 阴影文字 + 标签字符串缓存**：以 `(+1,+1)` 双通道阴影替代 5-pass 描边（减少 60% 文字顶点数），并按 `(entityId, intMeters, showName, showDistance)` 缓存格式化字符串；
  4. **`MaxVisibleMarkers` 预算 + 3 级距离 LOD**：可调同屏渲染上限（默认 80，10–300）与近/中/远三档细节分级（`<=60m` 完整标签、`60–140m` 菱形+紧凑距离、`>140m` 4px 菱形）；
  5. **零空闲帧率降频调度**：游戏最小化自动降频至 `~8 FPS`（`120ms`）、菜单与 ESP 均关闭降至 `~15 FPS`（`65ms`），交互或开启 ESP 即刻恢复满帧。
- **`sync-assets.py` 默认保护已有提取表（Preserve-Existing）**：无 `--force` 时默认保留 `ef-server/assets/` 与 `ef-server/proto/` 中已有 1.7.2 净室提取表与配置，仅补齐缺失文件，彻底避免被上游旧子模块回滚覆盖。

> [!WARNING]
> 1. **时间窗口提醒**：当前 `1.7` 版本周期预计持续至 `2027-01-07`；留存一份 `1.7.2` 冷备副本可保证后续官服升级到新大版本后仍能随时回测当前基线。

## 新手快速上手指南（Quick Start）

### 1. 环境准备
- **已提前安装的《明日方舟：终末地》官方 PC 客户端本体**（通过鹰角启动器 / Gryphline 启动器下载，当前服务端对齐版本 **`1.7.2`**；国服默认目录通常为 `C:\Program Files\Hypergryph Launcher\games\Arknights Endfield` 或自定义安装目录）。本仓库仅提供本地开源服务端与代理补丁，**不包含游戏本体与资源**，无法脱离本地客户端直接进入游戏画面。
- Windows 10 / 11（x64）
- **.NET 9 SDK**（主服务端、`Endfield.Launcher` 桌面启动器、`Endfield.Overlay` 悬浮窗与无头测试；可通过 `winget install Microsoft.DotNet.SDK.9` 安装；Windows 10/11 默认内置 WebView2 Runtime）
- **Python 3.12+**（补丁管理、Proto 规范化与离线表提取）
- **Git 与 Git LFS**（拉取 `prebuilt/gfsdk.dll` 开源预编译补丁以及桌面启动器 V2.1 官方干员立绘、动态视频与 96 段中/日双语语音；若需本地重编补丁再拉取 `client/`、`server/` 子模块）
- **Zig 0.17.0（可选）**：仅在需要本地自行编译 `client/` 源码或运行 `-Server Legacy` 时需要（`setup.ps1` 会按需自动下载至 `tools/`）；普通 `.NET 9` 私服/官服切换直接复用 `prebuilt/gfsdk.dll`，**无需安装 Zig**

### 2. 克隆仓库与子模块

```powershell
git clone --recursive https://github.com/QWQcool/ArknightsEndifieldCS.git
cd ArknightsEndifieldCS

# 拉取 Git LFS 托管的预编译 prebuilt/gfsdk.dll 与桌面启动器 V2.1 立绘/视频/中日语语音（若克隆时未启用 LFS 钩子）：
git lfs install
git lfs pull

# 如果克隆时漏了 --recursive（仅自行编译 client/ 或 Legacy 服务端时需要）：
git submodule update --init --recursive
```

### 3. 选择客户端接入方式（推荐隔离副本，也支持原地补丁）

| 模式 | 额外空间 | 是否修改官服目录 | 支持 `Endfield.Overlay` 悬浮窗 | 特点与注意事项 |
| :--- | :---: | :---: | :---: | :--- |
| **`[J]` NTFS Junction 轻量联接（推荐）** | `< 1 GB` | 否 | ✅ 支持 | 共享 `Endfield_Data` / `CefView`，秒级创建，不改动官服原 `hgsdk.dll`（未来官服大版本更新也会同步共享数据目录） |
| **`[F]` 完整隔离冷备副本** | `~71 GB` | 否 | ✅ 支持 | 完全独立，不受后续官服大版本更新覆盖，适合长期保留 `1.7.2` 基线 |
| **`[D]` 原地补丁（不克隆，默认直选可用）** | `0 GB` | 是（备份 `hgsdk.dll.bak`） | ✅ 支持 | 直接在 `start-pc.bat` 中选择客户端 `Endfield.exe` 即可（无路径硬拦截）；打补丁前须先关闭游戏，**切回官服或打开鹰角启动器前务必先执行 `.\restore-pc.bat` 还原** |

```powershell
# 方式 J（推荐）：NTFS Junction 轻量联接（绝不修改 Hypergryph Launcher 原目录；按需替换 -SourceDir 为实际安装目录）
.\scripts\clone-client.ps1 `
  -SourceDir "C:\Program Files\Hypergryph Launcher\games\Arknights Endfield" `
  -TargetDir "D:\ArknightsEndifieldClient_1.7.2" `
  -Junction

# 方式 F：完整冷备克隆（去掉 -Junction 即可）
.\scripts\clone-client.ps1 `
  -SourceDir "C:\Program Files\Hypergryph Launcher\games\Arknights Endfield" `
  -TargetDir "D:\ArknightsEndifieldClient_1.7.2"
```

> 若选择 **`[D]` 原地补丁（不克隆）**，可跳过本步，直接进入第 6 步运行 `.\start-pc.bat` 并选中官服目录下的 `Endfield.exe`（自动备份 `hgsdk.dll.bak`，且同样支持 `-Overlay`）。`[J]` / `[F]` 可按需通过 `clone-client.ps1` 创建。

### 4. 初始化编译与数据检查

```powershell
# 默认初始化：已安装 Zig 时应用 8 项补丁并本地编译 gfsdk.dll + .NET 9 服务端；
# 若本机未安装 Zig 且已拉取 Git LFS 的 prebuilt/gfsdk.dll，会自动跳过 Zig 编译（也可显式传 -UsePrebuilt 强制复用预编译补丁）
.\scripts\setup.ps1
.\scripts\setup.ps1 -UsePrebuilt

# 仓库已包含 1.7.2 提取表/配置可直接启动；如需从本机隔离副本重新离线提取：
python ef-server\scripts\extract-client-tables.py --client-dir "D:\ArknightsEndifieldClient_1.7.2" --include-core
```

### 5. 无头测试自检（无需启动游戏）

```powershell
# 运行 101 项 xUnit E2E、启动器/官服护栏与无损暂存校验、重启持久化测试 + 3 端口冒烟 + 端口隔离检查 + gfsdk.dll 57 导出校验
.\scripts\test-server.ps1

# 同时验收 .NET 9 新服务端与 Zig LR/S 参考服务端
.\scripts\test-server.ps1 -Server Both

# 校验独立悬浮窗结构偏移、VP 投影/LOD/标签缓存/空闲降频、`no_dither` 标志与 UIPI 诊断逻辑
.\ef-server\src\Endfield.Overlay\bin\Release\net9.0-windows\Endfield.Overlay.exe --self-test
```

### 6. 一键启动游玩、登录与日常使用

**推荐方式：双击根目录 `ArknightsEndfieldCS.exe`（自带终末地徽标图标 · 无边框破框毛玻璃总控中心）**

直接双击仓库根目录的 **`ArknightsEndfieldCS.exe`**（自带终末地工业徽标图标，支持创建桌面快捷方式或固定到任务栏；同时保留 `start-launcher.bat` 作为命令行脚本兜底），零黑框闪现——首次运行或源码变更后会自动静默编译 Release 版 `Endfield.Launcher.exe` 并拉起 V2.1 无边框毛玻璃桌面总控台，一站式完成：
- **官服 / 私服双模切换、安全护栏与新人向导**：右下角 **`[私服 | 官服]`** 一键切换；私服模式自动复用 `prebuilt/gfsdk.dll`（或本地编译版，免 Zig）并自动还原此前官服暂存文件；官服模式通过 **`[🛡 官服护栏 · ⚙]`** 与预检确认卡一键还原原版 `hgsdk.dll`、停服/关悬浮窗、无损暂存 `lrc_server.txt` 与 EFMI 后安全唤起官方 `Launcher.exe` 或 `Endfield.exe`（缺 `.bak` 时自动硬拦截）；首次使用自动弹出非侵入式 **新人向导体检卡** 一键探测官服目录、检查 Git LFS 与 `ClientVersion` 版本漂移；
- **三档渐进控制台与纯净赏鉴舞台**：默认 **Tier 1 收缩主页** 聚焦破框立绘与一键启停（内置 `UseShellExecute` UAC 提权启动修复），点击 `☰ 控制台` 滑出 **Tier 2 浮动控制台**（2×2 环境自检、快捷工具与按需日志），按 `H` 或点 `👁` 一键进入 **Tier 0 纯净赏鉴全隐藏 UI 模式**；
- **中/日双语官方干员语音、方案 A 舞台直操与工坊**：内置 12 位官方透明立绘干员、10 套动态视频/静态场景与 **96 段 1.7.2 官方中/日双语干员语音（48 CN + 48 JP，Git LFS 开箱即用，中文 UI 下 `auto` 默认播报中文，支持 `中`/`日` 实时切换）**；支持 **4 柱声波播放与点击立绘“戳一下”语音/台词气泡互动**、**立绘直接拖拽平移/滚轮缩放（`60%–160%`）/双击或 `R` 复位**、暗色/明昼玻璃态切换、拖拽导入自定义素材及一键调用 `extract-launcher-media.py` 本地全量解包；
- **苹果风多级设置抽屉（客户端补丁 + EFMI Mod 管理）**：分组滑入管理 `Endfield.exe` 选择、NTFS Junction 克隆隔离副本、`hgsdk.dll` / `.bak` / `gfsdk.dll` SHA256 核对、一键打补丁/还原、5 项兼容性体检，以及 **EFMI / XXMI 皮肤 `Mods/` `DISABLED_` 安全开关**（检测到 `d3d11.dll` + `d3dx.ini` 时自动启用 `-force-d3d11` 并与进程外 `Endfield.Overlay.exe` 无缝共存）。

**命令行方式：`.\start-pc.bat`（轻量 CLI 启动）**

`.\start-pc.bat` **不会全盘自动搜索游戏目录**：首次运行会弹出 Windows 文件选择框让你点选 `Endfield.exe`（也可在命令行传 `-ExePath "<路径>\Endfield.exe"`）。选定后脚本会自动定位目录内的 `hgsdk.dll`（国服）/ `gfsdk.dll`（国际服），并将路径写入 `.local\client_state.json`，**后续再运行 `.\start-pc.bat` 会自动沿用**（若游戏目录检测到 EFMI/3DMigoto `d3d11.dll` + `d3dx.ini`，还会自动附加 `-force-d3d11`）。若选中的是 `Hypergryph Launcher\games\` 目录，脚本会直接原地备份 `.bak` 并打印还原提示，无路径硬拦截（同样支持 `-Overlay`）。

```powershell
# 推荐：双击或运行根目录 ArknightsEndfieldCS.exe 打开 .NET 9 无边框毛玻璃桌面启动器 V2.1（自带终末地徽标图标，零黑框闪现）
.\ArknightsEndfieldCS.exe

# 脚本兜底方式启动桌面启动器（支持命令行查看构建日志）
.\start-launcher.bat

# 方式 A：命令行启动服务端 + 隔离客户端（Web GM 自动监听 http://127.0.0.1:10088）
.\start-pc.bat

# 方式 B：同时联动独立 ImGui 悬浮修改器（Endfield.Overlay）
.\start-pc.bat -Overlay

# 方式 C：仅起服调试 Web GM 或跑无头脚本（不拉起游戏窗口）
.\scripts\start-server.ps1

# 方式 D（0 GB 不克隆）：直接指定客户端目录原地打补丁启动（切回官服前务必先运行 .\restore-pc.bat）
.\start-pc.bat -ExePath "C:\Program Files\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe"

# 临时回退旧版 Zig LR/S 参考实现
.\start-pc.bat -Server Legacy
```

- **登录说明**：客户端登录界面输入**任意字母数字 UID**（如 `player1` 或已有存档 `73y352y`），默认 `endgame` 预设即可体验完整养成与满探索度；如需从头体验主线，可在游戏内/Web GM 执行 `preset story`。
- **Web GM 控制台**：浏览器打开 `http://127.0.0.1:10088`（默认简体中文，右上角支持一键中英切换与日间/暗黑双主题），支持干员/武器中英文真实名称展示、检索与自动补全添加，在线发道具/干员/武器/装备/基质、切换预设/冒险等级/世界等级、**发送自定义附件邮件**、查看/清空**未注册 `CS_*` 协议遥测**、导出/在线导入存档、热重载抽卡池，以及在 **`05 活动排期`** 切换官服排期/1.7 冻龄/自定义白名单并实时推送在线玩家。
- **常用 GM 指令**（游戏内或 Web GM 终端）：`help`、`preset story|endgame`、`advlv <lv>`、`worldlv <lv>`、`equip <equipId>`、`gem <gemId>`、`mail <title> [itemId] [count]`、`activity list|mode|on|off|popups|reload`、`unhandled`。

### 7. 常见排障与安全还原

| 现象 | 处理方式 |
| :--- | :--- |
| 悬浮窗提示 **UIPI 权限不匹配** | 游戏与悬浮窗运行权限不一致（一个管理员、一个普通权限），请保持两者同权限启动。 |
| 悬浮窗提示 **协议版本不匹配** | 重新打开 `ArknightsEndfieldCS.exe`（客户端与补丁页）或运行 `.\start-launcher.bat` / `.\start-pc.bat` 部署最新编译的 v3 `gfsdk.dll`（与 `Endfield.Overlay` 匹配）。 |
| 点击某界面无响应或报未实现 | 打开 `http://127.0.0.1:10088` → **Unhandled CS Packets Telemetry** 刷新，即可看到实际触发的未注册 `CS_*` 包名与计数。 |
| 还原隔离副本补丁 | 执行 `.\restore-pc.bat` 即可无损恢复备份的 `hgsdk.dll.bak`。 |

### 8. 多人局域网 / 组网联机指南（Tailscale / ZeroTier / 局域网）

1. **房主启动服务端**（监听所有网卡并下发可达组网 IP，Web GM `:10088` 默认仍**仅监听 `127.0.0.1`** 防止朋友误改全服）：
   ```powershell
   .\scripts\start-server.ps1 `
     -ConfAddr "0.0.0.0:10001" `
     -GameAddr "0.0.0.0:30000" `
     -PublicHost "<你的局域网或组网IP>"
   ```
   （也可直接运行 `.\start-pc.bat -ConfAddr "0.0.0.0:10001" -GameAddr "0.0.0.0:30000" -PublicHost "<IP>"`；防火墙需放行 TCP `10001` 与 `30000`。）
2. **朋友配置隔离客户端**：
   - 使用 `.\scripts\clone-client.ps1 -Junction` 创建各自的隔离副本并部署最新 `gfsdk.dll` / `hgsdk.dll`（包含第 7 项补丁 `lrc_custom_server_url` 与第 8 项补丁 `lrc_custom_console_banner`）。
   - 在 `Endfield.exe` 或 `hgsdk.dll` 同目录新建纯文本 `lrc_server.txt`，写入一行：
     ```text
     http://<房主的局域网或组网IP>:10001
     ```
     （未创建或内容无效时自动静默回退至 `http://127.0.0.1:10001`，不影响单机游玩；解析结果可在 `lrc.log` 查看。）
3. **联机功能范围**：
   - 每位玩家输入各自独有的字母数字 UID，系统自动分配全局唯一 `RoleId` / `ShortId`（老存档 `73y352y` 保持 `1`）。
   - 支持加好友、实时私聊（预设文本/表情/蓝图/牌桌邀约）、查名片与干员展柜、互访帝江号（含外部角色走动同步/助力/赠线索/信息交流会）、好友商店查价、地区仓库代运、好友排行，以及**联机斗地主（`game_id=3`）与 1.7 特色 21 点（`game_id=1`）匹配房/游玩房/AI 补位**。

## 版本升级工具链（Version Upgrade Toolchain）

面向后续客户端大/小版本更新（如 `1.7.2` → `1.8.0`），仓库内置一键化离线升级流水线：全程仅以**只读模式**访问目标客户端目录（支持直接读取本地客户端或隔离副本，绝不修改游戏文件），自动完成兼容性体检、全量表提取、IL2CPP 协议差异分析、快照归档与 Release 门禁测试，并输出统一升级报告 `ef-server/.upgrade/upgrade-report-<ver>.md`。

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
| `ef-server/scripts/inspect-client.py` | 只读嗅探客户端版本号、`resVersion`、区域/`appId`，执行 **5 项 LR/C 与 VFS 兼容性预检**（SDK PE 导出对齐、`OneChannelLC.dll` 序号 Hook、`GameAssembly.dll` 34 个 `il2cpp_*` 导出、`global-metadata.dat` 关键/可选/19 项 trainer 与去虚化托管 Hook、VFS ChaCha20 BLC 探测），并安全更新 `ClientVersion.json`。 |
| `ef-server/scripts/extract-client-tables.py --include-core` | 从 VFS (`42A8FCA6` / `775A31D1`) 净室离线解包 **全部核心 25 份表/配置**（`assets/tables/` & `configs/`，含热重载 `ActivityConfig.json`）与 **扩展 142 份玩法表**（`assets/extracted/`，新增 `TimeRangeTable.json` 495 条官方活动排期），同时生成确定性版本快照与跨版本 ID 增删 Diff。 |
| `ef-server/scripts/extract-il2cpp-diff.py` | 解析 `global-metadata.dat` + `GameAssembly.dll`，完整提取全部 2,277+ Protobuf 消息/枚举与关键玩法枚举（`UnlockSystemType`、`BitsetType`、工厂/任务枚举等），对比现有 `endfield.proto` 与历史快照，并支持 `--emit-proto` Day-0 导出。 |
| `ef-server/scripts/extract-launcher-media.py` | 只读解析本地 1.7.2 客户端 VFS（`55FC21C6` Video、`0CE8FA57`/`7064D8E2` UnityFS 及 `E1E7D7CE` 中文 / `F668D4EE` 日语等 Wwise `:)xD` PCK 音频块），离线提取官方透明 2D 干员立绘（RGBA WebP）、循环动态视频（VP9 WebM）、场景静图与 64kbps `.mp3` 双语干员语音（关联 `I18nTextTable` 中英字幕）并生成 `catalog.json`（默认 `--mode curated --voice-langs cn,jp`，支持 `--mode all` 与自动探测 `.local/tools/vgmstream/`）。 |
| `ef-server/assets/configs/ClientVersion.json` | ConfSv 统一客户端版本与资源版本配置，由 `inspect-client.py --write-config` 自动更新确定性版本字段（保留 `domain` / `canaryKeys` 等运行参数）。 |
| `AssetContractTests`（`Endfield.Tests`） | 升级后自动执行的资产契约门禁测试，校验全部离线解包表、配置与服务加载逻辑的结构完整性，配合全量 xUnit E2E 测试在 `upgrade-version.ps1` 第 5 阶段自动把关。 |

### 子目录定位说明

- **`ef-server/`**：**主服务端（自包含 `.NET 9` 单进程）**，已彻底解耦对 `server/assets/` 的运行时与表提取依赖，所有游戏表与配置均可通过 `extract-client-tables.py --include-core` 直接从隔离客户端离线生成。
- **`prebuilt/` + `client/`（`LR/C`）**：`prebuilt/gfsdk.dll`（Git LFS）与 `prebuilt/gfsdk.meta.json` 为终端用户提供免 Zig 零编译自动兜底；`client/` 子模块保持完全独立用于开源审查与本地自定义编译（若存在 `client/zig-out/bin/gfsdk.dll` 则优先于 `prebuilt/`）。
- **`server/`（`Endfield-LR-S`）**：**只读上游参考子模块**，保留用于协议对照与旧版 `-Server Legacy` 临时回退对比，不再作为 `ef-server/` 的运行时数据来源。

## 独立 ImGui 悬浮修改器（Endfield.Overlay）

- **架构设计**：
  - **独立悬浮窗（`Endfield.Overlay.exe`）**：基于 `.NET 9`（`net9.0-windows`）+ DX11 透明置顶 ImGui 窗口（支持鼠标穿透，嵌入 `asInvoker` + `PerMonitorV2` 清单，**零注入、零游戏 DX11 Hook**）。
  - **安全守卫与权限诊断**：路径规范化（解析 Junction/软链接）+ 多开拒绝附着 + `(PID, CreationTime)` 防 PID 复用 + 只读 `TokenElevation`/`TokenIntegrityLevel` UIPI 权限不匹配警示横幅。
  - **服务端权威联动（`ef-server`）**：通过 `http://127.0.0.1:10088/api/admin/trainer/*` 与本地服务端同步状态并下发操作。
  - **可选零偏移 `LR/C` 桥接（协议 v3 + 完整去虚化 + RIP 重定位）**：按需连接 `127.0.0.1:10081` 并读取 256B 共享内存快照 `Local\EndfieldBridgeSnapV1`（含分阶段初始化状态机、每进程防重入互斥体、Hook 掩码进度、7 处全链路去镜头虚化 `no_dither` 实时开关与 EFMI `d3d11.dll` 共存守卫），配合升级后的 `interceptor.zig` x86-64 RIP 相对指令近距 trampoline 重定位。
  - **5 项轻量化 3D ESP 渲染引擎**：支持 7-bit 类别缓存与关闭零轮询、单帧预乘 `VP = P × V` + `distSq` 前置剔除、2-pass 阴影文字 + 标签字符串缓存、`MaxVisibleMarkers`（10–300）上限 + 3 级距离 LOD，以及零空闲自动降频（最小化 `~8 FPS` / 菜单与 ESP 均关闭 `~15 FPS`）。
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
  - 窗口右上角 `[X]` 可直接干净退出悬浮窗；`F2`/`F3`/`F4` 热键受**游戏或悬浮窗位于前台且无 Ctrl/Alt/Shift 组合键**双重门控，避免后台误触（如 `Alt+F4`）。
  - `Insert` / `F1`：显示或隐藏菜单
  - `F2`：开关自由飞行（需可选 `LR/C` 桥接）
  - `F3`：周围清怪
  - `F4`：跳过当前任务
  - **5 个功能分页**：战斗（无敌/一击必杀/伤害倍率/无限终结技/全队回血/周围清怪，且「当前队伍状态」同步展示真实干员名）、玩家与移动（自由飞行、位移辅助与实时`完整去镜头虚化`开关）、视觉与 ESP（轻量化 3D 实体投影、距离 LOD、同屏上限与类别筛选）、传送与世界（传送点跳转与任务跳过）、物品与设置（掉落倍率/自动拾取/道具不消耗/帧率降频与桥接状态）。


## 端口与多项目隔离

| 服务 | 默认端口 | 说明 |
| :--- | :--- | :--- |
| `Endfield.Server` HTTP ConfSv | `127.0.0.1:10001` | 配置/调度/资源版本 HTTP（与 `LR/C` 一致，拒绝 `/api/admin/*`） |
| `Endfield.Server` TCP GameSv | `127.0.0.1:30000` | 游戏主 TCP 协议服务 |
| `Endfield.Server` Web Admin | `127.0.0.1:10088` | 本地 GM 控制台 / Trainer API / Box 导入 / 存档导入导出（可 `-NoAdmin` 关闭；默认改用 `10088` 以规避 Chrome/Edge/Firefox 对 `10080` 的 `ERR_UNSAFE_PORT` 拦截） |
| `LR/C` IL2CPP 反射桥接（可选） | `127.0.0.1:10081` | 配合 `Endfield.Overlay` 与 `Local\EndfieldBridgeSnapV1` 共享快照使用 |
| 本家 `ArknightsCS` | `127.0.0.1:8443` / `18443` | 完全隔离，互不冲突 |

> [!WARNING]
> **切回官服前务必还原**：如在 `Hypergryph Launcher` 目录使用原地补丁模式（`[D]`），切勿在补丁生效期间直接打开鹰角启动器或登录正式官服；推荐使用桌面启动器 **`ArknightsEndfieldCS.exe`** 的 **`[官服]` 模式与官服安全护栏** 自动完成还原、停服与无损暂存，或在命令行关闭私服与悬浮窗后手动执行 `.\restore-pc.bat` 还原 `hgsdk.dll.bak`（也可按需使用 `-Junction` 或完整冷备副本长期隔离）。
