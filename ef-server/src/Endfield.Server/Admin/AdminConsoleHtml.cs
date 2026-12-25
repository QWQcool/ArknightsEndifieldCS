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
    cmdHistory: [],
    cmdHistIdx: -1
  };

  const $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;' }[c]));

  async function api(url, opts) {
    const res = await fetch(url, opts);
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = { raw: text }; }
    if (!res.ok) {
      const msg = (data && (data.error || data.output)) || ('HTTP ' + res.status);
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
    const cat = await api('/api/admin/catalog?limit=50');
    for (const c of (cat.characters || [])) state.charNumToStr[c.numId] = c.id;
    for (const w of (cat.weapons || [])) state.itemNumToStr[w.numId] = w.id;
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
    renderPlayers();
    await loadPlayerSave(uid);
  }

  async function loadPlayerSave(uid) {
    if (!uid) return;
    const save = await api('/api/admin/players/' + encodeURIComponent(uid));
    state.currentSave = save;
    renderPlayerSummary(save);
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
      await Promise.all([refreshStatus(), refreshPlayers()]);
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

  // Boot
  (async () => {
    try {
      await Promise.all([refreshStatus(), loadBaseCatalog()]);
      await refreshPlayers();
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
