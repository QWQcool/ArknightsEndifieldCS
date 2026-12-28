namespace Endfield.Server.Admin;

public static class AdminConsoleHtml
{
    public const string PageHtml = """"
<!DOCTYPE html>
<html lang="en" data-theme="dark">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>ENDFIELD GM CONSOLE // TALOS-II PROTOCOL</title>
<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Cpolygon points='5,1 27,1 31,5 31,27 27,31 5,31 1,27 1,5' fill='%230A0B0D' stroke='%23FFE600' stroke-width='1.5'/%3E%3Cpath d='M7 10H23L19 15H11L7 10Z' fill='%23FFE600'/%3E%3Cpath d='M9 17H25L20.5 22H9V17Z' fill='%23FFE600'/%3E%3C/svg%3E" />
<script>
(() => {
  try {
    const saved = localStorage.getItem('ef_gm_theme');
    if (saved === 'light' || saved === 'dark') {
      document.documentElement.setAttribute('data-theme', saved);
    }
  } catch {}
})();
</script>
<style>
  :root, [data-theme="dark"] {
    color-scheme: dark;
    --bg: #0A0B0D;
    --surface-1: #111215;
    --surface-2: #17191E;
    --surface-3: #1F222A;
    --surface-well: #07080A;
    --hdr-bg: rgba(11, 12, 15, 0.94);
    --border: #24272E;
    --border-strong: #363B46;
    --border-subtle: rgba(255, 255, 255, 0.06);
    --accent: #FFE600;
    --accent-hover: #FFF04D;
    --accent-ink: #0A0B0D;
    --accent-text: #FFE600;
    --accent-dim: rgba(255, 230, 0, 0.10);
    --accent-border: rgba(255, 230, 0, 0.42);
    --warn-bg: rgba(255, 230, 0, 0.11);
    --warn-border: rgba(255, 230, 0, 0.44);
    --warn-fg: #FFE600;
    --bracket-color: #FFE600;
    --gold-icon: #FFE600;
    --pip-on-bg: #FFE600;
    --pip-on-border: #FFE600;
    --ref-empty: #2B303B;
    --ref-empty-border: rgba(255, 255, 255, 0.14);
    --select-chevron: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6' viewBox='0 0 10 6'%3E%3Cpath d='M1 1l4 4 4-4' fill='none' stroke='%23A6ACB8' stroke-width='1.5' stroke-linecap='square'/%3E%3C/svg%3E");
    --text: #F3F4F1;
    --text-2: #A6ACB8;
    --muted: #6E7583;
    --ok: #22D38A;
    --ok-dim: rgba(34, 211, 138, 0.12);
    --info: #38BDF8;
    --info-dim: rgba(56, 189, 248, 0.12);
    --err: #F43F5E;
    --err-dim: rgba(244, 63, 94, 0.12);
    --r6: #FF7A18;
    --r5: #FFE600;
    --r4: #9D7BFF;
    --r3: #38BDF8;
    --term-bg: #07080A;
    --term-bar: #121419;
    --term-foot: #0C0E12;
    --term-text: #E8ECEF;
    --term-muted: #767E8D;
    --term-border: #24272E;
    --topo-bg: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='240' height='240' viewBox='0 0 240 240'%3E%3Cg fill='none' stroke='%23ffffff' stroke-opacity='0.04'%3E%3Cpath d='M0 48h240M0 96h240M0 144h240M0 192h240M48 0v240M96 0v240M144 0v240M192 0v240' stroke-width='0.5'/%3E%3Cpath d='M45 48h6M48 45v6M141 144h6M144 141v6M192 45v6M189 48h6' stroke-opacity='0.12' stroke-width='0.9'/%3E%3Cpath d='M-20 74 C40 42, 92 106, 152 72 S226 30, 264 62' stroke-opacity='0.055' stroke-width='1'/%3E%3Cpath d='M-20 170 C54 134, 118 208, 184 166 S228 144, 260 172' stroke-opacity='0.045' stroke-width='1'/%3E%3C/g%3E%3C/svg%3E");
    --sans: "Segoe UI", "PingFang SC", "Microsoft YaHei UI", system-ui, -apple-system, sans-serif;
    --mono: "Cascadia Mono", "JetBrains Mono", Consolas, ui-monospace, monospace;
  }

  [data-theme="light"] {
    color-scheme: light;
    --bg: #E8EBE5;
    --surface-1: #F6F7F4;
    --surface-2: #ECEEE9;
    --surface-3: #E1E4DD;
    --surface-well: #FFFFFF;
    --hdr-bg: rgba(246, 247, 244, 0.94);
    --border: #CCD1C8;
    --border-strong: #99A196;
    --border-subtle: rgba(17, 18, 21, 0.08);
    --accent: #FFE600;
    --accent-hover: #F5DC00;
    --accent-ink: #0A0B0D;
    --accent-text: #8F7600;
    --accent-dim: rgba(255, 230, 0, 0.24);
    --accent-border: #B8A000;
    --warn-bg: #FFE600;
    --warn-border: #B8A000;
    --warn-fg: #111215;
    --bracket-color: #111215;
    --gold-icon: #9A7D00;
    --pip-on-bg: #FFE600;
    --pip-on-border: #9A7D00;
    --ref-empty: #D8DCD4;
    --ref-empty-border: rgba(17, 18, 21, 0.18);
    --select-chevron: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6' viewBox='0 0 10 6'%3E%3Cpath d='M1 1l4 4 4-4' fill='none' stroke='%233F4550' stroke-width='1.5' stroke-linecap='square'/%3E%3C/svg%3E");
    --text: #111215;
    --text-2: #3F4550;
    --muted: #646B76;
    --ok: #0F9D68;
    --ok-dim: rgba(15, 157, 104, 0.12);
    --info: #0284C7;
    --info-dim: rgba(2, 132, 199, 0.12);
    --err: #E11D48;
    --err-dim: rgba(225, 29, 72, 0.12);
    --r6: #E55B00;
    --r5: #B58F00;
    --r4: #7C3AED;
    --r3: #0284C7;
    --term-bg: #0B0C0F;
    --term-bar: #15171D;
    --term-foot: #0F1116;
    --term-text: #E8ECEF;
    --term-muted: #848C9C;
    --term-border: #2A2E38;
    --topo-bg: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='240' height='240' viewBox='0 0 240 240'%3E%3Cg fill='none' stroke='%23111215' stroke-opacity='0.055'%3E%3Cpath d='M0 48h240M0 96h240M0 144h240M0 192h240M48 0v240M96 0v240M144 0v240M192 0v240' stroke-width='0.5'/%3E%3Cpath d='M45 48h6M48 45v6M141 144h6M144 141v6M192 45v6M189 48h6' stroke-opacity='0.16' stroke-width='0.9'/%3E%3Cpath d='M-20 74 C40 42, 92 106, 152 72 S226 30, 264 62' stroke-opacity='0.075' stroke-width='1'/%3E%3Cpath d='M-20 170 C54 134, 118 208, 184 166 S228 144, 260 172' stroke-opacity='0.06' stroke-width='1'/%3E%3C/g%3E%3C/svg%3E");
  }

  *, *::before, *::after { box-sizing: border-box; }

  html, body {
    margin: 0;
    padding: 0;
    background: var(--bg);
    color: var(--text);
    font-family: var(--sans);
    font-size: 13px;
    line-height: 1.45;
    overflow-x: hidden;
    -webkit-font-smoothing: antialiased;
  }

  body {
    min-height: 100vh;
    position: relative;
  }

  body::before {
    content: "";
    position: fixed;
    inset: 0;
    pointer-events: none;
    z-index: 0;
    background-image: var(--topo-bg);
    background-size: 240px 240px;
  }

  /* Custom thin scrollbars */
  * {
    scrollbar-width: thin;
    scrollbar-color: var(--border-strong) transparent;
  }
  ::-webkit-scrollbar { width: 6px; height: 6px; }
  ::-webkit-scrollbar-track { background: transparent; }
  ::-webkit-scrollbar-thumb { background: var(--border-strong); border-radius: 0; }
  ::-webkit-scrollbar-thumb:hover { background: var(--accent); }
  ::-webkit-scrollbar-corner { background: transparent; }

  .mono {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
  }

  /* Top razor edge aligned to 18px outer pad + 300px sidebar seam */
  .top-razor {
    position: sticky;
    top: 0;
    z-index: 60;
    height: 2px;
    background: linear-gradient(90deg, var(--accent) 0 318px, var(--border-strong) 318px 100%);
  }

  /* Sticky Protocol Header */
  header.proto-header {
    position: sticky;
    top: 2px;
    z-index: 50;
    height: 54px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 0 18px;
    background: var(--hdr-bg);
    border-bottom: 1px solid var(--border);
    backdrop-filter: blur(8px);
  }

  .brand {
    display: flex;
    align-items: center;
    gap: 10px;
    min-width: 0;
    flex-shrink: 0;
  }

  .brand-mark {
    width: 30px;
    height: 30px;
    flex-shrink: 0;
    display: block;
  }

  .brand-stack {
    display: flex;
    flex-direction: column;
    justify-content: center;
    min-width: 0;
    line-height: 1.15;
  }

  .brand-kicker {
    display: flex;
    align-items: center;
    gap: 7px;
    font-family: var(--mono);
    font-size: 9px;
    font-weight: 600;
    letter-spacing: 0.14em;
    color: var(--text-2);
    text-transform: uppercase;
    white-space: nowrap;
  }

  .micro-hazard {
    display: inline-block;
    width: 24px;
    height: 5px;
    flex-shrink: 0;
    background: repeating-linear-gradient(-45deg, var(--accent) 0 3px, transparent 3px 6px);
  }

  .brand-title-row {
    display: flex;
    align-items: center;
    gap: 8px;
    margin-top: 2px;
  }

  .brand-title {
    font-family: var(--sans);
    font-weight: 800;
    font-size: 14px;
    letter-spacing: 0.06em;
    text-transform: uppercase;
    color: var(--text);
    white-space: nowrap;
  }

  .ver-chip {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 10px;
    font-weight: 800;
    padding: 1px 6px;
    border: 1px solid var(--warn-border);
    background: var(--warn-bg);
    color: var(--warn-fg);
    letter-spacing: 0.04em;
    white-space: nowrap;
  }

  .host-chip {
    font-family: var(--mono);
    font-size: 10px;
    padding: 1px 6px;
    border: 1px solid var(--border);
    background: var(--surface-2);
    color: var(--muted);
    white-space: nowrap;
  }

  .hdr-right {
    display: flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
    flex-shrink: 0;
  }

  .live-pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    height: 30px;
    padding: 0 10px;
    background: var(--ok-dim);
    border: 1px solid var(--ok);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11px;
    font-weight: 700;
    color: var(--ok);
    letter-spacing: 0.05em;
    white-space: nowrap;
  }

  .live-pill strong {
    color: var(--text);
    font-size: 12px;
  }

  .dot {
    width: 7px;
    height: 7px;
    border-radius: 50%;
    background: var(--muted);
    display: inline-block;
    flex-shrink: 0;
  }

  .dot.online {
    background: var(--ok);
    box-shadow: 0 0 0 2px var(--ok-dim), 0 0 7px var(--ok);
    animation: efPulse 2.4s ease-in-out infinite;
  }

  @keyframes efPulse {
    0%, 100% { opacity: 1; }
    50% { opacity: 0.55; }
  }

  .telem-strip {
    display: inline-flex;
    align-items: center;
    height: 30px;
    background: var(--surface-well);
    border: 1px solid var(--border);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
  }

  .telem-cell {
    display: inline-flex;
    align-items: baseline;
    gap: 5px;
    padding: 0 9px;
    height: 100%;
    border-right: 1px solid var(--border);
    white-space: nowrap;
  }

  .telem-cell:last-child { border-right: none; }

  .telem-k {
    font-size: 9px;
    letter-spacing: 0.08em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .telem-v {
    font-size: 11px;
    font-weight: 700;
    color: var(--text);
  }

  .hdr-btn {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    height: 30px;
    padding: 0 10px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    color: var(--text-2);
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.07em;
    text-transform: uppercase;
    cursor: pointer;
    white-space: nowrap;
    transition: border-color 0.14s, color 0.14s, background 0.14s;
  }

  .hdr-btn:hover {
    border-color: var(--accent);
    color: var(--text);
    background: var(--surface-3);
  }

  .hdr-btn svg { width: 13px; height: 13px; flex-shrink: 0; }

  /* Main App Layout */
  .layout {
    position: relative;
    z-index: 1;
    display: grid;
    grid-template-columns: 300px minmax(0, 1fr);
    gap: 16px;
    padding: 14px 18px 24px;
    max-width: 1600px;
    margin: 0 auto;
    align-items: start;
  }

  .layout > * { min-width: 0; }

  /* Architectural Cards */
  .card {
    background: var(--surface-1);
    border: 1px solid var(--border);
    position: relative;
    min-width: 0;
  }

  .card.corner-marks::before,
  .card.corner-marks::after {
    content: "";
    position: absolute;
    width: 7px;
    height: 7px;
    pointer-events: none;
    z-index: 3;
  }

  .card.corner-marks::before {
    top: -1px;
    left: -1px;
    border-top: 2px solid var(--bracket-color);
    border-left: 2px solid var(--bracket-color);
  }

  .card.corner-marks::after {
    bottom: -1px;
    right: -1px;
    border-bottom: 2px solid var(--bracket-color);
    border-right: 2px solid var(--bracket-color);
  }

  .card-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    padding: 8px 12px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
    min-width: 0;
  }

  .card-title {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-family: var(--sans);
    font-size: 11px;
    font-weight: 800;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: var(--text);
    min-width: 0;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .card-hint {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 600;
    letter-spacing: 0.04em;
    text-transform: uppercase;
    color: var(--muted);
    white-space: nowrap;
    flex-shrink: 0;
    max-width: 118px;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .idx-prefix {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    color: var(--muted);
  }

  .slash {
    font-family: var(--mono);
    font-weight: 800;
    color: var(--accent-text);
  }

  .card-bd { padding: 12px; min-width: 0; }
  .stack { display: flex; flex-direction: column; gap: 12px; min-width: 0; }
  .stack-sm { display: flex; flex-direction: column; gap: 8px; min-width: 0; }
  .row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; min-width: 0; }
  .row-nowrap { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .grow { flex: 1 1 auto; min-width: 0; }

  /* Section Kickers inside panes */
  .sec-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    margin-bottom: 8px;
  }

  .sec-kicker {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.10em;
    text-transform: uppercase;
    color: var(--text-2);
  }

  /* Form Controls */
  input, select, textarea {
    background: var(--surface-well);
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 6px 9px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 12px;
    line-height: 1.35;
    outline: none;
    border-radius: 0;
    transition: border-color 0.14s, background 0.14s;
    min-width: 0;
  }

  input::placeholder, textarea::placeholder {
    color: var(--muted);
    font-family: var(--sans);
    font-size: 11.5px;
  }

  input:focus, select:focus, textarea:focus {
    border-color: var(--accent);
  }

  select {
    appearance: none;
    -webkit-appearance: none;
    padding-right: 28px;
    font-weight: 600;
    background-image: var(--select-chevron);
    background-repeat: no-repeat;
    background-position: right 9px center;
    background-size: 10px 6px;
    cursor: pointer;
  }

  select option {
    background: var(--surface-1);
    color: var(--text);
  }

  textarea {
    width: 100%;
    resize: vertical;
    line-height: 1.45;
  }

  /* Buttons & Chamfered Primary CTAs */
  button {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 5px;
    background: var(--surface-2);
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 6px 11px;
    font-family: var(--sans);
    font-size: 11.5px;
    font-weight: 700;
    letter-spacing: 0.04em;
    cursor: pointer;
    border-radius: 0;
    white-space: nowrap;
    transition: background 0.12s, border-color 0.12s, color 0.12s, transform 0.08s;
  }

  button:hover {
    border-color: var(--accent);
    color: var(--accent-text);
    background: var(--surface-3);
  }

  button:active {
    transform: translateY(1px);
  }

  button.primary {
    background: var(--accent);
    color: var(--accent-ink);
    border: 1px solid var(--accent);
    font-weight: 800;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    clip-path: polygon(0 0, 100% 0, 100% calc(100% - 7px), calc(100% - 7px) 100%, 0 100%);
    padding-right: 14px;
  }

  button.primary:hover {
    background: var(--accent-hover);
    border-color: var(--accent-hover);
    color: var(--accent-ink);
  }

  button.btn-accent-outline {
    border-color: var(--warn-border);
    color: var(--warn-fg);
    background: var(--warn-bg);
  }

  button.btn-accent-outline:hover {
    background: var(--accent);
    color: var(--accent-ink);
    border-color: var(--accent);
  }

  button.quiet {
    background: var(--surface-well);
    border-color: var(--border);
    color: var(--text-2);
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 600;
    padding: 4px 9px;
  }

  button.quiet:hover {
    border-color: var(--border-strong);
    color: var(--text);
    background: var(--surface-2);
  }

  button.sm {
    padding: 3px 8px;
    font-size: 10.5px;
    font-family: var(--mono);
    letter-spacing: 0.03em;
  }

  button.danger:hover {
    border-color: var(--err);
    color: var(--err);
    background: var(--err-dim);
  }

  /* Segmented button group */
  .seg-group {
    display: inline-flex;
    align-items: stretch;
  }

  .seg-group button {
    margin-left: -1px;
    position: relative;
  }

  .seg-group button:first-child { margin-left: 0; }
  .seg-group button:hover { z-index: 2; }
  .seg-group button.active {
    background: var(--accent);
    color: var(--accent-ink);
    border-color: var(--accent);
    font-weight: 800;
    z-index: 1;
  }

  /* Badges */
  .badge {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 1px 6px;
    font-size: 10px;
    font-weight: 700;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    border: 1px solid var(--border-strong);
    background: var(--surface-well);
    color: var(--text-2);
    letter-spacing: 0.04em;
    white-space: nowrap;
  }

  .badge.ok { border-color: var(--ok); color: var(--ok); background: var(--ok-dim); }
  .badge.warn { border-color: var(--warn-border); color: var(--warn-fg); background: var(--warn-bg); }
  .badge.err { border-color: var(--err); color: var(--err); background: var(--err-dim); }
  .badge.info { border-color: var(--info); color: var(--info); background: var(--info-dim); }
  .badge.inverted {
    background: var(--text);
    color: var(--bg);
    border-color: var(--text);
    font-weight: 800;
    padding: 2px 7px;
  }

  .muted { color: var(--muted); font-size: 11px; font-family: var(--mono); }

  /* Left Rail: Player Registry */
  .player-list {
    max-height: 170px;
    overflow-y: auto;
    border: 1px solid var(--border);
    background: var(--surface-well);
  }

  .player-item {
    display: flex;
    flex-direction: column;
    gap: 3px;
    padding: 7px 10px;
    border-bottom: 1px solid var(--border-subtle);
    border-left: 3px solid transparent;
    cursor: pointer;
    transition: background 0.12s, border-color 0.12s;
  }

  .player-item:last-child { border-bottom: none; }
  .player-item:hover { background: var(--surface-2); }
  .player-item.active {
    background: var(--accent-dim);
    border-left-color: var(--accent);
  }

  .player-row-top, .player-row-sub {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    min-width: 0;
  }

  .player-uid-wrap {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    min-width: 0;
    font-family: var(--mono);
    font-size: 12px;
    font-weight: 700;
    color: var(--text);
  }

  .player-role {
    font-family: var(--sans);
    font-size: 11px;
    color: var(--text-2);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .player-meta {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 10px;
    color: var(--muted);
    white-space: nowrap;
  }

  /* Left Rail: Active Save Telemetry */
  .save-id-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding-bottom: 8px;
    border-bottom: 1px solid var(--border);
  }

  .save-role-name {
    font-family: var(--sans);
    font-size: 14px;
    font-weight: 800;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .stamina-box {
    background: var(--surface-well);
    border: 1px solid var(--border);
    padding: 7px 9px;
  }

  .stamina-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 5px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
  }

  .stamina-label {
    font-size: 9.5px;
    letter-spacing: 0.1em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .stamina-val {
    font-size: 11.5px;
    font-weight: 700;
    color: var(--text);
  }

  .stamina-track {
    height: 4px;
    background: var(--border);
    overflow: hidden;
  }

  .stamina-fill {
    height: 100%;
    width: 0%;
    background: var(--accent);
    transition: width 0.25s ease;
  }

  .kv-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 6px;
  }

  .kv {
    background: var(--surface-well);
    border: 1px solid var(--border);
    padding: 6px 8px;
    min-width: 0;
  }

  .kv-k {
    display: flex;
    align-items: center;
    gap: 4px;
    font-size: 9.5px;
    color: var(--muted);
    font-family: var(--mono);
    letter-spacing: 0.06em;
    text-transform: uppercase;
    white-space: nowrap;
  }

  .kv-k svg { width: 10px; height: 10px; flex-shrink: 0; }

  .kv-v {
    margin-top: 2px;
    font-size: 12.5px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-weight: 700;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  /* Left Rail: Catalog */
  .cat-filters {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  .cat-pill {
    padding: 2px 6px;
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.05em;
    background: var(--surface-well);
    border: 1px solid var(--border);
    color: var(--muted);
    cursor: pointer;
  }

  .cat-pill:hover { color: var(--text); border-color: var(--border-strong); }
  .cat-pill.active {
    background: var(--accent);
    color: var(--accent-ink);
    border-color: var(--accent);
  }

  .catalog-list {
    max-height: 220px;
    overflow-y: auto;
    border: 1px solid var(--border);
    background: var(--surface-well);
    font-family: var(--mono);
    font-size: 11px;
  }

  .catalog-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 5px 8px;
    border-bottom: 1px solid var(--border-subtle);
    cursor: pointer;
    min-width: 0;
  }

  .catalog-item:last-child { border-bottom: none; }
  .catalog-item:hover { background: var(--accent-dim); }
  .catalog-item:hover .cat-id { color: var(--accent-text); }

  .cat-main {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    min-width: 0;
    overflow: hidden;
  }

  .cat-id {
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .cat-info {
    font-size: 10px;
    color: var(--muted);
    white-space: nowrap;
    flex-shrink: 0;
  }

  .kind-tag {
    display: inline-block;
    padding: 0 4px;
    font-size: 9px;
    font-weight: 800;
    border: 1px solid var(--border-strong);
    color: var(--text-2);
    flex-shrink: 0;
  }
  .kind-tag.CHAR { border-color: var(--r6); color: var(--r6); }
  .kind-tag.WPN { border-color: var(--accent-border); color: var(--accent-text); }
  .kind-tag.ITEM { border-color: var(--info); color: var(--info); }
  .kind-tag.MSN { border-color: var(--ok); color: var(--ok); }
  .kind-tag.FAC { border-color: var(--r4); color: var(--r4); }

  /* Workspace Tabs */
  .tabs-bar {
    display: flex;
    align-items: stretch;
    justify-content: space-between;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
    padding: 6px 10px 0 10px;
    gap: 8px;
  }

  .tabs {
    display: flex;
    flex-wrap: nowrap;
    align-items: stretch;
    gap: 4px;
    overflow-x: auto;
  }

  .tab {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    padding: 8px 16px 9px 14px;
    font-family: var(--sans);
    font-size: 11.5px;
    font-weight: 800;
    letter-spacing: 0.06em;
    text-transform: uppercase;
    color: var(--text-2);
    background: transparent;
    border: 1px solid transparent;
    border-bottom: none;
    cursor: pointer;
    white-space: nowrap;
    transition: background 0.14s, color 0.14s;
  }

  .tab .tab-idx {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    color: var(--muted);
  }

  .tab:hover {
    color: var(--text);
    background: var(--surface-3);
    border-color: var(--border);
  }

  .tab.active {
    background: var(--accent);
    color: var(--accent-ink);
    border-color: var(--accent);
    clip-path: polygon(0 0, calc(100% - 10px) 0, 100% 10px, 100% 100%, 0 100%);
    padding-right: 20px;
  }

  .tab.active .tab-idx {
    color: rgba(10, 11, 13, 0.65);
  }

  .tabs-meta {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-family: var(--mono);
    font-size: 10px;
    letter-spacing: 0.08em;
    color: var(--muted);
    padding-bottom: 6px;
    white-space: nowrap;
  }

  .tab-pane { display: none; padding: 14px; min-width: 0; }
  .tab-pane.active { display: block; }

  /* Tab 1: GM Console Sections */
  .deploy-panel {
    background: var(--surface-2);
    border: 1px solid var(--border);
    border-left: 2px solid var(--accent);
    padding: 10px 12px;
    margin-bottom: 12px;
  }

  .preset-tier {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }

  .preset-tier + .preset-tier {
    margin-top: 7px;
    padding-top: 7px;
    border-top: 1px dashed var(--border);
  }

  .tier-tag {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.08em;
    color: var(--muted);
    text-transform: uppercase;
    margin-right: 2px;
  }

  .ctrl-deck {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 12px;
    margin-bottom: 12px;
    align-items: stretch;
  }

  .ctrl-card {
    background: var(--surface-2);
    border: 1px solid var(--border);
    padding: 10px 12px;
    min-width: 0;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
  }

  .ctrl-card.info-edge { border-top: 2px solid var(--info); }
  .ctrl-card.accent-edge { border-top: 2px solid var(--accent); }

  .ctrl-row-2 {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    margin-bottom: 9px;
  }

  .mini-field {
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;
  }

  .mini-field label {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.05em;
    color: var(--muted);
    text-transform: uppercase;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .input-join {
    display: flex;
    align-items: stretch;
    min-width: 0;
  }

  .input-join input {
    flex: 1 1 auto;
    min-width: 0;
    padding: 5px 8px;
    font-size: 12px;
  }

  .input-join button {
    margin-left: -1px;
    padding: 5px 9px;
    font-size: 10.5px;
  }

  .tac-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  .tac-actions button.sm {
    padding: 4px 7px;
    font-size: 10px;
    letter-spacing: 0.02em;
  }

  /* Active Missions Strip */
  .active-missions-box {
    margin-bottom: 12px;
    background: var(--surface-well);
    border: 1px solid var(--border);
  }

  .active-missions-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 10px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
  }

  .active-missions-list {
    max-height: 98px;
    overflow-y: auto;
  }

  .mission-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 5px 10px;
    border-bottom: 1px solid var(--border-subtle);
    font-family: var(--mono);
    font-size: 11px;
  }

  .mission-row:last-child { border-bottom: none; }
  .mission-row:hover { background: var(--surface-2); }

  /* Protocol Terminal Chassis (always dark carbon in both themes) */
  .term-chassis {
    border: 1px solid var(--term-border);
    background: var(--term-bg);
    margin-bottom: 16px;
  }

  .term-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 10px;
    background: var(--term-bar);
    border-bottom: 1px solid var(--term-border);
    color: var(--term-text);
  }

  .term-title {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 700;
    letter-spacing: 0.09em;
    text-transform: uppercase;
    color: var(--term-text);
  }

  .term-btn {
    padding: 3px 8px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    background: #1B1E26;
    color: #B4BCCB;
    border: 1px solid #2E3340;
    text-transform: uppercase;
  }

  .term-btn:hover {
    border-color: #FFE600;
    color: #FFE600;
    background: #232732;
  }

  .terminal {
    background: var(--term-bg);
    color: var(--term-text);
    padding: 10px 12px;
    height: 235px;
    overflow-y: auto;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 12px;
    line-height: 1.48;
    white-space: pre-wrap;
    word-break: break-word;
  }

  .log-entry {
    margin-bottom: 8px;
    padding: 0 0 7px 9px;
    border-bottom: 1px dashed rgba(255, 255, 255, 0.08);
    border-left: 2px solid #2A2F3A;
  }

  .log-entry.is-ok { border-left-color: #22D38A; }
  .log-entry.is-err { border-left-color: #F43F5E; }
  .log-cmd { color: #FFE600; font-weight: 700; }
  .log-ok { color: #D5F5E7; }
  .log-err { color: #FDA4AF; }
  .log-ts { color: var(--term-muted); margin-right: 6px; font-size: 10.5px; }

  .term-input-bar {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 7px 10px;
    background: var(--term-foot);
    border-top: 1px solid var(--term-border);
  }

  .term-prompt {
    font-family: var(--mono);
    font-size: 13px;
    font-weight: 800;
    color: #FFE600;
    user-select: none;
  }

  .term-input-bar input {
    background: transparent;
    border: 1px solid transparent;
    color: var(--term-text);
    padding: 5px 6px;
  }

  .term-input-bar input:focus {
    border-color: rgba(255, 230, 0, 0.35);
    background: rgba(255, 255, 255, 0.03);
  }

  .term-input-bar input::placeholder {
    color: #6B7280;
  }

  /* Field Operations Divider inside Tab 1 */
  .field-divider {
    display: flex;
    align-items: center;
    gap: 10px;
    margin: 18px 0 12px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.12em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .field-divider::after {
    content: "";
    flex: 1;
    height: 1px;
    background: var(--border);
  }

  /* World Explorer, Mail, Diagnostics inside Tab 1 */
  .sub-card {
    background: var(--surface-2);
    border: 1px solid var(--border);
    min-width: 0;
  }

  .sub-card-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 8px 12px;
    background: var(--surface-1);
    border-bottom: 1px solid var(--border);
    border-left: 2px solid var(--accent);
  }

  .sub-card-bd { padding: 12px; min-width: 0; }

  .bm-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 8px 10px;
    background: var(--surface-well);
    border: 1px solid var(--border);
    border-left: 2px solid var(--info);
  }

  .pos-pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 8px;
    background: var(--info-dim);
    border: 1px solid var(--info);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11px;
    font-weight: 700;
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
    background: var(--surface-1);
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 11px;
  }

  .bm-chip:hover { border-color: var(--accent); }
  .bm-name { color: var(--text); font-weight: 700; }
  .bm-coords { color: var(--muted); font-size: 10px; }

  .diag-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 12px;
    margin-top: 12px;
  }

  /* Tables */
  .table-wrap, .world-table-wrap {
    max-height: 310px;
    overflow: auto;
    border: 1px solid var(--border);
    background: var(--surface-well);
  }

  .world-table-wrap { max-height: 260px; }

  table {
    width: 100%;
    border-collapse: collapse;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 12px;
  }

  th, td {
    padding: 7px 10px;
    text-align: left;
    border-bottom: 1px solid var(--border-subtle);
    vertical-align: middle;
  }

  th {
    background: var(--surface-2);
    color: var(--muted);
    font-size: 9.5px;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.08em;
    position: sticky;
    top: 0;
    z-index: 2;
    border-bottom: 1px solid var(--border);
    white-space: nowrap;
  }

  tbody tr {
    transition: background 0.1s;
  }

  tbody tr:hover td {
    background: var(--surface-2);
  }

  tbody tr:hover td:first-child {
    box-shadow: inset 3px 0 0 var(--accent);
  }

  /* Tab 2: Roster & Weapons Craft */
  .roster-toolbar {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 8px;
    padding: 9px 10px;
    background: var(--surface-1);
    border: 1px solid var(--border);
  }

  .roster-search {
    width: 190px;
    padding: 4px 8px;
    font-size: 11px;
  }

  .entity-cell {
    display: flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
  }

  .rarity-bar {
    width: 3px;
    height: 18px;
    flex-shrink: 0;
    background: var(--border-strong);
  }
  .rarity-bar.r6 { background: var(--r6); }
  .rarity-bar.r5 { background: var(--r5); }
  .rarity-bar.r4 { background: var(--r4); }
  .rarity-bar.r3 { background: var(--r3); }

  .entity-id {
    font-weight: 700;
    color: var(--text);
  }

  .entity-sub {
    font-family: var(--sans);
    font-size: 11px;
    color: var(--text-2);
  }

  .r-pill {
    font-size: 9.5px;
    font-weight: 800;
    padding: 0 4px;
    border: 1px solid var(--border-strong);
    color: var(--muted);
  }
  .r-pill.r6 { border-color: var(--r6); color: var(--r6); }
  .r-pill.r5 { border-color: var(--warn-border); color: var(--warn-fg); background: var(--warn-bg); }
  .r-pill.r4 { border-color: var(--r4); color: var(--r4); }

  .lv-badge {
    display: inline-block;
    padding: 1px 6px;
    font-size: 11px;
    font-weight: 700;
    background: var(--surface-2);
    border: 1px solid var(--border);
    color: var(--text);
  }

  .lv-badge.max {
    border-color: var(--warn-border);
    background: var(--warn-bg);
    color: var(--warn-fg);
  }

  .brk-badge {
    display: inline-block;
    padding: 1px 5px;
    font-size: 10.5px;
    font-weight: 700;
    color: var(--text-2);
    border: 1px solid var(--border);
    background: var(--surface-1);
  }

  /* 5 Diamond Potential Pips */
  .pot-pips {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }

  .pot-diamond {
    width: 7px;
    height: 7px;
    transform: rotate(45deg);
    border: 1px solid var(--border-strong);
    background: var(--ref-empty);
    display: inline-block;
  }

  .pot-diamond.on {
    background: var(--pip-on-bg);
    border-color: var(--pip-on-border);
    box-shadow: 0 0 4px rgba(255, 230, 0, 0.30);
  }

  .pip-lbl {
    margin-left: 4px;
    font-size: 10px;
    font-weight: 600;
    color: var(--text-2);
  }

  /* 5-Segment Refine Bar */
  .ref-pips {
    display: inline-flex;
    align-items: center;
    gap: 3px;
  }

  .ref-seg {
    width: 9px;
    height: 6px;
    background: var(--ref-empty);
    border: 1px solid var(--ref-empty-border);
    display: inline-block;
  }

  .ref-seg.on {
    background: var(--pip-on-bg);
    border-color: var(--pip-on-border);
  }

  .wpn-chip {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 1px 6px;
    background: var(--surface-1);
    border: 1px solid var(--border);
    font-size: 11px;
    color: var(--text-2);
  }

  /* Tab 3: Box & Save I/O */
  .box-split {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 295px;
    gap: 14px;
    align-items: start;
  }

  .editor-chassis {
    border: 1px solid var(--term-border);
    background: var(--term-bg);
  }

  .editor-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 7px 11px;
    background: var(--term-bar);
    border-bottom: 1px solid var(--term-border);
    font-family: var(--mono);
    font-size: 10.5px;
    color: var(--term-text);
  }

  #boxJsonEditor {
    background: var(--term-bg);
    color: var(--term-text);
    border: none;
    padding: 12px 13px;
    min-height: 460px;
    height: clamp(420px, calc(100vh - 330px), 600px);
    resize: none;
    font-family: var(--mono);
    font-size: 12px;
    display: block;
  }

  .schema-hints {
    border-top: 1px solid var(--border);
    padding-top: 10px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .schema-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  .save-io-card {
    background: var(--surface-2);
    border: 1px solid var(--border);
    border-top: 2px solid var(--accent);
    padding: 12px;
  }

  .save-dropzone {
    border: 1px dashed var(--border-strong);
    background: var(--surface-well);
    padding: 18px 12px;
    text-align: center;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 8px;
    transition: border-color 0.14s, background 0.14s;
    cursor: pointer;
  }

  .save-dropzone:hover,
  .save-dropzone.dragover {
    border-color: var(--accent);
    background: var(--accent-dim);
  }

  .save-dropzone svg {
    width: 26px;
    height: 26px;
    color: var(--accent-text);
  }

  /* Tab 4: Gacha Protocol */
  .gacha-top-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 10px 12px;
    background: var(--surface-2);
    border: 1px solid var(--border);
  }

  .switch-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 12px;
  }

  .ef-switch {
    display: inline-flex;
    align-items: center;
    gap: 10px;
    padding: 6px 12px;
    background: var(--surface-well);
    border: 1px solid var(--border-strong);
    cursor: pointer;
    user-select: none;
    transition: border-color 0.14s;
  }

  .ef-switch:hover { border-color: var(--accent); }

  .ef-switch input {
    position: absolute;
    opacity: 0;
    width: 1px;
    height: 1px;
    pointer-events: none;
  }

  .ef-switch-track {
    position: relative;
    width: 36px;
    height: 18px;
    background: var(--border);
    border: 1px solid var(--border-strong);
    transition: background 0.16s, border-color 0.16s;
    flex-shrink: 0;
  }

  .ef-switch-thumb {
    position: absolute;
    top: 2px;
    left: 2px;
    width: 12px;
    height: 12px;
    background: var(--text-2);
    transition: transform 0.16s, background 0.16s;
  }

  .ef-switch input:checked + .ef-switch-track {
    background: var(--accent);
    border-color: var(--accent);
  }

  .ef-switch input:checked + .ef-switch-track .ef-switch-thumb {
    transform: translateX(18px);
    background: var(--accent-ink);
  }

  .ef-switch-meta {
    display: flex;
    flex-direction: column;
    line-height: 1.2;
  }

  .ef-switch-title {
    font-family: var(--sans);
    font-size: 11.5px;
    font-weight: 800;
    color: var(--text);
    letter-spacing: 0.04em;
  }

  .ef-switch-key {
    font-family: var(--mono);
    font-size: 9.5px;
    color: var(--muted);
  }

  .ef-switch-state {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    padding: 1px 5px;
    border: 1px solid var(--border-strong);
    color: var(--muted);
  }

  .ef-switch input:checked ~ .ef-switch-state {
    border-color: var(--warn-border);
    background: var(--warn-bg);
    color: var(--warn-fg);
  }

  .ef-switch-state::after { content: "OFF"; }
  .ef-switch input:checked ~ .ef-switch-state::after { content: "ON"; }

  .rates-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 14px;
  }

  .kpi-strip {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr));
    gap: 6px;
    margin-bottom: 10px;
  }

  .kpi-tile {
    background: var(--surface-well);
    border: 1px solid var(--border);
    padding: 7px 8px;
    min-width: 0;
  }

  .kpi-k {
    font-family: var(--mono);
    font-size: 9px;
    letter-spacing: 0.07em;
    color: var(--muted);
    text-transform: uppercase;
    white-space: nowrap;
  }

  .kpi-v {
    margin-top: 2px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 14px;
    font-weight: 800;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .kpi-v.r6 { color: var(--r6); }
  .kpi-v.acc { color: var(--accent-text); }
  .kpi-v.ok { color: var(--ok); }

  .pity-bar-wrap {
    margin-bottom: 12px;
    padding: 7px 9px;
    background: var(--surface-well);
    border: 1px solid var(--border);
  }

  .pity-bar-labels {
    display: flex;
    justify-content: space-between;
    font-family: var(--mono);
    font-size: 9.5px;
    color: var(--muted);
    margin-bottom: 5px;
  }

  .pity-bar-track {
    display: flex;
    height: 6px;
    width: 100%;
    background: var(--border);
    overflow: hidden;
  }

  .pity-seg-base { background: var(--border-strong); transition: width 0.2s; }
  .pity-seg-soft { background: var(--accent); transition: width 0.2s; }
  .pity-seg-guar { background: var(--ok); transition: width 0.2s; }

  .pity-legend {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 12px;
    margin-top: 6px;
    font-family: var(--mono);
    font-size: 9.5px;
    color: var(--text-2);
  }

  .legend-item {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }

  .legend-dot {
    width: 7px;
    height: 7px;
    display: inline-block;
    flex-shrink: 0;
  }

  .legend-dot.base { background: var(--border-strong); }
  .legend-dot.soft { background: var(--pip-on-bg); border: 1px solid var(--pip-on-border); }
  .legend-dot.guar { background: var(--ok); }

  .gacha-footer {
    background: var(--surface-2);
    border: 1px solid var(--border);
    border-left: 2px solid var(--accent);
    padding: 10px 12px;
    display: flex;
    flex-direction: column;
    gap: 9px;
  }

  .gacha-foot-metrics {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr));
    gap: 8px;
  }

  .gacha-foot-cell {
    background: var(--surface-well);
    border: 1px solid var(--border);
    padding: 6px 9px;
    min-width: 0;
  }

  .gacha-foot-k {
    font-family: var(--mono);
    font-size: 9px;
    letter-spacing: 0.08em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .gacha-foot-v {
    margin-top: 2px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11.5px;
    font-weight: 700;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .starter-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
    padding-top: 7px;
    border-top: 1px dashed var(--border);
  }

  .param-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 10px;
  }

  .param-field {
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;
  }

  .param-label-row {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 6px;
  }

  .param-human {
    font-family: var(--sans);
    font-size: 11px;
    font-weight: 700;
    color: var(--text-2);
    white-space: nowrap;
  }

  .param-key {
    font-family: var(--mono);
    font-size: 9.5px;
    color: var(--muted);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .param-input-wrap {
    display: flex;
    align-items: stretch;
    border: 1px solid var(--border-strong);
    background: var(--surface-well);
    transition: border-color 0.14s;
  }

  .param-input-wrap:focus-within {
    border-color: var(--accent);
  }

  .param-input-wrap input {
    border: none;
    background: transparent;
    flex: 1 1 auto;
    min-width: 0;
    padding: 6px 8px;
  }

  .param-suffix {
    display: inline-flex;
    align-items: center;
    padding: 0 8px;
    background: var(--surface-2);
    border-left: 1px solid var(--border);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 10.5px;
    font-weight: 700;
    color: var(--accent-text);
    white-space: nowrap;
  }

  .param-suffix.muted-sfx { color: var(--muted); font-weight: 600; }

  /* Notices */
  .notice {
    padding: 8px 10px;
    background: var(--surface-well);
    border: 1px solid var(--border);
    border-left: 3px solid var(--info);
    font-family: var(--mono);
    font-size: 11px;
    white-space: pre-wrap;
    word-break: break-word;
    margin-top: 8px;
  }

  .notice.ok { border-left-color: var(--ok); }
  .notice.err { border-left-color: var(--err); }

  /* Responsive Breakpoints (1440 / 1280 / 1024 / narrow) */
  @media (max-width: 1220px) {
    .telem-hide-md { display: none; }
  }

  @media (max-width: 1140px) {
    .top-razor { background: linear-gradient(90deg, var(--accent) 0 278px, var(--border-strong) 278px 100%); }
    .layout { grid-template-columns: 264px minmax(0, 1fr); gap: 12px; padding: 12px 14px 20px; }
    .ctrl-deck { grid-template-columns: 1fr; }
    .gacha-foot-metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .host-chip { display: none; }
    .tabs-meta { display: none; }
  }

  @media (max-width: 1040px) {
    header.proto-header { padding: 0 12px; gap: 8px; }
    .brand-kicker { display: none; }
    .box-split { grid-template-columns: 1fr; }
    .rates-grid { grid-template-columns: 1fr; }
    .diag-grid { grid-template-columns: 1fr; }
  }

  @media (max-width: 900px) {
    .layout { grid-template-columns: 1fr; }
    .telem-strip { display: none; }
  }
</style>
</head>
<body>
<div class="top-razor"></div>
<header class="proto-header">
  <div class="brand">
    <svg class="brand-mark" viewBox="0 0 30 30" fill="none" aria-hidden="true">
      <polygon points="4,1 26,1 29,4 29,26 26,29 4,29 1,26 1,4" fill="#111215" stroke="currentColor" stroke-width="1.3" opacity="0.9"/>
      <path d="M7 9H21L17.5 14H10.5L7 9Z" fill="#FFE600"/>
      <path d="M9 16H23L19 21H9V16Z" fill="#FFE600" opacity="0.9"/>
      <path d="M5 12V18M25 12V18M12 4H18M12 26H18" stroke="#F3F4F1" stroke-width="1.0" opacity="0.45"/>
    </svg>
    <div class="brand-stack">
      <div class="brand-kicker">
        <span class="micro-hazard"></span>
        <span>ENDFIELD INDUSTRIES // TALOS-II PROTOCOL</span>
      </div>
      <div class="brand-title-row">
        <span class="brand-title" id="hdrServerName">ENDFIELD GM CONSOLE</span>
        <span class="ver-chip" id="hdrVersion">v--</span>
        <span class="host-chip">127.0.0.1</span>
      </div>
    </div>
  </div>

  <div class="hdr-right">
    <span class="live-pill"><span class="dot online"></span>ONLINE <strong id="statOnline">0</strong></span>
    <div class="telem-strip" aria-label="Server Telemetry">
      <span class="telem-cell"><span class="telem-k">SAVES</span><span class="telem-v" id="statSaves">0</span></span>
      <span class="telem-cell"><span class="telem-k">CHARS</span><span class="telem-v" id="statChars">0</span></span>
      <span class="telem-cell"><span class="telem-k">WPNS</span><span class="telem-v" id="statWeapons">0</span></span>
      <span class="telem-cell telem-hide-md"><span class="telem-k">ITEMS</span><span class="telem-v" id="statItems">0</span></span>
      <span class="telem-cell telem-hide-md"><span class="telem-k">MSN</span><span class="telem-v" id="statMissions">0</span></span>
      <span class="telem-cell telem-hide-md"><span class="telem-k">FAC</span><span class="telem-v" id="statFac">0</span></span>
      <span class="telem-cell"><span class="telem-k">POOLS</span><span class="telem-v" id="statPools">0</span></span>
    </div>
    <button type="button" class="hdr-btn" id="btnThemeToggle" title="Toggle Tactical Dark / Daylight Paper theme">
      <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
        <circle cx="8" cy="8" r="3.5"/>
        <path d="M8 1.5V3M8 13V14.5M1.5 8H3M13 8H14.5M3.4 3.4L4.5 4.5M11.5 11.5L12.6 12.6M12.6 3.4L11.5 4.5M4.5 11.5L3.4 12.6"/>
      </svg>
      <span id="themeToggleLabel">DARK</span>
    </button>
    <button type="button" class="hdr-btn" id="btnRefreshAll">
      <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
        <path d="M13.5 8A5.5 5.5 0 1 1 11.8 4.1"/>
        <path d="M12.5 1.8V4.8H9.5"/>
      </svg>
      <span>REFRESH</span>
    </button>
  </div>
</header>

<div class="layout">
  <!-- LEFT RAIL -->
  <aside class="stack">
    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span>PLAYER REGISTRY</span>
        <span id="onlineUidBar" class="card-hint">0 ONLINE</span>
      </div>
      <div class="card-bd stack-sm">
        <div class="row-nowrap">
          <input id="newUidInput" class="grow" placeholder="UID (1–16 alnum)" maxlength="16" />
          <button class="primary" id="btnCreateUid">Load / New</button>
        </div>
        <div class="player-list" id="playerList"></div>
      </div>
    </section>

    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span>ACTIVE SAVE</span>
        <span class="badge inverted" id="activeUidBadge">NONE</span>
      </div>
      <div class="card-bd stack-sm">
        <div class="save-id-bar">
          <div class="save-role-name" id="sumRole">-</div>
          <span class="badge warn" id="sumPresetBadge" style="display:none;">-</span>
        </div>

        <div class="stamina-box">
          <div class="stamina-top">
            <span class="stamina-label">STAMINA // AP</span>
            <span class="stamina-val" id="sumStamina">-</span>
          </div>
          <div class="stamina-track">
            <div class="stamina-fill" id="sumStaminaBar"></div>
          </div>
        </div>

        <div class="kv-grid" id="playerSummary">
          <div class="kv">
            <div class="kv-k">ADV / WORLD</div>
            <div class="kv-v" id="sumLv">-</div>
          </div>
          <div class="kv">
            <div class="kv-k">SCENE</div>
            <div class="kv-v" id="sumScene">-</div>
          </div>
          <div class="kv">
            <div class="kv-k">
              <svg viewBox="0 0 12 12" fill="none" aria-hidden="true"><polygon points="6,1 11,6 6,11 1,6" stroke="var(--info)" stroke-width="1.4"/></svg>
              DIAMOND
            </div>
            <div class="kv-v" id="sumDiamond">-</div>
          </div>
          <div class="kv">
            <div class="kv-k">
              <svg viewBox="0 0 12 12" fill="none" aria-hidden="true"><polygon points="6,1 10.5,3.5 10.5,8.5 6,11 1.5,8.5 1.5,3.5" stroke="var(--gold-icon)" stroke-width="1.4"/></svg>
              GOLD
            </div>
            <div class="kv-v" id="sumGold">-</div>
          </div>
          <div class="kv">
            <div class="kv-k">ROSTER</div>
            <div class="kv-v" id="sumRoster">-</div>
          </div>
          <div class="kv">
            <div class="kv-k">FACTORY</div>
            <div class="kv-v" id="sumFactory">-</div>
          </div>
        </div>
      </div>
    </section>

    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">03</span><span class="slash">//</span>PROTOCOL CATALOG</span>
        <span class="card-hint">CLICK TO INSERT</span>
      </div>
      <div class="card-bd stack-sm">
        <div class="row-nowrap">
          <input id="catalogQuery" class="grow" placeholder="Search char / wpn / item / msn..." />
          <button id="btnSearchCatalog">Find</button>
        </div>
        <div class="cat-filters" id="catalogFilters">
          <button type="button" class="cat-pill active" data-cat-filter="ALL">ALL</button>
          <button type="button" class="cat-pill" data-cat-filter="CHAR">CHAR</button>
          <button type="button" class="cat-pill" data-cat-filter="WPN">WPN</button>
          <button type="button" class="cat-pill" data-cat-filter="ITEM">ITEM</button>
          <button type="button" class="cat-pill" data-cat-filter="MSN">MSN</button>
          <button type="button" class="cat-pill" data-cat-filter="FAC">FAC</button>
          <button type="button" class="cat-pill" data-cat-filter="TP">TP</button>
        </div>
        <div class="catalog-list" id="catalogResults">
          <div class="catalog-item"><span class="muted">Type a query or click Find...</span></div>
        </div>
      </div>
    </section>
  </aside>

  <!-- MAIN WORKSPACE -->
  <main class="card corner-marks">
    <div class="tabs-bar">
      <nav class="tabs" role="tablist">
        <button class="tab active" data-tab="gm" role="tab"><span class="tab-idx">01</span>GM Console</button>
        <button class="tab" data-tab="roster" role="tab"><span class="tab-idx">02</span>Roster &amp; Weapons</button>
        <button class="tab" data-tab="box" role="tab"><span class="tab-idx">03</span>Box &amp; Save I/O</button>
        <button class="tab" data-tab="gacha" role="tab"><span class="tab-idx">04</span>Gacha Protocol</button>
      </nav>
      <div class="tabs-meta">
        <span>PROTOCOL</span><span class="slash">//</span><span>LOCAL SYNC</span>
      </div>
    </div>

    <!-- TAB 1: GM CONSOLE -->
    <section class="tab-pane active" id="pane-gm">
      <!-- 1. Quick Deploy & Presets -->
      <div class="deploy-panel">
        <div class="preset-tier">
          <span class="tier-tag">DEPLOY</span>
          <button class="primary" data-gm="preset endgame">Preset: Endgame (Lv60/WL7/全解锁)</button>
          <button data-gm="preset story">Preset: Story (主线开荒)</button>
          <button data-gm="unlock all">解锁全图与工业核心</button>
          <button data-gm="char max all">Max All Chars</button>
          <button data-gm="weapon max all">Max All Weapons</button>
          <button data-gm="factory unlockall">Unlock Factory Tech</button>
        </div>
        <div class="preset-tier">
          <span class="tier-tag">UTILITY</span>
          <button class="quiet" data-gm="money item_diamond +100000">+100k Diamond</button>
          <button class="quiet" data-gm="stamina 200">Full Stamina</button>
          <button class="quiet" data-gm="gacha reload">Reload GachaConfig</button>
          <button class="quiet" data-gm="status">Status</button>
          <button class="quiet" data-gm="help">Help</button>
        </div>
      </div>

      <!-- 2. Two-Column Control Deck -->
      <div class="ctrl-deck">
        <div class="ctrl-card accent-edge">
          <div class="sec-hd">
            <span class="sec-kicker"><span class="slash">//</span>PROGRESSION &amp; MISSIONS</span>
          </div>
          <div class="ctrl-row-2">
            <div class="mini-field">
              <label for="progAdvLv">权限等阶 · ADV LV (1–60)</label>
              <div class="input-join">
                <input id="progAdvLv" type="number" min="1" max="60" value="60" />
                <button class="sm" id="btnSetAdvLv">Set</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="progWorldLv">探索等级 · WORLD LV (1–7)</label>
              <div class="input-join">
                <input id="progWorldLv" type="number" min="1" max="7" value="7" />
                <button class="sm" id="btnSetWorldLv">Set</button>
              </div>
            </div>
          </div>
          <div class="mini-field">
            <label for="progMissionId">任务 ID · MISSION DISPATCH</label>
            <div class="row-nowrap" style="gap:6px;">
              <input id="progMissionId" class="grow" placeholder="e.g. e1m1 / e12m6d7" />
              <div class="seg-group">
                <button class="sm" id="btnMissionAccept">接取</button>
                <button class="sm" id="btnMissionComplete">完成</button>
                <button class="sm" id="btnMissionTrack">追踪</button>
              </div>
            </div>
          </div>
        </div>

        <div class="ctrl-card info-edge" id="sandboxBar">
          <div class="sec-hd">
            <span class="sec-kicker"><span class="slash">//</span>SANDBOX &amp; COMBAT</span>
          </div>
          <div class="ctrl-row-2">
            <div class="mini-field">
              <label for="sandboxStatMult">属性倍率 · STAT MULT (0.1–100x)</label>
              <div class="input-join">
                <input id="sandboxStatMult" type="number" min="0.1" max="100" step="0.1" value="1" />
                <button class="sm" id="btnApplyStatMult">Apply</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="sandboxMonsterLv">怪物等级 · MONSTER LV (0=Auto)</label>
              <div class="input-join">
                <input id="sandboxMonsterLv" type="number" min="0" max="200" step="1" value="0" />
                <button class="sm" id="btnApplyMonsterLv">Apply</button>
              </div>
            </div>
          </div>
          <div class="mini-field">
            <label>战术快捷 · TACTICAL OVERRIDES</label>
            <div class="tac-actions">
              <button class="sm" data-gm="battle revive">Revive Team</button>
              <button class="sm" data-gm="battle clearmonsters">Clear Monsters</button>
              <button class="sm" data-gm="doodad refill" title="Refill all 358 mines">Refill Mines</button>
              <button class="sm btn-accent-outline" data-gm="supply all" title="Supply all materials">Supply Mats</button>
              <button class="sm" data-gm="mission completecurrent" title="Complete active missions">Complete Msn</button>
            </div>
          </div>
        </div>
      </div>

      <!-- 3. Active Missions -->
      <div class="active-missions-box" id="activeMissionsPanel">
        <div class="active-missions-hd">
          <span class="sec-kicker"><span class="slash">//</span>ACTIVE MISSIONS <span class="badge warn" id="activeMissionCount">0</span></span>
          <span class="muted" id="activeMissionTrackLabel">Track: -</span>
        </div>
        <div class="active-missions-list" id="activeMissionList">
          <div class="mission-row"><span class="muted">Select a player to inspect active missions...</span></div>
        </div>
      </div>

      <!-- 4. Protocol Terminal Chassis -->
      <div class="term-chassis">
        <div class="term-toolbar">
          <span class="term-title"><span class="dot online"></span><span class="slash">//</span>PROTOCOL TERMINAL</span>
          <div class="row-nowrap" style="gap:5px;">
            <button type="button" class="term-btn" data-gm="status">Status</button>
            <button type="button" class="term-btn" data-gm="help">Help</button>
            <button type="button" class="term-btn" id="btnCopyLog">Copy</button>
            <button type="button" class="term-btn" id="btnClearLog">Clear</button>
          </div>
        </div>
        <div class="terminal" id="gmTerminal"></div>
        <div class="term-input-bar">
          <span class="term-prompt">&gt;</span>
          <input id="gmCommandInput" class="grow" placeholder="Enter GM command (e.g. give item_diamond 100000, char max all, tp map01_lv001)..." />
          <button class="primary" id="btnRunGm">Execute</button>
        </div>
      </div>

      <!-- 5. Below-the-fold Field Operations & Telemetry (scoped cleanly inside Tab 1) -->
      <div class="field-divider"><span class="slash">//</span>FIELD OPERATIONS &amp; TELEMETRY</div>

      <section class="sub-card" id="worldExplorerCard">
        <div class="sub-card-hd">
          <span class="card-title"><span class="slash">//</span>WORLD EXPLORER &amp; WAYPOINTS</span>
          <span class="badge" id="worldResultCount">Ready</span>
        </div>
        <div class="sub-card-bd stack-sm">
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
            <input id="worldLevelFilter" placeholder="Level filter (e.g. map01_lv001 or 101)" style="width:220px;" />
            <input id="worldSearchQuery" class="grow" placeholder="Search ID / scene / name / mark template..." />
            <button class="primary" id="btnSearchWorld">Search</button>
          </div>

          <div class="world-table-wrap">
            <table>
              <thead>
                <tr>
                  <th style="width:104px;">Type</th>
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

      <div class="diag-grid">
        <section class="sub-card" id="mailSenderCard">
          <div class="sub-card-hd">
            <span class="card-title"><span class="slash">//</span>CUSTOM MAIL DISPATCH</span>
            <span class="badge warn" id="mailTargetBadge">UID: -</span>
          </div>
          <div class="sub-card-bd stack-sm">
            <div class="row-nowrap" style="align-items:flex-end;">
              <div class="mini-field grow">
                <label for="mailTitle">TITLE</label>
                <input id="mailTitle" placeholder="Mail title (e.g. Compensation)" maxlength="120" />
              </div>
              <div class="mini-field" style="width:136px;">
                <label for="mailSender">SENDER</label>
                <input id="mailSender" value="Endfield CS" placeholder="Sender" maxlength="64" />
              </div>
            </div>
            <div class="mini-field">
              <label for="mailContent">MESSAGE</label>
              <textarea id="mailContent" rows="2" placeholder="Mail content / message body..."></textarea>
            </div>
            <div class="row" style="align-items:flex-end;">
              <div class="mini-field grow" style="min-width:170px;">
                <label for="mailAttachItemId">ATTACH ITEM ID</label>
                <input id="mailAttachItemId" placeholder="Optional (e.g. item_diamond)" />
              </div>
              <div class="mini-field" style="width:88px;">
                <label for="mailAttachCount">QTY</label>
                <input id="mailAttachCount" type="number" min="1" value="1000" title="Attachment count" />
              </div>
              <button class="primary sm" id="btnSendMail" style="height:30px;">Send Mail</button>
            </div>
            <div class="notice" id="mailNotice" style="display:none;margin-top:0;"></div>
          </div>
        </section>

        <section class="sub-card" id="unhandledPacketsCard">
          <div class="sub-card-hd">
            <span class="card-title"><span class="slash">//</span>UNHANDLED CS TELEMETRY</span>
            <div class="row-nowrap" style="gap:5px;">
              <span class="badge warn" id="unhandledSummaryBadge">0 / 0</span>
              <button class="sm" id="btnRefreshUnhandled">Refresh</button>
              <button class="sm danger" id="btnClearUnhandled">Clear</button>
            </div>
          </div>
          <div class="sub-card-bd stack-sm">
            <div class="table-wrap" style="max-height:200px;">
              <table>
                <thead>
                  <tr>
                    <th style="width:64px;">Count</th>
                    <th>Msg Name</th>
                    <th style="width:72px;">Msg ID</th>
                    <th style="width:80px;">Bytes</th>
                    <th style="width:88px;">Last UID</th>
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
    </section>

    <!-- TAB 2: ROSTER & WEAPONS -->
    <section class="tab-pane" id="pane-roster">
      <div class="stack">
        <!-- Module 1: Operator Roster -->
        <section class="sub-card">
          <div class="sub-card-hd">
            <div class="row-nowrap" style="gap:8px;">
              <span class="card-title"><span class="slash">//</span>OPERATOR ROSTER</span>
              <span class="badge warn" id="charCountBadge">0 OPS</span>
            </div>
            <div class="row-nowrap" style="gap:6px;">
              <input id="rosterCharFilter" class="roster-search" placeholder="Filter charId / objId..." />
              <button class="sm btn-accent-outline" data-gm="char max all">Max All Chars</button>
            </div>
          </div>
          <div class="sub-card-bd stack-sm">
            <div class="roster-toolbar">
              <div class="mini-field grow" style="min-width:190px;">
                <label for="addCharId">CHAR ID</label>
                <input id="addCharId" placeholder="e.g. chr_0026_lastrite" />
              </div>
              <div class="mini-field" style="width:74px;">
                <label for="addCharLv">LV</label>
                <input id="addCharLv" type="number" min="1" max="90" value="90" title="Level" />
              </div>
              <div class="mini-field" style="width:70px;">
                <label for="addCharPot">POT</label>
                <input id="addCharPot" type="number" min="0" max="5" value="5" title="Potential" />
              </div>
              <button class="primary" id="btnAddChar">Add / Update Char</button>
            </div>

            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th style="width:70px;">Obj</th>
                    <th>Operator</th>
                    <th style="width:74px;">Lv</th>
                    <th style="width:66px;">Break</th>
                    <th style="width:126px;">Potential</th>
                    <th>Weapon</th>
                    <th style="width:210px;">Quick Actions</th>
                  </tr>
                </thead>
                <tbody id="charTableBody"></tbody>
              </table>
            </div>
          </div>
        </section>

        <!-- Module 2: Arsenal & Weapons -->
        <section class="sub-card">
          <div class="sub-card-hd">
            <div class="row-nowrap" style="gap:8px;">
              <span class="card-title"><span class="slash">//</span>ARSENAL &amp; WEAPONS</span>
              <span class="badge warn" id="wpnCountBadge">0 WPNS</span>
            </div>
            <div class="row-nowrap" style="gap:6px;">
              <input id="rosterWpnFilter" class="roster-search" placeholder="Filter weaponId / owner..." />
              <button class="sm btn-accent-outline" data-gm="weapon max all">Max All Weapons</button>
            </div>
          </div>
          <div class="sub-card-bd stack-sm">
            <div class="roster-toolbar">
              <div class="mini-field grow" style="min-width:190px;">
                <label for="addWpnId">WEAPON ID</label>
                <input id="addWpnId" placeholder="e.g. wpn_claym_0013" />
              </div>
              <div class="mini-field" style="width:74px;">
                <label for="addWpnLv">LV</label>
                <input id="addWpnLv" type="number" min="1" max="90" value="90" title="Level" />
              </div>
              <div class="mini-field" style="width:68px;">
                <label for="addWpnBrk">BRK</label>
                <input id="addWpnBrk" type="number" min="0" max="4" value="4" title="Break" />
              </div>
              <div class="mini-field" style="width:68px;">
                <label for="addWpnRef">REF</label>
                <input id="addWpnRef" type="number" min="0" max="5" value="5" title="Refine" />
              </div>
              <button class="primary" id="btnAddWpn">Add Weapon</button>
            </div>

            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th style="width:74px;">Inst</th>
                    <th>Weapon</th>
                    <th style="width:74px;">Lv</th>
                    <th style="width:66px;">Break</th>
                    <th style="width:124px;">Refine</th>
                    <th>Equipped By</th>
                    <th style="width:88px;">Action</th>
                  </tr>
                </thead>
                <tbody id="weaponTableBody"></tbody>
              </table>
            </div>
          </div>
        </section>
      </div>
    </section>

    <!-- TAB 3: BOX IMPORT & SAVE I/O -->
    <section class="tab-pane" id="pane-box">
      <div class="box-split">
        <div class="stack-sm">
          <div class="row">
            <div class="seg-group" aria-label="Import Mode">
              <button type="button" class="sm active" id="btnBoxModeMerge" data-box-mode="merge">Merge</button>
              <button type="button" class="sm" id="btnBoxModeReplace" data-box-mode="replace">Replace</button>
            </div>
            <button id="btnLoadBox">Export Current Box</button>
            <button id="btnLoadExampleBox">Load Example Box</button>
            <button type="button" class="quiet" id="btnFormatBox">Format</button>
            <span class="grow"></span>
            <button class="primary" id="btnImportBox">Import Box JSON</button>
          </div>

          <div class="editor-chassis">
            <div class="editor-bar">
              <span><span class="slash">//</span> BOX_LOADOUT.JSON</span>
              <div class="row-nowrap" style="gap:8px;">
                <span class="muted" id="boxJsonStats">0 lines</span>
                <span class="badge" id="boxJsonState">EMPTY</span>
              </div>
            </div>
            <textarea id="boxJsonEditor" rows="18" spellcheck="false" placeholder="Paste offline Box JSON here, or click Export Current Box / Load Example Box..."></textarea>
          </div>
          <div class="notice" id="boxNotice" style="display:none;margin-top:0;"></div>
        </div>

        <aside class="save-io-card stack">
          <div class="sec-hd" style="margin-bottom:0;">
            <span class="sec-kicker"><span class="slash">//</span>FULL SAVE SNAPSHOT I/O</span>
            <span class="badge inverted" id="boxTargetUid">NONE</span>
          </div>
          <p class="muted" style="margin:0;line-height:1.5;font-family:var(--sans);font-size:12px;">
            Export or restore a complete Schema v3 offline player save (<span class="mono">.json</span>) directly into the selected UID. Live sessions reload seamlessly.
          </p>
          <button id="btnDownloadSave" style="width:100%;padding:9px 12px;">
            <svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
              <path d="M8 2.5V10.5M4.5 7.5L8 11L11.5 7.5M2.5 13.5H13.5"/>
            </svg>
            Download Full Save (.json)
          </button>

          <div class="save-dropzone" id="saveDropzone">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
              <path d="M12 16V4M7.5 8.5L12 4L16.5 8.5"/>
              <path d="M4 15V19H20V15"/>
            </svg>
            <div style="font-weight:700;font-size:12px;">Drop Schema v3 .save.json here or browse</div>
            <div class="muted" style="font-size:10px;">Replaces active UID save &amp; syncs live session</div>
            <input type="file" id="uploadSaveFile" accept=".json,application/json" style="display:none;" />
            <button type="button" class="btn-accent-outline sm" id="btnUploadSave">Import Full Save (.json)</button>
          </div>

          <div class="schema-hints">
            <span class="sec-kicker"><span class="slash">//</span>BOX LOADOUT FIELDS</span>
            <div class="schema-chips">
              <span class="badge">characters[]</span>
              <span class="badge">extraWeapons[]</span>
              <span class="badge">teams[]</span>
              <span class="badge">wallet</span>
              <span class="badge">items</span>
              <span class="badge">replaceExistingRoster</span>
            </div>
            <span class="muted" style="font-size:10px;line-height:1.45;">100% offline JSON import — never touches official client credentials or directories.</span>
          </div>
        </aside>
      </div>
    </section>

    <!-- TAB 4: GACHA PROTOCOL -->
    <section class="tab-pane" id="pane-gacha">
      <div class="stack">
        <div class="gacha-top-bar">
          <div class="switch-row">
            <label class="ef-switch">
              <input type="checkbox" id="gcEnabled" />
              <span class="ef-switch-track"><span class="ef-switch-thumb"></span></span>
              <span class="ef-switch-meta">
                <span class="ef-switch-title">HEADHUNTING SYSTEM</span>
                <span class="ef-switch-key">enabled</span>
              </span>
              <span class="ef-switch-state"></span>
            </label>

            <label class="ef-switch">
              <input type="checkbox" id="gcUnlockAll" />
              <span class="ef-switch-track"><span class="ef-switch-thumb"></span></span>
              <span class="ef-switch-meta">
                <span class="ef-switch-title">UNLOCK ALL OPERATORS</span>
                <span class="ef-switch-key">unlock_all_chars</span>
              </span>
              <span class="ef-switch-state"></span>
            </label>
          </div>

          <div class="row-nowrap">
            <button id="btnReloadGachaDisk">Reload From Disk</button>
            <button class="primary" id="btnSaveGacha">Save &amp; Hot-Reload</button>
          </div>
        </div>

        <div class="rates-grid">
          <!-- Character Rates Card -->
          <section class="sub-card">
            <div class="sub-card-hd">
              <span class="card-title"><span class="slash">//</span>CHARACTER HEADHUNTING RATES</span>
              <span class="badge warn" id="charPoolsBadge">-- POOLS</span>
            </div>
            <div class="sub-card-bd">
              <div class="kpi-strip">
                <div class="kpi-tile">
                  <div class="kpi-k">6★ BASE</div>
                  <div class="kpi-v r6" id="kpiCr6Base">0.80%</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">SOFT PITY</div>
                  <div class="kpi-v acc" id="kpiCrSoft">@65 +5.0%</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">HARD PITY</div>
                  <div class="kpi-v" id="kpiCrHard">80</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">GUARANTEE</div>
                  <div class="kpi-v ok" id="kpiCrGuar">120</div>
                </div>
              </div>

              <div class="pity-bar-wrap">
                <div class="pity-bar-labels">
                  <span>0 PULLS</span>
                  <span id="pityCrMidLabel">SOFT 65 → HARD 80</span>
                  <span id="pityCrEndLabel">GUAR 120</span>
                </div>
                <div class="pity-bar-track">
                  <div class="pity-seg-base" id="pityCrSegBase" style="width:54%;"></div>
                  <div class="pity-seg-soft" id="pityCrSegSoft" style="width:13%;"></div>
                  <div class="pity-seg-guar" id="pityCrSegGuar" style="width:33%;"></div>
                </div>
                <div class="pity-legend">
                  <span class="legend-item"><span class="legend-dot base"></span>Base Rate</span>
                  <span class="legend-item"><span class="legend-dot soft"></span>Soft Pity Ramp</span>
                  <span class="legend-item"><span class="legend-dot guar"></span>Featured Guarantee</span>
                </div>
              </div>

              <div class="param-grid">
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">6★ Base Rate</span><span class="param-key">star6_base_rate</span></div>
                  <div class="param-input-wrap"><input type="number" id="cr6Base" /><span class="param-suffix" id="sfxCr6Base">0.80%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">5★ Base Rate</span><span class="param-key">star5_base_rate</span></div>
                  <div class="param-input-wrap"><input type="number" id="cr5Base" /><span class="param-suffix" id="sfxCr5Base">8.00%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">6★ Hard Pity</span><span class="param-key">star6_hard_pity</span></div>
                  <div class="param-input-wrap"><input type="number" id="cr6Hard" /><span class="param-suffix muted-sfx">pulls</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Soft Pity Start</span><span class="param-key">star6_soft_pity_start</span></div>
                  <div class="param-input-wrap"><input type="number" id="cr6SoftStart" /><span class="param-suffix muted-sfx">pull</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Soft Pity Step</span><span class="param-key">star6_soft_pity_step</span></div>
                  <div class="param-input-wrap"><input type="number" id="cr6SoftStep" /><span class="param-suffix" id="sfxCr6SoftStep">+5.00%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Featured Guarantee</span><span class="param-key">featured_hard_guarantee</span></div>
                  <div class="param-input-wrap"><input type="number" id="crFeatHard" /><span class="param-suffix muted-sfx">pulls</span></div>
                </div>
              </div>
            </div>
          </section>

          <!-- Weapon Rates Card -->
          <section class="sub-card">
            <div class="sub-card-hd">
              <span class="card-title"><span class="slash">//</span>WEAPON ARSENAL RATES</span>
              <span class="badge warn" id="wpnPoolsBadge">-- POOLS</span>
            </div>
            <div class="sub-card-bd">
              <div class="kpi-strip">
                <div class="kpi-tile">
                  <div class="kpi-k">6★ BASE</div>
                  <div class="kpi-v r6" id="kpiWr6Base">4.00%</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">5★ BASE</div>
                  <div class="kpi-v acc" id="kpiWr5Base">15.00%</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">HARD PITY</div>
                  <div class="kpi-v" id="kpiWrHard">40</div>
                </div>
                <div class="kpi-tile">
                  <div class="kpi-k">GUARANTEE</div>
                  <div class="kpi-v ok" id="kpiWrGuar">80</div>
                </div>
              </div>

              <div class="pity-bar-wrap">
                <div class="pity-bar-labels">
                  <span>0 PULLS</span>
                  <span id="pityWrMidLabel">HARD 40</span>
                  <span id="pityWrEndLabel">GUAR 80</span>
                </div>
                <div class="pity-bar-track">
                  <div class="pity-seg-base" id="pityWrSegBase" style="width:50%;"></div>
                  <div class="pity-seg-soft" id="pityWrSegSoft" style="width:0%;"></div>
                  <div class="pity-seg-guar" id="pityWrSegGuar" style="width:50%;"></div>
                </div>
                <div class="pity-legend">
                  <span class="legend-item"><span class="legend-dot base"></span>Base Rate</span>
                  <span class="legend-item"><span class="legend-dot soft"></span>Soft Pity Ramp</span>
                  <span class="legend-item"><span class="legend-dot guar"></span>Featured Guarantee</span>
                </div>
              </div>

              <div class="param-grid">
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">6★ Base Rate</span><span class="param-key">star6_base_rate</span></div>
                  <div class="param-input-wrap"><input type="number" id="wr6Base" /><span class="param-suffix" id="sfxWr6Base">4.00%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">5★ Base Rate</span><span class="param-key">star5_base_rate</span></div>
                  <div class="param-input-wrap"><input type="number" id="wr5Base" /><span class="param-suffix" id="sfxWr5Base">15.00%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">6★ Hard Pity</span><span class="param-key">star6_hard_pity</span></div>
                  <div class="param-input-wrap"><input type="number" id="wr6Hard" /><span class="param-suffix muted-sfx">pulls</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Soft Pity Start</span><span class="param-key">star6_soft_pity_start</span></div>
                  <div class="param-input-wrap"><input type="number" id="wr6SoftStart" /><span class="param-suffix muted-sfx">pull</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Soft Pity Step</span><span class="param-key">star6_soft_pity_step</span></div>
                  <div class="param-input-wrap"><input type="number" id="wr6SoftStep" /><span class="param-suffix" id="sfxWr6SoftStep">+0.00%</span></div>
                </div>
                <div class="param-field">
                  <div class="param-label-row"><span class="param-human">Featured Guarantee</span><span class="param-key">featured_hard_guarantee</span></div>
                  <div class="param-input-wrap"><input type="number" id="wrFeatHard" /><span class="param-suffix muted-sfx">pulls</span></div>
                </div>
              </div>
            </div>
          </section>
        </div>

        <section class="gacha-footer">
          <div class="sec-hd" style="margin-bottom:0;">
            <span class="sec-kicker"><span class="slash">//</span>PROTOCOL PARAMETERS &amp; STARTER ROSTER</span>
            <span class="badge ok">HOT-RELOAD ACTIVE</span>
          </div>
          <div class="gacha-foot-metrics">
            <div class="gacha-foot-cell">
              <div class="gacha-foot-k">RATE SCALE (BPS)</div>
              <div class="gacha-foot-v">10,000 = 100.00%</div>
            </div>
            <div class="gacha-foot-cell">
              <div class="gacha-foot-k">ACTIVE POOLS</div>
              <div class="gacha-foot-v" id="gachaTotalPools">-- (-- CHAR / -- WPN)</div>
            </div>
            <div class="gacha-foot-cell">
              <div class="gacha-foot-k">CONFIG SOURCE</div>
              <div class="gacha-foot-v">GachaConfig.json</div>
            </div>
            <div class="gacha-foot-cell">
              <div class="gacha-foot-k">STARTER OPERATORS</div>
              <div class="gacha-foot-v" id="gachaStarterCount">0 OPS</div>
            </div>
          </div>
          <div class="starter-row" id="gachaStarterChips">
            <span class="muted">No starter_char_ids configured.</span>
          </div>
        </section>

        <div class="notice" id="gachaNotice" style="display:none;margin-top:0;"></div>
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
    charMetaByNum: {},
    weaponMetaByNum: {},
    levelNumToStr: {},
    levelStrSet: {},
    lastCatalog: null,
    catalogFilter: 'ALL',
    boxReplaceMode: false,
    bookmarks: [],
    worldRows: [],
    cmdHistory: [],
    cmdHistIdx: -1
  };

  const $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;' }[c]));
  const fmtNum = v => Number.isFinite(Number(v)) ? Number(v).toFixed(1) : '0.0';
  const fmtPct = (v, digits = 2) => {
    const n = Number(v);
    return Number.isFinite(n) ? (n / 100).toFixed(digits) + '%' : '0.00%';
  };

  function syncThemeLabel() {
    const theme = document.documentElement.getAttribute('data-theme') || 'dark';
    $('themeToggleLabel').textContent = theme === 'light' ? 'PAPER' : 'DARK';
  }
  syncThemeLabel();

  $('btnThemeToggle').addEventListener('click', () => {
    const cur = document.documentElement.getAttribute('data-theme') || 'dark';
    const next = cur === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-theme', next);
    try { localStorage.setItem('ef_gm_theme', next); } catch {}
    syncThemeLabel();
  });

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
    div.className = 'log-entry ' + (ok ? 'is-ok' : 'is-err');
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

  function syncGachaVisuals() {
    const cr6 = Number($('cr6Base').value) || 0;
    const cr5 = Number($('cr5Base').value) || 0;
    const crHard = Math.max(1, Number($('cr6Hard').value) || 0);
    const crSoft = Math.max(0, Number($('cr6SoftStart').value) || 0);
    const crStep = Number($('cr6SoftStep').value) || 0;
    const crGuar = Math.max(crHard, Number($('crFeatHard').value) || 0);

    $('sfxCr6Base').textContent = fmtPct(cr6);
    $('sfxCr5Base').textContent = fmtPct(cr5);
    $('sfxCr6SoftStep').textContent = '+' + fmtPct(crStep);
    $('kpiCr6Base').textContent = fmtPct(cr6);
    $('kpiCrSoft').textContent = crStep > 0 ? ('@' + crSoft + ' +' + fmtPct(crStep, 1)) : 'NONE';
    $('kpiCrHard').textContent = String(crHard);
    $('kpiCrGuar').textContent = String(crGuar);

    const crBasePct = Math.min(100, (Math.min(crSoft, crHard) / crGuar) * 100);
    const crSoftPct = Math.max(0, Math.min(100 - crBasePct, ((crHard - Math.min(crSoft, crHard)) / crGuar) * 100));
    const crGuarPct = Math.max(0, 100 - crBasePct - crSoftPct);
    $('pityCrSegBase').style.width = crBasePct.toFixed(1) + '%';
    $('pityCrSegSoft').style.width = crSoftPct.toFixed(1) + '%';
    $('pityCrSegGuar').style.width = crGuarPct.toFixed(1) + '%';
    $('pityCrMidLabel').textContent = crStep > 0 ? ('SOFT ' + crSoft + ' → HARD ' + crHard) : ('HARD ' + crHard);
    $('pityCrEndLabel').textContent = 'GUAR ' + crGuar;

    const wr6 = Number($('wr6Base').value) || 0;
    const wr5 = Number($('wr5Base').value) || 0;
    const wrHard = Math.max(1, Number($('wr6Hard').value) || 0);
    const wrSoft = Math.max(0, Number($('wr6SoftStart').value) || 0);
    const wrStep = Number($('wr6SoftStep').value) || 0;
    const wrGuar = Math.max(wrHard, Number($('wrFeatHard').value) || 0);

    $('sfxWr6Base').textContent = fmtPct(wr6);
    $('sfxWr5Base').textContent = fmtPct(wr5);
    $('sfxWr6SoftStep').textContent = '+' + fmtPct(wrStep);
    $('kpiWr6Base').textContent = fmtPct(wr6);
    $('kpiWr5Base').textContent = fmtPct(wr5);
    $('kpiWrHard').textContent = String(wrHard);
    $('kpiWrGuar').textContent = String(wrGuar);

    const wrBasePct = Math.min(100, (Math.min(wrSoft, wrHard) / wrGuar) * 100);
    const wrSoftPct = Math.max(0, Math.min(100 - wrBasePct, ((wrHard - Math.min(wrSoft, wrHard)) / wrGuar) * 100));
    const wrGuarPct = Math.max(0, 100 - wrBasePct - wrSoftPct);
    $('pityWrSegBase').style.width = wrBasePct.toFixed(1) + '%';
    $('pityWrSegSoft').style.width = wrSoftPct.toFixed(1) + '%';
    $('pityWrSegGuar').style.width = wrGuarPct.toFixed(1) + '%';
    $('pityWrMidLabel').textContent = wrStep > 0 ? ('SOFT ' + wrSoft + ' → HARD ' + wrHard) : ('HARD ' + wrHard);
    $('pityWrEndLabel').textContent = 'GUAR ' + wrGuar;
  }

  function syncBoxEditorState() {
    const raw = $('boxJsonEditor').value;
    const lines = raw ? raw.split(/\r?\n/).length : 0;
    $('boxJsonStats').textContent = lines + ' line' + (lines === 1 ? '' : 's');
    const stEl = $('boxJsonState');
    if (!raw.trim()) {
      stEl.className = 'badge';
      stEl.textContent = 'EMPTY';
      return;
    }
    try {
      const parsed = JSON.parse(raw);
      stEl.className = 'badge ok';
      stEl.textContent = 'VALID JSON';
      if (parsed && typeof parsed === 'object' && typeof parsed.replaceExistingRoster === 'boolean') {
        state.boxReplaceMode = parsed.replaceExistingRoster;
        updateBoxModeButtons();
      }
    } catch {
      stEl.className = 'badge err';
      stEl.textContent = 'SYNTAX ERR';
    }
  }

  function updateBoxModeButtons() {
    $('btnBoxModeMerge').classList.toggle('active', !state.boxReplaceMode);
    $('btnBoxModeReplace').classList.toggle('active', state.boxReplaceMode);
  }

  function setBoxReplaceMode(replace) {
    state.boxReplaceMode = !!replace;
    updateBoxModeButtons();
    const raw = $('boxJsonEditor').value.trim();
    if (!raw) return;
    try {
      const obj = JSON.parse(raw);
      if (obj && typeof obj === 'object' && !Array.isArray(obj)) {
        obj.replaceExistingRoster = state.boxReplaceMode;
        $('boxJsonEditor').value = JSON.stringify(obj, null, 2);
        syncBoxEditorState();
      }
    } catch {}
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
    const onlineText = (st.onlineUids && st.onlineUids.length) ? ('ON: ' + st.onlineUids.join(', ')) : '0 ONLINE';
    $('onlineUidBar').textContent = onlineText;
    $('onlineUidBar').title = onlineText;

    const charPools = st.tables?.gachaCharPools ?? 0;
    const wpnPools = st.tables?.gachaWeaponPools ?? 0;
    const totalPools = st.tables?.gachaPools ?? (charPools + wpnPools);
    $('charPoolsBadge').textContent = charPools + ' POOLS';
    $('wpnPoolsBadge').textContent = wpnPools + ' POOLS';
    $('gachaTotalPools').textContent = totalPools + ' (' + charPools + ' CHAR / ' + wpnPools + ' WPN)';

    const gc = st.gachaConfig || {};
    const starters = Array.isArray(gc.starter_char_ids) ? gc.starter_char_ids : [];
    $('gachaStarterCount').textContent = starters.length + ' OPS';
    $('gachaStarterChips').innerHTML = starters.length
      ? ('<span class="tier-tag">STARTERS</span>' + starters.map(id => '<span class="badge">' + esc(id) + '</span>').join(''))
      : '<span class="muted">No starter_char_ids configured.</span>';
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

    syncGachaVisuals();
  }

  async function loadBaseCatalog() {
    const [cat, lvData] = await Promise.all([
      api('/api/admin/catalog?limit=50'),
      api('/api/admin/world/entities?type=level&limit=200').catch(() => null)
    ]);
    for (const c of (cat.characters || [])) {
      state.charNumToStr[c.numId] = c.id;
      state.charMetaByNum[c.numId] = c;
    }
    for (const w of (cat.weapons || [])) {
      state.itemNumToStr[w.numId] = w.id;
      state.weaponMetaByNum[w.numId] = w;
    }
    for (const lv of ((lvData && lvData.levels) || cat.levels || [])) {
      if (lv.numId) state.levelNumToStr[lv.numId] = lv.id;
      if (lv.id) state.levelStrSet[lv.id] = true;
    }
    state.lastCatalog = cat;
    renderCatalogList(cat);
  }

  async function searchCatalog() {
    const q = $('catalogQuery').value.trim();
    const cat = await api('/api/admin/catalog?q=' + encodeURIComponent(q) + '&limit=60');
    state.lastCatalog = cat;
    renderCatalogList(cat);
  }

  function renderCatalogList(cat) {
    const box = $('catalogResults');
    if (!cat) return;
    const f = state.catalogFilter;
    const rows = [];
    if (f === 'ALL' || f === 'CHAR') {
      for (const c of (cat.characters || []).slice(0, f === 'ALL' ? 18 : 60)) {
        rows.push({ kind: 'CHAR', id: c.id, info: c.rarity + '★ / wpn ' + c.weaponType });
      }
    }
    if (f === 'ALL' || f === 'WPN') {
      for (const w of (cat.weapons || []).slice(0, f === 'ALL' ? 18 : 60)) {
        rows.push({ kind: 'WPN', id: w.id, info: w.rarity + '★ ' + (w.engName || '') });
      }
    }
    if (f === 'ALL' || f === 'ITEM') {
      for (const it of (cat.items || []).slice(0, f === 'ALL' ? 18 : 60)) {
        rows.push({ kind: 'ITEM', id: it.id, info: it.name || ('type ' + it.type) });
      }
    }
    if (f === 'ALL' || f === 'MSN') {
      for (const m of (cat.missions || []).slice(0, f === 'ALL' ? 12 : 50)) {
        rows.push({ kind: 'MSN', id: m.id, info: 'T' + m.missionType + (m.levelId ? (' · ' + m.levelId) : '') });
      }
    }
    if (f === 'ALL' || f === 'FAC') {
      for (const fb of (cat.factoryBuildings || []).slice(0, f === 'ALL' ? 12 : 50)) {
        rows.push({ kind: 'FAC', id: fb.id, info: fb.name || ('type ' + fb.type) });
      }
    }
    if (f === 'ALL' || f === 'TP') {
      for (const tp of (cat.teleports || []).slice(0, f === 'ALL' ? 12 : 50)) {
        rows.push({ kind: 'TP', id: tp.id, info: tp.sceneId });
      }
      for (const lv of (cat.levels || []).slice(0, f === 'ALL' ? 10 : 40)) {
        rows.push({ kind: 'LVL', id: lv.id, info: '#' + lv.numId });
      }
    }

    if (!rows.length) {
      box.innerHTML = '<div class="catalog-item"><span class="muted">No matches</span></div>';
      return;
    }
    box.innerHTML = rows.map(r =>
      '<div class="catalog-item" data-id="' + esc(r.id) + '" data-kind="' + esc(r.kind) + '" title="' + esc(r.id + ' — ' + r.info) + '">' +
        '<span class="cat-main"><span class="kind-tag ' + esc(r.kind) + '">' + esc(r.kind) + '</span><span class="cat-id">' + esc(r.id) + '</span></span>' +
        '<span class="cat-info">' + esc(r.info) + '</span>' +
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
        '<div class="player-row-top">' +
          '<span class="player-uid-wrap"><span class="dot ' + (p.online ? 'online' : '') + '"></span><span>' + esc(p.uid) + '</span></span>' +
          '<span class="badge">Lv' + esc(p.level) + '</span>' +
        '</div>' +
        '<div class="player-row-sub">' +
          '<span class="player-role">' + esc(p.roleName) + '</span>' +
          '<span class="player-meta">' + esc(p.charCount) + 'C · ' + esc(p.weaponCount) + 'W</span>' +
        '</div>' +
      '</div>';
    }).join('');
  }

  async function selectPlayer(uid) {
    state.uid = uid;
    $('activeUidBadge').textContent = uid || 'NONE';
    $('mailTargetBadge').textContent = 'UID: ' + (uid || '-');
    $('boxTargetUid').textContent = uid || 'NONE';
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
    const presetBadge = $('sumPresetBadge');
    if (s.preset) {
      presetBadge.style.display = 'inline-flex';
      presetBadge.textContent = String(s.preset).toUpperCase();
      presetBadge.className = 'badge ' + (String(s.preset).toLowerCase() === 'story' ? 'info' : 'warn');
    } else {
      presetBadge.style.display = 'none';
    }

    $('sumLv').textContent = 'Lv ' + (s.adventure?.level ?? 1) + ' · W' + (s.adventure?.worldLevel ?? 1);
    const curAp = s.adventure?.curStamina ?? 0;
    const maxAp = Math.max(1, s.adventure?.maxStamina ?? 200);
    $('sumStamina').textContent = curAp + ' / ' + maxAp;
    $('sumStaminaBar').style.width = Math.min(100, Math.max(0, (curAp / maxAp) * 100)).toFixed(1) + '%';

    const lvId = s.scene?.levelId ?? 0;
    const rawSceneName = state.levelNumToStr[lvId] || '';
    const hasDistinctName = !!rawSceneName && rawSceneName !== ('#' + lvId);
    const sceneLabel = hasDistinctName ? (rawSceneName + ' (#' + lvId + ')') : ('#' + lvId);
    $('sumScene').textContent = hasDistinctName ? rawSceneName : ('#' + lvId);
    $('sumScene').title = sceneLabel;

    $('sumDiamond').textContent = (s.wallet?.item_diamond ?? 0).toLocaleString();
    $('sumGold').textContent = (s.wallet?.item_gold ?? 0).toLocaleString();
    $('sumRoster').textContent = (s.charBag?.chars?.length ?? 0) + 'C / ' + (s.itemBag?.weapons?.length ?? 0) + 'W';
    $('sumFactory').textContent = (s.factory?.unlockedTechNodes?.length ?? 0) + 'N / ' + (s.factory?.unlockedFormulas?.length ?? 0) + 'F';
    if (s.adventure?.level) $('progAdvLv').value = s.adventure.level;
    if (s.adventure?.worldLevel) $('progWorldLv').value = s.adventure.worldLevel;

    const sb = s.sandbox || s.Sandbox || {};
    const mult = Number(sb.charStatMultiplier ?? sb.CharStatMultiplier);
    const mlv = Number(sb.monsterLevelOverride ?? sb.MonsterLevelOverride);
    $('sandboxStatMult').value = (Number.isFinite(mult) && mult > 0) ? mult : 1;
    $('sandboxMonsterLv').value = Number.isFinite(mlv) ? Math.max(0, Math.round(mlv)) : 0;

    const pos = Array.isArray(s.scene?.position) ? s.scene.position : [0, 0, 0];
    $('curPosDisplay').textContent = 'POS: ' + sceneLabel + ' @ (' + fmtNum(pos[0]) + ', ' + fmtNum(pos[1]) + ', ' + fmtNum(pos[2]) + ')';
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
          '<button class="sm" data-gm="mission skip ' + esc(m.id) + '">Skip</button>' +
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
        actions.push('<button class="sm primary" data-gm="dungeon clear ' + esc(r.clearDungeonId) + '">Clear</button>');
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

  function renderPotentialPips(pot) {
    const n = Math.max(0, Math.min(5, Number(pot) || 0));
    let html = '<span class="pot-pips" title="Potential ' + n + '/5">';
    for (let i = 0; i < 5; i++) {
      html += '<span class="pot-diamond' + (i < n ? ' on' : '') + '"></span>';
    }
    html += '<span class="pip-lbl">P' + n + '</span></span>';
    return html;
  }

  function renderRefinePips(ref) {
    const n = Math.max(0, Math.min(5, Number(ref) || 0));
    let html = '<span class="ref-pips" title="Refine ' + n + '/5">';
    for (let i = 0; i < 5; i++) {
      html += '<span class="ref-seg' + (i < n ? ' on' : '') + '"></span>';
    }
    html += '<span class="pip-lbl">R' + n + '</span></span>';
    return html;
  }

  function renderRosterTables(s) {
    if (!s) return;
    const chars = s.charBag?.chars || [];
    const weapons = s.itemBag?.weapons || [];
    const wpnOwner = {};
    const wpnByInst = {};
    for (const w of weapons) {
      wpnByInst[w.instId] = state.itemNumToStr[w.templateId] || ('#' + w.templateId);
    }
    for (const c of chars) {
      if (c.weaponInstId) wpnOwner[c.weaponInstId] = state.charNumToStr[c.templateId] || ('#' + c.templateId);
    }

    const cFilter = ($('rosterCharFilter').value || '').trim().toLowerCase();
    const filteredChars = cFilter ? chars.filter(c => {
      const cid = (state.charNumToStr[c.templateId] || String(c.templateId)).toLowerCase();
      return cid.includes(cFilter) || String(c.objId).includes(cFilter);
    }) : chars;

    $('charCountBadge').textContent = cFilter ? (filteredChars.length + ' / ' + chars.length + ' OPS') : (chars.length + ' OPS');

    $('charTableBody').innerHTML = filteredChars.map(c => {
      const cid = state.charNumToStr[c.templateId] || String(c.templateId);
      const meta = state.charMetaByNum[c.templateId];
      const rar = meta?.rarity || 0;
      const rCls = rar >= 6 ? 'r6' : (rar === 5 ? 'r5' : (rar === 4 ? 'r4' : (rar === 3 ? 'r3' : '')));
      const lvCls = Number(c.level) >= 90 ? ' max' : '';
      const brk = c.talents?.charBreak ?? 0;
      const wpnStr = c.weaponInstId
        ? ('<span class="wpn-chip"><span class="muted">#' + esc(c.weaponInstId) + '</span> ' + esc(wpnByInst[c.weaponInstId] || '') + '</span>')
        : '<span class="muted">—</span>';
      return '<tr>' +
        '<td class="muted">#' + esc(c.objId) + '</td>' +
        '<td><div class="entity-cell"><span class="rarity-bar ' + rCls + '"></span><span class="entity-id">' + esc(cid) + '</span>' + (rar ? '<span class="r-pill ' + rCls + '">' + rar + '★</span>' : '') + '</div></td>' +
        '<td><span class="lv-badge' + lvCls + '">LV ' + esc(c.level) + '</span></td>' +
        '<td><span class="brk-badge">B' + esc(brk) + '</span></td>' +
        '<td>' + renderPotentialPips(c.potentialLevel) + '</td>' +
        '<td>' + wpnStr + '</td>' +
        '<td class="row" style="gap:4px;">' +
          '<button class="sm btn-accent-outline" data-gm="char max ' + esc(cid) + '">Max</button>' +
          '<button class="sm" data-gm="char lv ' + esc(cid) + ' 90">Lv90</button>' +
          '<button class="sm" data-gm="char pot ' + esc(cid) + ' 5">Pot5</button>' +
          '<button class="sm" data-gm="char skill ' + esc(cid) + ' 12">Sk12</button>' +
        '</td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">No matching characters</td></tr>';

    const wFilter = ($('rosterWpnFilter').value || '').trim().toLowerCase();
    const filteredWpns = wFilter ? weapons.filter(w => {
      const wid = (state.itemNumToStr[w.templateId] || String(w.templateId)).toLowerCase();
      const meta = state.weaponMetaByNum[w.templateId];
      const eng = (meta?.engName || '').toLowerCase();
      const owner = (wpnOwner[w.instId] || '').toLowerCase();
      return wid.includes(wFilter) || eng.includes(wFilter) || owner.includes(wFilter) || String(w.instId).includes(wFilter);
    }) : weapons;

    $('wpnCountBadge').textContent = wFilter ? (filteredWpns.length + ' / ' + weapons.length + ' WPNS') : (weapons.length + ' WPNS');

    $('weaponTableBody').innerHTML = filteredWpns.map(w => {
      const wid = state.itemNumToStr[w.templateId] || String(w.templateId);
      const meta = state.weaponMetaByNum[w.templateId];
      const rar = meta?.rarity || 0;
      const rCls = rar >= 6 ? 'r6' : (rar === 5 ? 'r5' : (rar === 4 ? 'r4' : (rar === 3 ? 'r3' : '')));
      const eng = meta?.engName ? ('<span class="entity-sub">' + esc(meta.engName) + '</span>') : '';
      const lvCls = Number(w.weaponLv) >= 90 ? ' max' : '';
      const ownerHtml = wpnOwner[w.instId]
        ? ('<span class="wpn-chip">' + esc(wpnOwner[w.instId]) + '</span>')
        : '<span class="muted">—</span>';
      return '<tr>' +
        '<td class="muted">#' + esc(w.instId) + '</td>' +
        '<td><div class="entity-cell"><span class="rarity-bar ' + rCls + '"></span><span class="entity-id">' + esc(wid) + '</span>' + eng + (rar ? '<span class="r-pill ' + rCls + '">' + rar + '★</span>' : '') + '</div></td>' +
        '<td><span class="lv-badge' + lvCls + '">LV ' + esc(w.weaponLv) + '</span></td>' +
        '<td><span class="brk-badge">B' + esc(w.breakthroughLv) + '</span></td>' +
        '<td>' + renderRefinePips(w.refineLv) + '</td>' +
        '<td>' + ownerHtml + '</td>' +
        '<td><button class="sm btn-accent-outline" data-gm="weapon max ' + esc(w.instId) + '">Max</button></td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">No matching weapons</td></tr>';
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

  async function importSaveFile(file) {
    if (!file || !state.uid) {
      if (!state.uid) showNotice('boxNotice', false, 'Select a player UID first.');
      return;
    }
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
    const catFilterBtn = ev.target.closest('[data-cat-filter]');
    if (catFilterBtn) {
      state.catalogFilter = catFilterBtn.getAttribute('data-cat-filter') || 'ALL';
      document.querySelectorAll('.cat-pill').forEach(b => b.classList.toggle('active', b === catFilterBtn));
      renderCatalogList(state.lastCatalog);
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

  $('newUidInput').addEventListener('keydown', ev => {
    if (ev.key === 'Enter') $('btnCreateUid').click();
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
  $('btnCopyLog').addEventListener('click', async () => {
    const text = $('gmTerminal').innerText || '';
    const btn = $('btnCopyLog');
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        await navigator.clipboard.writeText(text);
      }
      btn.textContent = 'Copied';
      setTimeout(() => { btn.textContent = 'Copy'; }, 1200);
    } catch {
      btn.textContent = 'Copy';
    }
  });

  $('btnSearchCatalog').addEventListener('click', searchCatalog);
  $('catalogQuery').addEventListener('keydown', ev => { if (ev.key === 'Enter') searchCatalog(); });

  $('rosterCharFilter').addEventListener('input', () => renderRosterTables(state.currentSave));
  $('rosterWpnFilter').addEventListener('input', () => renderRosterTables(state.currentSave));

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

  $('btnBoxModeMerge').addEventListener('click', () => setBoxReplaceMode(false));
  $('btnBoxModeReplace').addEventListener('click', () => setBoxReplaceMode(true));
  $('boxJsonEditor').addEventListener('input', syncBoxEditorState);

  $('btnFormatBox').addEventListener('click', () => {
    const raw = $('boxJsonEditor').value.trim();
    if (!raw) return;
    try {
      const obj = JSON.parse(raw);
      $('boxJsonEditor').value = JSON.stringify(obj, null, 2);
      syncBoxEditorState();
      showNotice('boxNotice', true, 'Formatted Box JSON.');
    } catch (e) {
      showNotice('boxNotice', false, 'Invalid JSON: ' + e.message);
    }
  });

  $('btnLoadBox').addEventListener('click', async () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    try {
      const box = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/box');
      $('boxJsonEditor').value = JSON.stringify(box, null, 2);
      syncBoxEditorState();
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
      replaceExistingRoster: state.boxReplaceMode,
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
    syncBoxEditorState();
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

  $('btnUploadSave').addEventListener('click', ev => {
    ev.stopPropagation();
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    $('uploadSaveFile').click();
  });

  const dropzone = $('saveDropzone');
  dropzone.addEventListener('click', () => {
    if (!state.uid) return showNotice('boxNotice', false, 'Select a player UID first.');
    $('uploadSaveFile').click();
  });
  dropzone.addEventListener('dragover', ev => {
    ev.preventDefault();
    dropzone.classList.add('dragover');
  });
  dropzone.addEventListener('dragleave', () => dropzone.classList.remove('dragover'));
  dropzone.addEventListener('drop', async ev => {
    ev.preventDefault();
    dropzone.classList.remove('dragover');
    const file = ev.dataTransfer && ev.dataTransfer.files && ev.dataTransfer.files[0];
    if (file) await importSaveFile(file);
  });

  $('uploadSaveFile').addEventListener('change', async ev => {
    const file = ev.target.files && ev.target.files[0];
    ev.target.value = '';
    if (file) await importSaveFile(file);
  });

  ['cr6Base','cr5Base','cr6Hard','cr6SoftStart','cr6SoftStep','crFeatHard','wr6Base','wr5Base','wr6Hard','wr6SoftStart','wr6SoftStep','wrFeatHard'].forEach(id => {
    $(id).addEventListener('input', syncGachaVisuals);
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
