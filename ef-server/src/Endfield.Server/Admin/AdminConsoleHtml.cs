namespace Endfield.Server.Admin;

public static class AdminConsoleHtml
{
    public const string PageHtml = """"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>ENDFIELD // LOCAL GM CONSOLE</title>
<style>
  :root {
    --bg: #0e1014;
    --bg-grid: rgba(255,255,255,0.025);
    --panel: #151820;
    --panel-2: #1b202b;
    --border: #2a3140;
    --border-strong: #3c465b;
    --accent: #f5c400;
    --accent-dim: rgba(245, 196, 0, 0.14);
    --text: #eef2f6;
    --muted: #8b95a7;
    --ok: #22c55e;
    --err: #ef4444;
    --info: #38bdf8;
    --mono: Consolas, "Cascadia Mono", "JetBrains Mono", ui-monospace, monospace;
    --sans: "Segoe UI", system-ui, -apple-system, Roboto, sans-serif;
  }
  * { box-sizing: border-box; }
  html, body { margin: 0; padding: 0; background: var(--bg); color: var(--text); font-family: var(--sans); font-size: 13px; line-height: 1.45; }
  body {
    background-image:
      linear-gradient(to right, var(--bg-grid) 1px, transparent 1px),
      linear-gradient(to bottom, var(--bg-grid) 1px, transparent 1px);
    background-size: 28px 28px;
    min-height: 100vh;
  }
  .hazard-bar {
    height: 4px;
    background: repeating-linear-gradient(-45deg, var(--accent) 0 12px, #111318 12px 24px);
  }
  header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 12px 18px;
    background: #12151c;
    border-bottom: 1px solid var(--border);
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 12px;
  }
  .brand-tag {
    background: var(--accent);
    color: #0e1014;
    font-weight: 800;
    font-family: var(--mono);
    letter-spacing: 0.08em;
    padding: 3px 8px;
    font-size: 11px;
  }
  .brand-title {
    font-weight: 700;
    letter-spacing: 0.06em;
    font-size: 15px;
    text-transform: uppercase;
  }
  .status-pills {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
  }
  .pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 10px;
    background: var(--panel-2);
    border: 1px solid var(--border);
    font-family: var(--mono);
    font-size: 11px;
    color: var(--muted);
  }
  .pill strong { color: var(--text); font-weight: 600; }
  .pill.accent { border-color: var(--accent); color: var(--accent); background: var(--accent-dim); }
  .dot { width: 7px; height: 7px; border-radius: 50%; background: var(--muted); display: inline-block; }
  .dot.online { background: var(--ok); box-shadow: 0 0 6px var(--ok); }

  .layout {
    display: grid;
    grid-template-columns: 310px minmax(0, 1fr);
    gap: 14px;
    padding: 14px 18px 28px;
    max-width: 1680px;
    margin: 0 auto;
  }
  @media (max-width: 980px) {
    .layout { grid-template-columns: 1fr; }
  }

  .card {
    background: var(--panel);
    border: 1px solid var(--border);
    position: relative;
  }
  .card-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 9px 12px;
    background: #181c26;
    border-bottom: 1px solid var(--border);
    border-left: 3px solid var(--accent);
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    letter-spacing: 0.08em;
    text-transform: uppercase;
  }
  .card-bd { padding: 12px; }
  .stack { display: flex; flex-direction: column; gap: 12px; }
  .row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
  .row-nowrap { display: flex; align-items: center; gap: 8px; }
  .grow { flex: 1 1 auto; min-width: 0; }

  input, select, textarea {
    background: #0d1016;
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 7px 9px;
    font-family: var(--mono);
    font-size: 12px;
    outline: none;
  }
  input:focus, select:focus, textarea:focus { border-color: var(--accent); }
  textarea { width: 100%; resize: vertical; line-height: 1.4; }

  button {
    background: var(--panel-2);
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 6px 11px;
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 600;
    letter-spacing: 0.04em;
    text-transform: uppercase;
    cursor: pointer;
    transition: background 0.12s, border-color 0.12s, color 0.12s;
  }
  button:hover { border-color: var(--accent); color: var(--accent); }
  button.primary {
    background: var(--accent);
    color: #0e1014;
    border-color: var(--accent);
    font-weight: 800;
  }
  button.primary:hover { background: #ffd226; color: #0e1014; }
  button.sm { padding: 3px 7px; font-size: 10px; }
  button.danger:hover { border-color: var(--err); color: var(--err); }

  .player-list {
    max-height: 220px;
    overflow-y: auto;
    border: 1px solid var(--border);
    background: #0d1016;
  }
  .player-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 7px 10px;
    border-bottom: 1px solid #1c212c;
    cursor: pointer;
    font-family: var(--mono);
    font-size: 12px;
  }
  .player-item:last-child { border-bottom: none; }
  .player-item:hover { background: #191f2a; }
  .player-item.active { background: var(--accent-dim); border-left: 3px solid var(--accent); }
  .player-meta { font-size: 10px; color: var(--muted); }

  .kv-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 6px;
  }
  .kv {
    background: #0e1118;
    border: 1px solid var(--border);
    padding: 6px 8px;
  }
  .kv-k { font-size: 10px; color: var(--muted); font-family: var(--mono); text-transform: uppercase; }
  .kv-v { font-size: 13px; font-family: var(--mono); font-weight: 700; color: var(--text); word-break: break-all; }

  .tabs {
    display: flex;
    flex-wrap: wrap;
    border-bottom: 1px solid var(--border);
    background: #12151d;
  }
  .tab {
    padding: 10px 16px;
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: var(--muted);
    background: transparent;
    border: none;
    border-right: 1px solid var(--border);
    border-bottom: 2px solid transparent;
  }
  .tab:hover { color: var(--text); }
  .tab.active { color: var(--accent); border-bottom-color: var(--accent); background: #181c26; }
  .tab-pane { display: none; padding: 14px; }
  .tab-pane.active { display: block; }

  .preset-grid {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    margin-bottom: 10px;
  }
  .prog-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 10px;
    padding: 8px 10px;
    margin-bottom: 10px;
    background: #10131b;
    border: 1px solid var(--border);
    border-left: 3px solid var(--accent);
  }
  .prog-group {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }
  .prog-group label {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--muted);
    white-space: nowrap;
  }
  .prog-group input {
    padding: 4px 7px;
    font-size: 11px;
  }
  .terminal {
    background: #090b0f;
    border: 1px solid var(--border);
    padding: 10px 12px;
    height: 310px;
    overflow-y: auto;
    font-family: var(--mono);
    font-size: 12px;
    white-space: pre-wrap;
    word-break: break-word;
  }
  .log-entry { margin-bottom: 8px; padding-bottom: 6px; border-bottom: 1px dashed #1e2430; }
  .log-cmd { color: var(--accent); }
  .log-ok { color: #d1fae5; }
  .log-err { color: #fca5a5; }
  .log-ts { color: var(--muted); margin-right: 6px; font-size: 11px; }

  table { width: 100%; border-collapse: collapse; font-family: var(--mono); font-size: 12px; }
  th, td { padding: 7px 8px; text-align: left; border-bottom: 1px solid #222836; }
  th { background: #121620; color: var(--muted); font-size: 10px; text-transform: uppercase; letter-spacing: 0.06em; position: sticky; top: 0; }
  tr:hover td { background: #191e2a; }
  .table-wrap { max-height: 340px; overflow: auto; border: 1px solid var(--border); background: #0d1016; }

  .catalog-list {
    max-height: 220px;
    overflow-y: auto;
    border: 1px solid var(--border);
    background: #0d1016;
    font-family: var(--mono);
    font-size: 11px;
  }
  .catalog-item {
    display: flex;
    justify-content: space-between;
    gap: 8px;
    padding: 5px 8px;
    border-bottom: 1px solid #1b202b;
    cursor: pointer;
  }
  .catalog-item:hover { background: var(--accent-dim); color: var(--accent); }
  .badge {
    display: inline-block;
    padding: 1px 5px;
    font-size: 10px;
    font-family: var(--mono);
    border: 1px solid var(--border-strong);
    color: var(--muted);
  }
  .badge.ok { border-color: var(--ok); color: var(--ok); }
  .badge.warn { border-color: var(--accent); color: var(--accent); }
  .badge.err { border-color: var(--err); color: var(--err); }

  .rates-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
    gap: 12px;
    margin-top: 10px;
  }
  .field { display: flex; flex-direction: column; gap: 4px; margin-bottom: 8px; }
  .field label { font-family: var(--mono); font-size: 11px; color: var(--muted); }
  .toggle {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 7px 12px;
    background: #0d1016;
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 12px;
    cursor: pointer;
  }
  .toggle input { width: auto; }
  .notice {
    padding: 8px 10px;
    background: #0d1016;
    border: 1px solid var(--border);
    border-left: 3px solid var(--info);
    font-family: var(--mono);
    font-size: 11px;
    white-space: pre-wrap;
    margin-top: 8px;
  }
  .notice.ok { border-left-color: var(--ok); }
  .notice.err { border-left-color: var(--err); }
  .muted { color: var(--muted); font-size: 11px; font-family: var(--mono); }

  .sandbox-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px 10px;
    padding: 8px 10px;
    margin-bottom: 10px;
    background: #10141e;
    border: 1px solid var(--border);
    border-left: 3px solid var(--info);
  }
  .sandbox-divider {
    width: 1px;
    height: 18px;
    background: var(--border-strong);
  }
  .active-missions-box {
    margin-bottom: 10px;
    background: #0d1016;
    border: 1px solid var(--border);
  }
  .active-missions-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 10px;
    background: #141822;
    border-bottom: 1px solid var(--border);
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    letter-spacing: 0.06em;
    text-transform: uppercase;
  }
  .active-missions-list {
    max-height: 132px;
    overflow-y: auto;
  }
  .mission-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 5px 10px;
    border-bottom: 1px solid #1b202b;
    font-family: var(--mono);
    font-size: 11px;
  }
  .mission-row:last-child { border-bottom: none; }
  .mission-row:hover { background: #171c26; }
  .full-width { grid-column: 1 / -1; }
  .bm-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 8px 10px;
    background: #0e1118;
    border: 1px solid var(--border);
    border-left: 3px solid var(--accent);
  }
  .pos-pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 8px;
    background: #151a24;
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 11px;
    color: var(--info);
  }
  .bm-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    margin-top: 8px;
  }
  .bm-chip {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 7px;
    background: #121620;
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 11px;
  }
  .bm-chip:hover { border-color: var(--accent); }
  .bm-name { color: var(--text); font-weight: 700; }
  .bm-coords { color: var(--muted); font-size: 10px; }
  .world-table-wrap { max-height: 290px; overflow: auto; border: 1px solid var(--border); background: #0d1016; }
  .diag-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(420px, 1fr));
    gap: 14px;
  }
  .badge.info { border-color: var(--info); color: var(--info); }
</style>
</head>
<body>
<div class="hazard-bar"></div>
<header>
  <div class="brand">
    <span class="brand-tag">LOCAL // 127.0.0.1</span>
    <span class="brand-title" id="hdrServerName">ENDFIELD GM CONSOLE</span>
    <span class="badge warn" id="hdrVersion">v--</span>
  </div>
  <div class="status-pills">
    <span class="pill accent"><span class="dot online"></span>ONLINE <strong id="statOnline">0</strong></span>
    <span class="pill">SAVES <strong id="statSaves">0</strong></span>
    <span class="pill">CHARS <strong id="statChars">0</strong></span>
    <span class="pill">WPNS <strong id="statWeapons">0</strong></span>
    <span class="pill">ITEMS <strong id="statItems">0</strong></span>
    <span class="pill">MISSIONS <strong id="statMissions">0</strong></span>
    <span class="pill">FAC <strong id="statFac">0</strong></span>
    <span class="pill">POOLS <strong id="statPools">0</strong></span>
    <button id="btnRefreshAll">Refresh</button>
  </div>
</header>

<div class="layout">
  <!-- LEFT RAIL -->
  <aside class="stack">
    <section class="card">
      <div class="card-hd">
        <span>Player Registry</span>
        <span id="onlineUidBar" class="muted"></span>
      </div>
      <div class="card-bd stack">
        <div class="row-nowrap">
          <input id="newUidInput" class="grow" placeholder="UID (alphanumeric, 1..16)" maxlength="16" />
          <button class="primary" id="btnCreateUid">Load / New</button>
        </div>
        <div class="player-list" id="playerList"></div>
      </div>
    </section>

    <section class="card">
      <div class="card-hd">
        <span>Active Save</span>
        <span class="badge" id="activeUidBadge">NONE</span>
      </div>
      <div class="card-bd">
        <div class="kv-grid" id="playerSummary">
          <div class="kv"><div class="kv-k">Role</div><div class="kv-v" id="sumRole">-</div></div>
          <div class="kv"><div class="kv-k">Adv / World Lv</div><div class="kv-v" id="sumLv">-</div></div>
          <div class="kv"><div class="kv-k">Stamina</div><div class="kv-v" id="sumStamina">-</div></div>
          <div class="kv"><div class="kv-k">Scene ID</div><div class="kv-v" id="sumScene">-</div></div>
          <div class="kv"><div class="kv-k">Diamond</div><div class="kv-v" id="sumDiamond">-</div></div>
          <div class="kv"><div class="kv-k">Gold</div><div class="kv-v" id="sumGold">-</div></div>
          <div class="kv"><div class="kv-k">Chars / Wpns</div><div class="kv-v" id="sumRoster">-</div></div>
          <div class="kv"><div class="kv-k">Factory Tech</div><div class="kv-v" id="sumFactory">-</div></div>
        </div>
      </div>
    </section>

    <section class="card">
      <div class="card-hd">
        <span>Catalog Search</span>
        <span class="muted">click to insert</span>
      </div>
      <div class="card-bd stack">
        <div class="row-nowrap">
          <input id="catalogQuery" class="grow" placeholder="Search char / weapon / item / mission / fac / tp..." />
          <button id="btnSearchCatalog">Find</button>
        </div>
        <div class="catalog-list" id="catalogResults">
          <div class="catalog-item"><span class="muted">Type a query or click Find...</span></div>
        </div>
      </div>
    </section>
  </aside>

  <!-- MAIN WORKSPACE -->
  <main class="card">
    <nav class="tabs">
      <button class="tab active" data-tab="gm">GM Console</button>
      <button class="tab" data-tab="roster">Roster &amp; Weapons</button>
      <button class="tab" data-tab="box">Box Import &amp; Save I/O</button>
      <button class="tab" data-tab="gacha">Gacha Config</button>
    </nav>

    <!-- TAB 1: GM CONSOLE -->
    <section class="tab-pane active" id="pane-gm">
      <div class="preset-grid">
        <button class="primary" data-gm="preset endgame">Preset: Endgame (Lv60/WL7/全解锁)</button>
        <button data-gm="preset story">Preset: Story (主线开荒)</button>
        <button data-gm="unlock all">解锁全图与工业核心</button>
        <button data-gm="char max all">Max All Chars</button>
        <button data-gm="weapon max all">Max All Weapons</button>
        <button data-gm="factory unlockall">Unlock All Factory Tech</button>
        <button data-gm="gacha reload">Reload GachaConfig</button>
        <button data-gm="money item_diamond +100000">+100k Diamond</button>
        <button data-gm="stamina 200">Full Stamina</button>
        <button data-gm="status">Status</button>
        <button data-gm="help">Help</button>
      </div>

      <div class="prog-bar">
        <div class="prog-group">
          <label for="progAdvLv">权限等阶 (1-60)</label>
          <input id="progAdvLv" type="number" min="1" max="60" value="60" style="width:64px;" />
          <button class="sm" id="btnSetAdvLv">Set AdvLv</button>
        </div>
        <div class="prog-group">
          <label for="progWorldLv">探索等级 (1-7)</label>
          <input id="progWorldLv" type="number" min="1" max="7" value="7" style="width:56px;" />
          <button class="sm" id="btnSetWorldLv">Set WorldLv</button>
        </div>
        <div class="prog-group grow">
          <label for="progMissionId">任务 ID</label>
          <input id="progMissionId" placeholder="e.g. e1m1 / e12m6d7" style="min-width:130px;flex:1 1 130px;" />
          <button class="sm" id="btnMissionAccept">接取</button>
          <button class="sm" id="btnMissionComplete">完成</button>
          <button class="sm" id="btnMissionTrack">追踪</button>
        </div>
      </div>

      <div class="sandbox-bar" id="sandboxBar">
        <div class="prog-group">
          <label for="sandboxStatMult">Stat Mult (0.1–100x)</label>
          <input id="sandboxStatMult" type="number" min="0.1" max="100" step="0.1" value="1" style="width:74px;" />
          <button class="sm" id="btnApplyStatMult">Apply</button>
        </div>
        <div class="prog-group">
          <label for="sandboxMonsterLv">Monster Lv (0=Auto)</label>
          <input id="sandboxMonsterLv" type="number" min="0" max="200" step="1" value="0" style="width:68px;" />
          <button class="sm" id="btnApplyMonsterLv">Apply</button>
        </div>
        <span class="sandbox-divider"></span>
        <button class="sm" data-gm="battle revive">Revive Team</button>
        <button class="sm" data-gm="battle clearmonsters">Clear Scene Monsters</button>
        <button class="sm" data-gm="doodad refill">Refill All 358 Mines</button>
        <button class="sm primary" data-gm="supply all">Supply All Mats</button>
        <button class="sm" data-gm="mission completecurrent">Complete Active Missions</button>
      </div>

      <div class="active-missions-box" id="activeMissionsPanel">
        <div class="active-missions-hd">
          <span>Active Missions (Processing) <span class="badge warn" id="activeMissionCount">0</span></span>
          <span class="muted" id="activeMissionTrackLabel">Track: -</span>
        </div>
        <div class="active-missions-list" id="activeMissionList">
          <div class="mission-row"><span class="muted">Select a player to inspect active missions...</span></div>
        </div>
      </div>

      <div class="terminal" id="gmTerminal"></div>

      <div class="row-nowrap" style="margin-top:10px;">
        <input id="gmCommandInput" class="grow" placeholder="Enter GM command (e.g. give item_diamond 100000, char max all, tp map01_lv001)..." />
        <button class="primary" id="btnRunGm">Execute</button>
        <button id="btnClearLog">Clear</button>
      </div>
    </section>

    <!-- TAB 2: ROSTER & WEAPONS -->
    <section class="tab-pane" id="pane-roster">
      <div class="stack">
        <div class="row">
          <input id="addCharId" placeholder="charId (e.g. chr_0026_lastrite)" style="min-width:210px;" />
          <input id="addCharLv" type="number" min="1" max="90" value="90" style="width:74px;" title="Level" />
          <input id="addCharPot" type="number" min="0" max="5" value="5" style="width:70px;" title="Potential" />
          <button class="primary" id="btnAddChar">Add / Update Char</button>
          <button data-gm="char max all">Max All Chars</button>
        </div>

        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>ObjId</th>
                <th>Char ID</th>
                <th>Lv</th>
                <th>Break</th>
                <th>Pot</th>
                <th>Weapon Inst</th>
                <th>Quick Actions</th>
              </tr>
            </thead>
            <tbody id="charTableBody"></tbody>
          </table>
        </div>

        <div class="row" style="margin-top:6px;">
          <input id="addWpnId" placeholder="weaponId (e.g. wpn_claym_0013)" style="min-width:210px;" />
          <input id="addWpnLv" type="number" min="1" max="90" value="90" style="width:74px;" title="Level" />
          <input id="addWpnBrk" type="number" min="0" max="4" value="4" style="width:70px;" title="Break" />
          <input id="addWpnRef" type="number" min="0" max="5" value="5" style="width:70px;" title="Refine" />
          <button class="primary" id="btnAddWpn">Add Weapon</button>
          <button data-gm="weapon max all">Max All Weapons</button>
        </div>

        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>InstId</th>
                <th>Weapon ID</th>
                <th>Lv</th>
                <th>Break</th>
                <th>Refine</th>
                <th>Equipped By</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody id="weaponTableBody"></tbody>
          </table>
        </div>
      </div>
    </section>

    <!-- TAB 3: BOX IMPORT & SAVE I/O -->
    <section class="tab-pane" id="pane-box">
      <div class="stack">
        <div class="row">
          <button id="btnLoadBox">Export Current Box</button>
          <button id="btnLoadExampleBox">Load Example Box</button>
          <button class="primary" id="btnImportBox">Import Box JSON</button>
          <span class="grow"></span>
          <button id="btnDownloadSave">Download Full Save (.json)</button>
          <span style="display:inline-flex;align-items:center;">
            <input type="file" id="uploadSaveFile" accept=".json,application/json" style="display:none;" />
            <button type="button" id="btnUploadSave">Import Full Save (.json)</button>
          </span>
        </div>
        <textarea id="boxJsonEditor" rows="18" spellcheck="false" placeholder="Paste offline Box JSON here..."></textarea>
        <div class="notice" id="boxNotice" style="display:none;"></div>
      </div>
    </section>

    <!-- TAB 4: GACHA CONFIG -->
    <section class="tab-pane" id="pane-gacha">
      <div class="stack">
        <div class="row">
          <label class="toggle"><input type="checkbox" id="gcEnabled" /> enabled</label>
          <label class="toggle"><input type="checkbox" id="gcUnlockAll" /> unlock_all_chars</label>
          <span class="grow"></span>
          <button id="btnReloadGachaDisk">Reload From Disk</button>
          <button class="primary" id="btnSaveGacha">Save &amp; Hot-Reload</button>
        </div>

        <div class="rates-grid">
          <div class="card">
            <div class="card-hd"><span>Character Rates (per 10000)</span></div>
            <div class="card-bd">
              <div class="field"><label>star6_base_rate</label><input type="number" id="cr6Base" /></div>
              <div class="field"><label>star5_base_rate</label><input type="number" id="cr5Base" /></div>
              <div class="field"><label>star6_hard_pity</label><input type="number" id="cr6Hard" /></div>
              <div class="field"><label>star6_soft_pity_start</label><input type="number" id="cr6SoftStart" /></div>
              <div class="field"><label>star6_soft_pity_step</label><input type="number" id="cr6SoftStep" /></div>
              <div class="field"><label>featured_hard_guarantee</label><input type="number" id="crFeatHard" /></div>
            </div>
          </div>

          <div class="card">
            <div class="card-hd"><span>Weapon Rates (per 10000)</span></div>
            <div class="card-bd">
              <div class="field"><label>star6_base_rate</label><input type="number" id="wr6Base" /></div>
              <div class="field"><label>star5_base_rate</label><input type="number" id="wr5Base" /></div>
              <div class="field"><label>star6_hard_pity</label><input type="number" id="wr6Hard" /></div>
              <div class="field"><label>star6_soft_pity_start</label><input type="number" id="wr6SoftStart" /></div>
              <div class="field"><label>star6_soft_pity_step</label><input type="number" id="wr6SoftStep" /></div>
              <div class="field"><label>featured_hard_guarantee</label><input type="number" id="wrFeatHard" /></div>
            </div>
          </div>
        </div>
        <div class="notice" id="gachaNotice" style="display:none;"></div>
      </div>
    </section>
  </main>

  <!-- FULL-WIDTH WORLD EXPLORER & COORDINATE BOOKMARKS -->
  <section class="card full-width" id="worldExplorerCard">
    <div class="card-hd">
      <span>World Explorer &amp; Coordinate Bookmarks</span>
      <span class="muted" id="worldResultCount">Ready</span>
    </div>
    <div class="card-bd stack">
      <div>
        <div class="bm-bar">
          <span class="pos-pill" id="curPosDisplay">POS: -</span>
          <input id="bookmarkNameInput" placeholder="Bookmark name (e.g. rare_mine_1)" maxlength="64" style="min-width:190px;" />
          <button class="primary sm" id="btnSaveBookmark">Save Current Pos</button>
          <span class="muted grow" id="bookmarkStatusMsg"></span>
        </div>
        <div class="bm-chips" id="bookmarkChips">
          <span class="muted">No saved bookmarks yet.</span>
        </div>
      </div>

      <div class="row">
        <select id="worldEntityType" aria-label="Entity Category">
          <option value="teleport">Teleports</option>
          <option value="doodad">Rare Mines &amp; Plants</option>
          <option value="level">Levels</option>
          <option value="dungeon">Dungeons</option>
          <option value="enemy">Enemies</option>
          <option value="mark">Map Marks</option>
        </select>
        <input id="worldLevelFilter" placeholder="Level filter (optional, e.g. map01_lv001 or 101)" style="width:230px;" />
        <input id="worldSearchQuery" class="grow" placeholder="Search ID / scene / name / mark template..." />
        <button class="primary" id="btnSearchWorld">Search</button>
      </div>

      <div class="world-table-wrap">
        <table>
          <thead>
            <tr>
              <th style="width:96px;">Type</th>
              <th>ID / Name</th>
              <th>Scene / Level</th>
              <th>Coordinates / Info</th>
              <th style="width:155px;">Action</th>
            </tr>
          </thead>
          <tbody id="worldResultsBody">
            <tr><td colspan="5" class="muted">Click Search to browse teleports, rare mines/plants, levels, dungeons, enemies, or map marks...</td></tr>
          </tbody>
        </table>
      </div>
      <div class="notice" id="worldNotice" style="display:none;margin-top:0;"></div>
    </div>
  </section>

  <!-- MAIL SENDER & UNHANDLED PACKETS -->
  <div class="full-width diag-grid">
    <section class="card" id="mailSenderCard">
      <div class="card-hd">
        <span>Custom Mail Sender</span>
        <span class="badge" id="mailTargetBadge">UID: -</span>
      </div>
      <div class="card-bd stack">
        <div class="row-nowrap">
          <input id="mailTitle" class="grow" placeholder="Mail title (e.g. Compensation)" maxlength="120" />
          <input id="mailSender" value="Endfield CS" placeholder="Sender" style="width:150px;" maxlength="64" />
        </div>
        <textarea id="mailContent" rows="2" placeholder="Mail content / message body..."></textarea>
        <div class="row">
          <input id="mailAttachItemId" class="grow" placeholder="Attachment itemId (optional, e.g. item_diamond)" style="min-width:190px;" />
          <input id="mailAttachCount" type="number" min="1" value="1000" style="width:100px;" title="Attachment count" />
          <button class="primary sm" id="btnSendMail">Send Mail</button>
        </div>
        <div class="notice" id="mailNotice" style="display:none;margin-top:0;"></div>
      </div>
    </section>

    <section class="card" id="unhandledPacketsCard">
      <div class="card-hd">
        <span>Unhandled CS Packets Telemetry</span>
        <div class="row-nowrap" style="gap:6px;">
          <span class="badge warn" id="unhandledSummaryBadge">0 / 0</span>
          <button class="sm" id="btnRefreshUnhandled">Refresh</button>
          <button class="sm danger" id="btnClearUnhandled">Clear</button>
        </div>
      </div>
      <div class="card-bd stack">
        <div class="table-wrap" style="max-height:220px;">
          <table>
            <thead>
              <tr>
                <th style="width:68px;">Count</th>
                <th>Msg Name</th>
                <th style="width:74px;">Msg ID</th>
                <th style="width:86px;">Last Bytes</th>
                <th style="width:96px;">Last UID</th>
              </tr>
            </thead>
            <tbody id="unhandledTableBody">
              <tr><td colspan="5" class="muted">No unhandled CS packets recorded.</td></tr>
            </tbody>
          </table>
        </div>
        <div class="notice" id="unhandledNotice" style="display:none;margin-top:0;"></div>
      </div>
    </section>
  </div>
</div>

<script>
(() => {
  const state = {
    uid: '',
    players: [],
    currentSave: null,
    status: null,
    charNumToStr: {},
    itemNumToStr: {},
    levelNumToStr: {},
    levelStrSet: {},
    bookmarks: [],
    worldRows: [],
    cmdHistory: [],
    cmdHistIdx: -1
  };

  const $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;' }[c]));
  const fmtNum = v => Number.isFinite(Number(v)) ? Number(v).toFixed(1) : '0.0';

  async function api(url, opts) {
    const res = await fetch(url, opts);
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = { raw: text }; }
    if (!res.ok) {
      const msg = (data && (data.error || data.output || data.message)) || ('HTTP ' + res.status);
      throw new Error(msg);
    }
    return data;
  }

  function appendLog(cmd, ok, output) {
    const term = $('gmTerminal');
    const ts = new Date().toLocaleTimeString();
    const div = document.createElement('div');
    div.className = 'log-entry';
    div.innerHTML =
      '<div><span class="log-ts">[' + esc(ts) + ']</span><span class="log-cmd">' + esc(state.uid || 'SYS') + ' &gt; ' + esc(cmd) + '</span></div>' +
      '<div class="' + (ok ? 'log-ok' : 'log-err') + '">' + esc(output) + '</div>';
    term.appendChild(div);
    term.scrollTop = term.scrollHeight;
  }

  function showNotice(elId, ok, text) {
    const el = $(elId);
    el.style.display = 'block';
    el.className = 'notice ' + (ok ? 'ok' : 'err');
    el.textContent = text;
  }

  async function refreshStatus() {
    const st = await api('/api/admin/status');
    state.status = st;
    $('hdrServerName').textContent = (st.serverName || 'ENDFIELD') + ' // GM CONSOLE';
    $('hdrVersion').textContent = st.version ? ('v' + st.version) : 'v--';
    if (st.resVersion || st.region) {
      $('hdrVersion').title = [st.region, st.resVersion].filter(Boolean).join(' // ');
    }
    $('statOnline').textContent = st.onlineCount ?? 0;
    $('statSaves').textContent = st.savedPlayerCount ?? 0;
    $('statChars').textContent = st.tables?.characters ?? 0;
    $('statWeapons').textContent = st.tables?.weapons ?? 0;
    $('statItems').textContent = st.tables?.items ?? 0;
    $('statMissions').textContent = st.tables?.missions ?? 0;
    $('statFac').textContent = st.tables?.factoryBuildings ?? 0;
    $('statPools').textContent = st.tables?.gachaPools ?? 0;
    $('onlineUidBar').textContent = (st.onlineUids && st.onlineUids.length) ? ('ON: ' + st.onlineUids.join(', ')) : 'no active sessions';

    const gc = st.gachaConfig || {};
    $('gcEnabled').checked = !!gc.enabled;
    $('gcUnlockAll').checked = !!gc.unlock_all_chars;
    const cr = gc.char_rates || {};
    $('cr6Base').value = cr.star6_base_rate ?? 80;
    $('cr5Base').value = cr.star5_base_rate ?? 800;
    $('cr6Hard').value = cr.star6_hard_pity ?? 80;
    $('cr6SoftStart').value = cr.star6_soft_pity_start ?? 65;
    $('cr6SoftStep').value = cr.star6_soft_pity_step ?? 500;
    $('crFeatHard').value = cr.featured_hard_guarantee ?? 120;
    const wr = gc.weapon_rates || {};
    $('wr6Base').value = wr.star6_base_rate ?? 400;
    $('wr5Base').value = wr.star5_base_rate ?? 1500;
    $('wr6Hard').value = wr.star6_hard_pity ?? 40;
    $('wr6SoftStart').value = wr.star6_soft_pity_start ?? 40;
    $('wr6SoftStep').value = wr.star6_soft_pity_step ?? 0;
    $('wrFeatHard').value = wr.featured_hard_guarantee ?? 80;
  }

  async function loadBaseCatalog() {
    const [cat, lvData] = await Promise.all([
      api('/api/admin/catalog?limit=50'),
      api('/api/admin/world/entities?type=level&limit=200').catch(() => null)
    ]);
    for (const c of (cat.characters || [])) state.charNumToStr[c.numId] = c.id;
    for (const w of (cat.weapons || [])) state.itemNumToStr[w.numId] = w.id;
    for (const lv of ((lvData && lvData.levels) || cat.levels || [])) {
      if (lv.numId) state.levelNumToStr[lv.numId] = lv.id;
      if (lv.id) state.levelStrSet[lv.id] = true;
    }
    renderCatalogList(cat);
  }

  async function searchCatalog() {
    const q = $('catalogQuery').value.trim();
    const cat = await api('/api/admin/catalog?q=' + encodeURIComponent(q) + '&limit=60');
    renderCatalogList(cat);
  }

  function renderCatalogList(cat) {
    const box = $('catalogResults');
    const rows = [];
    for (const c of (cat.characters || []).slice(0, 20)) rows.push({ kind: 'CHAR', id: c.id, info: c.rarity + '* / wpnType ' + c.weaponType });
    for (const w of (cat.weapons || []).slice(0, 20)) rows.push({ kind: 'WPN', id: w.id, info: w.rarity + '* ' + (w.engName || '') });
    for (const it of (cat.items || []).slice(0, 20)) rows.push({ kind: 'ITEM', id: it.id, info: it.name || ('type ' + it.type) });
    for (const m of (cat.missions || []).slice(0, 15)) rows.push({ kind: 'MSN', id: m.id, info: 'type ' + m.missionType + (m.levelId ? (' · ' + m.levelId) : '') });
    for (const fb of (cat.factoryBuildings || []).slice(0, 15)) rows.push({ kind: 'FAC', id: fb.id, info: fb.name || ('type ' + fb.type) });
    for (const tp of (cat.teleports || []).slice(0, 15)) rows.push({ kind: 'TP', id: tp.id, info: tp.sceneId });
    for (const lv of (cat.levels || []).slice(0, 15)) rows.push({ kind: 'LVL', id: lv.id, info: '#' + lv.numId });

    if (!rows.length) {
      box.innerHTML = '<div class="catalog-item"><span class="muted">No matches</span></div>';
      return;
    }
    box.innerHTML = rows.map(r =>
      '<div class="catalog-item" data-id="' + esc(r.id) + '" data-kind="' + esc(r.kind) + '">' +
        '<span><span class="badge">' + esc(r.kind) + '</span> ' + esc(r.id) + '</span>' +
        '<span class="muted">' + esc(r.info) + '</span>' +
      '</div>'
    ).join('');
  }

  async function refreshPlayers() {
    const data = await api('/api/admin/players');
    state.players = data.players || [];
    renderPlayers();
    if (!state.uid && state.players.length > 0) {
      await selectPlayer(state.players[0].uid);
    } else if (state.uid) {
      await loadPlayerSave(state.uid);
    }
  }

  function renderPlayers() {
    const list = $('playerList');
    if (!state.players.length) {
      list.innerHTML = '<div class="player-item"><span class="muted">No players yet — create a UID above</span></div>';
      return;
    }
    list.innerHTML = state.players.map(p => {
      const active = p.uid === state.uid ? ' active' : '';
      return '<div class="player-item' + active + '" data-uid="' + esc(p.uid) + '">' +
        '<div><span class="dot ' + (p.online ? 'online' : '') + '"></span> <strong>' + esc(p.uid) + '</strong> <span class="player-meta">' + esc(p.roleName) + '</span></div>' +
        '<div class="player-meta">Lv' + esc(p.level) + ' · ' + esc(p.charCount) + 'C/' + esc(p.weaponCount) + 'W</div>' +
      '</div>';
    }).join('');
  }

  async function selectPlayer(uid) {
    state.uid = uid;
    $('activeUidBadge').textContent = uid || 'NONE';
    $('mailTargetBadge').textContent = 'UID: ' + (uid || '-');
    renderPlayers();
    await loadPlayerSave(uid);
  }

  async function loadPlayerSave(uid) {
    if (!uid) return;
    const [save, bmRes] = await Promise.all([
      api('/api/admin/players/' + encodeURIComponent(uid)),
      api('/api/admin/players/' + encodeURIComponent(uid) + '/bookmarks').catch(() => null)
    ]);
    state.currentSave = save;
    const sb = save.sandbox || save.Sandbox || {};
    state.bookmarks = (bmRes && Array.isArray(bmRes.bookmarks))
      ? bmRes.bookmarks
      : (sb.bookmarks || sb.Bookmarks || []);
    renderPlayerSummary(save);
    renderActiveMissions(save);
    renderBookmarks();
    renderRosterTables(save);
  }

  function renderPlayerSummary(s) {
    $('sumRole').textContent = s.base?.roleName ?? '-';
    $('sumLv').textContent = 'Lv ' + (s.adventure?.level ?? 1) + ' / W' + (s.adventure?.worldLevel ?? 1) + (s.preset ? ' (' + s.preset + ')' : '');
    $('sumStamina').textContent = (s.adventure?.curStamina ?? 0) + ' / ' + (s.adventure?.maxStamina ?? 200);
    $('sumScene').textContent = '#' + (s.scene?.levelId ?? 0);
    $('sumDiamond').textContent = (s.wallet?.item_diamond ?? 0).toLocaleString();
    $('sumGold').textContent = (s.wallet?.item_gold ?? 0).toLocaleString();
    $('sumRoster').textContent = (s.charBag?.chars?.length ?? 0) + ' / ' + (s.itemBag?.weapons?.length ?? 0);
    $('sumFactory').textContent = (s.factory?.unlockedTechNodes?.length ?? 0) + 'N / ' + (s.factory?.unlockedFormulas?.length ?? 0) + 'F';
    if (s.adventure?.level) $('progAdvLv').value = s.adventure.level;
    if (s.adventure?.worldLevel) $('progWorldLv').value = s.adventure.worldLevel;

    const sb = s.sandbox || s.Sandbox || {};
    const mult = Number(sb.charStatMultiplier ?? sb.CharStatMultiplier);
    const mlv = Number(sb.monsterLevelOverride ?? sb.MonsterLevelOverride);
    $('sandboxStatMult').value = (Number.isFinite(mult) && mult > 0) ? mult : 1;
    $('sandboxMonsterLv').value = Number.isFinite(mlv) ? Math.max(0, Math.round(mlv)) : 0;

    const lvId = s.scene?.levelId ?? 0;
    const sceneName = state.levelNumToStr[lvId] || ('#' + lvId);
    const pos = Array.isArray(s.scene?.position) ? s.scene.position : [0, 0, 0];
    $('curPosDisplay').textContent = 'POS: ' + sceneName + ' (#' + lvId + ') @ (' + fmtNum(pos[0]) + ', ' + fmtNum(pos[1]) + ', ' + fmtNum(pos[2]) + ')';
  }

  function renderActiveMissions(s) {
    const listEl = $('activeMissionList');
    const trackId = s.mission?.trackMissionId || '';
    const curMainId = s.mission?.curMainMissionId || '';
    const missionMap = s.mission?.missions || {};
    const active = [];
    for (const [k, rec] of Object.entries(missionMap)) {
      if (!rec) continue;
      if (Number(rec.state) === 2) {
        active.push({
          id: rec.missionId || k,
          isPaused: !!rec.isPaused
        });
      }
    }
    active.sort((a, b) => {
      if (a.id === trackId && b.id !== trackId) return -1;
      if (b.id === trackId && a.id !== trackId) return 1;
      if (a.id === curMainId && b.id !== curMainId) return -1;
      if (b.id === curMainId && a.id !== curMainId) return 1;
      return a.id.localeCompare(b.id);
    });

    $('activeMissionCount').textContent = String(active.length);
    $('activeMissionTrackLabel').textContent = 'Track: ' + (trackId || '-');

    if (!active.length) {
      listEl.innerHTML = '<div class="mission-row"><span class="muted">No active (state=2) missions.</span></div>';
      return;
    }

    listEl.innerHTML = active.map(m => {
      const badges = [];
      if (m.id === trackId) badges.push('<span class="badge warn">TRACKED</span>');
      if (m.id === curMainId) badges.push('<span class="badge ok">MAIN</span>');
      if (m.isPaused) badges.push('<span class="badge">PAUSED</span>');
      return '<div class="mission-row">' +
        '<span><strong>' + esc(m.id) + '</strong> ' + badges.join(' ') + '</span>' +
        '<span class="row" style="gap:4px;">' +
          '<button class="sm" data-gm="mission track ' + esc(m.id) + '">Track</button>' +
          '<button class="sm" data-gm="mission skip ' + esc(m.id) + '">Skip/Complete</button>' +
        '</span>' +
      '</div>';
    }).join('');
  }

  function renderBookmarks() {
    const box = $('bookmarkChips');
    const list = state.bookmarks || [];
    if (!list.length) {
      box.innerHTML = '<span class="muted">No saved bookmarks yet — enter a name and click Save Current Pos.</span>';
      return;
    }
    box.innerHTML = list.map((bm, idx) => {
      const name = bm.name ?? bm.Name ?? '';
      const levelId = bm.levelId ?? bm.LevelId ?? 0;
      const sceneId = bm.sceneId ?? bm.SceneId ?? state.levelNumToStr[levelId] ?? ('#' + levelId);
      const x = bm.x ?? bm.X ?? 0;
      const y = bm.y ?? bm.Y ?? 0;
      const z = bm.z ?? bm.Z ?? 0;
      const coordText = sceneId + ' (' + fmtNum(x) + ', ' + fmtNum(y) + ', ' + fmtNum(z) + ')';
      return '<span class="bm-chip" title="' + esc(coordText) + '">' +
        '<span class="bm-name">' + esc(name) + '</span>' +
        '<span class="bm-coords">' + esc(coordText) + '</span>' +
        '<button class="sm" data-bm-tp="' + idx + '">TP</button>' +
        '<button class="sm danger" data-bm-del="' + idx + '" title="Delete bookmark">&times;</button>' +
      '</span>';
    }).join('');
  }

  async function teleportPlayer(payload, label) {
    if (!state.uid) {
      showNotice('worldNotice', false, 'Select or create a player UID first.');
      appendLog('teleport', false, 'Select or create a player UID first.');
      return;
    }
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/teleport', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });
      const msg = res.message || ('Teleported to ' + (label || 'target'));
      showNotice('worldNotice', true, msg);
      appendLog('tp ' + (label || JSON.stringify(payload)), true, msg);
      await Promise.all([refreshStatus(), refreshPlayers()]);
    } catch (e) {
      showNotice('worldNotice', false, 'Teleport failed: ' + e.message);
      appendLog('tp ' + (label || ''), false, e.message);
    }
  }

  async function saveCurrentBookmark() {
    if (!state.uid) {
      showNotice('worldNotice', false, 'Select or create a player UID first.');
      return;
    }
    const name = $('bookmarkNameInput').value.trim();
    if (!name) {
      showNotice('worldNotice', false, 'Enter a bookmark name first.');
      $('bookmarkNameInput').focus();
      return;
    }
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/bookmarks', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ name })
      });
      state.bookmarks = res.bookmarks || [];
      $('bookmarkNameInput').value = '';
      renderBookmarks();
      const bm = res.bookmark || {};
      const msg = 'Saved bookmark "' + name + '" @ ' + (bm.sceneId || ('#' + (bm.levelId ?? 0))) + ' (' + fmtNum(bm.x) + ', ' + fmtNum(bm.y) + ', ' + fmtNum(bm.z) + ')';
      $('bookmarkStatusMsg').textContent = msg;
      showNotice('worldNotice', true, msg);
      appendLog('bookmark save ' + name, true, msg);
    } catch (e) {
      showNotice('worldNotice', false, 'Save bookmark failed: ' + e.message);
      appendLog('bookmark save ' + name, false, e.message);
    }
  }

  async function deleteBookmark(idx) {
    if (!state.uid) return;
    const bm = state.bookmarks[idx];
    if (!bm) return;
    const name = bm.name ?? bm.Name ?? '';
    if (!name) return;
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/bookmarks/' + encodeURIComponent(name), {
        method: 'DELETE'
      });
      state.bookmarks = res.bookmarks || [];
      renderBookmarks();
      const msg = res.removed ? ('Deleted bookmark "' + name + '".') : ('Bookmark "' + name + '" not found.');
      $('bookmarkStatusMsg').textContent = msg;
      showNotice('worldNotice', true, msg);
      appendLog('bookmark del ' + name, true, msg);
    } catch (e) {
      showNotice('worldNotice', false, 'Delete bookmark failed: ' + e.message);
      appendLog('bookmark del ' + name, false, e.message);
    }
  }

  async function searchWorldEntities() {
    const type = $('worldEntityType').value || 'teleport';
    const q = $('worldSearchQuery').value.trim();
    const lv = $('worldLevelFilter').value.trim();
    const qs = new URLSearchParams();
    qs.set('type', type);
    if (q) qs.set('q', q);
    if (lv) qs.set('level', lv);
    qs.set('limit', '80');

    try {
      const data = await api('/api/admin/world/entities?' + qs.toString());
      renderWorldEntities(type, data);
    } catch (e) {
      showNotice('worldNotice', false, 'World query failed: ' + e.message);
    }
  }

  function renderWorldEntities(type, data) {
    const tbody = $('worldResultsBody');
    const rows = [];

    if (type === 'teleport') {
      for (const t of (data.teleports || [])) {
        rows.push({
          badge: 'TP',
          badgeClass: 'info',
          title: t.id,
          scene: (t.sceneId || '-') + (t.levelNumId ? ' (#' + t.levelNumId + ')' : ''),
          info: '(' + fmtNum(t.x) + ', ' + fmtNum(t.y) + ', ' + fmtNum(t.z) + ')',
          tpPayload: { tpPosId: t.id },
          tpLabel: t.id
        });
      }
    } else if (type === 'doodad') {
      for (const d of (data.doodads || [])) {
        const isRareMine = d.doodadGroupType === 3;
        const isRarePlant = d.doodadGroupType === 2;
        const badge = isRareMine ? 'RARE MINE' : (isRarePlant ? 'RARE PLANT' : 'MINE');
        const badgeClass = isRareMine ? 'warn' : (isRarePlant ? 'ok' : '');
        const title = d.mapMarkInstId ? (d.mapMarkInstId + ' [#' + d.groupId + ']') : ('#' + d.groupId);
        const tpPayload = d.hasPos
          ? { levelNumId: d.sceneNumId || undefined, levelId: d.sceneId || undefined, x: d.x, y: d.y, z: d.z }
          : (d.sceneNumId ? { levelNumId: d.sceneNumId, levelId: d.sceneId || undefined } : null);
        rows.push({
          badge,
          badgeClass,
          title,
          scene: (d.sceneId || '-') + (d.sceneNumId ? ' (#' + d.sceneNumId + ')' : ''),
          info: d.hasPos ? ('(' + fmtNum(d.x) + ', ' + fmtNum(d.y) + ', ' + fmtNum(d.z) + ')') : 'no map coords',
          tpPayload,
          tpLabel: d.mapMarkInstId || String(d.groupId),
          tpBtnText: d.hasPos ? 'TP' : 'TP Scene'
        });
      }
    } else if (type === 'level') {
      for (const l of (data.levels || [])) {
        rows.push({
          badge: 'LEVEL',
          badgeClass: 'info',
          title: l.id,
          scene: '#' + l.numId + (l.domain ? ' · ' + l.domain : ''),
          info: '(' + fmtNum(l.x) + ', ' + fmtNum(l.y) + ', ' + fmtNum(l.z) + ')',
          tpPayload: { levelNumId: l.numId, levelId: l.id, x: l.x, y: l.y, z: l.z },
          tpLabel: l.id
        });
      }
    } else if (type === 'dungeon') {
      for (const dg of (data.dungeons || [])) {
        const canTp = !!(dg.levelId && state.levelStrSet[dg.levelId]);
        rows.push({
          badge: 'DUNGEON',
          badgeClass: 'warn',
          title: dg.id + (dg.name ? (' — ' + dg.name) : ''),
          scene: (dg.levelId || '-') + (dg.category ? (' · ' + dg.category) : ''),
          info: 'Rec Lv' + (dg.recommendLv ?? 0) + ' · AP ' + (dg.costStamina ?? 0),
          clearDungeonId: dg.id,
          tpPayload: canTp ? { levelId: dg.levelId } : null,
          tpLabel: dg.levelId || dg.id
        });
      }
    } else if (type === 'enemy') {
      for (const e of (data.enemies || [])) {
        rows.push({
          badge: 'ENEMY',
          badgeClass: 'err',
          title: (e.detailId || '-') + ' [#' + e.entityId + ']',
          scene: (e.sceneId || '-') + (e.sceneNumId ? ' (#' + e.sceneNumId + ')' : ''),
          info: '(' + fmtNum(e.x) + ', ' + fmtNum(e.y) + ', ' + fmtNum(e.z) + ')',
          tpPayload: { levelNumId: e.sceneNumId || undefined, levelId: e.sceneId || undefined, x: e.x, y: e.y, z: e.z },
          tpLabel: (e.detailId || 'enemy') + ' #' + e.entityId
        });
      }
    } else if (type === 'mark') {
      for (const m of (data.marks || [])) {
        const fallbackLv = state.currentSave?.scene?.levelId || undefined;
        rows.push({
          badge: 'MARK',
          badgeClass: m.defaultVisible ? 'ok' : '',
          title: (m.templateId || '-') + ' (' + (m.markInstId || '-') + ')',
          scene: m.sceneId ? (m.sceneId + ' (#' + m.sceneNumId + ')') : ('mist ' + (m.mistMap ?? 0)),
          info: '(' + fmtNum(m.x) + ', ' + fmtNum(m.y) + ', ' + fmtNum(m.z) + ')',
          tpPayload: { levelNumId: m.sceneNumId || fallbackLv, levelId: m.sceneId || undefined, x: m.x, y: m.y, z: m.z },
          tpLabel: m.templateId || m.markInstId
        });
      }
    }

    state.worldRows = rows;
    $('worldResultCount').textContent = rows.length + ' result' + (rows.length === 1 ? '' : 's') + ' (' + type + ')';

    if (!rows.length) {
      tbody.innerHTML = '<tr><td colspan="5" class="muted">No matching world entities found.</td></tr>';
      return;
    }

    tbody.innerHTML = rows.map((r, idx) => {
      const actions = [];
      if (r.clearDungeonId) {
        actions.push('<button class="sm primary" data-gm="dungeon clear ' + esc(r.clearDungeonId) + '">Clear Dungeon</button>');
      }
      if (r.tpPayload) {
        actions.push('<button class="sm" data-world-tp="' + idx + '">' + esc(r.tpBtnText || 'TP') + '</button>');
      }
      return '<tr>' +
        '<td><span class="badge ' + esc(r.badgeClass || '') + '">' + esc(r.badge) + '</span></td>' +
        '<td>' + esc(r.title) + '</td>' +
        '<td>' + esc(r.scene) + '</td>' +
        '<td>' + esc(r.info) + '</td>' +
        '<td class="row" style="gap:4px;">' + (actions.join('') || '<span class="muted">-</span>') + '</td>' +
      '</tr>';
    }).join('');
  }

  function renderRosterTables(s) {
    const chars = s.charBag?.chars || [];
    const weapons = s.itemBag?.weapons || [];
    const wpnOwner = {};
    for (const c of chars) {
      if (c.weaponInstId) wpnOwner[c.weaponInstId] = state.charNumToStr[c.templateId] || ('#' + c.templateId);
    }

    $('charTableBody').innerHTML = chars.map(c => {
      const cid = state.charNumToStr[c.templateId] || String(c.templateId);
      return '<tr>' +
        '<td>' + esc(c.objId) + '</td>' +
        '<td>' + esc(cid) + '</td>' +
        '<td>' + esc(c.level) + '</td>' +
        '<td>' + esc(c.talents?.charBreak ?? 0) + '</td>' +
        '<td>' + esc(c.potentialLevel ?? 0) + '</td>' +
        '<td>' + esc(c.weaponInstId || '-') + '</td>' +
        '<td class="row">' +
          '<button class="sm" data-gm="char max ' + esc(cid) + '">Max</button>' +
          '<button class="sm" data-gm="char lv ' + esc(cid) + ' 90">Lv90</button>' +
          '<button class="sm" data-gm="char pot ' + esc(cid) + ' 5">Pot5</button>' +
          '<button class="sm" data-gm="char skill ' + esc(cid) + ' 12">Sk12</button>' +
        '</td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">No characters</td></tr>';

    $('weaponTableBody').innerHTML = weapons.map(w => {
      const wid = state.itemNumToStr[w.templateId] || String(w.templateId);
      return '<tr>' +
        '<td>' + esc(w.instId) + '</td>' +
        '<td>' + esc(wid) + '</td>' +
        '<td>' + esc(w.weaponLv) + '</td>' +
        '<td>' + esc(w.breakthroughLv) + '</td>' +
        '<td>' + esc(w.refineLv) + '</td>' +
        '<td>' + esc(wpnOwner[w.instId] || '-') + '</td>' +
        '<td><button class="sm" data-gm="weapon max ' + esc(w.instId) + '">Max</button></td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">No weapons</td></tr>';
  }

  async function sendCustomMail() {
    if (!state.uid) {
      showNotice('mailNotice', false, 'Select or create a player UID first.');
      return;
    }
    const title = $('mailTitle').value.trim();
    if (!title) {
      showNotice('mailNotice', false, 'Enter a mail title first.');
      $('mailTitle').focus();
      return;
    }
    const content = $('mailContent').value;
    const senderName = $('mailSender').value.trim() || 'Endfield CS';
    const itemId = $('mailAttachItemId').value.trim();
    const count = parseInt($('mailAttachCount').value, 10);
    const attachments = [];
    if (itemId) {
      if (!Number.isFinite(count) || count <= 0) {
        showNotice('mailNotice', false, 'Attachment count must be a positive integer.');
        return;
      }
      attachments.push({ itemId, count });
    }
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/mail', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ title, content, senderName, attachments })
      });
      const mode = res.online ? 'live push' : 'offline queued';
      const attachMsg = attachments.length ? (' + ' + attachments[0].count + 'x ' + attachments[0].itemId) : '';
      const msg = 'Sent mail #' + res.mailId + ' ("' + title + '"' + attachMsg + ') to UID ' + state.uid + ' (' + mode + ').';
      showNotice('mailNotice', true, msg);
      appendLog('mail "' + title + '"' + (itemId ? (' ' + itemId + ' ' + count) : ''), true, msg);
    } catch (e) {
      showNotice('mailNotice', false, 'Send mail failed: ' + e.message);
      appendLog('mail', false, e.message);
    }
  }

  async function refreshUnhandledPackets() {
    try {
      const snap = await api('/api/admin/diagnostics/unhandled-packets');
      const total = snap.totalUnhandledCount ?? 0;
      const unique = snap.uniqueMsgTypes ?? 0;
      const list = snap.byMessage || [];
      $('unhandledSummaryBadge').textContent = total + ' total / ' + unique + ' unique';
      const tbody = $('unhandledTableBody');
      if (!list.length) {
        tbody.innerHTML = '<tr><td colspan="5" class="muted">No unhandled CS packets recorded.</td></tr>';
        return;
      }
      tbody.innerHTML = list.map(row =>
        '<tr>' +
          '<td><strong>' + esc(row.count) + '</strong></td>' +
          '<td>' + esc(row.msgName || '(unknown)') + '</td>' +
          '<td>' + esc(row.msgId) + '</td>' +
          '<td>' + esc(row.lastPayloadBytes) + '</td>' +
          '<td>' + esc(row.lastUid || '-') + '</td>' +
        '</tr>'
      ).join('');
    } catch (e) {
      showNotice('unhandledNotice', false, 'Telemetry query failed: ' + e.message);
    }
  }

  async function clearUnhandledPackets() {
    try {
      await api('/api/admin/diagnostics/unhandled-packets/clear', { method: 'POST' });
      showNotice('unhandledNotice', true, 'Cleared unhandled packet telemetry.');
      await refreshUnhandledPackets();
    } catch (e) {
      showNotice('unhandledNotice', false, 'Clear failed: ' + e.message);
    }
  }

  async function runGm(command) {
    const cmd = (command || '').trim();
    if (!cmd) return;
    if (!state.uid) {
      appendLog(cmd, false, 'Select or create a player UID first.');
      return;
    }
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/gm', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ command: cmd })
      });
      appendLog(cmd, !!res.ok, res.output || '');
      await Promise.all([refreshStatus(), refreshPlayers()]);
    } catch (e) {
      appendLog(cmd, false, e.message);
    }
  }

  // Event bindings
  document.querySelectorAll('.tab').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.tab').forEach(b => b.classList.remove('active'));
      document.querySelectorAll('.tab-pane').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      $('pane-' + btn.dataset.tab).classList.add('active');
    });
  });

  document.body.addEventListener('click', ev => {
    const gmBtn = ev.target.closest('[data-gm]');
    if (gmBtn) {
      runGm(gmBtn.getAttribute('data-gm'));
      return;
    }
    const bmTpBtn = ev.target.closest('[data-bm-tp]');
    if (bmTpBtn) {
      const idx = parseInt(bmTpBtn.getAttribute('data-bm-tp'), 10);
      const bm = state.bookmarks[idx];
      if (bm) {
        teleportPlayer({
          levelNumId: bm.levelId ?? bm.LevelId ?? undefined,
          levelId: bm.sceneId ?? bm.SceneId ?? undefined,
          x: bm.x ?? bm.X ?? 0,
          y: bm.y ?? bm.Y ?? 0,
          z: bm.z ?? bm.Z ?? 0
        }, 'bookmark:' + (bm.name ?? bm.Name ?? ''));
      }
      return;
    }
    const bmDelBtn = ev.target.closest('[data-bm-del]');
    if (bmDelBtn) {
      const idx = parseInt(bmDelBtn.getAttribute('data-bm-del'), 10);
      if (Number.isFinite(idx)) deleteBookmark(idx);
      return;
    }
    const worldTpBtn = ev.target.closest('[data-world-tp]');
    if (worldTpBtn) {
      const idx = parseInt(worldTpBtn.getAttribute('data-world-tp'), 10);
      const row = state.worldRows[idx];
      if (row && row.tpPayload) teleportPlayer(row.tpPayload, row.tpLabel);
      return;
    }
    const pItem = ev.target.closest('.player-item[data-uid]');
    if (pItem) {
      selectPlayer(pItem.getAttribute('data-uid'));
      return;
    }
    const cItem = ev.target.closest('.catalog-item[data-id]');
    if (cItem) {
      const id = cItem.getAttribute('data-id');
      const kind = cItem.getAttribute('data-kind');
      const inp = $('gmCommandInput');
      if (kind === 'CHAR') { $('addCharId').value = id; inp.value = 'char add ' + id + ' 90 5'; }
      else if (kind === 'WPN') { $('addWpnId').value = id; inp.value = 'weapon add ' + id + ' 90 4 5'; }
      else if (kind === 'MSN') { $('progMissionId').value = id; inp.value = 'mission accept ' + id; }
      else if (kind === 'FAC') { inp.value = 'factory item ' + id + ' 10'; }
      else if (kind === 'TP' || kind === 'LVL') { inp.value = 'tp ' + id; }
      else { inp.value = 'give ' + id + ' 100'; }
      inp.focus();
    }
  });

  $('btnRefreshAll').addEventListener('click', async () => {
    try {
      await Promise.all([refreshStatus(), refreshPlayers(), refreshUnhandledPackets()]);
    } catch (e) {
      appendLog('refresh', false, e.message);
    }
  });

  $('btnCreateUid').addEventListener('click', async () => {
    const uid = $('newUidInput').value.trim();
    if (!/^[A-Za-z0-9]{1,16}$/.test(uid)) {
      appendLog('load ' + uid, false, 'UID must be 1..16 ASCII alphanumeric characters.');
      return;
    }
    try {
      await selectPlayer(uid);
      await refreshPlayers();
      $('newUidInput').value = '';
      appendLog('load ' + uid, true, 'Loaded/initialized save for UID ' + uid + '.');
    } catch (e) {
      appendLog('load ' + uid, false, e.message);
    }
  });

  $('btnRunGm').addEventListener('click', () => {
    const inp = $('gmCommandInput');
    const cmd = inp.value.trim();
    if (!cmd) return;
    state.cmdHistory.push(cmd);
    state.cmdHistIdx = state.cmdHistory.length;
    inp.value = '';
    runGm(cmd);
  });

  $('gmCommandInput').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') {
      $('btnRunGm').click();
    } else if (ev.key === 'ArrowUp' && state.cmdHistory.length) {
      ev.preventDefault();
      state.cmdHistIdx = Math.max(0, state.cmdHistIdx - 1);
      ev.target.value = state.cmdHistory[state.cmdHistIdx] || '';
    } else if (ev.key === 'ArrowDown' && state.cmdHistory.length) {
      ev.preventDefault();
      state.cmdHistIdx = Math.min(state.cmdHistory.length, state.cmdHistIdx + 1);
      ev.target.value = state.cmdHistory[state.cmdHistIdx] || '';
    }
  });

  $('btnClearLog').addEventListener('click', () => { $('gmTerminal').innerHTML = ''; });
  $('btnSearchCatalog').addEventListener('click', searchCatalog);
  $('catalogQuery').addEventListener('keydown', ev => { if (ev.key === 'Enter') searchCatalog(); });

  $('btnSetAdvLv').addEventListener('click', () => {
    const lv = parseInt($('progAdvLv').value, 10);
    if (!Number.isFinite(lv)) return;
    runGm('advlv ' + Math.max(1, Math.min(60, lv)));
  });

  $('btnSetWorldLv').addEventListener('click', () => {
    const wl = parseInt($('progWorldLv').value, 10);
    if (!Number.isFinite(wl)) return;
    runGm('worldlv ' + Math.max(1, Math.min(7, wl)));
  });

  $('btnMissionAccept').addEventListener('click', () => {
    const id = $('progMissionId').value.trim();
    if (!id) return;
    runGm('mission accept ' + id);
  });

  $('btnMissionComplete').addEventListener('click', () => {
    const id = $('progMissionId').value.trim();
    if (!id) return;
    runGm('mission complete ' + id);
  });

  $('btnMissionTrack').addEventListener('click', () => {
    const id = $('progMissionId').value.trim();
    if (!id) return;
    runGm('mission track ' + id);
  });

  $('btnApplyStatMult').addEventListener('click', () => {
    const raw = parseFloat($('sandboxStatMult').value);
    if (!Number.isFinite(raw)) return;
    const clamped = Math.max(0.1, Math.min(100, raw));
    $('sandboxStatMult').value = clamped;
    runGm('sandbox mult ' + clamped);
  });

  $('sandboxStatMult').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') $('btnApplyStatMult').click();
  });

  $('btnApplyMonsterLv').addEventListener('click', () => {
    const raw = parseInt($('sandboxMonsterLv').value, 10);
    if (!Number.isFinite(raw)) return;
    const clamped = Math.max(0, Math.min(200, raw));
    $('sandboxMonsterLv').value = clamped;
    runGm('sandbox monsterlv ' + clamped);
  });

  $('sandboxMonsterLv').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') $('btnApplyMonsterLv').click();
  });

  $('btnSaveBookmark').addEventListener('click', saveCurrentBookmark);
  $('bookmarkNameInput').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') saveCurrentBookmark();
  });

  $('btnSearchWorld').addEventListener('click', searchWorldEntities);
  $('worldEntityType').addEventListener('change', searchWorldEntities);
  $('worldSearchQuery').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') searchWorldEntities();
  });
  $('worldLevelFilter').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') searchWorldEntities();
  });

  $('btnAddChar').addEventListener('click', () => {
    const id = $('addCharId').value.trim();
    if (!id) return;
    runGm('char add ' + id + ' ' + ($('addCharLv').value || 1) + ' ' + ($('addCharPot').value || 0));
  });

  $('btnAddWpn').addEventListener('click', () => {
    const id = $('addWpnId').value.trim();
    if (!id) return;
    runGm('weapon add ' + id + ' ' + ($('addWpnLv').value || 1) + ' ' + ($('addWpnBrk').value || 0) + ' ' + ($('addWpnRef').value || 0));
  });

  $('btnLoadBox').addEventListener('click', async () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    try {
      const box = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/box');
      $('boxJsonEditor').value = JSON.stringify(box, null, 2);
      showNotice('boxNotice', true, 'Exported current box for UID ' + state.uid + '.');
    } catch (e) {
      showNotice('boxNotice', false, e.message);
    }
  });

  $('btnLoadExampleBox').addEventListener('click', () => {
    const example = {
      preset: 'endgame',
      roleName: 'Endministrator',
      adventureLevel: 60,
      worldLevel: 7,
      replaceExistingRoster: false,
      characters: [
        { charId: 'chr_0026_lastrite', level: 90, breakStage: 4, potentialLevel: 5, allSkillLevel: 12, weapon: { weaponId: 'wpn_claym_0013', level: 90, breakthroughLv: 4, refineLv: 5, isLocked: true } },
        { charId: 'chr_0040_sweetpie', level: 90, breakStage: 4, potentialLevel: 3, allSkillLevel: 10, weapon: { weaponId: 'wpn_lance_0017', level: 80, breakthroughLv: 3, refineLv: 2, isLocked: true } },
        { charId: 'chr_0036_jsspsi', level: 80, potentialLevel: 2, allSkillLevel: 9, weapon: { weaponId: 'wpn_claym_0018', level: 80, refineLv: 1, isLocked: true } },
        { charId: 'chr_0034_typhoea', level: 80, potentialLevel: 1, allSkillLevel: 9, weapon: { weaponId: 'wpn_funnel_0019', level: 80, refineLv: 1, isLocked: false } }
      ],
      extraWeapons: [
        { weaponId: 'wpn_claym_0003', level: 60, breakthroughLv: 2, refineLv: 5, isLocked: false },
        { weaponId: 'wpn_sword_0007', level: 70, breakthroughLv: 3, refineLv: 3, isLocked: true }
      ],
      teams: [
        { teamIndex: 0, name: 'Alpha Squad', charIds: ['chr_0026_lastrite', 'chr_0040_sweetpie', 'chr_0036_jsspsi', 'chr_0034_typhoea'], leaderCharId: 'chr_0026_lastrite' }
      ],
      wallet: { item_diamond: 500000, item_gold: 2500000 },
      items: { item_expcard_stage1_high: 500, item_weapon_expcard_high: 500 }
    };
    $('boxJsonEditor').value = JSON.stringify(example, null, 2);
    showNotice('boxNotice', true, 'Loaded example box JSON.');
  });

  $('btnImportBox').addEventListener('click', async () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    let payload;
    try {
      payload = JSON.parse($('boxJsonEditor').value);
    } catch (e) {
      return showNotice('boxNotice', false, 'Invalid JSON: ' + e.message);
    }
    try {
      const report = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/import-box', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });
      showNotice('boxNotice', true, JSON.stringify(report, null, 2));
      await refreshPlayers();
    } catch (e) {
      showNotice('boxNotice', false, e.message);
    }
  });

  $('btnDownloadSave').addEventListener('click', () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    window.location.href = '/api/admin/players/' + encodeURIComponent(state.uid) + '/export';
  });

  $('btnUploadSave').addEventListener('click', () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    $('uploadSaveFile').click();
  });

  $('uploadSaveFile').addEventListener('change', async ev => {
    const file = ev.target.files && ev.target.files[0];
    ev.target.value = '';
    if (!file || !state.uid) return;
    try {
      const text = await file.text();
      JSON.parse(text);
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/import', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: text
      });
      showNotice('boxNotice', true, 'Imported full save: ' + JSON.stringify(res));
      await refreshPlayers();
    } catch (e) {
      showNotice('boxNotice', false, 'Save import failed: ' + e.message);
    }
  });

  $('btnSaveGacha').addEventListener('click', async () => {
    const cur = state.status?.gachaConfig || {};
    const cr = Object.assign({}, cur.char_rates || {}, {
      star6_base_rate: Number($('cr6Base').value),
      star5_base_rate: Number($('cr5Base').value),
      star6_hard_pity: Number($('cr6Hard').value),
      star6_soft_pity_start: Number($('cr6SoftStart').value),
      star6_soft_pity_step: Number($('cr6SoftStep').value),
      featured_hard_guarantee: Number($('crFeatHard').value)
    });
    const wr = Object.assign({}, cur.weapon_rates || {}, {
      star6_base_rate: Number($('wr6Base').value),
      star5_base_rate: Number($('wr5Base').value),
      star6_hard_pity: Number($('wr6Hard').value),
      star6_soft_pity_start: Number($('wr6SoftStart').value),
      star6_soft_pity_step: Number($('wr6SoftStep').value),
      featured_hard_guarantee: Number($('wrFeatHard').value)
    });
    try {
      const res = await api('/api/admin/gacha-config', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          enabled: $('gcEnabled').checked,
          unlock_all_chars: $('gcUnlockAll').checked,
          char_rates: cr,
          weapon_rates: wr
        })
      });
      showNotice('gachaNotice', true, 'Saved & hot-reloaded GachaConfig.json (enabled=' + res.enabled + ', unlock_all_chars=' + res.unlock_all_chars + ', pools=' + res.pool_count + ').');
      await refreshStatus();
    } catch (e) {
      showNotice('gachaNotice', false, e.message);
    }
  });

  $('btnReloadGachaDisk').addEventListener('click', async () => {
    try {
      const res = await api('/api/admin/gacha-config', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
      showNotice('gachaNotice', true, 'Reloaded GachaConfig.json from disk (pools=' + res.pool_count + ').');
      await refreshStatus();
    } catch (e) {
      showNotice('gachaNotice', false, e.message);
    }
  });

  $('btnSendMail').addEventListener('click', sendCustomMail);
  $('btnRefreshUnhandled').addEventListener('click', refreshUnhandledPackets);
  $('btnClearUnhandled').addEventListener('click', clearUnhandledPackets);

  // Boot
  (async () => {
    try {
      await Promise.all([refreshStatus(), loadBaseCatalog()]);
      await Promise.all([refreshPlayers(), searchWorldEntities(), refreshUnhandledPackets()]);
      appendLog('init', true, 'Connected to local Endfield GM Console. Type "help" for commands.');
    } catch (e) {
      appendLog('init', false, 'Initialization error: ' + e.message);
    }
  })();
})();
</script>
</body>
</html>
"""";
}
