/* ============================================================================
 * EndfieldCS V2 Deep-Space Dijiang Frosted Glass Launcher — UI Controller
 * 100% Offline: Pure local HTML5 / CSS3 / JS, WebView2 JSON-RPC bridge,
 *               plus full Standalone Preview & Headless Edge QA mode.
 * ============================================================================ */

(function initEndfieldLauncherV2(global) {
  "use strict";

  const HAS_WEBVIEW =
    typeof global.chrome !== "undefined" &&
    global.chrome !== null &&
    typeof global.chrome.webview !== "undefined" &&
    global.chrome.webview !== null &&
    typeof global.chrome.webview.postMessage === "function";

  const BOOT = global.__EF_BOOT || {
    lang: "zh",
    glassPref: "dark",
    effectiveGlass: "dark",
    drawer: "",
    studioTab: "",
    charId: "",
    sceneId: "",
    logsOpen: false,
    dockOpen: false,
    pureMode: false,
    pokeOnBoot: false,
    previewTransparent: false
  };

  /* ========================================================================
   * 1. COMPLETE BILINGUAL I18N DICTIONARY (100% Symmetric zh / en keys)
   * ======================================================================== */
  const I18N = {
    zh: {
      fallbackHint: "拖入透明立绘或从工坊选择干员",
      pokeTitle: "点击互动 · 拖拽移动 · 滚轮缩放 · 双击或按 R 复位",
      transformHudDefault: "缩放 100% · 拖拽移动 · 双击或按 R 复位",
      transformHudScale: "缩放 {scale}% · 拖拽移动 · 双击或按 R 复位",
      transformHudPos: "位置 {x}, {y} · 双击或按 R 复位",
      transformHudReset: "立绘构图已复位",
      dragWindowTitle: "按住拖动窗口",
      studioBtnTitle: "切换终末地干员、动态场景与玻璃质感",
      dockBtnTitle: "展开 / 收起右侧控制台 (环境自检 · 开关 · 快捷工具)",
      pureModeTitle: "纯净赏鉴模式 (快捷键 H)",
      exitPureTitle: "退出纯净赏鉴模式 (快捷键 H / Esc)",
      exitPureMode: "恢复界面 (H)",
      langBtnTitle: "切换中文 / English",
      winMinimize: "最小化",
      winClose: "关闭启动器",
      topStudio: "看板 / 场景",
      topConsole: "控制台",
      switchOpTitle: "在看板工坊切换终末地干员",
      quoteClickTitle: "点击切换台词并播放语音",
      voicePlayTitle: "播放干员语音 / 切换台词",
      voiceBtn: "语音",
      voicePlaying: "播放中",
      voiceLangTitle: "切换配音语言",
      voiceMuteTitle: "静音 / 取消静音",
      tagPoke: "戳一下",
      tagGreet: "招呼",
      tagTalk: "交谈",
      tagTrust: "信赖",
      tagVoice: "语音",
      chipOverlay: "悬浮窗",
      consoleTitle: "控制台",
      consoleSubtitle: "环境自检 · 启动开关 · 快捷工具",
      closeConsoleTitle: "收起控制台",
      envCheckTitle: "环境自检",
      refreshEnvTitle: "重新检测本地环境",
      healthClient: "客户端",
      healthPatch: "补丁",
      healthServer: "本地服务",
      quickToolsTitle: "快捷工具",
      quickSettings: "高级设置",
      quickLogsOpen: "展开日志",
      quickLogsClose: "收起日志",
      logButton: "日志",
      logDrawerTitle: "实时运行日志",
      filterAll: "全部",
      filterEnabled: "已启用",
      filterDisabled: "已禁用",
      srcLauncher: "启动器",
      srcServer: "服务端",
      srcPatch: "补丁",
      srcMods: "Mod",
      copyLogs: "复制",
      clearLogs: "清空",
      collapseLogs: "收起",
      toggleOverlayLabel: "悬浮修改器 Overlay",
      toggleEfmiLabel: "EFMI 皮肤兼容 DX11",
      quickWebGm: "Web GM 控制台",
      quickMods: "皮肤与 Mod",
      microServerOnly: "仅启服务端",
      microOverlayOnly: "仅启悬浮窗",
      studioTitle: "看板与场景工坊",
      studioSubtitle: "左侧舞台实时预览 · 官方素材离线即用",
      studioTabChars: "终末地干员",
      studioTabScenes: "动态场景",
      studioTabCustom: "自定义与微调",
      glassToneTitle: "玻璃质感色调",
      glassToneHint: "深空默认 / 明昼浅霜 / 自动",
      glassDark: "深空玻璃",
      glassLight: "浅霜玻璃",
      glassAuto: "自动",
      customMediaTitle: "自定义立绘与动态壁纸",
      dropzoneHint: "将本地图片或视频拖入窗口，或下方直接导入",
      pickCustomHero: "导入本地立绘",
      pickCustomBg: "导入壁纸 / 视频",
      resetHero: "恢复默认干员",
      resetBg: "恢复默认场景",
      importedMediaLabel: "已导入自定义素材",
      extractCardTitle: "本机客户端素材解包",
      extractCardDesc: "从本地 1.7.2 游戏客户端额外解包全部 29 段官方动态视频与角色立绘。",
      extractMediaBtn: "提取本地全部客户端素材",
      fineTuneTitle: "舞台偏移与画面微调",
      resetSliders: "重置默认",
      sliderX: "水平偏移 X",
      sliderY: "垂直偏移 Y",
      sliderScale: "立绘缩放",
      sliderVoiceVol: "干员语音音量",
      sliderBlur: "背景模糊",
      sliderBright: "背景亮度",
      fxPopout: "顶部破框 Pop-Out",
      fxPopoutSub: "人物轮廓自然跃出玻璃卡上沿",
      fxParallax: "3D 鼠标视差",
      fxParallaxSub: "随光标产生轻微景深视差",
      fxParticles: "星尘粒子特效",
      fxParticlesSub: "深空星光与微弱源石金尘",
      fxHideHero: "纯动态背景模式",
      fxHideHeroSub: "隐藏人物立绘，全屏欣赏场景视频",
      backToSettings: "返回设置",
      settingsTitle: "设置与工具",
      settingsSubtitle: "本地私服 · 客户端 · EFMI Mod · 联机",
      grpLaunchClient: "核心与客户端",
      grpNetworkSystem: "联机与系统维护",
      menuLaunch: "启动与画面",
      menuLaunchSub: "渲染后端 · 悬浮修改器 · 单独启动",
      menuClient: "客户端与补丁",
      menuClientSub: "路径 · NTFS 克隆 · SHA256 · 5 项体检",
      menuMods: "皮肤与 Mod (EFMI)",
      menuModsSub: "可视化开关 · DISABLED_ 目录同步",
      menuNetwork: "联机与网络",
      menuNetworkSub: "--public-host · 区服 · 监听端口",
      menuMaintenance: "维护与快捷目录",
      menuMaintenanceSub: "快捷打开目录 · 提取素材 · 重新编译",
      settingsFooter: "EndfieldCS v1.7.2 · 100% 离线本地运行 · 按 Esc 关闭",
      rendererTitle: "图形渲染后端",
      rendererAuto: "自动",
      rendererDesc: "启用 EFMI 皮肤兼容时将自动附带 -force-d3d11，确保 d3d11.dll 稳定加载。",
      optLaunchOverlay: "随游戏启动悬浮修改器",
      optLaunchOverlaySub: "Endfield.Overlay · 3D ESP / 去虚化",
      optEfmiCompat: "EFMI 皮肤兼容模式",
      optEfmiCompatSub: "自动切至 DX11 并检测 d3d11.dll 共存",
      optAutoGm: "启动后自动打开 Web GM",
      optAutoGmSub: "在浏览器打开本地 :10080 GM 面板",
      granularLaunchTitle: "独立组件控制",
      granularLaunchHint: "按需单独启停",
      btnServerOnly: "仅启服务端",
      btnGameOnly: "仅启客户端",
      btnToggleOverlay: "启动 / 关闭悬浮修改器",
      clientPathTitle: "当前客户端路径",
      btnBrowse: "浏览",
      officialDirWarn: "检测到当前为官服原目录，建议使用下方 NTFS Junction 安全克隆隔离游玩。",
      cloneTitle: "NTFS Junction 安全克隆",
      cloneBadge: "零空间占用 ▾",
      cloneSourceLabel: "源目录（官服客户端目录）",
      cloneTargetLabel: "目标目录（隔离私服副本）",
      btnPick: "选择",
      cloneJunctionLabel: "使用 NTFS Junction（极速省空间）",
      btnRunClone: "一键克隆并切换至副本",
      patchCardTitle: "LR/C SDK 补丁与校验",
      hashBackupLabel: "原版 .bak 备份",
      hashBuiltLabel: "本地编译 gfsdk.dll",
      btnApplyPatch: "部署补丁",
      btnRestorePatch: "安全还原",
      btnRebuildAll: "重编全套",
      preflightTitle: "5 项兼容性体检",
      btnRunPreflight: "运行 inspect-client.py 五项体检",
      efmiEnvTitle: "EFMI 3DMigoto 环境",
      btnPickEfmi: "切换目录",
      btnOpenMods: "打开 Mods",
      btnRefresh: "刷新",
      efmiTip: "启用 EFMI 时自动附加 -force-d3d11；游戏内按 F10 热重载皮肤。",
      modSearchPlaceholder: "搜索皮肤或 Mod 名称...",
      regionTitle: "客户端区服识别",
      regionAuto: "自动",
      regionCn: "国服 CN",
      regionGlobal: "国际服",
      publicHostTitle: "联机公网 / 局域网地址",
      publicHostPlaceholder: "留空表示仅本机 127.0.0.1",
      remoteConfLabel: "远程 Conf URL（可选 lrc_server.txt）",
      portsTitle: "本地监听端口",
      optNoAdmin: "禁用 Web GM (--no-admin)",
      optNoAdminSub: "不监听 :10080 管理接口",
      btnSaveNetwork: "保存网络设置",
      foldersTitle: "快捷打开目录",
      folderGame: "游戏目录",
      folderStore: "存档目录",
      folderMods: "Mods 目录",
      folderLogs: "日志目录",
      folderMedia: "自定义素材",
      folderWorkspace: "项目根目录",
      maintToolsTitle: "本地维护工具",
      maintExtractBtn: "提取本地客户端角色素材",
      maintRebuildBtn: "重新编译服务端 / 补丁 / 悬浮窗",
      maintWebGmBtn: "在浏览器打开 Web GM 控制台",
      dropHeroTitle: "设为看板立绘",
      dropBgTitle: "设为动态背景",
      // Dynamic UI strings
      ctaLaunchMain: "启动游戏",
      ctaLaunchSub: "本地私服 · v{ver}",
      ctaStopMain: "停止服务",
      ctaStopSub: "私服 / 游戏 / 悬浮窗运行中",
      ctaBusyMain: "正在执行任务...",
      ctaBusySub: "请稍候 · 日志实时同步中",
      statusReady: "私服就绪 · v{ver}",
      statusRunning: "运行中 · :10001 / :30000",
      statusPortConflict: "端口冲突 · {detail}",
      statusNeedClient: "未配置 Endfield.exe · 点击设置客户端",
      statusNeedPatch: "补丁待部署 · 启动时将自动完成",
      statusBusy: "正在执行：{task}",
      valReady: "就绪",
      valRunning: "运行中",
      valConflict: "端口冲突",
      valMissing: "未就绪",
      valPatched: "已就绪",
      valStale: "需更新",
      valUnpatched: "待部署",
      valLocalOnly: "仅本机",
      valNotDetected: "未检测",
      valPending: "待检",
      valCustomOp: "自定义干员",
      valCustomSub: "CUSTOM STAGE",
      sceneVideoTag: "动态",
      sceneImageTag: "静态",
      sceneDarkTag: "深空",
      sceneLightTag: "浅霜",
      charMetaFmt: "官方透明立绘 · 共 {n} 位干员",
      sceneMetaFmt: "官方动态与场景 · 共 {n} 套",
      modsEmpty: "未发现 EFMI Mod 目录或尚未放入皮肤包",
      modsNoMatch: "没有匹配当前筛选条件的 Mod",
      logsEmpty: "暂无匹配日志",
      toastSwitchedChar: "已切换看板干员：{name}",
      toastSwitchedScene: "已切换场景：{name}",
      toastSaved: "设置已保存",
      toastVoiceLang: "配音语言已切换：{lang}",
      toastVoiceLangOnlyOne: "当前本地仅内置 {lang} 语音包",
      toastVoiceOn: "已开启干员语音",
      toastVoiceOff: "已静音干员语音",
      toastEnvRefreshed: "本地环境状态已刷新",
      langNameJp: "日语",
      langNameCn: "中文",
      langNameEn: "英语",
      langNameKr: "韩语",
      toastLogsCopied: "已复制 {n} 条日志到剪贴板",
      toastLogsCleared: "运行日志已清空",
      toastPatchApplied: "SDK 补丁已成功部署",
      toastPatchRestored: "已从 .bak 备份安全还原原版 SDK",
      toastRebuildDone: "服务端 / 补丁 / 悬浮窗重编完成",
      toastPreflightDone: "5 项兼容性体检完成：{overall}",
      toastCloneDone: "NTFS Junction 客户端克隆完成并已切换",
      toastMediaImported: "已导入自定义素材：{name}",
      toastMediaReset: "已恢复默认官方素材",
      toastExtractDone: "本机客户端素材解包完成",
      toastModToggled: "{name} 已{state}",
      stateEnabled: "启用",
      stateDisabled: "禁用",
      toastStarted: "服务与客户端已启动",
      toastStopped: "已停止全部受管进程",
      toastServerToggled: "本地服务端状态已更新",
      toastGameLaunched: "已启动 Endfield.exe 客户端",
      toastOverlayToggled: "悬浮修改器状态已切换",
      toastWebGmOpened: "已在浏览器打开 Web GM 控制台",
      toastFolderOpened: "已打开目录：{target}",
      toastError: "操作失败：{msg}",
      toastInitFailed: "加载配置失败，已禁止自动覆写：{msg}",
      toastConfigNotLoaded: "启动器配置尚未加载成功，请先点击刷新重试",
      toastPatchCancelled: "已取消强制部署补丁",
      confirmForcePatch: "备份 / 原版 DLL 校验未通过：\n\n{reason}\n\n强行覆盖前将自动留存时间戳备份。\n确认已核对客户端版本并继续强制部署补丁吗？",
      cloneNeedDirs: "请先填写源目录与目标目录",
      taskStarting: "启动私服与游戏",
      taskStopping: "停止全部进程",
      taskPatch: "部署 LR/C 补丁",
      taskRestore: "还原原版备份",
      taskRebuild: "重编服务端与组件",
      taskPreflight: "运行 5 项体检",
      taskClone: "克隆隔离客户端",
      taskExtract: "解包本机官方素材"
    },
    en: {
      fallbackHint: "Drop a transparent portrait or pick an operator",
      pokeTitle: "Click to poke · Drag to move · Scroll to zoom · Double-click or R to reset",
      transformHudDefault: "Scale 100% · Drag to move · Double-click or R to reset",
      transformHudScale: "Scale {scale}% · Drag to move · Double-click or R to reset",
      transformHudPos: "Offset {x}, {y} · Double-click or R to reset",
      transformHudReset: "Portrait transform reset",
      dragWindowTitle: "Drag window",
      studioBtnTitle: "Switch Endfield operators, dynamic scenes & glass tone",
      dockBtnTitle: "Toggle right control console (Health · Switches · Tools)",
      pureModeTitle: "Pure Showcase Mode (Hotkey H)",
      exitPureTitle: "Exit Pure Showcase Mode (Hotkey H / Esc)",
      exitPureMode: "Restore UI (H)",
      langBtnTitle: "Switch 中文 / English",
      winMinimize: "Minimize",
      winClose: "Close Launcher",
      topStudio: "Stage / Scenes",
      topConsole: "Console",
      switchOpTitle: "Switch Endfield operator in Studio",
      quoteClickTitle: "Click to play next operator voice line",
      voicePlayTitle: "Play operator voice / Next line",
      voiceBtn: "Voice",
      voicePlaying: "Playing",
      voiceLangTitle: "Cycle voice language",
      voiceMuteTitle: "Mute / Unmute voice",
      tagPoke: "POKE",
      tagGreet: "GREET",
      tagTalk: "TALK",
      tagTrust: "TRUST",
      tagVoice: "VOICE",
      chipOverlay: "Overlay",
      consoleTitle: "Console",
      consoleSubtitle: "Health · Switches · Quick Tools",
      closeConsoleTitle: "Collapse Console",
      envCheckTitle: "Environment Check",
      refreshEnvTitle: "Re-scan local environment",
      healthClient: "Client",
      healthPatch: "Patch",
      healthServer: "Server",
      quickToolsTitle: "Quick Tools",
      quickSettings: "Settings",
      quickLogsOpen: "Open Logs",
      quickLogsClose: "Hide Logs",
      logButton: "Logs",
      logDrawerTitle: "Live Process Logs",
      filterAll: "All",
      filterEnabled: "Enabled",
      filterDisabled: "Disabled",
      srcLauncher: "Launcher",
      srcServer: "Server",
      srcPatch: "Patch",
      srcMods: "Mods",
      copyLogs: "Copy",
      clearLogs: "Clear",
      collapseLogs: "Hide",
      toggleOverlayLabel: "In-Game Overlay Trainer",
      toggleEfmiLabel: "EFMI Skins DX11 Mode",
      quickWebGm: "Web GM Console",
      quickMods: "Skins & Mods",
      microServerOnly: "Server Only",
      microOverlayOnly: "Overlay Only",
      studioTitle: "Stage & Scene Studio",
      studioSubtitle: "Live left-stage preview · 100% offline official assets",
      studioTabChars: "Operators",
      studioTabScenes: "Scenes",
      studioTabCustom: "Custom & Tune",
      glassToneTitle: "Glass Surface Tone",
      glassToneHint: "Deep Space / Talos Frost / Auto",
      glassDark: "Deep Space",
      glassLight: "Frost Light",
      glassAuto: "Auto",
      customMediaTitle: "Custom Portrait & Dynamic Backdrop",
      dropzoneHint: "Drop local images or video onto window, or import below",
      pickCustomHero: "Import Portrait",
      pickCustomBg: "Import Backdrop",
      resetHero: "Reset Operator",
      resetBg: "Reset Scene",
      importedMediaLabel: "Imported Custom Media",
      extractCardTitle: "Local Client Asset Extractor",
      extractCardDesc: "Extract all 29 official UI looping videos and extra portraits from your local 1.7.2 client.",
      extractMediaBtn: "Extract All Local Client Media",
      fineTuneTitle: "Stage Transform & Backdrop Tune",
      resetSliders: "Reset",
      sliderX: "Offset X",
      sliderY: "Offset Y",
      sliderScale: "Scale",
      sliderVoiceVol: "Voice Vol",
      sliderBlur: "BG Blur",
      sliderBright: "Brightness",
      fxPopout: "Top Rim Pop-Out",
      fxPopoutSub: "Character silhouette rises cleanly above top card rim",
      fxParallax: "3D Mouse Parallax",
      fxParallaxSub: "Subtle depth tracking as cursor moves",
      fxParticles: "Starlight Particles",
      fxParticlesSub: "Orbital starlight & subtle Volt originium motes",
      fxHideHero: "Pure Dynamic Video Mode",
      fxHideHeroSub: "Hide portrait to enjoy full-bleed animated scenes",
      backToSettings: "Settings",
      settingsTitle: "Settings & Tools",
      settingsSubtitle: "Server · Client · EFMI Mods · Network",
      grpLaunchClient: "Core & Client",
      grpNetworkSystem: "Network & Maintenance",
      menuLaunch: "Launch & Graphics",
      menuLaunchSub: "Renderer · Overlay Trainer · Granular Start",
      menuClient: "Client & Patch",
      menuClientSub: "Path · NTFS Clone · SHA256 · 5-Check Preflight",
      menuMods: "Skins & Mods (EFMI)",
      menuModsSub: "Visual toggles · DISABLED_ prefix sync",
      menuNetwork: "Multiplayer & Network",
      menuNetworkSub: "--public-host · Region · Listen Ports",
      menuMaintenance: "Maintenance & Folders",
      menuMaintenanceSub: "Quick folders · Asset extractor · Rebuild",
      settingsFooter: "EndfieldCS v1.7.2 · 100% Offline Local · Press Esc to close",
      rendererTitle: "Graphics Renderer",
      rendererAuto: "Auto",
      rendererDesc: "Enabling EFMI compatibility automatically appends -force-d3d11 so d3d11.dll loads reliably.",
      optLaunchOverlay: "Launch Overlay Trainer",
      optLaunchOverlaySub: "Endfield.Overlay · 3D ESP / Anti-Dither",
      optEfmiCompat: "EFMI Skin Compatibility",
      optEfmiCompatSub: "Auto DX11 & d3d11.dll coexistence guard",
      optAutoGm: "Auto-Open Web GM Console",
      optAutoGmSub: "Open local :10080 Web GM after launch",
      granularLaunchTitle: "Granular Process Controls",
      granularLaunchHint: "Start components independently",
      btnServerOnly: "Server Only",
      btnGameOnly: "Game Only",
      btnToggleOverlay: "Toggle Overlay Trainer",
      clientPathTitle: "Active Client Executable",
      btnBrowse: "Browse",
      officialDirWarn: "Official launcher directory detected. Use NTFS Junction Clone below for isolated play.",
      cloneTitle: "NTFS Junction Safe Clone",
      cloneBadge: "Zero Extra Space ▾",
      cloneSourceLabel: "Source Directory (Official Client)",
      cloneTargetLabel: "Target Directory (Isolated Clone)",
      btnPick: "Pick",
      cloneJunctionLabel: "Use NTFS Junction (instant, zero disk copy)",
      btnRunClone: "Clone & Switch to Copy",
      patchCardTitle: "LR/C SDK Patch & SHA256",
      hashBackupLabel: "Original .bak Backup",
      hashBuiltLabel: "Local Built gfsdk.dll",
      btnApplyPatch: "Deploy Patch",
      btnRestorePatch: "Restore .bak",
      btnRebuildAll: "Rebuild All",
      preflightTitle: "5-Check Compatibility Preflight",
      btnRunPreflight: "Run inspect-client.py Preflight",
      efmiEnvTitle: "EFMI 3DMigoto Environment",
      btnPickEfmi: "Change Dir",
      btnOpenMods: "Open Mods",
      btnRefresh: "Refresh",
      efmiTip: "EFMI auto-appends -force-d3d11; press F10 in-game to hot-reload skins.",
      modSearchPlaceholder: "Search skins or mods...",
      regionTitle: "Client Region Detection",
      regionAuto: "Auto",
      regionCn: "CN",
      regionGlobal: "Global",
      publicHostTitle: "LAN / Public Multiplayer Host",
      publicHostPlaceholder: "Blank = localhost 127.0.0.1 only",
      remoteConfLabel: "Remote Conf URL (optional lrc_server.txt)",
      portsTitle: "Local Listening Ports",
      optNoAdmin: "Disable Web GM (--no-admin)",
      optNoAdminSub: "Do not expose :10080 admin HTTP port",
      btnSaveNetwork: "Save Network Settings",
      foldersTitle: "Quick Open Folders",
      folderGame: "Game Folder",
      folderStore: "Save Store",
      folderMods: "Mods Folder",
      folderLogs: "Logs Folder",
      folderMedia: "Custom Media",
      folderWorkspace: "Workspace",
      maintToolsTitle: "Local Maintenance Tools",
      maintExtractBtn: "Extract Local Client Character Media",
      maintRebuildBtn: "Rebuild Server / Patch / Overlay",
      maintWebGmBtn: "Open Web GM Console in Browser",
      dropHeroTitle: "Set as Stage Portrait",
      dropBgTitle: "Set as Dynamic Backdrop",
      // Dynamic UI strings
      ctaLaunchMain: "LAUNCH GAME",
      ctaLaunchSub: "Local Server · v{ver}",
      ctaStopMain: "STOP SERVICES",
      ctaStopSub: "Server / Game / Overlay active",
      ctaBusyMain: "PROCESSING TASK...",
      ctaBusySub: "Please wait · Streaming live logs",
      statusReady: "Private Server Ready · v{ver}",
      statusRunning: "Running · :10001 / :30000",
      statusPortConflict: "Port Conflict · {detail}",
      statusNeedClient: "Endfield.exe not configured · Open Settings",
      statusNeedPatch: "Patch pending · Auto-deploys on Launch",
      statusBusy: "Running: {task}",
      valReady: "Ready",
      valRunning: "Running",
      valConflict: "Conflict",
      valMissing: "Missing",
      valPatched: "Ready",
      valStale: "Update",
      valUnpatched: "Pending",
      valLocalOnly: "Local Only",
      valNotDetected: "None",
      valPending: "Idle",
      valCustomOp: "Custom Stage",
      valCustomSub: "CUSTOM PORTRAIT",
      sceneVideoTag: "VIDEO",
      sceneImageTag: "SCENE",
      sceneDarkTag: "DARK",
      sceneLightTag: "FROST",
      charMetaFmt: "Official transparent art · {n} operators",
      sceneMetaFmt: "Official videos & scenes · {n} total",
      modsEmpty: "No EFMI Mods folder detected or no mod packages found",
      modsNoMatch: "No mods match your current search or filter",
      logsEmpty: "No logs match the current filter",
      toastSwitchedChar: "Switched operator: {name}",
      toastSwitchedScene: "Switched scene: {name}",
      toastSaved: "Settings saved",
      toastVoiceLang: "Voice language: {lang}",
      toastVoiceLangOnlyOne: "Only {lang} voice pack is currently bundled",
      toastVoiceOn: "Operator voice enabled",
      toastVoiceOff: "Operator voice muted",
      toastEnvRefreshed: "Environment status refreshed",
      langNameJp: "Japanese",
      langNameCn: "Chinese",
      langNameEn: "English",
      langNameKr: "Korean",
      toastLogsCopied: "Copied {n} log lines to clipboard",
      toastLogsCleared: "Logs cleared",
      toastPatchApplied: "LR/C SDK patch deployed cleanly",
      toastPatchRestored: "Restored original SDK from verified .bak",
      toastRebuildDone: "Rebuilt Server, Patch DLL & Overlay",
      toastPreflightDone: "5-check preflight complete: {overall}",
      toastCloneDone: "NTFS Junction clone complete and selected",
      toastMediaImported: "Imported custom media: {name}",
      toastMediaReset: "Restored default official media",
      toastExtractDone: "Local client media extraction completed",
      toastModToggled: "{name} {state}",
      stateEnabled: "enabled",
      stateDisabled: "disabled",
      toastStarted: "Server & client launch sequence complete",
      toastStopped: "Stopped all managed processes",
      toastServerToggled: "Local server state updated",
      toastGameLaunched: "Launched Endfield.exe client",
      toastOverlayToggled: "Overlay trainer toggled",
      toastWebGmOpened: "Opened Web GM console in browser",
      toastFolderOpened: "Opened folder: {target}",
      toastError: "Action failed: {msg}",
      toastInitFailed: "Failed to load config (writes locked to prevent overwrite): {msg}",
      toastConfigNotLoaded: "Launcher configuration is not loaded yet; click refresh to retry first",
      toastPatchCancelled: "Force patch deployment cancelled",
      confirmForcePatch: "Backup / original DLL verification failed:\n\n{reason}\n\nA timestamped backup will be saved before overwriting.\nHave you verified your client version and want to force-deploy the patch?",
      cloneNeedDirs: "Please select both source and target directories",
      taskStarting: "Starting Server & Game",
      taskStopping: "Stopping Services",
      taskPatch: "Deploying SDK Patch",
      taskRestore: "Restoring Backup",
      taskRebuild: "Rebuilding Components",
      taskPreflight: "Running 5-Check Preflight",
      taskClone: "Cloning Client",
      taskExtract: "Extracting Client Media"
    }
  };

  /* ========================================================================
   * 2. BUILT-IN FALLBACK CATALOG (Used only if catalog.json is absent/empty)
   * ======================================================================== */
  const FALLBACK_CATALOG = {
    version: 1,
    defaultCharacterId: "pelica",
    defaultSceneId: "dijiang_orbit",
    characters: [
      {
        id: "pelica",
        name: "佩丽卡",
        enName: "PERLICA",
        title: "终末地工业 · 监督官",
        enTitle: "ENDFIELD · SUPERVISOR",
        rarity: 5,
        accent: "#FFE600",
        portrait: "",
        thumb: "",
        anchor: { x: 0, y: 0, scale: 100 },
        quotesZh: [
          "管理员，帝江号各模块运行正常，随时可以启程前往塔卫二。",
          "所有协议链路已校验完毕，愿此行一切顺利。"
        ],
        quotesEn: [
          "Endministrator, all OMV Dijiang modules are nominal and ready for deployment.",
          "Protocol links verified. Wishing you a smooth expedition on Talos-II."
        ]
      }
    ],
    scenes: [
      {
        id: "dijiang_orbit",
        name: "帝江号 · 深空星环",
        enName: "OMV DIJIANG · ORBITAL",
        type: "gradient",
        src: "",
        poster: "",
        glassTone: "dark",
        taglineZh: "深空轨道 · 帝江号暗色毛玻璃",
        taglineEn: "Deep Space · Dijiang Smoked Glass"
      },
      {
        id: "talos_frost",
        name: "塔卫二 · 明昼浅霜",
        enName: "TALOS-II · FROST LIGHT",
        type: "gradient",
        src: "",
        poster: "",
        glassTone: "light",
        taglineZh: "冰雪高原 · 浅霜明昼玻璃质感",
        taglineEn: "Glacial Plateau · Talos Frost Light Glass"
      }
    ],
    customMedia: { directory: "", hero: [], bg: [] }
  };

  /* ========================================================================
   * 3. STANDALONE MOCK STORE (Enables Live Browser & Headless Edge QA)
   * ======================================================================== */
  function createEmptyHostConfig() {
    return {
      exePath: "",
      region: "Auto",
      confAddr: "127.0.0.1:10001",
      gameAddr: "127.0.0.1:30000",
      adminAddr: "127.0.0.1:10080",
      publicHost: "",
      remoteConfUrl: "",
      renderer: "auto",
      launchOverlay: true,
      enableEfmiMods: false,
      efmiDir: "",
      noAdmin: false,
      autoOpenGm: false,
      theme: "dark",
      lang: BOOT.lang || "zh",
      selectedCharacterId: BOOT.charId || "",
      selectedSceneId: BOOT.sceneId || "",
      glassTone: BOOT.glassPref || "dark",
      heroPopout: true,
      heroParallax: true,
      particlesEnabled: true,
      heroX: 0,
      heroY: 0,
      heroScale: 100,
      bgBlur: 0,
      bgBrightness: 96,
      hideHero: false,
      customHeroUrl: "",
      customBgUrl: "",
      customBgIsVideo: false,
      voiceEnabled: true,
      voiceLang: "auto",
      voiceVolume: 85
    };
  }

  function createEmptyHostProcesses() {
    return {
      serverRunning: false,
      serverManaged: false,
      serverExternal: false,
      serverPid: null,
      confListening: false,
      gameListening: false,
      adminListening: false,
      portConflict: false,
      portConflictDetail: "",
      confAddr: "127.0.0.1:10001",
      gameAddr: "127.0.0.1:30000",
      adminAddr: "127.0.0.1:10080",
      adminUrl: "http://127.0.0.1:10080",
      gameRunning: false,
      gamePid: null,
      overlayRunning: false,
      overlayManaged: false,
      overlayPid: null,
      bridgeConnected: false,
      isRunning: false,
      busy: false,
      busyTask: null
    };
  }

  function createEmptyHostClient() {
    return {
      exePath: "",
      exeExists: false,
      gameDir: "",
      region: "Unknown",
      dllName: "",
      targetDllPath: "",
      backupDllPath: "",
      hasBackup: false,
      targetEscapesGameDir: false,
      patchState: "missing",
      currentDllSha256: "",
      originalSha256: "",
      builtPatchSha256: "",
      isOfficialDir: false,
      hasD3d11: false,
      hasD3dxIni: false,
      efmiDetected: false,
      efmiDir: "",
      efmiModsDir: "",
      effectiveRenderer: "default",
      effectiveGameArgs: [],
      clientVersion: "1.7.2",
      resVersion: "",
      customServerUrl: ""
    };
  }

  function createEmptyHostWorkspace() {
    return {
      rootDir: "",
      serverDllExists: false,
      serverDllBuiltUtc: null,
      serverDllVersion: null,
      overlayExeExists: false,
      patchDllExists: false,
      patchDllSha256: "",
      assetsReady: false,
      launcherVersion: "1.7.2"
    };
  }

  function createDefaultConfig() {
    return {
      exePath: "D:\\ArknightsEndifieldClient_1.7.2\\Endfield.exe",
      region: "Auto",
      confAddr: "127.0.0.1:10001",
      gameAddr: "127.0.0.1:30000",
      adminAddr: "127.0.0.1:10080",
      publicHost: "",
      remoteConfUrl: "",
      renderer: "auto",
      launchOverlay: true,
      enableEfmiMods: true,
      efmiDir: "D:\\Tools\\EFMI",
      noAdmin: false,
      autoOpenGm: false,
      theme: "dark",
      lang: BOOT.lang || "zh",
      selectedCharacterId: BOOT.charId || "",
      selectedSceneId: BOOT.sceneId || "",
      glassTone: BOOT.glassPref || "dark",
      heroPopout: true,
      heroParallax: true,
      particlesEnabled: true,
      heroX: 0,
      heroY: 0,
      heroScale: 100,
      bgBlur: 0,
      bgBrightness: 96,
      hideHero: false,
      customHeroUrl: "",
      customBgUrl: "",
      customBgIsVideo: false,
      voiceEnabled: true,
      voiceLang: "auto",
      voiceVolume: 85
    };
  }

  let mockLogSeq = 1;
  const mockStore = {
    config: createDefaultConfig(),
    processes: {
      serverRunning: false,
      serverPid: null,
      confListening: false,
      gameListening: false,
      adminListening: false,
      confAddr: "127.0.0.1:10001",
      gameAddr: "127.0.0.1:30000",
      adminAddr: "127.0.0.1:10080",
      adminUrl: "http://127.0.0.1:10080",
      gameRunning: false,
      gamePid: null,
      overlayRunning: false,
      overlayPid: null,
      bridgeConnected: false,
      isRunning: false,
      busy: false,
      busyTask: null
    },
    client: {
      exePath: "D:\\ArknightsEndifieldClient_1.7.2\\Endfield.exe",
      exeExists: true,
      gameDir: "D:\\ArknightsEndifieldClient_1.7.2",
      region: "CN",
      dllName: "hgsdk.dll",
      targetDllPath: "D:\\ArknightsEndifieldClient_1.7.2\\Endfield_Data\\Plugins\\x86_64\\hgsdk.dll",
      backupDllPath: "D:\\ArknightsEndifieldClient_1.7.2\\Endfield_Data\\Plugins\\x86_64\\hgsdk.dll.bak",
      hasBackup: true,
      patchState: "patched",
      currentDllSha256: "7f4a9c2e81b04d19a6c3e2f5b80194d38a7c6e1f2d9b4a8c",
      originalSha256: "3d8e1a5b94c72f01e6a4b9c2d1785f30a9c4b2e8f7d1c6a2",
      builtPatchSha256: "7f4a9c2e81b04d19a6c3e2f5b80194d38a7c6e1f2d9b4a8c",
      isOfficialDir: false,
      hasD3d11: true,
      hasD3dxIni: true,
      efmiDetected: true,
      efmiDir: "D:\\Tools\\EFMI",
      efmiModsDir: "D:\\Tools\\EFMI\\Mods",
      effectiveRenderer: "d3d11",
      effectiveGameArgs: ["-force-d3d11"],
      clientVersion: "1.7.2",
      resVersion: "1.7.2.429",
      customServerUrl: ""
    },
    workspace: {
      rootDir: "D:\\ArknightsEndifieldCS",
      serverDllExists: true,
      serverDllBuiltUtc: "2026-12-29T04:00:00Z",
      serverDllVersion: "1.7.2",
      overlayExeExists: true,
      patchDllExists: true,
      patchDllSha256: "7f4a9c2e81b04d19a6c3e2f5b80194d38a7c6e1f2d9b4a8c",
      assetsReady: true,
      launcherVersion: "1.7.2"
    },
    mods: [
      {
        id: "mod_perlica_orbit",
        folderName: "Perlica_Dijiang_Formal",
        displayName: "佩丽卡 · 帝江号礼装",
        enabled: true,
        category: "Operator",
        iniCount: 2,
        fileCount: 18,
        sizeBytes: 14820400,
        previewDataUrl: null,
        relativePath: "Perlica_Dijiang_Formal"
      },
      {
        id: "mod_laevat_cyber",
        folderName: "Laevatain_Obsidian_Flame",
        displayName: "莱万汀 · 黑曜炽焰",
        enabled: true,
        category: "Operator",
        iniCount: 3,
        fileCount: 24,
        sizeBytes: 22410200,
        previewDataUrl: null,
        relativePath: "Laevatain_Obsidian_Flame"
      },
      {
        id: "mod_chen_coat",
        folderName: "ChenQianyu_Tactical_V2",
        displayName: "陈千语 · 战术风衣改模",
        enabled: true,
        category: "Operator",
        iniCount: 2,
        fileCount: 15,
        sizeBytes: 11240000,
        previewDataUrl: null,
        relativePath: "ChenQianyu_Tactical_V2"
      },
      {
        id: "mod_nodither_plus",
        folderName: "DISABLED_Transparent_HUD_Minimal",
        displayName: "极简无边框战斗 HUD",
        enabled: false,
        category: "UI / FX",
        iniCount: 1,
        fileCount: 6,
        sizeBytes: 1840000,
        previewDataUrl: null,
        relativePath: "DISABLED_Transparent_HUD_Minimal"
      },
      {
        id: "mod_wulfgard_night",
        folderName: "DISABLED_Wulfgard_NightOps",
        displayName: "狼卫 · 夜行突击涂装",
        enabled: false,
        category: "Operator",
        iniCount: 2,
        fileCount: 19,
        sizeBytes: 16490000,
        previewDataUrl: null,
        relativePath: "DISABLED_Wulfgard_NightOps"
      }
    ],
    preflight: {
      overall: "PASS",
      fatalCount: 0,
      warnCount: 0,
      elapsedSeconds: 1.42,
      clientVersion: "1.7.2",
      gameVersion: "1.7.2",
      unityVersion: "2021.3.34f5",
      resVersion: "1.7.2.429",
      region: "CN",
      checks: [
        { id: 1, name: "Client Version & Metadata", status: "PASS", summary: "Endfield 1.7.2 CN · Unity 2021.3.34f5", elapsedMs: 182 },
        { id: 2, name: "SDK DLL & Backup Integrity", status: "PASS", summary: "hgsdk.dll matches built gfsdk.dll (bak verified)", elapsedMs: 96 },
        { id: 3, name: "Protobuf / Wire Compatibility", status: "PASS", summary: "0 missing critical opcodes", elapsedMs: 412 },
        { id: 4, name: "Assets & Tables Sync", status: "PASS", summary: "Character, Weapon & Scene tables present", elapsedMs: 368 },
        { id: 5, name: "EFMI d3d11 Coexistence Guard", status: "PASS", summary: "d3d11.dll + d3dx.ini clean; -force-d3d11 ready", elapsedMs: 362 }
      ]
    },
    logs: [
      { id: mockLogSeq++, timestamp: "12:00:01", level: "info", source: "launcher", message: "Endfield.Launcher V2 ready (workspace: D:\\ArknightsEndifieldCS)." },
      { id: mockLogSeq++, timestamp: "12:00:02", level: "success", source: "patch", message: "Verified isolated 1.7.2 client & hgsdk.dll LR/C patch SHA256." },
      { id: mockLogSeq++, timestamp: "12:00:02", level: "info", source: "mods", message: "EFMI 3DMigoto detected (3/5 mods enabled, -force-d3d11 active)." }
    ]
  };

  function buildMockModsResult() {
    const enabledCount = mockStore.mods.filter((m) => m.enabled).length;
    return {
      modsDir: mockStore.client.efmiModsDir,
      efmiDir: mockStore.client.efmiDir,
      efmiDetected: mockStore.client.efmiDetected,
      hasD3d11: mockStore.client.hasD3d11,
      hasD3dxIni: mockStore.client.hasD3dxIni,
      enabledCount,
      totalCount: mockStore.mods.length,
      mods: mockStore.mods.map((m) => ({ ...m }))
    };
  }

  function mockPushLog(level, source, message) {
    const now = new Date();
    const ts = [now.getHours(), now.getMinutes(), now.getSeconds()]
      .map((n) => String(n).padStart(2, "0"))
      .join(":");
    const entry = { id: mockLogSeq++, timestamp: ts, level, source, message };
    mockStore.logs.push(entry);
    handleHostEvent({ type: "log", data: entry });
  }

  function mockEmitStatus() {
    const c = mockStore.config;
    mockStore.client.effectiveRenderer = c.enableEfmiMods
      ? "d3d11"
      : c.renderer === "auto"
        ? "default"
        : c.renderer;
    mockStore.client.effectiveGameArgs =
      mockStore.client.effectiveRenderer === "d3d11"
        ? ["-force-d3d11"]
        : mockStore.client.effectiveRenderer === "vulkan"
          ? ["-force-vulkan"]
          : [];
    mockStore.processes.isRunning =
      mockStore.processes.serverRunning ||
      mockStore.processes.confListening ||
      mockStore.processes.gameListening;
    handleHostEvent({
      type: "status",
      data: {
        config: { ...mockStore.config },
        processes: { ...mockStore.processes },
        client: { ...mockStore.client },
        workspace: { ...mockStore.workspace }
      }
    });
  }

  async function fetchCatalogJsonFallback() {
    try {
      const resp = await fetch("assets/media/catalog.json", { cache: "no-cache" });
      if (resp.ok) {
        const json = await resp.json();
        if (json && typeof json === "object") {
          return normalizeCatalog(json);
        }
      }
    } catch (_) {
      // Fall back gracefully when offline file:// or catalog not generated yet
    }
    return normalizeCatalog(FALLBACK_CATALOG);
  }

  async function invokeMock(action, payload) {
    const p = payload || {};
    switch (action) {
      case "getState":
        return {
          config: { ...mockStore.config },
          processes: { ...mockStore.processes },
          client: { ...mockStore.client },
          workspace: { ...mockStore.workspace },
          recentLogs: mockStore.logs.slice()
        };
      case "getMediaCatalog":
        return await fetchCatalogJsonFallback();
      case "saveConfig":
        Object.assign(mockStore.config, p);
        mockEmitStatus();
        return { ...mockStore.config };
      case "listMods":
        return buildMockModsResult();
      case "toggleMod": {
        const target = mockStore.mods.find((m) => m.relativePath === p.relativePath);
        if (target) {
          target.enabled = Boolean(p.enabled);
          const clean = target.folderName.replace(/^DISABLED_/i, "");
          target.folderName = target.enabled ? clean : "DISABLED_" + clean;
          target.relativePath = target.folderName;
          mockPushLog("info", "mods", `${target.enabled ? "Enabled" : "Disabled"} EFMI mod: ${target.relativePath}`);
        }
        const res = buildMockModsResult();
        handleHostEvent({ type: "mods", data: res });
        return res;
      }
      case "startAll":
        mockStore.processes.serverRunning = true;
        mockStore.processes.serverPid = 18420;
        mockStore.processes.confListening = true;
        mockStore.processes.gameListening = true;
        mockStore.processes.adminListening = !mockStore.config.noAdmin;
        mockStore.processes.gameRunning = true;
        mockStore.processes.gamePid = 22196;
        mockStore.processes.overlayRunning = Boolean(mockStore.config.launchOverlay);
        mockStore.processes.overlayPid = mockStore.config.launchOverlay ? 24012 : null;
        mockStore.processes.bridgeConnected = true;
        mockPushLog("success", "server", "Endfield.Server ready on conf=127.0.0.1:10001, game=127.0.0.1:30000.");
        mockPushLog("success", "launcher", `Launched Endfield.exe ${mockStore.client.effectiveGameArgs.join(" ") || "(default)"}`);
        mockEmitStatus();
        return { ok: true };
      case "stopAll":
        mockStore.processes.serverRunning = false;
        mockStore.processes.serverPid = null;
        mockStore.processes.confListening = false;
        mockStore.processes.gameListening = false;
        mockStore.processes.adminListening = false;
        mockStore.processes.gameRunning = false;
        mockStore.processes.gamePid = null;
        mockStore.processes.overlayRunning = false;
        mockStore.processes.overlayPid = null;
        mockStore.processes.bridgeConnected = false;
        mockPushLog("warn", "launcher", "Stopped all managed Endfield processes.");
        mockEmitStatus();
        return { ok: true };
      case "startServerOnly":
        mockStore.processes.serverRunning = !mockStore.processes.serverRunning;
        mockStore.processes.confListening = mockStore.processes.serverRunning;
        mockStore.processes.gameListening = mockStore.processes.serverRunning;
        mockStore.processes.adminListening = mockStore.processes.serverRunning && !mockStore.config.noAdmin;
        mockPushLog(
          mockStore.processes.serverRunning ? "success" : "warn",
          "server",
          mockStore.processes.serverRunning ? "Endfield.Server started on :10001 / :30000 / :10080." : "Endfield.Server stopped."
        );
        mockEmitStatus();
        return { ok: true };
      case "launchGameOnly":
        mockStore.processes.gameRunning = true;
        mockStore.processes.gamePid = 22196;
        mockPushLog("success", "launcher", "Launched Endfield.exe (UseShellExecute=true).");
        mockEmitStatus();
        return { ok: true };
      case "toggleOverlay":
        mockStore.processes.overlayRunning = !mockStore.processes.overlayRunning;
        mockStore.processes.overlayPid = mockStore.processes.overlayRunning ? 24012 : null;
        mockPushLog("info", "launcher", mockStore.processes.overlayRunning ? "Endfield.Overlay started." : "Endfield.Overlay stopped.");
        mockEmitStatus();
        return { running: mockStore.processes.overlayRunning };
      case "applyPatch":
        mockStore.client.patchState = "patched";
        mockStore.client.hasBackup = true;
        mockPushLog("success", "patch", "LR/C hgsdk.dll patch deployed and verified.");
        mockEmitStatus();
        return { client: { ...mockStore.client } };
      case "restorePatch":
        mockStore.client.patchState = "unpatched";
        mockPushLog("warn", "patch", "Restored original hgsdk.dll from .bak backup.");
        mockEmitStatus();
        return { client: { ...mockStore.client } };
      case "rebuildAll":
        mockPushLog("success", "launcher", "Rebuild complete (Endfield.Server, Endfield.Overlay, gfsdk.dll).");
        mockEmitStatus();
        return { workspace: { ...mockStore.workspace }, client: { ...mockStore.client } };
      case "runPreflight":
        mockPushLog("success", "patch", "Preflight PASS: v1.7.2 (5/5 checks passed).");
        return { ...mockStore.preflight };
      case "cloneClient":
        mockStore.config.exePath = (p.targetDir || "D:\\ArknightsEndifieldClient_1.7.2") + "\\Endfield.exe";
        mockStore.client.exePath = mockStore.config.exePath;
        mockStore.client.isOfficialDir = false;
        mockPushLog("success", "patch", `Cloned client via NTFS Junction -> ${mockStore.config.exePath}`);
        mockEmitStatus();
        return { ok: true, exePath: mockStore.config.exePath, config: { ...mockStore.config }, client: { ...mockStore.client } };
      case "browseExe":
        return { cancelled: true };
      case "browseEfmiDir":
      case "browseFolder":
        return { cancelled: true };
      case "importCustomMedia":
        return { cancelled: true };
      case "resetCustomMedia": {
        const kind = p.kind || "all";
        if (kind === "hero" || kind === "all") mockStore.config.customHeroUrl = "";
        if (kind === "bg" || kind === "all") {
          mockStore.config.customBgUrl = "";
          mockStore.config.customBgIsVideo = false;
        }
        mockEmitStatus();
        const cat = await fetchCatalogJsonFallback();
        return { config: { ...mockStore.config }, catalog: cat };
      }
      case "extractLocalMedia": {
        mockPushLog("success", "media", "Local client media catalog refreshed.");
        const cat = await fetchCatalogJsonFallback();
        handleHostEvent({ type: "media", data: cat });
        return cat;
      }
      case "openWebGm":
        mockPushLog("info", "launcher", "Opened Web GM console: http://127.0.0.1:10080");
        return { url: "http://127.0.0.1:10080" };
      case "openFolder":
        mockPushLog("info", "launcher", `Opened folder: ${p.target || "workspace"}`);
        return { path: p.target || "workspace" };
      case "clearLogs":
        mockStore.logs = [];
        return { cleared: true };
      case "windowDrag":
      case "windowMinimize":
      case "windowClose":
        return { ok: true };
      default:
        return { ok: true };
    }
  }

  /* ========================================================================
   * 4. WEBVIEW2 JSON-RPC BRIDGE CLIENT
   * ======================================================================== */
  let rpcSeq = 1;
  const pendingRpc = new Map();

  function settleBridgeReply(raw) {
    let msg = raw;
    if (typeof msg === "string") {
      try { msg = JSON.parse(msg); } catch (_) { return; }
    }
    if (!msg || typeof msg !== "object") return;
    const entry = pendingRpc.get(msg.id);
    if (!entry) return;
    pendingRpc.delete(msg.id);
    clearTimeout(entry.timer);
    if (msg.ok) {
      entry.resolve(msg.data);
    } else {
      entry.reject(new Error(msg.error || "Host RPC error"));
    }
  }

  global.__efBridgeReply = settleBridgeReply;
  global.__efBridgeEvent = function onBridgeEvent(raw) {
    let evt = raw;
    if (typeof evt === "string") {
      try { evt = JSON.parse(evt); } catch (_) { return; }
    }
    if (evt && typeof evt === "object") {
      handleHostEvent(evt);
    }
  };

  if (HAS_WEBVIEW && typeof global.chrome.webview.addEventListener === "function") {
    global.chrome.webview.addEventListener("message", (ev) => {
      let parsed = ev && ev.data;
      if (!parsed) return;
      if (typeof parsed === "string") {
        try { parsed = JSON.parse(parsed); } catch (_) { return; }
      }
      if (parsed && typeof parsed === "object") {
        if ("id" in parsed && "ok" in parsed) settleBridgeReply(parsed);
        else if ("type" in parsed) handleHostEvent(parsed);
      }
    });
  }

  function invokeHost(action, payload, timeoutMs) {
    if (!HAS_WEBVIEW) {
      return invokeMock(action, payload || {});
    }
    const ms = typeof timeoutMs === "number" ? timeoutMs : 45000;
    return new Promise((resolve, reject) => {
      const id = "rpc_" + rpcSeq++;
      const timer = setTimeout(() => {
        if (pendingRpc.has(id)) {
          pendingRpc.delete(id);
          reject(new Error(`Host timeout on "${action}"`));
        }
      }, ms);
      pendingRpc.set(id, { resolve, reject, timer });
      try {
        global.chrome.webview.postMessage({ id, action, payload: payload || {} });
      } catch (err) {
        pendingRpc.delete(id);
        clearTimeout(timer);
        reject(err);
      }
    });
  }

  function invokeHostWithObjects(action, payload, objects, timeoutMs) {
    if (!HAS_WEBVIEW || typeof global.chrome.webview.postMessageWithAdditionalObjects !== "function") {
      return invokeHost(action, payload, timeoutMs);
    }
    const ms = typeof timeoutMs === "number" ? timeoutMs : 60000;
    return new Promise((resolve, reject) => {
      const id = "rpc_" + rpcSeq++;
      const timer = setTimeout(() => {
        if (pendingRpc.has(id)) {
          pendingRpc.delete(id);
          reject(new Error(`Host timeout on "${action}"`));
        }
      }, ms);
      pendingRpc.set(id, { resolve, reject, timer });
      try {
        global.chrome.webview.postMessageWithAdditionalObjects(
          { id, action, payload: payload || {} },
          objects || []
        );
      } catch (err) {
        pendingRpc.delete(id);
        clearTimeout(timer);
        reject(err);
      }
    });
  }

  /* ========================================================================
   * 5. APPLICATION STATE & HELPERS
   * ======================================================================== */
  const state = {
    lang: BOOT.lang === "en" ? "en" : "zh",
    hostConfigLoaded: !HAS_WEBVIEW,
    config: HAS_WEBVIEW ? createEmptyHostConfig() : createDefaultConfig(),
    processes: HAS_WEBVIEW ? createEmptyHostProcesses() : { ...mockStore.processes },
    client: HAS_WEBVIEW ? createEmptyHostClient() : { ...mockStore.client },
    workspace: HAS_WEBVIEW ? createEmptyHostWorkspace() : { ...mockStore.workspace },
    modsResult: HAS_WEBVIEW
      ? { modsDir: "", efmiDir: "", efmiDetected: false, hasD3d11: false, hasD3dxIni: false, enabledCount: 0, totalCount: 0, mods: [] }
      : buildMockModsResult(),
    preflight: null,
    logs: [],
    catalog: normalizeCatalog(FALLBACK_CATALOG),
    activeDrawer: "", // "" | "dock" | "studio" | "settings"
    pureMode: false,
    studioTab: "operators", // "operators" | "scenes" | "custom"
    settingsView: "root", // "root" | "launch" | "client" | "mods" | "network" | "maintenance"
    logOpen: false,
    logSourceFilter: "all",
    modFilter: "all",
    modSearch: "",
    quoteIndex: 0,
    localBusyTask: "",
    effectiveGlass: BOOT.effectiveGlass === "light" ? "light" : "dark"
  };

  let particleEngine = null;
  let configSaveTimer = 0;
  let pendingConfigPatch = {};
  const NETWORK_INPUT_IDS = [
    "input-public-host",
    "input-remote-conf",
    "input-conf-addr",
    "input-game-addr",
    "input-admin-addr"
  ];
  const dirtyNetworkFields = new Set();
  let dragEnterDepth = 0;
  let isHeroDragging = false;
  let transformHudTimer = 0;
  let lastPokeMs = 0;

  const voiceState = {
    audio: null,
    playing: false,
    activeClip: null,
    activeTagOverride: "",
    lastClipIdByChar: {},
    clipCursorByChar: {},
    subtitleFadeTimer: 0,
    previewPlayTimer: 0
  };

  function clampNum(val, min, max, fallback) {
    const n = Number(val);
    if (!Number.isFinite(n)) return fallback;
    return Math.min(max, Math.max(min, n));
  }

  function isTypingElement(el) {
    if (!el || !el.tagName) return false;
    const tag = el.tagName.toUpperCase();
    return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || Boolean(el.isContentEditable);
  }

  function $(id) {
    return document.getElementById(id);
  }

  function t(key, vars) {
    const dict = I18N[state.lang] || I18N.zh;
    let str = Object.prototype.hasOwnProperty.call(dict, key) ? dict[key] : (I18N.zh[key] || key);
    if (vars && typeof vars === "object") {
      Object.keys(vars).forEach((k) => {
        str = str.replace(new RegExp("\\{" + k + "\\}", "g"), String(vars[k]));
      });
    }
    return str;
  }

  function escHtml(val) {
    return String(val == null ? "" : val)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function shortHash(hash) {
    const s = String(hash || "").trim();
    if (!s) return "—";
    if (s.length <= 16) return s;
    return s.slice(0, 10) + "…" + s.slice(-6);
  }

  function formatBytes(bytes) {
    const n = Number(bytes) || 0;
    if (n <= 0) return "0 B";
    if (n < 1024) return n + " B";
    if (n < 1024 * 1024) return (n / 1024).toFixed(1) + " KB";
    return (n / (1024 * 1024)).toFixed(1) + " MB";
  }

  function normalizeCatalog(raw) {
    const src = raw && typeof raw === "object" ? raw : {};
    const characters = Array.isArray(src.characters) && src.characters.length > 0
      ? src.characters
      : FALLBACK_CATALOG.characters;
    const scenes = Array.isArray(src.scenes) && src.scenes.length > 0
      ? src.scenes
      : FALLBACK_CATALOG.scenes;
    const defaultCharacterId = src.defaultCharacterId || (characters[0] ? characters[0].id : "");
    const defaultSceneId = src.defaultSceneId || (scenes[0] ? scenes[0].id : "");

    // Normalize customMedia whether host sends { directory, hero: [], bg: [] } or flat array
    let customList = [];
    if (Array.isArray(src.customMedia)) {
      customList = src.customMedia;
    } else if (src.customMedia && typeof src.customMedia === "object") {
      const heroes = Array.isArray(src.customMedia.hero) ? src.customMedia.hero : [];
      const bgs = Array.isArray(src.customMedia.bg) ? src.customMedia.bg : [];
      heroes.forEach((item) => {
        if (typeof item === "string") customList.push({ kind: "hero", url: item, fileName: item.split("/").pop() || "hero" });
        else if (item && item.url) customList.push({ kind: "hero", ...item });
      });
      bgs.forEach((item) => {
        if (typeof item === "string") customList.push({ kind: "bg", url: item, fileName: item.split("/").pop() || "bg" });
        else if (item && item.url) customList.push({ kind: "bg", ...item });
      });
    }

    // Collect available voice languages (top-level catalog.voiceLangs OR inferred from characters[].voices[])
    const langSet = new Set();
    if (Array.isArray(src.voiceLangs)) {
      src.voiceLangs.forEach((l) => {
        const s = String(l || "").trim().toLowerCase();
        if (s) langSet.add(s);
      });
    }
    characters.forEach((ch) => {
      if (ch && Array.isArray(ch.voices)) {
        ch.voices.forEach((v) => {
          const s = String((v && v.lang) || "").trim().toLowerCase();
          if (s) langSet.add(s);
        });
      }
    });
    const voiceLangs = langSet.size > 0 ? Array.from(langSet) : ["jp"];

    return {
      version: src.version || 1,
      defaultCharacterId,
      defaultSceneId,
      voiceLangs,
      characters,
      scenes,
      customList
    };
  }

  function getActiveCharacter() {
    const list = state.catalog.characters || [];
    if (list.length === 0) return FALLBACK_CATALOG.characters[0];
    const wanted = state.config.selectedCharacterId || state.catalog.defaultCharacterId;
    return list.find((c) => c.id === wanted) || list[0];
  }

  function getActiveScene() {
    const list = state.catalog.scenes || [];
    if (list.length === 0) return FALLBACK_CATALOG.scenes[0];
    const wanted = state.config.selectedSceneId || state.catalog.defaultSceneId;
    return list.find((s) => s.id === wanted) || list[0];
  }

  function showToast(message, tone) {
    const stack = $("toast-stack");
    if (!stack || !message) return;
    const pill = document.createElement("div");
    pill.className = "toast-pill" + (tone ? " is-" + tone : "");
    pill.innerHTML = `<span class="toast-dot"></span><span>${escHtml(message)}</span>`;
    stack.appendChild(pill);
    setTimeout(() => {
      pill.style.opacity = "0";
      pill.style.transform = "translateY(-6px)";
      pill.style.transition = "opacity 0.2s ease, transform 0.2s ease";
      setTimeout(() => pill.remove(), 220);
    }, 2600);
  }

  function queueSaveConfig(patch, immediate) {
    if (HAS_WEBVIEW && !state.hostConfigLoaded) {
      showToast(t("toastConfigNotLoaded"), "warn");
      return;
    }

    Object.assign(state.config, patch);
    Object.assign(pendingConfigPatch, patch);
    try {
      if (patch.lang) localStorage.setItem("ef_launcher_v2_lang", patch.lang);
      if (patch.glassTone) localStorage.setItem("ef_launcher_v2_glass", patch.glassTone);
    } catch (_) {}

    clearTimeout(configSaveTimer);
    const send = () => {
      const delta = pendingConfigPatch;
      pendingConfigPatch = {};
      if (!delta || Object.keys(delta).length === 0) return;
      invokeHost("saveConfig", delta)
        .then((updated) => {
          if (updated && typeof updated === "object") {
            Object.assign(state.config, updated);
          }
        })
        .catch((err) => {
          showToast(t("toastError", { msg: err.message }), "err");
        });
    };
    if (immediate) send();
    else configSaveTimer = setTimeout(send, 180);
  }

  /* ========================================================================
   * 6. VISUAL STAGE, GLASS TONE, HERO POP-OUT & BACKDROP RENDERING
   * ======================================================================== */
  function resolveEffectiveGlass() {
    const pref = state.config.glassTone || "dark";
    if (pref === "light") return "light";
    if (pref === "dark") return "dark";
    const scene = getActiveScene();
    return scene && scene.glassTone === "light" ? "light" : "dark";
  }

  function applyGlassTone() {
    const glass = resolveEffectiveGlass();
    state.effectiveGlass = glass;
    const vp = $("launcher-viewport");
    if (vp) vp.setAttribute("data-glass", glass);
    document.documentElement.setAttribute("data-glass-boot", glass);

    if (!HAS_WEBVIEW && !BOOT.previewTransparent) {
      document.body.classList.add("preview-stage");
      document.body.classList.toggle("is-light-stage", glass === "light");
    }

    if (particleEngine) {
      particleEngine.setPreset(glass === "light" ? "talos_light" : "dijiang_dark");
      particleEngine.setEnabled(state.config.particlesEnabled !== false);
    }

    // Update glass tone segmented buttons
    const seg = $("glass-tone-seg");
    if (seg) {
      const pref = state.config.glassTone || "dark";
      seg.querySelectorAll("[data-glass-pref]").forEach((btn) => {
        btn.classList.toggle("is-active", btn.getAttribute("data-glass-pref") === pref);
      });
    }
  }

  function applyStageTransformAndFx() {
    const vp = $("launcher-viewport");
    const cfg = state.config;
    if (vp) {
      vp.classList.toggle("no-popout", cfg.heroPopout === false);
      vp.classList.toggle("hide-hero", Boolean(cfg.hideHero));
    }

    const ch = getActiveCharacter();
    const anchor = !cfg.customHeroUrl && ch && ch.anchor ? ch.anchor : { x: 0, y: 0, scale: 100 };
    const totalX = (Number(anchor.x) || 0) + (Number(cfg.heroX) || 0);
    const totalY = (Number(anchor.y) || 0) + (Number(cfg.heroY) || 0);
    const totalScale = ((Number(anchor.scale) || 100) * (Number(cfg.heroScale) || 100)) / 10000;

    const userBox = $("hero-user-box");
    if (userBox) {
      userBox.style.transform = `translate3d(${totalX}px, ${totalY}px, 0) scale(${totalScale.toFixed(3)})`;
    }

    const blurPx = Number(cfg.bgBlur) || 0;
    const brightPct = Number(cfg.bgBrightness) || 96;
    const filterCss = `blur(${blurPx}px) brightness(${brightPct}%)`;
    const bgImg = $("backdrop-img");
    const bgVid = $("backdrop-video");
    if (bgImg) bgImg.style.filter = filterCss;
    if (bgVid) bgVid.style.filter = filterCss;

    if (particleEngine) {
      particleEngine.setEnabled(cfg.particlesEnabled !== false);
    }

    // Sync sliders & toggles UI
    const setRange = (id, valId, val, suffix) => {
      const el = $(id);
      const out = $(valId);
      if (el && Number(el.value) !== Number(val)) el.value = String(val);
      if (out) out.textContent = `${val}${suffix}`;
    };
    setRange("range-hero-x", "val-hero-x", cfg.heroX || 0, "px");
    setRange("range-hero-y", "val-hero-y", cfg.heroY || 0, "px");
    setRange("range-hero-scale", "val-hero-scale", cfg.heroScale || 100, "%");
    setRange("range-voice-vol", "val-voice-vol", clampNum(cfg.voiceVolume, 0, 100, 85), "%");
    setRange("range-bg-blur", "val-bg-blur", cfg.bgBlur || 0, "px");
    setRange("range-bg-bright", "val-bg-bright", cfg.bgBrightness || 96, "%");

    if ($("chk-fx-popout")) $("chk-fx-popout").checked = cfg.heroPopout !== false;
    if ($("chk-fx-parallax")) $("chk-fx-parallax").checked = cfg.heroParallax !== false;
    if ($("chk-fx-particles")) $("chk-fx-particles").checked = cfg.particlesEnabled !== false;
    if ($("chk-fx-hide-hero")) $("chk-fx-hide-hero").checked = Boolean(cfg.hideHero);
  }

  function renderBackdropMedia() {
    const vp = $("launcher-viewport");
    const bgImg = $("backdrop-img");
    const bgVid = $("backdrop-video");
    if (!bgImg || !bgVid) return;

    const setHasMedia = (has) => {
      if (vp) vp.classList.toggle("has-bg-media", Boolean(has));
    };

    const cfg = state.config;
    if (cfg.customBgUrl) {
      setHasMedia(true);
      if (cfg.customBgIsVideo) {
        bgImg.classList.add("is-hidden");
        bgImg.removeAttribute("src");
        if (bgVid.getAttribute("data-src") !== cfg.customBgUrl) {
          bgVid.setAttribute("data-src", cfg.customBgUrl);
          bgVid.src = cfg.customBgUrl;
          bgVid.play().catch(() => {});
        }
        bgVid.classList.remove("is-hidden");
      } else {
        bgVid.pause();
        bgVid.classList.add("is-hidden");
        bgVid.removeAttribute("src");
        bgVid.removeAttribute("data-src");
        bgImg.src = cfg.customBgUrl;
        bgImg.classList.remove("is-hidden");
      }
      applyGlassTone();
      return;
    }

    const scene = getActiveScene();
    if (!scene || !scene.src) {
      setHasMedia(false);
      bgVid.pause();
      bgVid.classList.add("is-hidden");
      bgVid.removeAttribute("src");
      bgVid.removeAttribute("data-src");
      bgImg.classList.add("is-hidden");
      bgImg.removeAttribute("src");
      applyGlassTone();
      return;
    }

    setHasMedia(true);

    if (scene.type === "video") {
      if (scene.poster) {
        bgImg.src = scene.poster;
        bgImg.classList.remove("is-hidden");
      } else {
        bgImg.classList.add("is-hidden");
      }
      if (bgVid.getAttribute("data-src") !== scene.src) {
        bgVid.setAttribute("data-src", scene.src);
        bgVid.poster = scene.poster || "";
        bgVid.src = scene.src;
        bgVid.muted = true;
        bgVid.loop = true;
        bgVid.playsInline = true;
        bgVid.play().catch(() => {});
      }
      bgVid.classList.remove("is-hidden");
    } else {
      bgVid.pause();
      bgVid.classList.add("is-hidden");
      bgVid.removeAttribute("src");
      bgVid.removeAttribute("data-src");
      bgImg.src = scene.src;
      bgImg.classList.remove("is-hidden");
    }

    applyGlassTone();
  }

  function renderHeroAndNameplate() {
    const heroImg = $("hero-img");
    const fallback = $("hero-fallback-aura");
    const ch = getActiveCharacter();
    const isCustom = Boolean(state.config.customHeroUrl);
    const portraitSrc = isCustom ? state.config.customHeroUrl : (ch && ch.portrait) || "";

    if (heroImg && fallback) {
      if (portraitSrc) {
        if (heroImg.getAttribute("data-src") !== portraitSrc) {
          heroImg.setAttribute("data-src", portraitSrc);
          heroImg.onload = () => {
            heroImg.classList.remove("is-hidden");
            fallback.classList.add("is-hidden");
          };
          heroImg.onerror = () => {
            heroImg.classList.add("is-hidden");
            fallback.classList.remove("is-hidden");
          };
          heroImg.src = portraitSrc;
        }
      } else {
        heroImg.classList.add("is-hidden");
        heroImg.removeAttribute("src");
        heroImg.removeAttribute("data-src");
        fallback.classList.remove("is-hidden");
      }
    }

    // Update bottom-left Operator Nameplate
    const rarityEl = $("op-rarity-badge");
    const namePrimary = $("op-name-primary");
    const nameSecondary = $("op-name-secondary");

    const rarity = Number(ch && ch.rarity) || 5;
    if (rarityEl) {
      rarityEl.textContent = isCustom ? "CUSTOM" : `${rarity}★`;
      rarityEl.classList.toggle("is-five", !isCustom && rarity < 6);
      rarityEl.classList.toggle("is-six", isCustom || rarity >= 6);
    }

    if (isCustom) {
      if (namePrimary) namePrimary.textContent = t("valCustomOp");
      if (nameSecondary) nameSecondary.textContent = t("valCustomSub");
    } else if (ch) {
      const isEn = state.lang === "en";
      if (namePrimary) namePrimary.textContent = isEn ? (ch.enName || ch.name) : (ch.name || ch.enName);
      if (nameSecondary) nameSecondary.textContent = isEn ? (ch.name || "") : (ch.enName || "");
    }

    syncSubtitleBubbleText();
    updateVoiceUiState();
    applyStageTransformAndFx();
  }

  /* ========================================================================
   * 6B. OFFICIAL OPERATOR VOICE PLAYER, SUBTITLE BUBBLE & SCHEME A STAGE
   * ======================================================================== */
  function getAvailableVoiceLangs() {
    const langs = state.catalog && Array.isArray(state.catalog.voiceLangs) ? state.catalog.voiceLangs : [];
    return langs.length > 0 ? langs : ["jp"];
  }

  function getEffectiveVoiceLang() {
    const avail = getAvailableVoiceLangs();
    const pref = String(state.config.voiceLang || "auto").toLowerCase();
    if (pref !== "auto" && avail.includes(pref)) return pref;
    if (pref === "auto") {
      if (state.lang === "zh" && avail.includes("cn")) return "cn";
      if (state.lang === "en" && avail.includes("en")) return "en";
    }
    return avail[0] || "jp";
  }

  function formatVoiceLangChip(lang) {
    const l = String(lang || "jp").toLowerCase();
    if (state.lang === "en") {
      if (l === "cn" || l === "zh") return "CN";
      if (l === "en") return "EN";
      if (l === "kr" || l === "ko") return "KR";
      return "JP";
    }
    if (l === "cn" || l === "zh") return "中";
    if (l === "en") return "EN";
    if (l === "kr" || l === "ko") return "韩";
    return "日";
  }

  function formatVoiceLangName(lang) {
    const l = String(lang || "jp").toLowerCase();
    if (l === "cn" || l === "zh") return t("langNameCn");
    if (l === "en") return t("langNameEn");
    if (l === "kr" || l === "ko") return t("langNameKr");
    return t("langNameJp");
  }

  function setupVoiceAudio() {
    const el = $("operator-voice-audio");
    if (!el) return;
    voiceState.audio = el;
    el.addEventListener("play", () => {
      clearTimeout(voiceState.previewPlayTimer);
      voiceState.previewPlayTimer = 0;
      voiceState.playing = true;
      updateVoiceUiState();
      showSubtitleBubble(0);
    });
    el.addEventListener("ended", () => {
      voiceState.playing = false;
      updateVoiceUiState();
      scheduleSubtitleFade(1600);
    });
    el.addEventListener("pause", () => {
      if (voiceState.previewPlayTimer) return;
      voiceState.playing = false;
      updateVoiceUiState();
      scheduleSubtitleFade(1500);
    });
    el.addEventListener("error", () => {
      if (voiceState.previewPlayTimer) return;
      voiceState.playing = false;
      updateVoiceUiState();
      scheduleSubtitleFade(1800);
    });
  }

  function showSubtitleBubble(autoFadeMs) {
    const pill = $("quote-pill");
    if (!pill) return;
    if (voiceState.subtitleFadeTimer) {
      clearTimeout(voiceState.subtitleFadeTimer);
      voiceState.subtitleFadeTimer = 0;
    }
    pill.classList.add("is-visible");
    if (autoFadeMs > 0) {
      voiceState.subtitleFadeTimer = setTimeout(() => {
        voiceState.subtitleFadeTimer = 0;
        if (!voiceState.playing) {
          pill.classList.remove("is-visible");
        }
      }, autoFadeMs);
    }
  }

  function scheduleSubtitleFade(ms) {
    const pill = $("quote-pill");
    if (!pill) return;
    if (voiceState.subtitleFadeTimer) {
      clearTimeout(voiceState.subtitleFadeTimer);
      voiceState.subtitleFadeTimer = 0;
    }
    voiceState.subtitleFadeTimer = setTimeout(() => {
      voiceState.subtitleFadeTimer = 0;
      if (!voiceState.playing) {
        pill.classList.remove("is-visible");
      }
    }, Math.max(200, ms || 1500));
  }

  function stopVoicePlayback() {
    if (voiceState.previewPlayTimer) {
      clearTimeout(voiceState.previewPlayTimer);
      voiceState.previewPlayTimer = 0;
    }
    if (voiceState.subtitleFadeTimer) {
      clearTimeout(voiceState.subtitleFadeTimer);
      voiceState.subtitleFadeTimer = 0;
    }
    if (voiceState.audio) {
      try {
        voiceState.audio.pause();
        voiceState.audio.currentTime = 0;
      } catch (_) {}
    }
    voiceState.playing = false;
    updateVoiceUiState();
    const pill = $("quote-pill");
    if (pill) pill.classList.remove("is-visible");
  }

  function updateVoiceUiState() {
    const muted = state.config.voiceEnabled === false;
    const isPlaying = voiceState.playing && !muted;
    const btnPlay = $("btn-play-voice");
    const lblPlay = $("voice-btn-label");
    const btnMute = $("btn-voice-mute");
    const iconOn = $("icon-vol-on");
    const iconOff = $("icon-vol-off");
    const btnLang = $("btn-voice-lang");

    if (btnPlay) btnPlay.classList.toggle("is-playing", isPlaying);
    if (lblPlay) lblPlay.textContent = isPlaying ? t("voicePlaying") : t("voiceBtn");
    if (btnMute) btnMute.classList.toggle("is-muted", muted);
    if (iconOn) iconOn.classList.toggle("is-hidden", muted);
    if (iconOff) iconOff.classList.toggle("is-hidden", !muted);
    if (btnLang) btnLang.textContent = formatVoiceLangChip(getEffectiveVoiceLang());

    if (voiceState.audio) {
      voiceState.audio.volume = clampNum(state.config.voiceVolume, 0, 100, 85) / 100;
    }
  }

  function syncSubtitleBubbleText() {
    const tagEl = $("quote-tag");
    const textEl = $("quote-text");
    if (!tagEl || !textEl) return;

    const ch = getActiveCharacter();
    const isEn = state.lang === "en";
    const clip = voiceState.activeClip;

    if (clip && ch && Array.isArray(ch.voices) && ch.voices.some((v) => v.src === clip.src && v.id === clip.id)) {
      const clipTag = isEn ? (clip.tagEn || clip.tagZh || t("tagVoice")) : (clip.tagZh || clip.tagEn || t("tagVoice"));
      tagEl.textContent = voiceState.activeTagOverride === "poke" ? t("tagPoke") : clipTag;
      textEl.textContent = isEn ? (clip.textEn || clip.textZh || "") : (clip.textZh || clip.textEn || "");
      return;
    }

    const voices = ch && Array.isArray(ch.voices) ? ch.voices : [];
    const effLang = getEffectiveVoiceLang();
    const firstClip = voices.find((v) => !v.lang || String(v.lang).toLowerCase() === effLang) || voices[0] || null;
    if (firstClip) {
      tagEl.textContent = isEn ? (firstClip.tagEn || firstClip.tagZh || t("tagGreet")) : (firstClip.tagZh || firstClip.tagEn || t("tagGreet"));
      textEl.textContent = isEn ? (firstClip.textEn || firstClip.textZh || "") : (firstClip.textZh || firstClip.textEn || "");
      return;
    }

    const quotes = isEn
      ? (ch && Array.isArray(ch.quotesEn) && ch.quotesEn.length ? ch.quotesEn : FALLBACK_CATALOG.characters[0].quotesEn)
      : (ch && Array.isArray(ch.quotesZh) && ch.quotesZh.length ? ch.quotesZh : FALLBACK_CATALOG.characters[0].quotesZh);
    tagEl.textContent = voiceState.activeTagOverride === "poke" ? t("tagPoke") : t("tagTalk");
    textEl.textContent = quotes[state.quoteIndex % quotes.length] || "";
  }

  function pickNextVoiceClip(ch, sourceMode) {
    const voices = ch && Array.isArray(ch.voices) ? ch.voices : [];
    if (voices.length === 0) return null;

    const effLang = getEffectiveVoiceLang();
    let pool = voices.filter((v) => !v.lang || String(v.lang).toLowerCase() === effLang);
    if (pool.length === 0) pool = voices;

    const charKey = ch.id || "default";
    const lastId = voiceState.lastClipIdByChar[charKey] || "";

    if (sourceMode === "poke") {
      const pokeClip = pool.find((v) => {
        const key = `${v.id || ""} ${v.tagZh || ""} ${v.tagEn || ""}`.toLowerCase();
        return /poke|touch|tap|戳/.test(key) && (v.id || v.src) !== lastId;
      });
      if (pokeClip) {
        voiceState.lastClipIdByChar[charKey] = pokeClip.id || pokeClip.src;
        return pokeClip;
      }
    }

    let cursor = Number(voiceState.clipCursorByChar[charKey]) || 0;
    let chosen = pool[cursor % pool.length];
    if (pool.length > 1 && (chosen.id || chosen.src) === lastId) {
      cursor += 1;
      chosen = pool[cursor % pool.length];
    }
    voiceState.clipCursorByChar[charKey] = (cursor + 1) % pool.length;
    voiceState.lastClipIdByChar[charKey] = chosen.id || chosen.src;
    return chosen;
  }

  function playOperatorVoice(sourceMode, options) {
    const opts = options || {};
    const ch = getActiveCharacter();
    const isPoke = sourceMode === "poke";

    if (voiceState.previewPlayTimer) {
      clearTimeout(voiceState.previewPlayTimer);
      voiceState.previewPlayTimer = 0;
    }

    const clip = pickNextVoiceClip(ch, sourceMode);
    voiceState.activeClip = clip;
    voiceState.activeTagOverride = isPoke ? "poke" : "";

    if (!clip) {
      state.quoteIndex += 1;
    }
    syncSubtitleBubbleText();

    if (state.config.voiceEnabled === false) {
      showSubtitleBubble(3200);
      updateVoiceUiState();
      return;
    }

    if (voiceState.audio && clip && clip.src) {
      const a = voiceState.audio;
      showSubtitleBubble(0);
      try {
        a.pause();
        a.src = clip.src;
        a.volume = clampNum(state.config.voiceVolume, 0, 100, 85) / 100;
        a.currentTime = 0;
        const playPromise = a.play();
        if (playPromise && typeof playPromise.catch === "function") {
          playPromise.catch(() => {
            try { a.load(); } catch (_) {}
            if (opts.allowPreviewFallback) {
              voiceState.playing = true;
              updateVoiceUiState();
              showSubtitleBubble(0);
              voiceState.previewPlayTimer = setTimeout(() => {
                voiceState.previewPlayTimer = 0;
                voiceState.playing = false;
                updateVoiceUiState();
                scheduleSubtitleFade(1800);
              }, 4800);
            } else {
              voiceState.playing = false;
              updateVoiceUiState();
              scheduleSubtitleFade(2800);
            }
          });
        }
      } catch (_) {
        voiceState.playing = false;
        updateVoiceUiState();
        scheduleSubtitleFade(2800);
      }
      return;
    }

    // Graceful visual-only fallback when character has no audio file bundled
    showSubtitleBubble(3400);
    updateVoiceUiState();
  }

  function spawnPokeRipple(clientX, clientY) {
    const fxLayer = $("stage-fx-layer");
    if (!fxLayer) return;
    const rect = fxLayer.getBoundingClientRect();
    const x = Math.round(clientX - rect.left);
    const y = Math.round(clientY - rect.top);
    const ring = document.createElement("span");
    ring.className = "poke-ripple";
    ring.style.left = `${x}px`;
    ring.style.top = `${y}px`;
    fxLayer.appendChild(ring);
    const cleanup = () => {
      if (ring.parentNode) ring.parentNode.removeChild(ring);
    };
    ring.addEventListener("animationend", cleanup, { once: true });
    setTimeout(cleanup, 650);
  }

  function triggerHeroPoke(clientX, clientY, options) {
    const opts = options || {};
    if (typeof clientX === "number" && typeof clientY === "number") {
      spawnPokeRipple(clientX, clientY);
    }
    const now = Date.now();
    if (!opts.bypassCooldown && now - lastPokeMs < 350) return;
    lastPokeMs = now;

    const heroImg = $("hero-img");
    if (heroImg && !heroImg.classList.contains("is-hidden")) {
      heroImg.classList.remove("is-poked");
      void heroImg.offsetWidth;
      heroImg.classList.add("is-poked");
    }
    playOperatorVoice("poke", opts);
  }

  function showTransformHud(text, autoHideMs) {
    const hud = $("stage-transform-hud");
    const hudText = $("stage-transform-hud-text");
    if (!hud || !hudText) return;
    if (transformHudTimer) {
      clearTimeout(transformHudTimer);
      transformHudTimer = 0;
    }
    hudText.textContent = text;
    hud.classList.add("is-visible");
    if (autoHideMs > 0) {
      transformHudTimer = setTimeout(() => {
        transformHudTimer = 0;
        hud.classList.remove("is-visible");
      }, autoHideMs);
    }
  }

  function resetHeroTransform() {
    state.config.heroX = 0;
    state.config.heroY = 0;
    state.config.heroScale = 100;
    applyStageTransformAndFx();
    showTransformHud(t("transformHudReset"), 1600);
    queueSaveConfig({ heroX: 0, heroY: 0, heroScale: 100 }, true);
  }

  function setupHeroStageGestures() {
    const zone = $("hero-poke-zone");
    const vp = $("launcher-viewport");
    if (!zone || !vp) return;

    let dragSession = null;

    const endDrag = (ev, allowPoke) => {
      if (!dragSession) return;
      if (ev && ev.pointerId !== undefined && ev.pointerId !== dragSession.pointerId) return;
      const wasMoved = dragSession.moved;
      const pid = dragSession.pointerId;
      const upX = ev ? ev.clientX : dragSession.startX;
      const upY = ev ? ev.clientY : dragSession.startY;
      dragSession = null;

      if (wasMoved) {
        isHeroDragging = false;
        zone.classList.remove("is-dragging");
        vp.classList.remove("is-hero-dragging");
        try { zone.releasePointerCapture(pid); } catch (_) {}
        showTransformHud(
          t("transformHudPos", { x: Math.round(state.config.heroX || 0), y: Math.round(state.config.heroY || 0) }),
          1600
        );
        queueSaveConfig({ heroX: state.config.heroX, heroY: state.config.heroY }, true);
      } else if (allowPoke && !state.config.hideHero) {
        triggerHeroPoke(upX, upY);
      }
    };

    zone.addEventListener("pointerdown", (ev) => {
      if (ev.button !== 0) return;
      if (state.activeDrawer || state.config.hideHero) return;
      dragSession = {
        pointerId: ev.pointerId,
        startX: ev.clientX,
        startY: ev.clientY,
        origX: Number(state.config.heroX) || 0,
        origY: Number(state.config.heroY) || 0,
        moved: false
      };
    });

    zone.addEventListener("pointermove", (ev) => {
      if (!dragSession || ev.pointerId !== dragSession.pointerId) return;
      const dx = ev.clientX - dragSession.startX;
      const dy = ev.clientY - dragSession.startY;

      if (!dragSession.moved && Math.hypot(dx, dy) >= 6) {
        dragSession.moved = true;
        isHeroDragging = true;
        zone.classList.add("is-dragging");
        vp.classList.add("is-hero-dragging");
        try { zone.setPointerCapture(ev.pointerId); } catch (_) {}
      }

      if (dragSession.moved) {
        const nx = Math.round(clampNum(dragSession.origX + dx, -180, 180, 0));
        const ny = Math.round(clampNum(dragSession.origY + dy, -120, 140, 0));
        state.config.heroX = nx;
        state.config.heroY = ny;
        applyStageTransformAndFx();
        showTransformHud(t("transformHudPos", { x: nx, y: ny }), 0);
      }
    });

    zone.addEventListener("pointerup", (ev) => endDrag(ev, true));
    zone.addEventListener("pointercancel", (ev) => endDrag(ev, false));

    zone.addEventListener("dblclick", (ev) => {
      if (ev.button !== 0 || state.activeDrawer || state.config.hideHero) return;
      resetHeroTransform();
    });

    const handleStageWheel = (ev) => {
      if (state.config.hideHero || !ev.deltaY) return;
      if (!isHeroDragging) {
        if (state.activeDrawer) return;
        if (
          ev.target &&
          ev.target.closest &&
          ev.target.closest(".slide-drawer, .slide-panel, .log-drawer, .panel-body, .dock-body, .log-list, select, textarea, input")
        ) {
          return;
        }
      }
      ev.preventDefault();
      const steps = clampNum(-ev.deltaY / 100, -3, 3, 0);
      const factor = Math.pow(1.06, steps);
      const curScale = Number(state.config.heroScale) || 100;
      const nextScale = Math.round(clampNum(curScale * factor, 60, 160, 100));
      state.config.heroScale = nextScale;
      applyStageTransformAndFx();
      showTransformHud(t("transformHudScale", { scale: nextScale }), isHeroDragging ? 0 : 1600);
      queueSaveConfig({ heroScale: nextScale }, false);
    };

    zone.addEventListener("wheel", handleStageWheel, { passive: false });
    global.addEventListener(
      "wheel",
      (ev) => {
        if (isHeroDragging && ev.target !== zone) {
          handleStageWheel(ev);
        }
      },
      { passive: false }
    );
  }

  /* ========================================================================
   * 7. STATUS, DECK, STUDIO & SETTINGS RENDERERS
   * ======================================================================== */
  function applyI18nStatic() {
    document.documentElement.setAttribute("data-lang", state.lang);
    document.documentElement.setAttribute("lang", state.lang === "en" ? "en" : "zh-CN");

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (key) el.textContent = t(key);
    });
    document.querySelectorAll("[data-i18n-title]").forEach((el) => {
      const key = el.getAttribute("data-i18n-title");
      if (key) el.setAttribute("title", t(key));
    });
    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const key = el.getAttribute("data-i18n-placeholder");
      if (key) el.setAttribute("placeholder", t(key));
    });

    if ($("lang-opt-zh")) $("lang-opt-zh").classList.toggle("is-active", state.lang === "zh");
    if ($("lang-opt-en")) $("lang-opt-en").classList.toggle("is-active", state.lang === "en");

    updateSettingsHeaderTitle();
  }

  function formatBusyTaskLabel(task) {
    const map = {
      starting: "taskStarting",
      stopping: "taskStopping",
      patch: "taskPatch",
      restore: "taskRestore",
      rebuild: "taskRebuild",
      preflight: "taskPreflight",
      clone: "taskClone",
      extract: "taskExtract"
    };
    return map[task] ? t(map[task]) : String(task || "");
  }

  function renderStatusAndDeck() {
    const proc = state.processes || {};
    const cli = state.client || {};
    const ws = state.workspace || {};
    const cfg = state.config || {};
    const mods = state.modsResult || {};

    const ver = cli.clientVersion || ws.launcherVersion || "1.7.2";
    if ($("brand-version")) $("brand-version").textContent = "v" + ver;

    const isBusy = Boolean(proc.busy || state.localBusyTask);
    const busyTask = state.localBusyTask || proc.busyTask || "";
    const hasPortConflict = Boolean(proc.portConflict && !proc.serverRunning);
    const hasManagedServer = Boolean(proc.serverManaged);
    const isRunning = Boolean(hasManagedServer || (proc.serverRunning && !proc.serverExternal) || proc.gameRunning);
    const serverActive = Boolean(proc.serverRunning);

    // Floating Busy Pill
    const busyPill = $("stage-busy-pill");
    if (busyPill) {
      busyPill.classList.toggle("is-hidden", !isBusy);
      if (isBusy && $("stage-busy-text")) {
        $("stage-busy-text").textContent = t("statusBusy", { task: formatBusyTaskLabel(busyTask) });
      }
    }

    // Bottom-Left Compact Status Pill + Topbar & Dock Live Dots
    const statusDot = $("status-dot");
    const topDot = $("topbar-status-dot");
    const dockDot = $("dock-live-dot");
    const statusText = $("status-summary-text");
    let healthTone = "ok";
    if (isBusy) {
      healthTone = "busy";
    } else if (hasPortConflict) {
      healthTone = "warn";
    } else if (serverActive || proc.gameRunning) {
      healthTone = "ok";
    } else if (!cli.exeExists || cli.patchState !== "patched") {
      healthTone = "warn";
    }
    if (topDot) topDot.className = "topbar-status-dot is-" + healthTone;
    if (dockDot) dockDot.className = "dock-live-dot is-" + healthTone;

    if (statusDot && statusText) {
      statusDot.className = "status-dot is-" + healthTone;
      if (isBusy) {
        statusText.textContent = t("statusBusy", { task: formatBusyTaskLabel(busyTask) });
      } else if (hasPortConflict) {
        statusText.textContent = t("statusPortConflict", { detail: proc.portConflictDetail || proc.confAddr || ":10001" });
      } else if (serverActive || proc.gameRunning) {
        statusText.textContent = t("statusRunning");
      } else if (!cli.exeExists) {
        statusText.textContent = t("statusNeedClient");
      } else if (cli.patchState !== "patched") {
        statusText.textContent = t("statusNeedPatch");
      } else {
        statusText.textContent = t("statusReady", { ver });
      }
    }

    // Tier 2 Card 1: 2×2 Environment Self-Check Pills
    const setEnv = (dotId, valId, tone, text) => {
      const dot = $(dotId);
      const val = $(valId);
      if (dot) dot.className = "env-dot" + (tone ? " is-" + tone : "");
      if (val) val.textContent = text;
    };

    if (cli.exeExists) {
      const reg = cli.region && cli.region !== "Unknown" ? ` ${cli.region}` : "";
      setEnv("dot-env-client", "val-env-client", "ok", `${ver}${reg}`);
    } else {
      setEnv("dot-env-client", "val-env-client", "warn", t("valMissing"));
    }

    if (cli.patchState === "patched") {
      setEnv("dot-env-patch", "val-env-patch", "ok", t("valPatched"));
    } else if (cli.patchState === "stale") {
      setEnv("dot-env-patch", "val-env-patch", "warn", t("valStale"));
    } else if (cli.exeExists) {
      setEnv("dot-env-patch", "val-env-patch", "warn", t("valUnpatched"));
    } else {
      setEnv("dot-env-patch", "val-env-patch", "", t("valMissing"));
    }

    if (serverActive) {
      setEnv("dot-env-server", "val-env-server", "ok", t("valRunning"));
    } else if (hasPortConflict) {
      setEnv("dot-env-server", "val-env-server", "warn", t("valConflict"));
    } else if (ws.serverDllExists) {
      setEnv("dot-env-server", "val-env-server", "ok", t("valReady"));
    } else {
      setEnv("dot-env-server", "val-env-server", "warn", t("valMissing"));
    }

    const modTotal = Number(mods.totalCount) || 0;
    const modEnabled = Number(mods.enabledCount) || 0;
    if (mods.efmiDetected || cli.efmiDetected) {
      setEnv("dot-env-efmi", "val-env-efmi", modEnabled > 0 ? "volt" : "ok", `${modEnabled}/${modTotal}`);
    } else {
      setEnv("dot-env-efmi", "val-env-efmi", "", t("valNotDetected"));
    }

    // Tier 1 Inline Quick Chips + Tier 2 iOS Switches synced with Settings Launch Sub-page
    const overlayOn = Boolean(cfg.launchOverlay);
    const efmiOn = Boolean(cfg.enableEfmiMods);
    if ($("btn-chip-overlay")) {
      $("btn-chip-overlay").classList.toggle("is-active", overlayOn);
      $("btn-chip-overlay").setAttribute("aria-pressed", String(overlayOn));
    }
    if ($("btn-chip-efmi")) {
      $("btn-chip-efmi").classList.toggle("is-active", efmiOn);
      $("btn-chip-efmi").setAttribute("aria-pressed", String(efmiOn));
    }
    if ($("chk-deck-overlay")) $("chk-deck-overlay").checked = overlayOn;
    if ($("chk-deck-efmi")) $("chk-deck-efmi").checked = efmiOn;
    if ($("badge-overlay-live")) $("badge-overlay-live").classList.toggle("is-hidden", !proc.overlayRunning);
    if ($("badge-efmi-dx11")) $("badge-efmi-dx11").classList.toggle("is-hidden", !efmiOn);

    // Flagship Launch CTA Button
    const btnLaunch = $("btn-launch");
    const ctaMain = $("cta-main-label");
    const ctaSub = $("cta-sub-label");
    const ctaBadge = $("cta-badge");
    const playSvg = $("cta-play-svg");
    const stopSvg = $("cta-stop-svg");

    if (btnLaunch) {
      btnLaunch.disabled = isBusy;
      btnLaunch.classList.toggle("is-busy", isBusy);
      btnLaunch.classList.toggle("is-running", !isBusy && isRunning);
    }
    if (playSvg) playSvg.classList.toggle("is-hidden", isRunning);
    if (stopSvg) stopSvg.classList.toggle("is-hidden", !isRunning);

    if (isBusy) {
      if (ctaMain) ctaMain.textContent = t("ctaBusyMain");
      if (ctaSub) ctaSub.textContent = formatBusyTaskLabel(busyTask) || t("ctaBusySub");
      if (ctaBadge) ctaBadge.textContent = "...";
    } else if (isRunning) {
      if (ctaMain) ctaMain.textContent = t("ctaStopMain");
      if (ctaSub) ctaSub.textContent = t("ctaStopSub");
      if (ctaBadge) ctaBadge.textContent = "STOP";
    } else {
      if (ctaMain) ctaMain.textContent = t("ctaLaunchMain");
      if (ctaSub) ctaSub.textContent = t("ctaLaunchSub", { ver });
      if (ctaBadge) ctaBadge.textContent = "PLAY";
    }

    // Tier 2 Quick Tools live indicators
    if ($("btn-quick-server")) $("btn-quick-server").classList.toggle("is-active", serverActive);
    if ($("btn-quick-overlay")) $("btn-quick-overlay").classList.toggle("is-active", Boolean(proc.overlayRunning));
    if ($("btn-quick-logs")) $("btn-quick-logs").classList.toggle("is-active", Boolean(state.logOpen));
    if ($("quick-logs-label")) $("quick-logs-label").textContent = state.logOpen ? t("quickLogsClose") : t("quickLogsOpen");

    // Settings Root Preview Badges
    const rendLabel = cfg.renderer === "d3d11" ? "DX11" : cfg.renderer === "vulkan" ? "Vulkan" : t("rendererAuto");
    if ($("preview-val-launch")) $("preview-val-launch").textContent = cfg.enableEfmiMods ? "DX11 (EFMI)" : rendLabel;

    const prevClient = $("preview-val-client");
    if (prevClient) {
      prevClient.className = "ios-row-preview";
      if (cli.patchState === "patched") {
        prevClient.classList.add("is-ok");
        prevClient.textContent = t("valPatched");
      } else if (cli.exeExists) {
        prevClient.classList.add("is-warn");
        prevClient.textContent = cli.patchState === "stale" ? t("valStale") : t("valUnpatched");
      } else {
        prevClient.textContent = t("valMissing");
      }
    }

    if ($("preview-val-mods")) {
      $("preview-val-mods").textContent = (mods.efmiDetected || cli.efmiDetected)
        ? `${modEnabled}/${modTotal}`
        : t("valNotDetected");
    }
    if ($("preview-val-network")) {
      $("preview-val-network").textContent = cfg.publicHost ? cfg.publicHost : t("valLocalOnly");
    }
    if ($("preview-val-maint")) {
      $("preview-val-maint").textContent = "v" + ver;
    }

    renderSettingsFields();
  }

  function renderSettingsFields() {
    const cfg = state.config || {};
    const cli = state.client || {};
    const proc = state.processes || {};

    // Launch sub-page
    const rendSeg = $("renderer-seg");
    if (rendSeg) {
      rendSeg.querySelectorAll("[data-renderer]").forEach((btn) => {
        btn.classList.toggle("is-active", btn.getAttribute("data-renderer") === (cfg.renderer || "auto"));
      });
    }
    if ($("effective-args-pill")) {
      const args = Array.isArray(cli.effectiveGameArgs) && cli.effectiveGameArgs.length
        ? cli.effectiveGameArgs.join(" ")
        : (cfg.enableEfmiMods ? "-force-d3d11" : "default");
      $("effective-args-pill").textContent = args;
    }
    if ($("chk-set-overlay")) $("chk-set-overlay").checked = Boolean(cfg.launchOverlay);
    if ($("chk-set-efmi")) $("chk-set-efmi").checked = Boolean(cfg.enableEfmiMods);
    if ($("chk-set-autogm")) $("chk-set-autogm").checked = Boolean(cfg.autoOpenGm);

    // Client & Patch sub-page
    if ($("input-exe-path")) $("input-exe-path").value = cfg.exePath || cli.exePath || "";
    if ($("client-ver-badge")) {
      $("client-ver-badge").textContent = `v${cli.clientVersion || "1.7.2"} · ${cli.region || "Auto"}`;
    }
    if ($("official-dir-warn")) $("official-dir-warn").classList.toggle("is-hidden", !cli.isOfficialDir);

    const patchBadge = $("patch-state-badge");
    if (patchBadge) {
      patchBadge.className = "status-badge";
      if (cli.patchState === "patched") {
        patchBadge.classList.add("is-ok");
        patchBadge.textContent = t("valPatched");
      } else if (cli.patchState === "stale") {
        patchBadge.classList.add("is-warn");
        patchBadge.textContent = t("valStale");
      } else if (cli.patchState === "unpatched") {
        patchBadge.classList.add("is-warn");
        patchBadge.textContent = t("valUnpatched");
      } else {
        patchBadge.classList.add("is-idle");
        patchBadge.textContent = t("valMissing");
      }
    }
    if ($("hash-dll-name")) $("hash-dll-name").textContent = cli.dllName || "hgsdk.dll";
    if ($("hash-current")) $("hash-current").textContent = shortHash(cli.currentDllSha256);
    if ($("hash-backup")) $("hash-backup").textContent = cli.hasBackup ? shortHash(cli.originalSha256 || "verified") : "—";
    if ($("hash-built")) $("hash-built").textContent = shortHash(cli.builtPatchSha256 || (state.workspace && state.workspace.patchDllSha256));

    // Network sub-page (never overwrite focused or unsaved dirty inputs during background refreshes)
    const setIfIdle = (id, val) => {
      const el = $(id);
      if (el && document.activeElement !== el && !dirtyNetworkFields.has(id)) {
        el.value = val || "";
      }
    };
    const regSeg = $("region-seg");
    if (regSeg) {
      regSeg.querySelectorAll("[data-region]").forEach((btn) => {
        btn.classList.toggle("is-active", btn.getAttribute("data-region") === (cfg.region || "Auto"));
      });
    }
    setIfIdle("input-public-host", cfg.publicHost || "");
    setIfIdle("input-remote-conf", cfg.remoteConfUrl || "");
    setIfIdle("input-conf-addr", cfg.confAddr || "127.0.0.1:10001");
    setIfIdle("input-game-addr", cfg.gameAddr || "127.0.0.1:30000");
    setIfIdle("input-admin-addr", cfg.adminAddr || "127.0.0.1:10080");
    if ($("chk-set-noadmin")) $("chk-set-noadmin").checked = Boolean(cfg.noAdmin);
    if ($("dot-port-conf")) $("dot-port-conf").classList.toggle("is-ok", Boolean(proc.confListening));
    if ($("dot-port-game")) $("dot-port-game").classList.toggle("is-ok", Boolean(proc.gameListening));
    if ($("dot-port-admin")) $("dot-port-admin").classList.toggle("is-ok", Boolean(proc.adminListening));
  }

  function renderPreflight() {
    const list = $("preflight-list");
    const badge = $("preflight-overall-badge");
    if (!list || !badge) return;

    const pf = state.preflight;
    if (!pf) {
      badge.className = "status-badge is-idle";
      badge.textContent = t("valPending");
      list.innerHTML = "";
      return;
    }

    const overall = String(pf.overall || "PASS").toUpperCase();
    badge.className = "status-badge " + (overall === "PASS" ? "is-ok" : overall === "WARN" ? "is-warn" : "is-err");
    badge.textContent = overall;

    const checks = Array.isArray(pf.checks) ? pf.checks : [];
    list.innerHTML = checks.map((chk) => {
      const st = String(chk.status || "PASS").toUpperCase();
      const cls = st === "PASS" ? "is-ok" : st === "WARN" ? "is-warn" : "is-err";
      const ms = chk.elapsedMs ? `${Math.round(chk.elapsedMs)}ms` : "";
      return `
        <div class="preflight-row">
          <div class="preflight-top">
            <span class="preflight-name">${escHtml(chk.name || "")}</span>
            <span class="status-badge ${cls}">${escHtml(st)}${ms ? " · " + escHtml(ms) : ""}</span>
          </div>
          <div class="preflight-summary">${escHtml(chk.summary || "")}</div>
        </div>
      `;
    }).join("");
  }

  function renderMods() {
    const m = state.modsResult || {};
    const d3d = $("badge-efmi-d3d11");
    const ini = $("badge-efmi-ini");
    if (d3d) {
      d3d.className = "mono-mini-tag " + (m.hasD3d11 ? "is-ok" : "is-warn");
    }
    if (ini) {
      ini.className = "mono-mini-tag " + (m.hasD3dxIni ? "is-ok" : "is-warn");
    }
    if ($("efmi-dir-text")) {
      $("efmi-dir-text").textContent = m.modsDir || m.efmiDir || t("valNotDetected");
    }

    const listEl = $("mods-list");
    if (!listEl) return;

    const allMods = Array.isArray(m.mods) ? m.mods : [];
    if (allMods.length === 0) {
      listEl.innerHTML = `<div class="empty-state-card">${escHtml(t("modsEmpty"))}</div>`;
      return;
    }

    const q = state.modSearch.trim().toLowerCase();
    const filtered = allMods.filter((item) => {
      if (state.modFilter === "enabled" && !item.enabled) return false;
      if (state.modFilter === "disabled" && item.enabled) return false;
      if (!q) return true;
      const hay = `${item.displayName || ""} ${item.folderName || ""} ${item.category || ""}`.toLowerCase();
      return hay.includes(q);
    });

    if (filtered.length === 0) {
      listEl.innerHTML = `<div class="empty-state-card">${escHtml(t("modsNoMatch"))}</div>`;
      return;
    }

    listEl.innerHTML = filtered.map((item) => {
      const initials = (item.displayName || item.folderName || "M").slice(0, 2).toUpperCase();
      const thumbHtml = item.previewDataUrl
        ? `<img src="${escHtml(item.previewDataUrl)}" alt="" />`
        : escHtml(initials);
      return `
        <div class="mod-card ${item.enabled ? "is-enabled" : ""}">
          <div class="mod-thumb">${thumbHtml}</div>
          <div class="mod-info">
            <div class="mod-name">${escHtml(item.displayName || item.folderName)}</div>
            <div class="mod-meta">
              <span class="mod-cat-pill">${escHtml(item.category || "Mod")}</span>
              <span class="mono">${Number(item.iniCount) || 0} ini</span>
              <span class="mono">${escHtml(formatBytes(item.sizeBytes))}</span>
            </div>
          </div>
          <input
            type="checkbox"
            class="ios-switch mod-toggle-input"
            data-rel="${escHtml(item.relativePath)}"
            data-name="${escHtml(item.displayName || item.folderName)}"
            ${item.enabled ? "checked" : ""}
          />
        </div>
      `;
    }).join("");
  }

  function renderStudioCatalog() {
    const chars = state.catalog.characters || [];
    const scenes = state.catalog.scenes || [];
    const activeChar = getActiveCharacter();
    const activeScene = getActiveScene();
    const isEn = state.lang === "en";

    if ($("count-studio-chars")) $("count-studio-chars").textContent = String(chars.length);
    if ($("count-studio-scenes")) $("count-studio-scenes").textContent = String(scenes.length);
    if ($("studio-char-meta")) $("studio-char-meta").textContent = t("charMetaFmt", { n: chars.length });
    if ($("studio-scene-meta")) $("studio-scene-meta").textContent = t("sceneMetaFmt", { n: scenes.length });

    const charGrid = $("studio-char-grid");
    if (charGrid) {
      charGrid.innerHTML = chars.map((ch) => {
        const isActive = !state.config.customHeroUrl && activeChar && activeChar.id === ch.id;
        const imgSrc = ch.thumb || ch.portrait || "";
        const primary = isEn ? (ch.enName || ch.name) : (ch.name || ch.enName);
        const secondary = isEn ? (ch.name || "") : (ch.enName || "");
        const sub = isEn ? (ch.enTitle || ch.title || "") : (ch.title || ch.enTitle || "");
        return `
          <button type="button" class="char-card ${isActive ? "is-active" : ""}" data-char-id="${escHtml(ch.id)}">
            <div class="char-thumb-box">
              ${imgSrc ? `<img class="char-thumb-img" src="${escHtml(imgSrc)}" alt="" loading="lazy" />` : ""}
              <span class="char-rarity-chip">${Number(ch.rarity) || 6}★</span>
              <span class="char-active-check" aria-hidden="true">✓</span>
            </div>
            <div class="char-meta">
              <div class="char-name-row">
                <span class="char-name">${escHtml(primary)}</span>
                <span class="char-en">${escHtml(secondary)}</span>
              </div>
              <div class="char-sub">${escHtml(sub)}</div>
            </div>
          </button>
        `;
      }).join("");
    }

    const sceneList = $("studio-scene-list");
    if (sceneList) {
      sceneList.innerHTML = scenes.map((sc) => {
        const isActive = !state.config.customBgUrl && activeScene && activeScene.id === sc.id;
        const poster = sc.poster || (sc.type !== "video" ? sc.src : "");
        const name = isEn ? (sc.enName || sc.name) : (sc.name || sc.enName);
        const desc = isEn ? (sc.taglineEn || sc.taglineZh || "") : (sc.taglineZh || sc.taglineEn || "");
        const typeLabel = sc.type === "video" ? t("sceneVideoTag") : t("sceneImageTag");
        const isLight = sc.glassTone === "light";
        return `
          <button type="button" class="scene-card ${isActive ? "is-active" : ""}" data-scene-id="${escHtml(sc.id)}">
            <div class="scene-poster-wrap">
              ${poster ? `<img class="scene-poster-img" src="${escHtml(poster)}" alt="" loading="lazy" />` : ""}
              <span class="scene-type-tag">${escHtml(typeLabel)}</span>
            </div>
            <div class="scene-info">
              <div class="scene-name-row">
                <span class="scene-name">${escHtml(name)}</span>
                <span class="scene-tone-pill ${isLight ? "is-light" : ""}">${escHtml(isLight ? t("sceneLightTag") : t("sceneDarkTag"))}</span>
              </div>
              <div class="scene-desc">${escHtml(desc)}</div>
            </div>
          </button>
        `;
      }).join("");
    }

    // Custom imported media strip
    const wrap = $("custom-media-wrap");
    const grid = $("custom-media-grid");
    const customList = state.catalog.customList || [];
    if (wrap && grid) {
      wrap.classList.toggle("is-hidden", customList.length === 0);
      grid.innerHTML = customList.map((item) => `
        <button type="button" class="custom-thumb-btn" data-custom-kind="${escHtml(item.kind || "hero")}" data-custom-url="${escHtml(item.url)}" data-custom-video="${item.isVideo ? "1" : "0"}">
          ${item.isVideo ? "" : `<img src="${escHtml(item.url)}" alt="" />`}
          <span class="custom-thumb-label">${escHtml(item.fileName || "media")}</span>
        </button>
      `).join("");
    }
  }

  function renderLogs() {
    const countBadge = $("log-count-badge");
    if (countBadge) countBadge.textContent = String(state.logs.length);

    const listEl = $("log-list");
    if (!listEl) return;

    const src = state.logSourceFilter;
    const rows = state.logs.filter((entry) => {
      if (src === "all") return true;
      return String(entry.source || "").toLowerCase() === src;
    });

    if (rows.length === 0) {
      listEl.innerHTML = `<div class="log-empty">${escHtml(t("logsEmpty"))}</div>`;
      return;
    }

    listEl.innerHTML = rows.slice(-260).map((entry) => {
      const lvl = String(entry.level || "info").toLowerCase();
      const lvlClass = lvl === "success" || lvl === "ok" ? "lvl-ok" : lvl === "warn" ? "lvl-warn" : lvl === "error" ? "lvl-error" : "lvl-info";
      return `
        <div class="log-line ${lvlClass}">
          <span class="log-time">${escHtml(entry.timestamp || "")}</span>
          <span class="log-tag">${escHtml(entry.source || "sys")}</span>
          <span class="log-msg">${escHtml(entry.message || "")}</span>
        </div>
      `;
    }).join("");
    listEl.scrollTop = listEl.scrollHeight;
  }

  /* ========================================================================
   * 8. 3-TIER PROGRESSIVE DRAWER, PURE MODE & APPLE 2-LEVEL NAVIGATION
   * ======================================================================== */
  function openDrawer(drawerName, options) {
    const opts = options || {};
    const next = !opts.forceOpen && drawerName && drawerName === state.activeDrawer ? "" : (drawerName || "");
    if (next && state.pureMode) {
      setPureMode(false);
    }
    state.activeDrawer = next;

    const vp = $("launcher-viewport");
    const scrim = $("panel-scrim");
    const dock = $("command-deck");
    const studio = $("studio-panel");
    const settings = $("settings-panel");

    const isDock = next === "dock";
    const isStudio = next === "studio";
    const isSettings = next === "settings";

    if (vp) {
      vp.classList.toggle("panel-open", Boolean(next));
      vp.setAttribute("data-panel", next);
    }
    if (scrim) scrim.classList.toggle("is-hidden", !next);

    if (dock) {
      dock.classList.toggle("is-open", isDock);
      dock.setAttribute("aria-hidden", String(!isDock));
    }
    if (studio) {
      studio.classList.toggle("is-hidden", !isStudio);
      studio.setAttribute("aria-hidden", String(!isStudio));
    }
    if (settings) {
      settings.classList.toggle("is-hidden", !isSettings);
      settings.setAttribute("aria-hidden", String(!isSettings));
    }

    if ($("btn-toggle-dock")) {
      $("btn-toggle-dock").classList.toggle("is-active", isDock);
      $("btn-toggle-dock").setAttribute("aria-expanded", String(isDock));
    }
    if ($("btn-open-studio")) $("btn-open-studio").classList.toggle("is-active", isStudio);

    if (isStudio && opts.studioTab) {
      switchStudioTab(opts.studioTab);
    }
    if (isSettings) {
      navigateSettings(opts.subpage || "root");
    }
  }

  function closeDrawers() {
    openDrawer("", { forceOpen: true });
  }

  function setPureMode(enabled) {
    const next = Boolean(enabled);
    state.pureMode = next;
    if (next) {
      if (state.activeDrawer) closeDrawers();
      if (state.logOpen) setLogDrawerOpen(false);
      const pill = $("quote-pill");
      if (pill) pill.classList.remove("is-visible");
    }
    const vp = $("launcher-viewport");
    if (vp) vp.classList.toggle("pure-mode", next);
    if ($("btn-pure-mode")) $("btn-pure-mode").classList.toggle("is-active", next);
  }

  function switchStudioTab(tabName) {
    const next = tabName === "scenes" || tabName === "custom" ? tabName : "operators";
    state.studioTab = next;
    document.querySelectorAll("[data-studio-tab]").forEach((btn) => {
      const active = btn.getAttribute("data-studio-tab") === next;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-selected", active ? "true" : "false");
    });
    if ($("studio-pane-operators")) $("studio-pane-operators").classList.toggle("is-hidden", next !== "operators");
    if ($("studio-pane-scenes")) $("studio-pane-scenes").classList.toggle("is-hidden", next !== "scenes");
    if ($("studio-pane-custom")) $("studio-pane-custom").classList.toggle("is-hidden", next !== "custom");
  }

  function updateSettingsHeaderTitle() {
    const titleEl = $("settings-header-title");
    const subEl = $("settings-header-sub");
    const backBtn = $("btn-settings-back");
    const view = state.settingsView;
    const isRoot = view === "root";

    if (backBtn) backBtn.classList.toggle("is-hidden", isRoot);
    if (subEl) subEl.classList.toggle("is-hidden", !isRoot);

    const map = {
      root: "settingsTitle",
      launch: "menuLaunch",
      client: "menuClient",
      mods: "menuMods",
      network: "menuNetwork",
      maintenance: "menuMaintenance"
    };
    if (titleEl) titleEl.textContent = t(map[view] || "settingsTitle");
    if (subEl && isRoot) subEl.textContent = t("settingsSubtitle");
  }

  function navigateSettings(view) {
    const valid = ["root", "launch", "client", "mods", "network", "maintenance"];
    const next = valid.includes(view) ? view : "root";
    state.settingsView = next;

    const panel = $("settings-panel");
    if (panel) panel.setAttribute("data-view", next === "root" ? "root" : "sub");

    ["launch", "client", "mods", "network", "maintenance"].forEach((name) => {
      const el = $("subpage-" + name);
      if (el) el.classList.toggle("is-hidden", next !== name);
    });

    const subLevel = panel ? panel.querySelector(".settings-sub-level") : null;
    if (subLevel) subLevel.scrollTop = 0;

    updateSettingsHeaderTitle();

    if (next === "mods") {
      refreshModsList();
    }
  }

  function setLogDrawerOpen(open) {
    state.logOpen = Boolean(open);
    if ($("log-drawer")) $("log-drawer").classList.toggle("is-hidden", !state.logOpen);
    const btn = $("btn-toggle-log");
    if (btn) {
      btn.classList.toggle("is-open", state.logOpen);
      btn.setAttribute("aria-expanded", state.logOpen ? "true" : "false");
    }
    if ($("btn-quick-logs")) $("btn-quick-logs").classList.toggle("is-active", state.logOpen);
    if ($("quick-logs-label")) $("quick-logs-label").textContent = state.logOpen ? t("quickLogsClose") : t("quickLogsOpen");
    if (state.logOpen) renderLogs();
  }

  /* ========================================================================
   * 9. HOST EVENTS & ACTION HANDLERS
   * ======================================================================== */
  function handleHostEvent(evt) {
    if (!evt || typeof evt !== "object") return;
    switch (evt.type) {
      case "status": {
        const d = evt.data || {};
        if (d.config) Object.assign(state.config, d.config);
        if (d.processes) state.processes = d.processes;
        if (d.client) state.client = d.client;
        if (d.workspace) state.workspace = d.workspace;
        renderStatusAndDeck();
        break;
      }
      case "log": {
        if (evt.data) {
          state.logs.push(evt.data);
          if (state.logs.length > 600) state.logs.splice(0, state.logs.length - 600);
          renderLogs();
        }
        break;
      }
      case "mods": {
        if (evt.data) {
          state.modsResult = evt.data;
          renderMods();
          renderStatusAndDeck();
        }
        break;
      }
      case "media": {
        if (evt.data && (Array.isArray(evt.data.characters) || Array.isArray(evt.data.scenes))) {
          state.catalog = normalizeCatalog(evt.data);
          renderStudioCatalog();
          renderBackdropMedia();
          renderHeroAndNameplate();
        } else {
          refreshMediaCatalog();
        }
        break;
      }
      case "fileDrop": {
        const d = evt.data || {};
        if (d.path) {
          const kind = d.kind === "bg" || d.isVideo ? "bg" : "hero";
          invokeHost("importCustomMedia", { kind, sourcePath: d.path }, 120000)
            .then((res) => {
              if (!res || res.cancelled || !res.url) return;
              if (kind === "hero") queueSaveConfig({ customHeroUrl: res.url, hideHero: false }, true);
              else queueSaveConfig({ customBgUrl: res.url, customBgIsVideo: Boolean(res.isVideo || d.isVideo) }, true);
              renderHeroAndNameplate();
              renderBackdropMedia();
              refreshMediaCatalog();
              showToast(t("toastMediaImported", { name: res.fileName || kind }), "ok");
            })
            .catch((err) => showToast(t("toastError", { msg: err.message }), "err"));
        }
        break;
      }
      default:
        break;
    }
  }

  async function refreshModsList() {
    try {
      const res = await invokeHost("listMods", {});
      if (res) {
        state.modsResult = res;
        renderMods();
        renderStatusAndDeck();
      }
    } catch (_) {}
  }

  async function refreshMediaCatalog() {
    let data = null;
    try {
      data = await invokeHost("getMediaCatalog", {});
    } catch (_) {
      data = null;
    }
    if (!data || (!Array.isArray(data.characters) || data.characters.length === 0)) {
      data = await fetchCatalogJsonFallback();
    } else {
      data = normalizeCatalog(data);
    }
    state.catalog = data;
    renderStudioCatalog();
    renderBackdropMedia();
    renderHeroAndNameplate();
  }

  async function runBusyAction(taskKey, fn, successToastKey) {
    state.localBusyTask = taskKey;
    renderStatusAndDeck();
    try {
      const res = await fn();
      if (successToastKey) showToast(t(successToastKey), "ok");
      return res;
    } catch (err) {
      showToast(t("toastError", { msg: err && err.message ? err.message : String(err) }), "err");
      return null;
    } finally {
      state.localBusyTask = "";
      renderStatusAndDeck();
    }
  }

  /* ========================================================================
   * 10. EVENT BINDING (Drag Bar, Parallax, Click-to-Poke, Drawers, DnD)
   * ======================================================================== */
  function bindWindowControlsAndParallax() {
    const startDrag = (ev) => {
      if (ev.button !== 0) return;
      if (ev.target && ev.target.closest("button, input, select")) return;
      invokeHost("windowDrag", {}, 3000).catch(() => {});
    };
    if ($("brand-pill")) $("brand-pill").addEventListener("mousedown", startDrag);
    if ($("topbar-drag-spacer")) $("topbar-drag-spacer").addEventListener("mousedown", startDrag);

    if ($("btn-win-min")) {
      $("btn-win-min").addEventListener("click", () => invokeHost("windowMinimize", {}, 3000).catch(() => {}));
    }
    if ($("btn-win-close")) {
      $("btn-win-close").addEventListener("click", () => invokeHost("windowClose", {}, 3000).catch(() => {}));
    }

    // Smooth 3D mouse-follow parallax over viewport
    const vp = $("launcher-viewport");
    const parallaxBox = $("hero-parallax-box");
    if (vp && parallaxBox) {
      vp.addEventListener("mousemove", (ev) => {
        const rect = vp.getBoundingClientRect();
        const nx = ((ev.clientX - rect.left) / rect.width - 0.5) * 2;
        const ny = ((ev.clientY - rect.top) / rect.height - 0.5) * 2;
        if (particleEngine) particleEngine.setPointerOffset(nx, ny);
        if (state.config.heroParallax !== false && !state.activeDrawer && !isHeroDragging) {
          const tx = (nx * -9).toFixed(2);
          const ty = (ny * -5).toFixed(2);
          const ry = (nx * 1.4).toFixed(2);
          parallaxBox.style.transform = `perspective(900px) translate3d(${tx}px, ${ty}px, 0) rotateY(${ry}deg)`;
        }
      });
      vp.addEventListener("mouseleave", () => {
        if (particleEngine) particleEngine.setPointerOffset(0, 0);
        parallaxBox.style.transform = "translate3d(0, 0, 0)";
      });
    }

    // Scheme A Direct Stage Manipulation (Poke / Drag / Wheel Zoom / Dblclick Reset)
    setupHeroStageGestures();

    // Operator Voice Strip & Quote Bubble Controls
    if ($("btn-play-voice")) {
      $("btn-play-voice").addEventListener("click", () => playOperatorVoice("button"));
    }
    if ($("quote-pill")) {
      $("quote-pill").addEventListener("click", () => playOperatorVoice("quote"));
    }
    if ($("btn-voice-lang")) {
      $("btn-voice-lang").addEventListener("click", () => {
        const avail = getAvailableVoiceLangs();
        const cur = getEffectiveVoiceLang();
        if (avail.length <= 1) {
          showToast(t("toastVoiceLangOnlyOne", { lang: formatVoiceLangName(cur) }), "ok");
          return;
        }
        const idx = avail.indexOf(cur);
        const next = avail[(idx + 1) % avail.length];
        stopVoicePlayback();
        voiceState.activeClip = null;
        queueSaveConfig({ voiceLang: next }, true);
        syncSubtitleBubbleText();
        updateVoiceUiState();
        showToast(t("toastVoiceLang", { lang: formatVoiceLangName(next) }), "ok");
      });
    }
    if ($("btn-voice-mute")) {
      $("btn-voice-mute").addEventListener("click", () => {
        const nextEnabled = state.config.voiceEnabled === false;
        if (!nextEnabled) stopVoicePlayback();
        queueSaveConfig({ voiceEnabled: nextEnabled }, true);
        updateVoiceUiState();
        showToast(t(nextEnabled ? "toastVoiceOn" : "toastVoiceOff"), "ok");
      });
    }
    if ($("btn-switch-operator")) {
      $("btn-switch-operator").addEventListener("click", () => openDrawer("studio", { studioTab: "operators", forceOpen: true }));
    }

    // Global Keyboard Shortcuts: Esc (exit Pure / Drawer / Log), H (Pure Mode), R (Reset Portrait Transform)
    document.addEventListener("keydown", (ev) => {
      if (ev.key === "Escape") {
        if (state.pureMode) {
          setPureMode(false);
        } else if (state.activeDrawer) {
          closeDrawers();
        } else if (state.logOpen) {
          setLogDrawerOpen(false);
        }
        return;
      }

      if (ev.ctrlKey || ev.metaKey || ev.altKey || isTypingElement(ev.target)) return;
      if (ev.key === "h" || ev.key === "H") {
        ev.preventDefault();
        setPureMode(!state.pureMode);
      } else if (ev.key === "r" || ev.key === "R") {
        if (!state.config.hideHero) {
          ev.preventDefault();
          resetHeroTransform();
        }
      }
    });
  }

  function bindTopbarAndDeckEvents() {
    if ($("btn-open-studio")) {
      $("btn-open-studio").addEventListener("click", () => {
        openDrawer("studio", { studioTab: state.studioTab });
      });
    }
    if ($("btn-toggle-dock")) {
      $("btn-toggle-dock").addEventListener("click", () => {
        openDrawer("dock");
      });
    }
    if ($("btn-pure-mode")) {
      $("btn-pure-mode").addEventListener("click", () => setPureMode(!state.pureMode));
    }
    if ($("btn-exit-pure")) {
      $("btn-exit-pure").addEventListener("click", () => setPureMode(false));
    }
    if ($("btn-lang-toggle")) {
      $("btn-lang-toggle").addEventListener("click", () => {
        state.lang = state.lang === "zh" ? "en" : "zh";
        applyI18nStatic();
        renderHeroAndNameplate();
        renderStudioCatalog();
        renderStatusAndDeck();
        renderMods();
        renderPreflight();
        renderLogs();
        queueSaveConfig({ lang: state.lang }, true);
      });
    }

    // Scrim & close buttons
    if ($("panel-scrim")) $("panel-scrim").addEventListener("click", closeDrawers);
    if ($("btn-close-dock")) $("btn-close-dock").addEventListener("click", closeDrawers);
    if ($("btn-close-studio")) $("btn-close-studio").addEventListener("click", closeDrawers);
    if ($("btn-close-settings")) $("btn-close-settings").addEventListener("click", closeDrawers);
    if ($("btn-settings-back")) $("btn-settings-back").addEventListener("click", () => navigateSettings("root"));

    // Environment pills quick jump to Settings sub-pages
    document.querySelectorAll("[data-open-settings]").forEach((btn) => {
      btn.addEventListener("click", () => {
        openDrawer("settings", { subpage: btn.getAttribute("data-open-settings") || "root", forceOpen: true });
      });
    });

    // Environment refresh button
    if ($("btn-refresh-state")) {
      $("btn-refresh-state").addEventListener("click", async () => {
        try {
          const [hostState, modsRes] = await Promise.all([
            invokeHost("getState", {}),
            invokeHost("listMods", {}).catch(() => null)
          ]);
          if (hostState) {
            if (hostState.config) {
              Object.assign(state.config, hostState.config);
              state.hostConfigLoaded = true;
            }
            if (hostState.processes) state.processes = hostState.processes;
            if (hostState.client) state.client = hostState.client;
            if (hostState.workspace) state.workspace = hostState.workspace;
          }
          if (modsRes) state.modsResult = modsRes;
          renderStatusAndDeck();
          renderMods();
          showToast(t("toastEnvRefreshed"), "ok");
        } catch (err) {
          showToast(t("toastError", { msg: err.message }), "err");
        }
      });
    }

    // Tier 1 Bottom-Right Inline Quick Toggle Chips (Synced with Dock & Settings!)
    if ($("btn-chip-overlay")) {
      $("btn-chip-overlay").addEventListener("click", () => {
        const next = !state.config.launchOverlay;
        queueSaveConfig({ launchOverlay: next }, true);
        renderStatusAndDeck();
      });
    }
    if ($("btn-chip-efmi")) {
      $("btn-chip-efmi").addEventListener("click", () => {
        const next = !state.config.enableEfmiMods;
        queueSaveConfig({ enableEfmiMods: next }, true);
        renderStatusAndDeck();
      });
    }

    // Tier 2 Deck iOS switches
    if ($("chk-deck-overlay")) {
      $("chk-deck-overlay").addEventListener("change", (ev) => {
        queueSaveConfig({ launchOverlay: Boolean(ev.target.checked) }, true);
        renderStatusAndDeck();
      });
    }
    if ($("chk-deck-efmi")) {
      $("chk-deck-efmi").addEventListener("change", (ev) => {
        queueSaveConfig({ enableEfmiMods: Boolean(ev.target.checked) }, true);
        renderStatusAndDeck();
      });
    }

    // Tier 2 Quick 2×3 Tools Grid
    if ($("btn-quick-webgm")) {
      $("btn-quick-webgm").addEventListener("click", () => {
        invokeHost("openWebGm", {})
          .then(() => showToast(t("toastWebGmOpened"), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    }
    if ($("btn-quick-mods")) {
      $("btn-quick-mods").addEventListener("click", () => openDrawer("settings", { subpage: "mods", forceOpen: true }));
    }
    if ($("btn-quick-server")) {
      $("btn-quick-server").addEventListener("click", () => {
        runBusyAction("starting", () => invokeHost("startServerOnly", {}, 60000), "toastServerToggled");
      });
    }
    if ($("btn-quick-overlay")) {
      $("btn-quick-overlay").addEventListener("click", () => {
        invokeHost("toggleOverlay", {}, 30000)
          .then(() => showToast(t("toastOverlayToggled"), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    }
    if ($("btn-quick-settings")) {
      $("btn-quick-settings").addEventListener("click", () => openDrawer("settings", { subpage: "root", forceOpen: true }));
    }
    if ($("btn-quick-logs")) {
      $("btn-quick-logs").addEventListener("click", () => setLogDrawerOpen(!state.logOpen));
    }

    // Flagship Launch / Stop CTA
    if ($("btn-launch")) {
      $("btn-launch").addEventListener("click", () => {
        const proc = state.processes || {};
        const canStop = Boolean(proc.serverManaged || (proc.serverRunning && !proc.serverExternal) || proc.gameRunning);
        if (canStop) {
          runBusyAction("stopping", () => invokeHost("stopAll", {}, 60000), "toastStopped");
        } else {
          runBusyAction("starting", () => invokeHost("startAll", {}, 120000), "toastStarted");
        }
      });
    }

    // Log Drawer Controls
    if ($("btn-toggle-log")) {
      $("btn-toggle-log").addEventListener("click", () => setLogDrawerOpen(!state.logOpen));
    }
    if ($("btn-close-log")) {
      $("btn-close-log").addEventListener("click", () => setLogDrawerOpen(false));
    }
    if ($("btn-clear-log")) {
      $("btn-clear-log").addEventListener("click", () => {
        invokeHost("clearLogs", {}).finally(() => {
          state.logs = [];
          renderLogs();
          showToast(t("toastLogsCleared"), "ok");
        });
      });
    }
    if ($("btn-copy-log")) {
      $("btn-copy-log").addEventListener("click", () => {
        const text = state.logs.map((l) => `[${l.timestamp}] [${l.source}/${l.level}] ${l.message}`).join("\n");
        if (navigator.clipboard && navigator.clipboard.writeText) {
          navigator.clipboard.writeText(text).then(() => {
            showToast(t("toastLogsCopied", { n: state.logs.length }), "ok");
          }).catch(() => {});
        }
      });
    }
    if ($("log-source-filters")) {
      $("log-source-filters").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-log-src]");
        if (!btn) return;
        state.logSourceFilter = btn.getAttribute("data-log-src") || "all";
        $("log-source-filters").querySelectorAll("[data-log-src]").forEach((el) => {
          el.classList.toggle("is-active", el === btn);
        });
        renderLogs();
      });
    }
  }

  function bindStudioEvents() {
    document.querySelectorAll("[data-studio-tab]").forEach((btn) => {
      btn.addEventListener("click", () => switchStudioTab(btn.getAttribute("data-studio-tab")));
    });

    // Character Grid Selection
    if ($("studio-char-grid")) {
      $("studio-char-grid").addEventListener("click", (ev) => {
        const card = ev.target.closest("[data-char-id]");
        if (!card) return;
        const id = card.getAttribute("data-char-id");
        const ch = (state.catalog.characters || []).find((c) => c.id === id);
        if (!ch) return;
        stopVoicePlayback();
        voiceState.activeClip = null;
        voiceState.activeTagOverride = "";
        state.quoteIndex = 0;
        queueSaveConfig({ selectedCharacterId: id, customHeroUrl: "", hideHero: false }, true);
        renderHeroAndNameplate();
        renderStudioCatalog();
        showToast(t("toastSwitchedChar", { name: state.lang === "en" ? (ch.enName || ch.name) : ch.name }), "ok");
      });
    }

    // Scene List Selection
    if ($("studio-scene-list")) {
      $("studio-scene-list").addEventListener("click", (ev) => {
        const card = ev.target.closest("[data-scene-id]");
        if (!card) return;
        const id = card.getAttribute("data-scene-id");
        const sc = (state.catalog.scenes || []).find((s) => s.id === id);
        if (!sc) return;
        queueSaveConfig({ selectedSceneId: id, customBgUrl: "", customBgIsVideo: false }, true);
        renderBackdropMedia();
        renderStudioCatalog();
        showToast(t("toastSwitchedScene", { name: state.lang === "en" ? (sc.enName || sc.name) : sc.name }), "ok");
      });
    }

    // Glass Tone Segmented Switch
    if ($("glass-tone-seg")) {
      $("glass-tone-seg").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-glass-pref]");
        if (!btn) return;
        const pref = btn.getAttribute("data-glass-pref") || "dark";
        queueSaveConfig({ glassTone: pref }, true);
        applyGlassTone();
      });
    }

    // Custom Media Import & Reset
    const doImport = async (kind) => {
      try {
        const res = await invokeHost("importCustomMedia", { kind }, 120000);
        if (!res || res.cancelled) return;
        if (kind === "hero") {
          queueSaveConfig({ customHeroUrl: res.url, hideHero: false }, true);
        } else {
          queueSaveConfig({ customBgUrl: res.url, customBgIsVideo: Boolean(res.isVideo) }, true);
        }
        renderHeroAndNameplate();
        renderBackdropMedia();
        await refreshMediaCatalog();
        showToast(t("toastMediaImported", { name: res.fileName || kind }), "ok");
      } catch (err) {
        showToast(t("toastError", { msg: err.message }), "err");
      }
    };
    if ($("btn-import-hero")) $("btn-import-hero").addEventListener("click", () => doImport("hero"));
    if ($("btn-import-bg")) $("btn-import-bg").addEventListener("click", () => doImport("bg"));

    if ($("btn-reset-hero")) {
      $("btn-reset-hero").addEventListener("click", async () => {
        try {
          await invokeHost("resetCustomMedia", { kind: "hero" });
          queueSaveConfig({ customHeroUrl: "" }, true);
          renderHeroAndNameplate();
          renderStudioCatalog();
          showToast(t("toastMediaReset"), "ok");
        } catch (err) {
          showToast(t("toastError", { msg: err.message }), "err");
        }
      });
    }
    if ($("btn-reset-bg")) {
      $("btn-reset-bg").addEventListener("click", async () => {
        try {
          await invokeHost("resetCustomMedia", { kind: "bg" });
          queueSaveConfig({ customBgUrl: "", customBgIsVideo: false }, true);
          renderBackdropMedia();
          renderStudioCatalog();
          showToast(t("toastMediaReset"), "ok");
        } catch (err) {
          showToast(t("toastError", { msg: err.message }), "err");
        }
      });
    }

    // Clicking an already-imported custom thumb
    if ($("custom-media-grid")) {
      $("custom-media-grid").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-custom-url]");
        if (!btn) return;
        const kind = btn.getAttribute("data-custom-kind");
        const url = btn.getAttribute("data-custom-url");
        const isVideo = btn.getAttribute("data-custom-video") === "1";
        if (kind === "bg") {
          queueSaveConfig({ customBgUrl: url, customBgIsVideo: isVideo }, true);
          renderBackdropMedia();
        } else {
          queueSaveConfig({ customHeroUrl: url, hideHero: false }, true);
          renderHeroAndNameplate();
        }
        renderStudioCatalog();
      });
    }

    // Extract Local Client Media
    const triggerExtract = () => {
      runBusyAction("extract", async () => {
        const cat = await invokeHost("extractLocalMedia", {}, 300000);
        if (cat && (cat.characters || cat.scenes)) {
          state.catalog = normalizeCatalog(cat);
          renderStudioCatalog();
          renderBackdropMedia();
          renderHeroAndNameplate();
        } else {
          await refreshMediaCatalog();
        }
      }, "toastExtractDone");
    };
    if ($("btn-extract-media")) $("btn-extract-media").addEventListener("click", triggerExtract);
    if ($("btn-maint-extract")) $("btn-maint-extract").addEventListener("click", triggerExtract);

    // Sliders
    const bindSlider = (id, key) => {
      const el = $(id);
      if (!el) return;
      el.addEventListener("input", () => {
        const val = Number(el.value);
        state.config[key] = val;
        applyStageTransformAndFx();
        queueSaveConfig({ [key]: val }, false);
      });
    };
    bindSlider("range-hero-x", "heroX");
    bindSlider("range-hero-y", "heroY");
    bindSlider("range-hero-scale", "heroScale");
    bindSlider("range-voice-vol", "voiceVolume");
    bindSlider("range-bg-blur", "bgBlur");
    bindSlider("range-bg-bright", "bgBrightness");

    if ($("range-voice-vol")) {
      $("range-voice-vol").addEventListener("input", () => {
        updateVoiceUiState();
      });
    }

    if ($("btn-reset-sliders")) {
      $("btn-reset-sliders").addEventListener("click", () => {
        queueSaveConfig({ heroX: 0, heroY: 0, heroScale: 100, voiceVolume: 85, bgBlur: 0, bgBrightness: 96 }, true);
        applyStageTransformAndFx();
        updateVoiceUiState();
        showToast(t("toastSaved"), "ok");
      });
    }

    // Visual FX Switches
    const bindFxSwitch = (id, key) => {
      const el = $(id);
      if (!el) return;
      el.addEventListener("change", () => {
        queueSaveConfig({ [key]: Boolean(el.checked) }, true);
        applyStageTransformAndFx();
      });
    };
    bindFxSwitch("chk-fx-popout", "heroPopout");
    bindFxSwitch("chk-fx-parallax", "heroParallax");
    bindFxSwitch("chk-fx-particles", "particlesEnabled");
    bindFxSwitch("chk-fx-hide-hero", "hideHero");
  }

  function bindSettingsEvents() {
    // Apple-style Root Menu -> Level 2 Sub-Page Navigation
    document.querySelectorAll(".ios-menu-row[data-subpage]").forEach((row) => {
      row.addEventListener("click", () => {
        navigateSettings(row.getAttribute("data-subpage") || "root");
      });
    });

    // Sub-page 1: Launch & Graphics
    if ($("renderer-seg")) {
      $("renderer-seg").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-renderer]");
        if (!btn) return;
        queueSaveConfig({ renderer: btn.getAttribute("data-renderer") || "auto" }, true);
        renderStatusAndDeck();
      });
    }
    if ($("chk-set-overlay")) {
      $("chk-set-overlay").addEventListener("change", (ev) => {
        queueSaveConfig({ launchOverlay: Boolean(ev.target.checked) }, true);
        renderStatusAndDeck();
      });
    }
    if ($("chk-set-efmi")) {
      $("chk-set-efmi").addEventListener("change", (ev) => {
        queueSaveConfig({ enableEfmiMods: Boolean(ev.target.checked) }, true);
        renderStatusAndDeck();
      });
    }
    if ($("chk-set-autogm")) {
      $("chk-set-autogm").addEventListener("change", (ev) => {
        queueSaveConfig({ autoOpenGm: Boolean(ev.target.checked) }, true);
      });
    }
    if ($("btn-set-server-only")) {
      $("btn-set-server-only").addEventListener("click", () => {
        runBusyAction("starting", () => invokeHost("startServerOnly", {}, 60000), "toastServerToggled");
      });
    }
    if ($("btn-set-game-only")) {
      $("btn-set-game-only").addEventListener("click", () => {
        runBusyAction("starting", () => invokeHost("launchGameOnly", {}, 60000), "toastGameLaunched");
      });
    }
    if ($("btn-set-overlay-toggle")) {
      $("btn-set-overlay-toggle").addEventListener("click", () => {
        invokeHost("toggleOverlay", {}, 30000)
          .then(() => showToast(t("toastOverlayToggled"), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    }

    // Sub-page 2: Client, Patch & Preflight
    if ($("btn-browse-exe")) {
      $("btn-browse-exe").addEventListener("click", async () => {
        try {
          const res = await invokeHost("browseExe", {});
          if (res && !res.cancelled && res.path) {
            queueSaveConfig({ exePath: res.path }, true);
            showToast(t("toastSaved"), "ok");
          }
        } catch (err) {
          showToast(t("toastError", { msg: err.message }), "err");
        }
      });
    }
    if ($("btn-browse-clone-src")) {
      $("btn-browse-clone-src").addEventListener("click", async () => {
        const res = await invokeHost("browseFolder", { title: t("cloneSourceLabel") }).catch(() => null);
        if (res && !res.cancelled && res.path && $("input-clone-src")) $("input-clone-src").value = res.path;
      });
    }
    if ($("btn-browse-clone-dst")) {
      $("btn-browse-clone-dst").addEventListener("click", async () => {
        const res = await invokeHost("browseFolder", { title: t("cloneTargetLabel") }).catch(() => null);
        if (res && !res.cancelled && res.path && $("input-clone-dst")) $("input-clone-dst").value = res.path;
      });
    }
    if ($("btn-run-clone")) {
      $("btn-run-clone").addEventListener("click", () => {
        const sourceDir = ($("input-clone-src") && $("input-clone-src").value.trim()) || "";
        const targetDir = ($("input-clone-dst") && $("input-clone-dst").value.trim()) || "";
        const junction = Boolean($("chk-clone-junction") && $("chk-clone-junction").checked);
        if (!sourceDir || !targetDir) {
          showToast(t("cloneNeedDirs"), "warn");
          return;
        }
        runBusyAction("clone", async () => {
          const res = await invokeHost("cloneClient", { sourceDir, targetDir, junction, force: true }, 300000);
          if (res) {
            if (res.config && typeof res.config === "object") {
              Object.assign(state.config, res.config);
            } else if (res.exePath) {
              state.config.exePath = res.exePath;
            }
            if (res.client) state.client = res.client;
            renderStatusAndDeck();
          }
          return res;
        }, "toastCloneDone");
      });
    }
    if ($("btn-apply-patch")) {
      $("btn-apply-patch").addEventListener("click", () => {
        runBusyAction("patch", async () => {
          try {
            const res = await invokeHost("applyPatch", { force: false }, 120000);
            if (res && res.client) state.client = res.client;
            showToast(t("toastPatchApplied"), "ok");
            return res;
          } catch (err) {
            const msg = err && err.message ? err.message : String(err);
            const needsForceConfirm = /BACKUP_CHECK_FAILED|SHA256 mismatch|may be stale|Pass -Force/i.test(msg);
            if (!needsForceConfirm) throw err;

            showToast(t("toastError", { msg }), "err");
            const confirmed = typeof window.confirm === "function" &&
              window.confirm(t("confirmForcePatch", { reason: msg }));
            if (!confirmed) {
              showToast(t("toastPatchCancelled"), "warn");
              return null;
            }

            const forcedRes = await invokeHost("applyPatch", { force: true }, 120000);
            if (forcedRes && forcedRes.client) state.client = forcedRes.client;
            showToast(t("toastPatchApplied"), "ok");
            return forcedRes;
          }
        });
      });
    }
    if ($("btn-restore-patch")) {
      $("btn-restore-patch").addEventListener("click", () => {
        runBusyAction("restore", () => invokeHost("restorePatch", {}, 120000), "toastPatchRestored");
      });
    }
    const triggerRebuild = () => {
      runBusyAction("rebuild", () => invokeHost("rebuildAll", {}, 300000), "toastRebuildDone");
    };
    if ($("btn-rebuild-all")) $("btn-rebuild-all").addEventListener("click", triggerRebuild);
    if ($("btn-maint-rebuild")) $("btn-maint-rebuild").addEventListener("click", triggerRebuild);

    if ($("btn-run-preflight")) {
      $("btn-run-preflight").addEventListener("click", () => {
        runBusyAction("preflight", async () => {
          const rep = await invokeHost("runPreflight", {}, 120000);
          if (rep) {
            state.preflight = rep;
            renderPreflight();
            showToast(t("toastPreflightDone", { overall: rep.overall || "PASS" }), rep.fatalCount ? "warn" : "ok");
          }
        });
      });
    }

    // Sub-page 3: EFMI Mods
    if ($("btn-pick-efmi-dir")) {
      $("btn-pick-efmi-dir").addEventListener("click", async () => {
        const res = await invokeHost("browseEfmiDir", {}).catch(() => null);
        if (res && !res.cancelled && res.path) {
          queueSaveConfig({ efmiDir: res.path }, true);
          await refreshModsList();
          showToast(t("toastSaved"), "ok");
        }
      });
    }
    if ($("btn-open-mods-dir")) {
      $("btn-open-mods-dir").addEventListener("click", () => {
        invokeHost("openFolder", { target: "mods" })
          .then(() => showToast(t("toastFolderOpened", { target: "Mods" }), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    }
    if ($("btn-refresh-mods")) {
      $("btn-refresh-mods").addEventListener("click", () => refreshModsList());
    }
    if ($("input-mod-search")) {
      $("input-mod-search").addEventListener("input", (ev) => {
        state.modSearch = ev.target.value || "";
        renderMods();
      });
    }
    if ($("mod-filter-seg")) {
      $("mod-filter-seg").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-mod-filter]");
        if (!btn) return;
        state.modFilter = btn.getAttribute("data-mod-filter") || "all";
        $("mod-filter-seg").querySelectorAll("[data-mod-filter]").forEach((el) => {
          el.classList.toggle("is-active", el === btn);
        });
        renderMods();
      });
    }
    if ($("mods-list")) {
      $("mods-list").addEventListener("change", async (ev) => {
        const chk = ev.target.closest(".mod-toggle-input");
        if (!chk) return;
        const rel = chk.getAttribute("data-rel");
        const name = chk.getAttribute("data-name") || rel;
        const enabled = Boolean(chk.checked);
        try {
          const res = await invokeHost("toggleMod", { relativePath: rel, enabled });
          if (res) {
            state.modsResult = res;
            renderMods();
            renderStatusAndDeck();
            showToast(t("toastModToggled", { name, state: enabled ? t("stateEnabled") : t("stateDisabled") }), "ok");
          }
        } catch (err) {
          chk.checked = !enabled;
          showToast(t("toastError", { msg: err.message }), "err");
        }
      });
    }

    // Sub-page 4: Network
    if ($("region-seg")) {
      $("region-seg").addEventListener("click", (ev) => {
        const btn = ev.target.closest("[data-region]");
        if (!btn) return;
        queueSaveConfig({ region: btn.getAttribute("data-region") || "Auto" }, true);
        renderStatusAndDeck();
      });
    }
    if ($("chk-set-noadmin")) {
      $("chk-set-noadmin").addEventListener("change", (ev) => {
        queueSaveConfig({ noAdmin: Boolean(ev.target.checked) }, true);
      });
    }
    NETWORK_INPUT_IDS.forEach((id) => {
      const el = $(id);
      if (el) {
        el.addEventListener("input", () => {
          dirtyNetworkFields.add(id);
        });
      }
    });
    if ($("btn-save-network")) {
      $("btn-save-network").addEventListener("click", async () => {
        if (HAS_WEBVIEW && !state.hostConfigLoaded) {
          showToast(t("toastConfigNotLoaded"), "warn");
          return;
        }
        const networkPatch = {
          publicHost: ($("input-public-host") && $("input-public-host").value.trim()) || "",
          remoteConfUrl: ($("input-remote-conf") && $("input-remote-conf").value.trim()) || "",
          confAddr: ($("input-conf-addr") && $("input-conf-addr").value.trim()) || "127.0.0.1:10001",
          gameAddr: ($("input-game-addr") && $("input-game-addr").value.trim()) || "127.0.0.1:30000",
          adminAddr: ($("input-admin-addr") && $("input-admin-addr").value.trim()) || "127.0.0.1:10080"
        };
        try {
          const updated = await invokeHost("saveConfig", networkPatch);
          if (updated && typeof updated === "object") {
            Object.assign(state.config, updated);
          } else {
            Object.assign(state.config, networkPatch);
          }
          dirtyNetworkFields.clear();
          renderStatusAndDeck();
          showToast(t("toastSaved"), "ok");
        } catch (err) {
          showToast(t("toastError", { msg: err && err.message ? err.message : String(err) }), "err");
        }
      });
    }

    // Sub-page 5: Maintenance & Folders
    document.querySelectorAll("[data-open-folder]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const target = btn.getAttribute("data-open-folder") || "workspace";
        invokeHost("openFolder", { target })
          .then(() => showToast(t("toastFolderOpened", { target }), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    });
    if ($("btn-maint-webgm")) {
      $("btn-maint-webgm").addEventListener("click", () => {
        invokeHost("openWebGm", {})
          .then(() => showToast(t("toastWebGmOpened"), "ok"))
          .catch((e) => showToast(t("toastError", { msg: e.message }), "err"));
      });
    }
  }

  function bindDragAndDrop() {
    const overlay = $("drop-overlay");
    if (!overlay) return;

    const showOverlay = (show) => {
      overlay.classList.toggle("is-hidden", !show);
      if (!show) {
        overlay.querySelectorAll(".drop-target-card").forEach((c) => c.classList.remove("is-over"));
      }
    };

    window.addEventListener("dragenter", (ev) => {
      ev.preventDefault();
      dragEnterDepth += 1;
      showOverlay(true);
    });
    window.addEventListener("dragover", (ev) => {
      ev.preventDefault();
    });
    window.addEventListener("dragleave", (ev) => {
      ev.preventDefault();
      dragEnterDepth = Math.max(0, dragEnterDepth - 1);
      if (dragEnterDepth === 0) showOverlay(false);
    });
    window.addEventListener("drop", (ev) => {
      ev.preventDefault();
      dragEnterDepth = 0;
      showOverlay(false);
    });

    overlay.querySelectorAll(".drop-target-card").forEach((zone) => {
      zone.addEventListener("dragover", (ev) => {
        ev.preventDefault();
        zone.classList.add("is-over");
      });
      zone.addEventListener("dragleave", () => zone.classList.remove("is-over"));
      zone.addEventListener("drop", async (ev) => {
        ev.preventDefault();
        ev.stopPropagation();
        dragEnterDepth = 0;
        showOverlay(false);

        const kind = zone.getAttribute("data-drop-kind") || "hero";
        const file = ev.dataTransfer && ev.dataTransfer.files && ev.dataTransfer.files[0];
        if (!file) return;

        const isVideo = /\.(webm|mp4)$/i.test(file.name);
        if (HAS_WEBVIEW) {
          try {
            const res = await invokeHostWithObjects(
              "importCustomMedia",
              { kind, fileName: file.name },
              [file],
              120000
            );
            if (res && !res.cancelled && res.url) {
              if (kind === "hero") queueSaveConfig({ customHeroUrl: res.url, hideHero: false }, true);
              else queueSaveConfig({ customBgUrl: res.url, customBgIsVideo: Boolean(res.isVideo || isVideo) }, true);
              renderHeroAndNameplate();
              renderBackdropMedia();
              await refreshMediaCatalog();
              showToast(t("toastMediaImported", { name: file.name }), "ok");
            }
          } catch (err) {
            showToast(t("toastError", { msg: err.message }), "err");
          }
        } else {
          const blobUrl = URL.createObjectURL(file);
          if (kind === "hero") queueSaveConfig({ customHeroUrl: blobUrl, hideHero: false }, true);
          else queueSaveConfig({ customBgUrl: blobUrl, customBgIsVideo: isVideo }, true);
          renderHeroAndNameplate();
          renderBackdropMedia();
          showToast(t("toastMediaImported", { name: file.name }), "ok");
        }
      });
    });
  }

  /* ========================================================================
   * 11. INITIALIZATION & QUERY-PARAM DEEP-LINKING FOR QA
   * ======================================================================== */
  async function init() {
    applyGlassTone();
    applyI18nStatic();

    if (global.EF_PARTICLES && $("particles-canvas")) {
      particleEngine = new global.EF_PARTICLES.LauncherParticles($("particles-canvas"));
      particleEngine.setPreset(state.effectiveGlass === "light" ? "talos_light" : "dijiang_dark");
    }

    setupVoiceAudio();
    bindWindowControlsAndParallax();
    bindTopbarAndDeckEvents();
    bindStudioEvents();
    bindSettingsEvents();
    bindDragAndDrop();

    // Load initial host state, mods & media catalog in parallel
    try {
      const [hostState, modsRes] = await Promise.all([
        invokeHost("getState", {}),
        invokeHost("listMods", {}).catch(() => null)
      ]);
      if (hostState) {
        if (hostState.config) {
          Object.assign(state.config, hostState.config);
          state.hostConfigLoaded = true;
        }
        if (hostState.processes) state.processes = hostState.processes;
        if (hostState.client) state.client = hostState.client;
        if (hostState.workspace) state.workspace = hostState.workspace;
        if (Array.isArray(hostState.recentLogs)) state.logs = hostState.recentLogs;
      }
      if (modsRes) state.modsResult = modsRes;
    } catch (err) {
      if (HAS_WEBVIEW) {
        state.hostConfigLoaded = false;
        showToast(t("toastInitFailed", { msg: err && err.message ? err.message : String(err) }), "err");
      }
    }

    // Apply URL query overrides cleanly (always wins for QA preview!)
    const sp = new URLSearchParams(window.location.search);
    if (sp.get("lang") === "zh" || sp.get("lang") === "en") state.config.lang = sp.get("lang");
    if (sp.get("glass") === "dark" || sp.get("glass") === "light" || sp.get("glass") === "auto") {
      state.config.glassTone = sp.get("glass");
    }
    if (sp.get("char")) state.config.selectedCharacterId = sp.get("char");
    if (sp.get("scene")) state.config.selectedSceneId = sp.get("scene");

    state.lang = state.config.lang === "en" ? "en" : "zh";
    applyI18nStatic();

    await refreshMediaCatalog();
    applyGlassTone();
    renderStatusAndDeck();
    renderMods();
    renderPreflight();
    renderLogs();
    updateVoiceUiState();

    // Optional deep-link drawer/mode via URL query params (?dock=open, ?pure=1, ?poke=1, ?drawer=studio|settings|...)
    const qDrawer = BOOT.drawer;
    if (BOOT.pureMode) {
      setPureMode(true);
    } else if (BOOT.dockOpen) {
      openDrawer("dock", { forceOpen: true });
    } else if (qDrawer === "studio") {
      openDrawer("studio", { studioTab: BOOT.studioTab || "operators", forceOpen: true });
    } else if (qDrawer === "settings") {
      openDrawer("settings", { subpage: "root", forceOpen: true });
    } else if (["launch", "client", "mods", "network", "maintenance"].includes(qDrawer)) {
      openDrawer("settings", { subpage: qDrawer, forceOpen: true });
    }
    if (BOOT.logsOpen && !BOOT.pureMode) {
      setLogDrawerOpen(true);
    }
    if (BOOT.pokeOnBoot && !BOOT.pureMode) {
      setTimeout(() => {
        triggerHeroPoke(undefined, undefined, { bypassCooldown: true, allowPreviewFallback: true });
      }, 220);
    }
  }

  document.addEventListener("DOMContentLoaded", init);
})(window);
