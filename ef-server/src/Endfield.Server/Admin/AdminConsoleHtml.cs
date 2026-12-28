namespace Endfield.Server.Admin;

public static class AdminConsoleHtml
{
    public const string PageHtml = """"
<!DOCTYPE html>
<html lang="en" data-theme="light">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Endfield GM Console // Protocol Terminal</title>
<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Cpolygon points='5,1 27,1 31,5 31,27 27,31 5,31 1,27 1,5' fill='%23111215' stroke='%23FFE600' stroke-width='1.5'/%3E%3Cpath d='M7 10H23L19 15H11L7 10Z' fill='%23FFE600'/%3E%3Cpath d='M9 17H25L20.5 22H9V17Z' fill='%23FFE600'/%3E%3C/svg%3E" />
<script>
(() => {
  try {
    const q = new URLSearchParams(window.location.search).get('theme');
    if (q === 'dark' || q === 'light') {
      document.documentElement.setAttribute('data-theme', q);
      return;
    }
    const saved = localStorage.getItem('ef_gm_theme_v2');
    if (saved === 'dark' || saved === 'light') {
      document.documentElement.setAttribute('data-theme', saved);
      return;
    }
  } catch {}
  document.documentElement.setAttribute('data-theme', 'light');
})();
</script>
<style>
  :root, [data-theme="light"] {
    color-scheme: light;
    --bg: #EFEFED;
    --surface-1: #FFFFFF;
    --surface-2: #F6F6F3;
    --surface-3: #EAEAE4;
    --surface-well: #F8F8F5;
    --hdr-bg: rgba(255, 255, 255, 0.93);
    --slab-bg: #111215;
    --slab-bg-2: #191B20;
    --slab-border: #282B34;
    --slab-ink: #F5F5F2;
    --slab-muted: #939AA8;
    --border: #D6D6D0;
    --border-strong: #B4B4AC;
    --border-ink: #111215;
    --border-subtle: rgba(17, 18, 21, 0.08);
    --text: #111215;
    --text-2: #434750;
    --muted: #6C717B;
    --accent: #FFE600;
    --accent-hover: #F2DA00;
    --accent-ink: #111215;
    --accent-text: #111215;
    --accent-ochre: #786000;
    --accent-soft: rgba(255, 230, 0, 0.24);
    --ok: #0E8F5B;
    --ok-dim: rgba(14, 143, 91, 0.11);
    --info: #0369A1;
    --info-dim: rgba(3, 105, 161, 0.10);
    --err: #D91E46;
    --err-dim: rgba(217, 30, 70, 0.10);
    --r6: #E04B00;
    --r6-bg: rgba(224, 75, 0, 0.10);
    --r6-pill-bg: #E04B00;
    --r6-pill-ink: #FFFFFF;
    --r6-pill-border: #B83C00;
    --r5: #8A6800;
    --r5-pill-bg: #FFF4BD;
    --r5-pill-ink: #664C00;
    --r5-pill-border: #C49B00;
    --r4: #5B21B6;
    --r4-bg: rgba(91, 33, 182, 0.08);
    --r3: #0369A1;
    --r3-bg: rgba(3, 105, 161, 0.08);
    --term-bg: #131417;
    --term-bar: #1B1D22;
    --term-foot: #0E1013;
    --term-text: #ECEEF0;
    --term-muted: #848B99;
    --term-border: #292C35;
    --pip-on-bg: #FFE600;
    --pip-on-border: #111215;
    --ref-empty: #E4E4DE;
    --ref-empty-border: #C4C4BC;
    --btn-dark-bg: #111215;
    --btn-dark-ink: #FFFFFF;
    --btn-dark-border: #111215;
    --btn-dark-hover-bg: #FFE600;
    --btn-dark-hover-ink: #111215;
    --btn-dark-hover-border: #111215;
    --sfx-bg: #EAEAE4;
    --sfx-ink: #111215;
    --shadow-card: 0 1px 2px rgba(17, 18, 21, 0.04);
    --shadow-slab: 4px 4px 0 rgba(17, 18, 21, 0.07);
    --shadow-pop: 0 16px 36px rgba(17, 18, 21, 0.16), 4px 4px 0 rgba(17, 18, 21, 0.08);
    --row-hover: #FAF9EE;
    --dropzone-bg: #F7F7F4;
    --select-chevron: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6' viewBox='0 0 10 6'%3E%3Cpath d='M1 1l4 4 4-4' fill='none' stroke='%23111215' stroke-width='1.5' stroke-linecap='square'/%3E%3C/svg%3E");
    --topo-bg: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='240' height='240' viewBox='0 0 240 240'%3E%3Cg fill='none' stroke='%23111215'%3E%3Cpath d='M0 24h240M0 48h240M0 72h240M0 96h240M0 120h240M0 144h240M0 168h240M0 192h240M0 216h240M24 0v240M48 0v240M72 0v240M96 0v240M120 0v240M144 0v240M168 0v240M192 0v240M216 0v240' stroke-opacity='0.042' stroke-width='0.5'/%3E%3Cpath d='M44 48h8M48 44v8M164 144h8M168 140v8M212 24h8M216 20v8' stroke-opacity='0.14' stroke-width='0.9'/%3E%3Cpath d='M-20 82 C44 48, 102 114, 166 76 S226 36, 264 68' stroke-opacity='0.05' stroke-width='1'/%3E%3Cpath d='M-20 184 C54 146, 124 218, 190 176 S230 156, 262 184' stroke-opacity='0.045' stroke-width='1'/%3E%3C/g%3E%3C/svg%3E");
    --sans: "Segoe UI", "PingFang SC", "Microsoft YaHei UI", system-ui, -apple-system, sans-serif;
    --mono: "Cascadia Mono", "JetBrains Mono", Consolas, ui-monospace, monospace;
  }

  [data-theme="dark"] {
    color-scheme: dark;
    --bg: #0D0E11;
    --surface-1: #16181D;
    --surface-2: #1D2027;
    --surface-3: #252932;
    --surface-well: #101216;
    --hdr-bg: rgba(16, 18, 22, 0.94);
    --slab-bg: #090A0D;
    --slab-bg-2: #121419;
    --slab-border: #2A2E38;
    --slab-ink: #F3F4F1;
    --slab-muted: #868D9B;
    --border: #262A33;
    --border-strong: #3A404D;
    --border-ink: #FFE600;
    --border-subtle: rgba(255, 255, 255, 0.06);
    --text: #F2F3EF;
    --text-2: #A6ADB9;
    --muted: #727987;
    --accent: #FFE600;
    --accent-hover: #FFF04D;
    --accent-ink: #0D0E11;
    --accent-text: #FFE600;
    --accent-ochre: #FFE600;
    --accent-soft: rgba(255, 230, 0, 0.12);
    --ok: #22D38A;
    --ok-dim: rgba(34, 211, 138, 0.13);
    --info: #38BDF8;
    --info-dim: rgba(56, 189, 248, 0.13);
    --err: #FB4766;
    --err-dim: rgba(251, 71, 102, 0.13);
    --r6: #FF6B1A;
    --r6-bg: rgba(255, 107, 26, 0.16);
    --r6-pill-bg: #FF6B1A;
    --r6-pill-ink: #0D0E11;
    --r6-pill-border: #FF853D;
    --r5: #FFE600;
    --r5-pill-bg: rgba(255, 230, 0, 0.14);
    --r5-pill-ink: #FFE600;
    --r5-pill-border: rgba(255, 230, 0, 0.55);
    --r4: #A78BFA;
    --r4-bg: rgba(167, 139, 250, 0.14);
    --r3: #38BDF8;
    --r3-bg: rgba(56, 189, 248, 0.14);
    --term-bg: #090A0D;
    --term-bar: #121419;
    --term-foot: #0C0D10;
    --term-text: #ECEEF0;
    --term-muted: #848B99;
    --term-border: #262A33;
    --pip-on-bg: #FFE600;
    --pip-on-border: #FFE600;
    --ref-empty: #2A2E38;
    --ref-empty-border: #3E4452;
    --btn-dark-bg: #242832;
    --btn-dark-ink: #F2F3EF;
    --btn-dark-border: #404656;
    --btn-dark-hover-bg: #FFE600;
    --btn-dark-hover-ink: #0D0E11;
    --btn-dark-hover-border: #FFE600;
    --sfx-bg: #1F232C;
    --sfx-ink: #FFE600;
    --shadow-card: 0 2px 6px rgba(0, 0, 0, 0.28);
    --shadow-slab: 0 4px 16px rgba(0, 0, 0, 0.42);
    --shadow-pop: 0 18px 42px rgba(0, 0, 0, 0.65);
    --row-hover: #1D2028;
    --dropzone-bg: #121419;
    --select-chevron: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6' viewBox='0 0 10 6'%3E%3Cpath d='M1 1l4 4 4-4' fill='none' stroke='%23A6ADB9' stroke-width='1.5' stroke-linecap='square'/%3E%3C/svg%3E");
    --topo-bg: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='240' height='240' viewBox='0 0 240 240'%3E%3Cg fill='none' stroke='%23FFFFFF'%3E%3Cpath d='M0 24h240M0 48h240M0 72h240M0 96h240M0 120h240M0 144h240M0 168h240M0 192h240M0 216h240M24 0v240M48 0v240M72 0v240M96 0v240M120 0v240M144 0v240M168 0v240M192 0v240M216 0v240' stroke-opacity='0.032' stroke-width='0.5'/%3E%3Cpath d='M44 48h8M48 44v8M164 144h8M168 140v8M212 24h8M216 20v8' stroke-opacity='0.10' stroke-width='0.9'/%3E%3Cpath d='M-20 82 C44 48, 102 114, 166 76 S226 36, 264 68' stroke-opacity='0.045' stroke-width='1'/%3E%3Cpath d='M-20 184 C54 146, 124 218, 190 176 S230 156, 262 184' stroke-opacity='0.04' stroke-width='1'/%3E%3C/g%3E%3C/svg%3E");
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

  /* 1. Top 2px Razor Rule */
  .top-razor {
    position: sticky;
    top: 0;
    z-index: 70;
    height: 2px;
    background: linear-gradient(90deg, #FFE600 0 180px, var(--border-ink) 180px 100%);
  }

  /* 2. Architectural 64px Sticky Top Bar */
  header.proto-header {
    position: sticky;
    top: 2px;
    z-index: 60;
    height: 64px;
    background: var(--hdr-bg);
    border-bottom: 1px solid var(--border);
    backdrop-filter: blur(10px);
  }

  .hdr-inner {
    max-width: 1360px;
    height: 100%;
    margin: 0 auto;
    padding: 0 32px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 16px;
  }

  .brand {
    display: flex;
    align-items: center;
    gap: 11px;
    min-width: 0;
    flex-shrink: 0;
  }

  .brand-mark {
    width: 32px;
    height: 32px;
    flex-shrink: 0;
    display: block;
  }

  .brand-stack {
    display: flex;
    flex-direction: column;
    justify-content: center;
    line-height: 1.12;
    min-width: 0;
  }

  .brand-kicker {
    display: flex;
    align-items: center;
    gap: 6px;
    font-family: var(--mono);
    font-size: 9px;
    font-weight: 700;
    letter-spacing: 0.14em;
    color: var(--muted);
    text-transform: uppercase;
    white-space: nowrap;
  }

  .micro-hazard {
    display: inline-block;
    width: 22px;
    height: 5px;
    flex-shrink: 0;
    background: repeating-linear-gradient(-45deg, #FFE600 0 3px, #111215 3px 6px);
  }

  [data-theme="dark"] .micro-hazard {
    background: repeating-linear-gradient(-45deg, #FFE600 0 3px, transparent 3px 6px);
  }

  .brand-title-row {
    display: flex;
    align-items: center;
    gap: 7px;
    margin-top: 3px;
  }

  .brand-title {
    font-family: var(--sans);
    font-size: 13px;
    font-weight: 800;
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
    padding: 2px 6px;
    background: var(--slab-bg);
    color: #FFE600;
    border: 1px solid var(--slab-bg);
    letter-spacing: 0.04em;
    white-space: nowrap;
  }

  [data-theme="dark"] .ver-chip {
    border-color: rgba(255, 230, 0, 0.45);
  }

  .live-pill {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    height: 22px;
    padding: 0 7px;
    background: var(--ok-dim);
    border: 1px solid var(--ok);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 10px;
    font-weight: 700;
    color: var(--ok);
    letter-spacing: 0.05em;
    white-space: nowrap;
  }

  .live-pill strong {
    color: var(--text);
    font-size: 10.5px;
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
    box-shadow: 0 0 0 2px var(--ok-dim);
    animation: efPulse 2.4s ease-in-out infinite;
  }

  @keyframes efPulse {
    0%, 100% { opacity: 1; }
    50% { opacity: 0.5; }
  }

  /* Center 4-Tab Nav */
  nav.tabs {
    display: flex;
    align-items: stretch;
    height: 64px;
    gap: 2px;
    flex-shrink: 0;
  }

  .tab {
    position: relative;
    display: inline-flex;
    align-items: center;
    gap: 7px;
    height: 100%;
    padding: 0 14px;
    background: transparent;
    border: none;
    border-bottom: 3px solid transparent;
    color: var(--text-2);
    font-family: var(--sans);
    font-size: 12px;
    font-weight: 700;
    letter-spacing: 0.06em;
    text-transform: uppercase;
    cursor: pointer;
    white-space: nowrap;
    transition: color 0.14s, background 0.14s, border-color 0.14s;
  }

  .tab:hover {
    color: var(--text);
    background: var(--surface-2);
    border-color: transparent;
  }

  .tab:active { transform: none; }

  .tab-idx {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 1px 5px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    color: var(--muted);
    background: var(--surface-3);
    letter-spacing: 0.04em;
    transition: background 0.14s, color 0.14s;
  }

  .tab.active {
    color: var(--text);
    font-weight: 800;
    border-bottom-color: #FFE600;
    background: transparent;
  }

  .tab.active .tab-idx {
    background: #111215;
    color: #FFE600;
  }

  [data-theme="dark"] .tab.active .tab-idx {
    background: #FFE600;
    color: #0D0E11;
  }

  /* Right Utility Cluster */
  .hdr-right {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-shrink: 0;
  }

  .save-anchor {
    position: relative;
  }

  .save-pill-btn {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    height: 34px;
    padding: 0 11px;
    background: var(--surface-1);
    border: 1px solid var(--border-ink);
    color: var(--text);
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    letter-spacing: 0.04em;
    cursor: pointer;
    white-space: nowrap;
    transition: background 0.14s, border-color 0.14s;
  }

  [data-theme="dark"] .save-pill-btn {
    border-color: var(--border-strong);
    background: var(--surface-2);
  }

  .save-pill-btn:hover,
  .save-pill-btn.open {
    background: var(--surface-2);
    border-color: var(--border-ink);
    color: var(--text);
  }

  .save-pill-btn .uid-k {
    font-size: 9px;
    letter-spacing: 0.08em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .save-pill-btn .uid-val {
    font-weight: 800;
    color: var(--text);
    max-width: 96px;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .save-pill-btn .caret {
    font-size: 10px;
    color: var(--muted);
    margin-left: 1px;
  }

  .hdr-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    height: 34px;
    padding: 0 11px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    color: var(--text);
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 700;
    letter-spacing: 0.06em;
    text-transform: uppercase;
    cursor: pointer;
    white-space: nowrap;
    transition: border-color 0.14s, background 0.14s, color 0.14s;
  }

  .hdr-btn:hover {
    background: var(--btn-dark-bg);
    border-color: var(--btn-dark-border);
    color: var(--btn-dark-ink);
  }

  [data-theme="dark"] .hdr-btn:hover {
    border-color: var(--accent);
    color: var(--accent);
    background: var(--surface-3);
  }

  .hdr-btn.icon-only {
    width: 34px;
    padding: 0;
  }

  .hdr-btn svg {
    width: 14px;
    height: 14px;
    flex-shrink: 0;
  }

  .icon-sun { display: block; }
  .icon-moon { display: none; }
  [data-theme="dark"] .icon-sun { display: none; }
  [data-theme="dark"] .icon-moon { display: block; }

  /* Player Registry Popover */
  .player-popover {
    position: absolute;
    top: calc(100% + 8px);
    right: 0;
    width: 340px;
    max-width: calc(100vw - 24px);
    background: var(--surface-1);
    border: 1px solid var(--border-ink);
    box-shadow: var(--shadow-pop);
    z-index: 90;
    display: none;
  }

  .player-popover.open {
    display: block;
  }

  .pop-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 10px 14px;
    background: var(--slab-bg);
    color: var(--slab-ink);
    border-bottom: 1px solid var(--slab-border);
  }

  .pop-hd-title {
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    letter-spacing: 0.10em;
    text-transform: uppercase;
  }

  .pop-hd-meta {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    color: #FFE600;
    max-width: 140px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .pop-bd {
    padding: 12px 14px 14px;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }

  .player-list {
    max-height: 240px;
    overflow-y: auto;
    border: 1px solid var(--border);
    background: var(--surface-well);
  }

  .player-item {
    display: flex;
    flex-direction: column;
    gap: 3px;
    padding: 9px 11px;
    border-bottom: 1px solid var(--border-subtle);
    border-left: 3px solid transparent;
    cursor: pointer;
    transition: background 0.12s, border-color 0.12s;
  }

  .player-item:last-child { border-bottom: none; }
  .player-item:hover { background: var(--row-hover); }
  .player-item.active {
    background: var(--accent-soft);
    border-left-color: #111215;
  }

  [data-theme="dark"] .player-item.active {
    border-left-color: #FFE600;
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
    font-weight: 800;
    color: var(--text);
  }

  .player-role {
    font-size: 11.5px;
    color: var(--text-2);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .player-meta {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 10.5px;
    color: var(--muted);
    white-space: nowrap;
  }

  /* Slide-Over Catalog Drawer */
  .drawer-backdrop {
    position: fixed;
    inset: 0;
    background: rgba(13, 14, 17, 0.44);
    z-index: 92;
    opacity: 0;
    visibility: hidden;
    pointer-events: none;
    transition: opacity 0.18s ease, visibility 0.18s ease;
  }

  .drawer-backdrop.open {
    opacity: 1;
    visibility: visible;
    pointer-events: auto;
  }

  .catalog-drawer {
    position: fixed;
    top: 0;
    right: 0;
    bottom: 0;
    width: 420px;
    max-width: 92vw;
    height: 100vh;
    background: var(--surface-1);
    border-left: 2px solid var(--border-ink);
    box-shadow: -12px 0 36px rgba(13, 14, 17, 0.25);
    z-index: 95;
    display: flex;
    flex-direction: column;
    transform: translateX(100%);
    visibility: hidden;
    pointer-events: none;
    transition: transform 0.2s cubic-bezier(0.2, 0.8, 0.2, 1), visibility 0.2s ease;
  }

  .catalog-drawer.open {
    transform: translateX(0);
    visibility: visible;
    pointer-events: auto;
  }

  .drawer-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 16px 18px;
    background: var(--slab-bg);
    color: var(--slab-ink);
    border-bottom: 2px solid #FFE600;
    flex-shrink: 0;
  }

  .drawer-title {
    font-family: var(--mono);
    font-size: 12px;
    font-weight: 800;
    letter-spacing: 0.10em;
    text-transform: uppercase;
  }

  .drawer-sub {
    font-family: var(--mono);
    font-size: 9.5px;
    color: var(--slab-muted);
    letter-spacing: 0.08em;
    margin-top: 2px;
  }

  .drawer-close {
    width: 30px;
    height: 30px;
    padding: 0;
    background: var(--slab-bg-2);
    border: 1px solid var(--slab-border);
    color: var(--slab-ink);
    font-family: var(--mono);
    font-size: 16px;
    line-height: 1;
  }

  .drawer-close:hover {
    background: #FFE600;
    color: #111215;
    border-color: #FFE600;
  }

  .drawer-controls {
    padding: 14px 18px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
    display: flex;
    flex-direction: column;
    gap: 10px;
    flex-shrink: 0;
  }

  .cat-filters {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }

  .cat-pill {
    padding: 3px 8px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.05em;
    background: var(--surface-1);
    border: 1px solid var(--border-strong);
    color: var(--text-2);
    cursor: pointer;
  }

  .cat-pill:hover {
    border-color: var(--border-ink);
    color: var(--text);
  }

  .cat-pill.active {
    background: #111215;
    border-color: #111215;
    color: #FFE600;
  }

  [data-theme="dark"] .cat-pill.active {
    background: #FFE600;
    border-color: #FFE600;
    color: #0D0E11;
  }

  .catalog-list {
    flex: 1 1 auto;
    overflow-y: auto;
    background: var(--surface-1);
  }

  .catalog-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 9px 18px;
    border-bottom: 1px solid var(--border-subtle);
    cursor: pointer;
    transition: background 0.1s;
  }

  .catalog-item:hover {
    background: var(--row-hover);
    box-shadow: inset 3px 0 0 #FFE600;
  }

  .cat-main {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
  }

  .cat-id {
    font-family: var(--mono);
    font-size: 11.5px;
    font-weight: 700;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .cat-info {
    font-family: var(--mono);
    font-size: 10.5px;
    color: var(--muted);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    max-width: 140px;
    flex-shrink: 0;
  }

  .kind-tag {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-width: 38px;
    padding: 1px 5px;
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 800;
    letter-spacing: 0.04em;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    color: var(--text-2);
    flex-shrink: 0;
  }

  .kind-tag.CHAR { border-color: var(--r6); color: var(--r6); background: var(--r6-bg); }
  .kind-tag.WPN { border-color: var(--r5-pill-border); color: var(--r5-pill-ink); background: var(--r5-pill-bg); }
  .kind-tag.ITEM { border-color: var(--info); color: var(--info); background: var(--info-dim); }
  .kind-tag.MSN { border-color: var(--ok); color: var(--ok); background: var(--ok-dim); }
  .kind-tag.FAC { border-color: var(--r4); color: var(--r4); background: var(--r4-bg); }
  .kind-tag.TP, .kind-tag.LVL { border-color: var(--border-ink); color: var(--text); background: var(--surface-3); }

  /* 3. Centered 1360px Workspace Canvas */
  .canvas {
    position: relative;
    z-index: 1;
    max-width: 1360px;
    margin: 0 auto;
    padding: 18px 32px 26px;
  }

  .tab-pane {
    display: none;
  }

  .tab-pane.active {
    display: flex;
    flex-direction: column;
    gap: 18px;
  }

  /* Shared Primitives */
  .card {
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
    position: relative;
    min-width: 0;
  }

  .card-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 11px 18px;
    background: var(--surface-1);
    border-bottom: 1px solid var(--border);
    min-width: 0;
  }

  .card-title {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    font-family: var(--sans);
    font-size: 12px;
    font-weight: 800;
    letter-spacing: 0.09em;
    text-transform: uppercase;
    color: var(--text);
    white-space: nowrap;
  }

  .idx-prefix {
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    color: var(--muted);
  }

  .slash {
    font-family: var(--mono);
    font-weight: 800;
    color: var(--accent-ochre);
  }

  .slab-slash {
    font-family: var(--mono);
    font-weight: 800;
    color: #FFE600;
  }

  .sec-kicker {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.10em;
    text-transform: uppercase;
    color: var(--text-2);
  }

  .stack { display: flex; flex-direction: column; gap: 16px; min-width: 0; }
  .stack-sm { display: flex; flex-direction: column; gap: 10px; min-width: 0; }
  .row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; min-width: 0; }
  .row-nowrap { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .grow { flex: 1 1 auto; min-width: 0; }
  .muted { color: var(--muted); font-size: 11.5px; font-family: var(--mono); }

  /* Form Controls */
  input, select, textarea {
    background: var(--surface-well);
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 7px 10px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 12px;
    line-height: 1.35;
    outline: none;
    border-radius: 0;
    min-width: 0;
    transition: border-color 0.14s, background 0.14s;
  }

  input::placeholder, textarea::placeholder {
    color: var(--muted);
    font-family: var(--sans);
    font-size: 11.5px;
  }

  input:focus, select:focus, textarea:focus {
    border-color: var(--border-ink);
    background: var(--surface-1);
  }

  select {
    appearance: none;
    -webkit-appearance: none;
    padding-right: 28px;
    font-weight: 700;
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
  }

  /* Buttons */
  button {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    background: var(--surface-1);
    color: var(--text);
    border: 1px solid var(--border-strong);
    padding: 7px 13px;
    font-family: var(--sans);
    font-size: 12px;
    font-weight: 700;
    letter-spacing: 0.03em;
    cursor: pointer;
    border-radius: 0;
    white-space: nowrap;
    transition: background 0.12s, border-color 0.12s, color 0.12s, transform 0.08s;
  }

  button:hover {
    background: var(--btn-dark-bg);
    border-color: var(--btn-dark-border);
    color: var(--btn-dark-ink);
  }

  [data-theme="dark"] button:hover {
    background: var(--surface-3);
    border-color: #FFE600;
    color: #FFE600;
  }

  button:active { transform: translateY(1px); }

  button.primary {
    background: #FFE600;
    color: #111215;
    border: none;
    box-shadow: inset 3px 0 0 #111215;
    font-weight: 800;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    clip-path: polygon(0 0, 100% 0, 100% calc(100% - 8px), calc(100% - 8px) 100%, 0 100%);
    padding: 8px 18px 8px 14px;
  }

  [data-theme="dark"] button.primary {
    box-shadow: none;
  }

  button.primary:hover {
    background: #111215;
    color: #FFE600;
    box-shadow: inset 3px 0 0 #FFE600;
  }

  [data-theme="dark"] button.primary:hover {
    background: #FFF04D;
    color: #0D0E11;
    box-shadow: none;
  }

  button.primary.sm {
    padding: 5px 14px 5px 11px;
    clip-path: polygon(0 0, 100% 0, 100% calc(100% - 6px), calc(100% - 6px) 100%, 0 100%);
  }

  button.btn-dark {
    background: var(--btn-dark-bg);
    color: var(--btn-dark-ink);
    border: 1px solid var(--btn-dark-border);
    font-weight: 800;
    letter-spacing: 0.05em;
    text-transform: uppercase;
  }

  button.btn-dark:hover {
    background: var(--btn-dark-hover-bg);
    color: var(--btn-dark-hover-ink);
    border-color: var(--btn-dark-hover-border);
  }

  button.btn-volt-tint {
    background: #FFFFFF;
    color: #111215;
    border: 1.5px solid #111215;
    box-shadow: inset 3px 0 0 #FFE600;
    font-weight: 800;
  }

  [data-theme="dark"] button.btn-volt-tint {
    background: rgba(255, 230, 0, 0.12);
    border: 1px solid rgba(255, 230, 0, 0.58);
    color: #FFE600;
    box-shadow: none;
  }

  button.btn-volt-tint:hover {
    background: #FFE600;
    color: #111215;
    border-color: #111215;
    box-shadow: none;
  }

  button.quiet {
    background: var(--surface-2);
    border-color: var(--border-strong);
    color: var(--text);
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    padding: 6px 11px;
  }

  [data-theme="light"] .ops-right button.quiet {
    background: #F2F2EE;
    border-color: #8A8C84;
    color: #111215;
  }

  [data-theme="dark"] .ops-right button.quiet {
    background: #20242D;
    border-color: #454C5C;
    color: #ECEEF0;
  }

  button.quiet:hover {
    background: var(--btn-dark-bg);
    border-color: var(--btn-dark-border);
    color: var(--btn-dark-ink);
  }

  [data-theme="light"] .ops-right button.quiet:hover {
    background: #111215;
    border-color: #111215;
    color: #FFE600;
  }

  button.sm {
    padding: 4px 9px;
    font-size: 11px;
    font-family: var(--mono);
    letter-spacing: 0.03em;
  }

  button.danger:hover {
    background: var(--err);
    border-color: var(--err);
    color: #FFFFFF;
  }

  /* Segmented Group */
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
    background: #111215;
    color: #FFE600;
    border-color: #111215;
    font-weight: 800;
    z-index: 1;
  }

  [data-theme="dark"] .seg-group button.active {
    background: #FFE600;
    color: #0D0E11;
    border-color: #FFE600;
  }

  /* Badges */
  .badge {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 2px 7px;
    font-size: 10px;
    font-weight: 800;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    color: var(--text-2);
    letter-spacing: 0.04em;
    white-space: nowrap;
  }

  .badge.ok { border-color: var(--ok); color: var(--ok); background: var(--ok-dim); }
  .badge.warn { border-color: #111215; color: #111215; background: #FFE600; }
  [data-theme="dark"] .badge.warn { border-color: rgba(255, 230, 0, 0.5); color: #FFE600; background: rgba(255, 230, 0, 0.14); }
  .badge.err { border-color: var(--err); color: var(--err); background: var(--err-dim); }
  .badge.info { border-color: var(--info); color: var(--info); background: var(--info-dim); }
  .badge.inverted {
    background: #111215;
    color: #FFE600;
    border-color: #111215;
  }
  [data-theme="dark"] .badge.inverted {
    background: #FFE600;
    color: #0D0E11;
    border-color: #FFE600;
  }

  /* Notices */
  .notice {
    padding: 9px 12px;
    font-family: var(--mono);
    font-size: 11.5px;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    white-space: pre-wrap;
    word-break: break-word;
  }
  .notice.ok { border-color: var(--ok); background: var(--ok-dim); color: var(--ok); }
  .notice.err { border-color: var(--err); background: var(--err-dim); color: var(--err); }

  /* =========================================================
     TAB 1: 01 CONSOLE — EDITORIAL COMMAND DECK
     ========================================================= */
  #pane-gm.active {
    gap: 14px;
  }

  /* 1. Signature Split Hero Band */
  .hero-band {
    display: grid;
    grid-template-columns: minmax(0, 4.7fr) minmax(0, 7.3fr);
    border: 1px solid var(--border-ink);
    background: var(--surface-1);
    box-shadow: var(--shadow-slab);
    min-height: 150px;
  }

  [data-theme="dark"] .hero-band {
    border-color: var(--border-strong);
  }

  .hero-slab {
    position: relative;
    background: var(--slab-bg);
    color: var(--slab-ink);
    border-left: 4px solid #FFE600;
    padding: 14px 20px 13px;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    gap: 9px;
    overflow: hidden;
  }

  .hero-slab::after {
    content: "TL-II // SEC-01";
    position: absolute;
    right: 20px;
    bottom: 42px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.16em;
    color: #7E8594;
    pointer-events: none;
  }

  .hero-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
  }

  .hero-kicker {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.14em;
    color: var(--slab-muted);
    text-transform: uppercase;
  }

  .hero-hazard {
    display: inline-block;
    width: 28px;
    height: 6px;
    background: repeating-linear-gradient(-45deg, #FFE600 0 3px, transparent 3px 6px);
  }

  .hero-preset {
    display: inline-flex;
    align-items: center;
    padding: 2px 8px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    background: #FFE600;
    color: #111215;
    clip-path: polygon(0 0, 100% 0, 100% calc(100% - 5px), calc(100% - 5px) 100%, 0 100%);
  }

  .hero-preset.story {
    background: rgba(56, 189, 248, 0.16);
    color: #38BDF8;
    border: 1px solid #38BDF8;
    clip-path: none;
  }

  .hero-identity {
    display: flex;
    flex-direction: column;
    gap: 5px;
    min-width: 0;
  }

  .hero-role {
    font-family: var(--sans);
    font-size: 27px;
    font-weight: 800;
    letter-spacing: -0.02em;
    line-height: 1.1;
    color: var(--slab-ink);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .hero-meta-row {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;
    font-family: var(--mono);
    font-size: 11px;
  }

  .hero-uid-chip {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 2px 7px;
    background: var(--slab-bg-2);
    border: 1px solid var(--slab-border);
    color: #FFE600;
    font-weight: 700;
  }

  .hero-uid-chip span {
    color: var(--slab-muted);
    font-weight: 600;
    font-size: 9.5px;
  }

  .hero-scene {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    color: var(--slab-muted);
    font-weight: 600;
  }

  .hero-scene::before {
    content: "";
    width: 5px;
    height: 5px;
    background: #22D38A;
    display: inline-block;
  }

  .hero-stamina {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .stamina-top {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    font-family: var(--mono);
  }

  .stamina-label {
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.12em;
    color: var(--slab-muted);
    text-transform: uppercase;
  }

  .stamina-val {
    font-size: 12px;
    font-weight: 800;
    color: var(--slab-ink);
    font-variant-numeric: tabular-nums;
  }

  .stamina-track {
    position: relative;
    height: 6px;
    background: #23262F;
    overflow: hidden;
  }

  .stamina-fill {
    height: 100%;
    width: 0%;
    background: #FFE600;
    transition: width 0.25s ease;
  }

  /* Hero Right 2x2 Big-Number KPI Grid */
  .hero-kpis {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    grid-template-rows: repeat(2, minmax(0, 1fr));
    background: var(--border);
    gap: 1px;
  }

  .hero-kpi {
    position: relative;
    background: var(--surface-1);
    padding: 12px 20px;
    display: flex;
    flex-direction: column;
    justify-content: center;
    gap: 3px;
    min-width: 0;
  }

  .hero-kpi-idx {
    position: absolute;
    top: 10px;
    right: 14px;
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    color: var(--border-strong);
  }

  .hero-kpi-k {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.10em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .hero-kpi-k svg {
    width: 11px;
    height: 11px;
    flex-shrink: 0;
  }

  .hero-kpi-v {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 23px;
    font-weight: 800;
    letter-spacing: -0.02em;
    line-height: 1.15;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .hero-kpi-sub {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11px;
    font-weight: 700;
    color: var(--text-2);
  }

  .hero-kpi-sub .sub-lbl {
    font-size: 9.5px;
    color: var(--muted);
    letter-spacing: 0.06em;
  }

  /* 2. Single-Row Preset & Quick-Ops Strip */
  .ops-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 10px;
    padding: 8px 14px;
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
  }

  .ops-group {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 7px;
  }

  .ops-tag {
    display: inline-flex;
    align-items: center;
    padding: 3px 7px;
    background: var(--slab-bg);
    color: #FFE600;
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 800;
    letter-spacing: 0.10em;
    text-transform: uppercase;
    margin-right: 2px;
  }

  .ops-right {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 7px;
    padding-left: 14px;
    border-left: 1px solid var(--border);
  }

  /* 3. Spacious 7:5 Workspace */
  .gm-workspace {
    display: grid;
    grid-template-columns: minmax(0, 7fr) minmax(0, 5fr);
    gap: 22px;
    align-items: stretch;
  }

  /* Left: Stark-Black Protocol Terminal */
  .term-chassis {
    background: var(--term-bg);
    border: 1px solid var(--border-ink);
    box-shadow: var(--shadow-slab);
    display: flex;
    flex-direction: column;
    min-height: 436px;
    min-width: 0;
  }

  [data-theme="dark"] .term-chassis {
    border-color: var(--border-strong);
  }

  .term-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 10px 16px;
    background: var(--term-bar);
    border-bottom: 1px solid var(--term-border);
  }

  .term-title {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 800;
    letter-spacing: 0.10em;
    color: var(--term-text);
    text-transform: uppercase;
  }

  .term-btn {
    padding: 4px 9px;
    background: #23262E;
    border: 1px solid #353945;
    color: #CBD1DC;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 700;
    letter-spacing: 0.04em;
    text-transform: uppercase;
  }

  .term-btn:hover {
    background: #FFE600;
    border-color: #FFE600;
    color: #111215;
  }

  .terminal {
    flex: 1 1 auto;
    min-height: 230px;
    max-height: 318px;
    overflow-y: auto;
    padding: 13px 16px;
    background: var(--term-bg);
    color: var(--term-text);
    font-family: var(--mono);
    font-size: 12px;
    line-height: 1.55;
    white-space: pre-wrap;
    word-break: break-word;
  }

  .log-entry {
    padding: 7px 0 7px 11px;
    margin-bottom: 7px;
    border-left: 2px solid #2E323D;
  }

  .log-entry:last-child { margin-bottom: 0; }
  .log-entry.is-ok { border-left-color: #22D38A; }
  .log-entry.is-err { border-left-color: #FB4766; }

  .log-ts {
    color: var(--term-muted);
    margin-right: 8px;
    font-size: 11px;
  }

  .log-cmd {
    color: #FFE600;
    font-weight: 700;
  }

  .log-ok {
    color: #DCE2EA;
    margin-top: 3px;
  }

  .log-err {
    color: #FB637E;
    margin-top: 3px;
  }

  .term-chips {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 6px;
    padding: 9px 16px;
    background: #17191F;
    border-top: 1px solid var(--term-border);
  }

  .term-chips-k {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 800;
    letter-spacing: 0.10em;
    color: var(--term-muted);
    margin-right: 4px;
  }

  .term-chip {
    padding: 3px 8px;
    background: #21242C;
    border: 1px solid #323744;
    color: #D7DCE6;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 600;
    cursor: pointer;
  }

  .term-chip:hover {
    background: #FFE600;
    border-color: #FFE600;
    color: #111215;
  }

  .term-input-bar {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 11px 16px;
    background: var(--term-foot);
    border-top: 1px solid var(--term-border);
  }

  .term-prompt {
    font-family: var(--mono);
    font-size: 15px;
    font-weight: 800;
    color: #FFE600;
    user-select: none;
  }

  .term-input-bar input {
    background: #17191F;
    border-color: #2E323D;
    color: #F5F5F2;
    font-size: 12.5px;
    padding: 8px 11px;
  }

  .term-input-bar input::placeholder {
    color: #7D8494;
  }

  .term-input-bar input:focus {
    border-color: #FFE600;
    background: #1A1D24;
  }

  /* Right: Sub-Tabbed Control Module */
  .ctrl-module {
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
    display: flex;
    flex-direction: column;
    position: relative;
    min-width: 0;
  }

  .ctrl-module::before {
    content: "";
    position: absolute;
    top: -1px;
    left: -1px;
    width: 10px;
    height: 10px;
    border-top: 2px solid var(--border-ink);
    border-left: 2px solid var(--border-ink);
    pointer-events: none;
    z-index: 2;
  }

  .subtab-bar {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
  }

  .gm-subtab {
    position: relative;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    padding: 10px 8px;
    background: transparent;
    border: none;
    border-right: 1px solid var(--border);
    color: var(--text-2);
    font-family: var(--sans);
    font-size: 12px;
    font-weight: 700;
    cursor: pointer;
    white-space: nowrap;
    transition: background 0.14s, color 0.14s;
  }

  .gm-subtab:last-child { border-right: none; }

  .gm-subtab:hover {
    background: var(--surface-3);
    color: var(--text);
  }

  .gm-subtab:active { transform: none; }

  .gm-subtab .st-idx {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    color: var(--muted);
  }

  .gm-subtab.active {
    background: var(--surface-1);
    color: var(--text);
    font-weight: 800;
    box-shadow: inset 0 -3px 0 #FFE600;
  }

  .gm-subtab.active .st-idx {
    padding: 1px 4px;
    background: #111215;
    color: #FFE600;
  }

  [data-theme="dark"] .gm-subtab.active .st-idx {
    background: #FFE600;
    color: #0D0E11;
  }

  .subpane {
    display: none;
    padding: 13px 16px 14px;
    flex: 1 1 auto;
    min-width: 0;
  }

  .subpane.active {
    display: flex;
    flex-direction: column;
    gap: 11px;
  }

  .ctrl-grid-2x2 {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 10px 12px;
  }

  .mini-field {
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;
  }

  .mini-field label {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.05em;
    color: var(--text-2);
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
    border-right: none;
    height: 30px;
  }

  .input-join button {
    height: 30px;
    padding: 0 11px;
    flex-shrink: 0;
    font-family: var(--mono);
    font-size: 10.5px;
  }

  .sub-section {
    padding-top: 10px;
    border-top: 1px solid var(--border-subtle);
    display: flex;
    flex-direction: column;
    gap: 7px;
  }

  .sub-section.missions-grow {
    flex: 1 1 auto;
    min-height: 0;
  }

  .tac-actions {
    display: grid;
    grid-template-columns: repeat(6, minmax(0, 1fr));
    gap: 6px;
  }

  .tac-actions button:nth-child(-n+3) { grid-column: span 2; }
  .tac-actions button:nth-child(n+4) { grid-column: span 3; }

  /* Active Missions inside Sub-Pane 1 */
  .active-missions-box {
    flex: 1 1 auto;
    border: 1px solid var(--border);
    background: var(--surface-well);
    display: flex;
    flex-direction: column;
    min-height: 0;
  }

  .active-missions-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 10px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
    flex-shrink: 0;
  }

  .active-missions-list {
    flex: 1 1 auto;
    min-height: 76px;
    max-height: 82px;
    overflow-y: auto;
  }

  .mission-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 6.5px 10px;
    border-bottom: 1px solid var(--border-subtle);
    font-family: var(--mono);
    font-size: 11.5px;
  }

  .mission-row:last-child { border-bottom: none; }

  /* World Explorer inside Sub-Pane 2 */
  .pos-pill {
    display: inline-flex;
    align-items: center;
    padding: 5px 10px;
    background: var(--slab-bg);
    color: #FFE600;
    font-family: var(--mono);
    font-size: 11px;
    font-weight: 700;
    letter-spacing: 0.03em;
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .bm-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }

  .bm-chip {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 3px 6px 3px 9px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 10.5px;
  }

  .bm-name { font-weight: 800; color: var(--text); }
  .bm-coords { color: var(--muted); font-size: 10px; }

  .world-table-wrap {
    max-height: 215px;
    overflow: auto;
    border: 1px solid var(--border);
    background: var(--surface-1);
  }

  /* Mail & Telemetry inside Sub-Pane 3 */
  .sub-block {
    display: flex;
    flex-direction: column;
    gap: 9px;
  }

  .sub-block + .sub-block {
    padding-top: 13px;
    border-top: 1px solid var(--border);
  }

  .sub-block-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }

  /* =========================================================
     TABLES (Shared across Tab 1 World/Telemetry & Tab 2 Roster)
     ========================================================= */
  .table-wrap {
    max-height: 360px;
    overflow: auto;
    border: 1px solid var(--border);
    background: var(--surface-1);
  }

  table {
    width: 100%;
    border-collapse: collapse;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 12px;
  }

  thead th {
    position: sticky;
    top: 0;
    z-index: 3;
    text-align: left;
    padding: 9px 14px;
    background: var(--surface-2);
    color: var(--text-2);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    border-bottom: 1px solid var(--border);
    white-space: nowrap;
  }

  tbody td {
    padding: 10px 14px;
    border-bottom: 1px solid var(--border-subtle);
    vertical-align: middle;
    color: var(--text);
  }

  tbody tr:last-child td { border-bottom: none; }

  tbody tr:hover td {
    background: var(--row-hover);
  }

  tbody tr:hover td:first-child {
    box-shadow: inset 3px 0 0 #FFE600;
  }

  /* Compact tables inside narrow subpanes */
  .subpane thead th { padding: 7px 9px; font-size: 9.5px; }
  .subpane tbody td { padding: 7px 9px; font-size: 11px; }

  /* =========================================================
     TAB 2: 02 ROSTER — OPERATORS & ARSENAL
     ========================================================= */
  #pane-roster.active {
    gap: 13px;
  }

  .roster-kpis {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr));
    gap: 14px;
  }

  .rkpi {
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
    padding: 12px 18px;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    gap: 6px;
    min-width: 0;
  }

  .rkpi.dark-anchor {
    background: var(--slab-bg);
    color: var(--slab-ink);
    border: 1px solid var(--slab-bg);
    border-left: 4px solid #FFE600;
    box-shadow: var(--shadow-slab);
  }

  [data-theme="dark"] .rkpi.dark-anchor {
    border-color: var(--border-strong);
    border-left: 4px solid #FFE600;
  }

  .rkpi-k {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.10em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .rkpi.dark-anchor .rkpi-k { color: var(--slab-muted); }

  .rkpi-main {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 10px;
  }

  .rkpi-v {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 25px;
    font-weight: 800;
    line-height: 1.05;
    letter-spacing: -0.02em;
    color: var(--text);
  }

  .rkpi.dark-anchor .rkpi-v { color: var(--slab-ink); }

  .rkpi-rarity-row {
    display: flex;
    align-items: center;
    gap: 10px;
    font-family: var(--mono);
    font-size: 13px;
    font-weight: 800;
    flex-wrap: wrap;
  }

  .rar-stat {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }

  .rar-stat strong {
    font-family: var(--mono);
    font-size: 14px;
    font-weight: 800;
    color: var(--text);
  }

  .rar-bar {
    display: flex;
    height: 9px;
    width: 100%;
    padding: 1px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    overflow: hidden;
    gap: 1px;
  }

  .rar-seg-6 { background: var(--r6); height: 100%; }
  .rar-seg-5 { background: #E0B800; height: 100%; }
  [data-theme="dark"] .rar-seg-5 { background: #FFE600; }
  .rar-seg-4 { background: var(--r4); height: 100%; }
  .rar-seg-other { background: var(--info); height: 100%; }

  #pane-roster .card-hd {
    padding: 8px 16px;
  }

  .roster-toolbar {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 10px;
    padding: 8px 16px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
  }

  #pane-roster .table-wrap {
    max-height: 226px;
  }

  #pane-roster thead th {
    padding: 7px 14px;
  }

  #pane-roster tbody td {
    padding: 6.5px 14px;
  }

  .roster-search {
    width: 210px;
    height: 30px;
    padding: 4px 10px;
  }

  .rarity-pills {
    display: inline-flex;
    align-items: center;
    gap: 4px;
  }

  .rar-pill-btn {
    padding: 4px 8px;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    color: var(--text-2);
  }

  .rar-pill-btn.active {
    background: #111215;
    border-color: #111215;
    color: #FFE600;
  }

  [data-theme="dark"] .rar-pill-btn.active {
    background: #FFE600;
    border-color: #FFE600;
    color: #0D0E11;
  }

  .entity-cell {
    display: inline-flex;
    align-items: center;
    gap: 9px;
    min-width: 0;
  }

  .rarity-bar {
    width: 4px;
    height: 20px;
    background: var(--border-strong);
    flex-shrink: 0;
  }

  .rarity-bar.r6 { background: var(--r6); }
  .rarity-bar.r5 { background: #D4A900; }
  [data-theme="dark"] .rarity-bar.r5 { background: #FFE600; }
  .rarity-bar.r4 { background: var(--r4); }
  .rarity-bar.r3 { background: var(--r3); }

  .entity-id {
    font-weight: 800;
    color: var(--text);
  }

  .entity-sub {
    font-family: var(--sans);
    font-size: 11.5px;
    color: var(--muted);
    font-weight: 600;
  }

  .r-pill {
    display: inline-flex;
    align-items: center;
    padding: 1px 6px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    border: 1px solid var(--border-strong);
    color: var(--text-2);
  }

  .r-pill.r6 { color: var(--r6-pill-ink); border-color: var(--r6-pill-border); background: var(--r6-pill-bg); }
  .r-pill.r5 { color: var(--r5-pill-ink); border-color: var(--r5-pill-border); background: var(--r5-pill-bg); }
  .r-pill.r4 { color: var(--r4); border-color: var(--r4); background: var(--r4-bg); }
  .r-pill.r3 { color: var(--r3); border-color: var(--r3); background: var(--r3-bg); }

  .lv-badge {
    display: inline-flex;
    align-items: center;
    padding: 2px 7px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    font-size: 11px;
    font-weight: 800;
    color: var(--text);
  }

  .lv-badge.max {
    background: var(--slab-bg);
    color: #FFE600;
    border-color: var(--slab-bg);
  }

  [data-theme="dark"] .lv-badge.max {
    border-color: rgba(255, 230, 0, 0.45);
  }

  .brk-badge {
    display: inline-flex;
    align-items: center;
    padding: 2px 6px;
    background: var(--surface-well);
    border: 1px solid var(--border);
    font-size: 11px;
    font-weight: 700;
    color: var(--text-2);
  }

  /* 5 Diamond Potential Pips */
  .pot-pips, .ref-pips {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }

  .pot-diamond {
    width: 8px;
    height: 8px;
    transform: rotate(45deg);
    background: var(--ref-empty);
    border: 1px solid var(--ref-empty-border);
    display: inline-block;
    flex-shrink: 0;
  }

  .pot-diamond.on {
    background: var(--pip-on-bg);
    border: 1.5px solid var(--pip-on-border);
  }

  /* 5-Segment Refine Bar */
  .ref-seg {
    width: 11px;
    height: 7px;
    background: var(--ref-empty);
    border: 1px solid var(--ref-empty-border);
    display: inline-block;
    flex-shrink: 0;
  }

  .ref-seg.on {
    background: var(--pip-on-bg);
    border-color: var(--pip-on-border);
  }

  .pip-lbl {
    margin-left: 4px;
    font-size: 10.5px;
    font-weight: 800;
    color: var(--text-2);
  }

  .wpn-chip {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 2px 8px;
    background: var(--surface-2);
    border: 1px solid var(--border);
    font-size: 11px;
    font-weight: 700;
    color: var(--text);
  }

  .btn-max-op {
    background: #111215;
    color: #FFE600;
    border: 1px solid #111215;
    font-weight: 800;
  }

  [data-theme="dark"] .btn-max-op {
    background: rgba(255, 230, 0, 0.14);
    color: #FFE600;
    border-color: rgba(255, 230, 0, 0.55);
  }

  .btn-max-op:hover {
    background: #FFE600;
    color: #111215;
    border-color: #111215;
  }

  /* =========================================================
     TAB 3: 03 BOX & SAVE — 60/40 ARCHITECTURAL SPLIT
     ========================================================= */
  .box-split {
    display: grid;
    grid-template-columns: minmax(0, 6fr) minmax(0, 4fr);
    gap: 24px;
    align-items: stretch;
  }

  .box-split > .card {
    display: flex;
    flex-direction: column;
  }

  .box-toolbar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 11px 18px;
    background: var(--surface-2);
    border-bottom: 1px solid var(--border);
  }

  .editor-viewport {
    background: var(--term-bg);
    border-top: 2px solid #FFE600;
    flex: 1 1 auto;
    display: flex;
    flex-direction: column;
  }

  #boxJsonEditor {
    display: block;
    width: 100%;
    flex: 1 1 auto;
    min-height: 496px;
    padding: 16px 18px;
    background: var(--term-bg);
    color: var(--term-text);
    border: none;
    font-family: var(--mono);
    font-size: 12.5px;
    line-height: 1.55;
    caret-color: #FFE600;
  }

  #boxJsonEditor::placeholder {
    color: #7D8494;
    font-family: var(--mono);
  }

  #boxJsonEditor:focus {
    background: var(--term-bg);
  }

  .save-io-card {
    background: var(--surface-1);
    border: 1px solid var(--border);
    border-top: 3px solid var(--border-ink);
    box-shadow: var(--shadow-card);
    padding: 20px 22px;
    display: flex;
    flex-direction: column;
    gap: 16px;
    height: 100%;
  }

  .save-dropzone {
    position: relative;
    flex: 1 1 auto;
    min-height: 220px;
    padding: 34px 20px;
    border: 2px dashed var(--border-strong);
    background-color: var(--dropzone-bg);
    background-image: var(--topo-bg);
    background-size: 160px 160px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    text-align: center;
    gap: 10px;
    cursor: pointer;
    transition: border-color 0.15s, background-color 0.15s;
  }

  .save-dropzone::before,
  .save-dropzone::after {
    content: "";
    position: absolute;
    width: 10px;
    height: 10px;
    pointer-events: none;
  }

  .save-dropzone::before {
    top: -2px;
    left: -2px;
    border-top: 2px solid var(--border-ink);
    border-left: 2px solid var(--border-ink);
  }

  .save-dropzone::after {
    bottom: -2px;
    right: -2px;
    border-bottom: 2px solid var(--border-ink);
    border-right: 2px solid var(--border-ink);
  }

  .save-dropzone:hover,
  .save-dropzone.dragover {
    border-color: var(--border-ink);
    background-color: var(--accent-soft);
  }

  .save-dropzone svg {
    width: 28px;
    height: 28px;
    color: var(--text);
  }

  .schema-hints {
    padding-top: 14px;
    border-top: 1px solid var(--border);
    display: flex;
    flex-direction: column;
    gap: 9px;
  }

  .schema-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }

  /* =========================================================
     TAB 4: 04 GACHA — HEADHUNTING PROTOCOL
     ========================================================= */
  .gacha-switchboard {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 16px;
    padding: 16px 22px;
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
  }

  .switch-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 26px;
  }

  .ef-switch {
    display: inline-flex;
    align-items: center;
    gap: 12px;
    cursor: pointer;
    user-select: none;
  }

  .ef-switch input {
    position: absolute;
    opacity: 0;
    width: 1px;
    height: 1px;
    pointer-events: none;
  }

  .ef-switch-track {
    position: relative;
    width: 48px;
    height: 24px;
    background: var(--ref-empty);
    border: 1.5px solid var(--border-strong);
    transition: background 0.16s, border-color 0.16s;
    flex-shrink: 0;
  }

  .ef-switch-thumb {
    position: absolute;
    top: 3px;
    left: 3px;
    width: 15px;
    height: 15px;
    background: var(--muted);
    transition: transform 0.16s, background 0.16s;
  }

  .ef-switch input:checked + .ef-switch-track {
    background: #FFE600;
    border-color: #111215;
  }

  [data-theme="dark"] .ef-switch input:checked + .ef-switch-track {
    border-color: #FFE600;
  }

  .ef-switch input:checked + .ef-switch-track .ef-switch-thumb {
    transform: translateX(24px);
    background: #111215;
  }

  .ef-switch-meta {
    display: flex;
    flex-direction: column;
    line-height: 1.2;
  }

  .ef-switch-title {
    font-size: 12px;
    font-weight: 800;
    letter-spacing: 0.06em;
    color: var(--text);
  }

  .ef-switch-key {
    font-family: var(--mono);
    font-size: 10px;
    color: var(--muted);
  }

  .ef-switch-state {
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    padding: 2px 7px;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    color: var(--muted);
    min-width: 38px;
    text-align: center;
  }

  .ef-switch-state::after { content: "OFF"; }

  .ef-switch input:checked ~ .ef-switch-state {
    background: #111215;
    border-color: #111215;
    color: #FFE600;
  }

  [data-theme="dark"] .ef-switch input:checked ~ .ef-switch-state {
    background: #FFE600;
    border-color: #FFE600;
    color: #0D0E11;
  }

  .ef-switch input:checked ~ .ef-switch-state::after { content: "ON"; }

  .rates-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 24px;
  }

  /* Stark-Black Digital Instrument Strip inside Gacha Card */
  .instrument-strip {
    background: var(--term-bg);
    color: var(--term-text);
    border-bottom: 1px solid var(--border);
  }

  .kpi-strip {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr));
    border-bottom: 1px solid #262932;
  }

  .kpi-tile {
    padding: 14px 16px;
    border-right: 1px solid #262932;
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;
  }

  .kpi-tile:last-child { border-right: none; }

  .kpi-k {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.10em;
    color: #8E95A4;
    text-transform: uppercase;
  }

  .kpi-v {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 20px;
    font-weight: 800;
    line-height: 1.1;
    color: #FFFFFF;
    white-space: nowrap;
  }

  .kpi-v.r6 { color: #FF8A2A; }
  .kpi-v.acc { color: #FFE600; }
  .kpi-v.ok { color: #22D38A; }

  .pity-bar-wrap {
    padding: 12px 18px 14px;
    background: var(--term-foot);
    display: flex;
    flex-direction: column;
    gap: 7px;
  }

  .pity-bar-labels {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    color: #9CA3B2;
  }

  .pity-bar-track {
    display: flex;
    height: 8px;
    width: 100%;
    background: #23262F;
    overflow: hidden;
  }

  .pity-seg-base { background: #525866; height: 100%; transition: width 0.2s; }
  .pity-seg-soft { background: #FFE600; height: 100%; transition: width 0.2s; }
  .pity-seg-guar { background: #22D38A; height: 100%; transition: width 0.2s; }

  .pity-legend {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 14px;
    font-family: var(--mono);
    font-size: 10px;
    color: #8E95A4;
  }

  .legend-item {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }

  .legend-dot {
    width: 8px;
    height: 8px;
    display: inline-block;
  }

  .legend-dot.base { background: #525866; }
  .legend-dot.soft { background: #FFE600; }
  .legend-dot.guar { background: #22D38A; }

  .param-grid {
    padding: 18px 20px 20px;
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 14px 18px;
  }

  .param-field {
    display: flex;
    flex-direction: column;
    gap: 6px;
    min-width: 0;
  }

  .param-label-row {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 6px;
  }

  .param-human {
    font-size: 12px;
    font-weight: 800;
    color: var(--text);
    white-space: nowrap;
  }

  .param-key {
    font-family: var(--mono);
    font-size: 10px;
    color: var(--muted);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .param-input-wrap {
    display: flex;
    align-items: stretch;
  }

  .param-input-wrap input {
    flex: 1 1 auto;
    height: 36px;
    font-size: 13px;
    font-weight: 700;
    border-right: none;
  }

  .param-suffix {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-width: 64px;
    padding: 0 9px;
    background: var(--sfx-bg);
    color: var(--sfx-ink);
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11px;
    font-weight: 800;
    white-space: nowrap;
  }

  .param-suffix.muted-sfx {
    color: var(--muted);
    font-weight: 700;
  }

  .gacha-footer {
    background: var(--surface-1);
    border: 1px solid var(--border);
    border-left: 4px solid var(--border-ink);
    box-shadow: var(--shadow-card);
    padding: 16px 20px;
    display: flex;
    flex-direction: column;
    gap: 12px;
  }

  .gacha-foot-metrics {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr));
    gap: 12px;
  }

  .gacha-foot-cell {
    padding: 10px 12px;
    background: var(--surface-2);
    border: 1px solid var(--border);
  }

  .gacha-foot-k {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.08em;
    color: var(--muted);
    text-transform: uppercase;
  }

  .gacha-foot-v {
    margin-top: 3px;
    font-family: var(--mono);
    font-size: 12.5px;
    font-weight: 800;
    color: var(--text);
  }

  .starter-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 6px;
  }

  /* 4. Minimalist Blueprint Footer Strip */
  footer.blueprint-footer {
    margin-top: 14px;
    background: var(--surface-1);
    border: 1px solid var(--border);
    border-top: 2px solid var(--border-ink);
    padding: 8px 18px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 12px;
  }

  .bp-left {
    display: inline-flex;
    align-items: center;
    gap: 9px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 700;
    letter-spacing: 0.10em;
    color: var(--text-2);
    text-transform: uppercase;
  }

  .telem-strip {
    display: inline-flex;
    align-items: center;
    flex-wrap: wrap;
    border: 1px solid var(--border);
    background: var(--surface-2);
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
  }

  .telem-cell {
    display: inline-flex;
    align-items: baseline;
    gap: 5px;
    padding: 4px 10px;
    border-right: 1px solid var(--border);
    white-space: nowrap;
  }

  .telem-cell:last-child { border-right: none; }

  .telem-k {
    font-size: 9px;
    font-weight: 700;
    letter-spacing: 0.08em;
    color: var(--muted);
  }

  .telem-v {
    font-size: 11px;
    font-weight: 800;
    color: var(--text);
  }

  /* =========================================================
     RESPONSIVE INTEGRITY (1440x900, 1280x800, 1024x640)
     ========================================================= */
  @media (max-width: 1320px) {
    .hdr-inner { padding: 0 22px; gap: 10px; }
    .canvas { padding: 20px 22px 28px; }
    .tab { padding: 0 11px; font-size: 11.5px; }
  }

  @media (max-width: 1160px) {
    .hdr-inner { padding: 0 16px; gap: 8px; }
    .brand-kicker { display: none; }
    .brand-title { font-size: 12px; }
    .live-pill .live-word { display: none; }
    .tab { padding: 0 9px; font-size: 11px; gap: 5px; }
    .save-pill-btn { padding: 0 8px; }
    .save-pill-btn .uid-k { display: none; }
    .hdr-btn { padding: 0 8px; font-size: 10px; }
    .canvas { padding: 18px 16px 24px; }
    .hero-kpi-v { font-size: 20px; }
    .hero-role { font-size: 23px; }
    .ops-right { border-left: none; padding-left: 0; }
    .roster-kpis { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .gacha-foot-metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  }

  @media (max-width: 960px) {
    header.proto-header { height: auto; }
    .hdr-inner { flex-wrap: wrap; padding: 8px 16px; }
    nav.tabs { order: 3; width: 100%; height: 42px; overflow-x: auto; border-top: 1px solid var(--border); }
    .hero-band,
    .gm-workspace,
    .box-split,
    .rates-grid { grid-template-columns: minmax(0, 1fr); }
    .kpi-strip { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .kpi-tile { border-bottom: 1px solid #262932; }
    .param-grid { grid-template-columns: minmax(0, 1fr); }
  }
</style>
</head>
<body>
<div class="top-razor"></div>

<header class="proto-header">
  <div class="hdr-inner">
    <div class="brand">
      <svg class="brand-mark" viewBox="0 0 32 32" fill="none" aria-hidden="true">
        <polygon points="5,1 27,1 31,5 31,27 27,31 5,31 1,27 1,5" fill="#111215" stroke="#111215" stroke-width="1.2"/>
        <path d="M7 9.5H23L19 14.5H11L7 9.5Z" fill="#FFE600"/>
        <path d="M9 16.5H25L20.5 22H9V16.5Z" fill="#FFE600"/>
        <path d="M5 13V19M27 13V19M13 4H19M13 28H19" stroke="#F5F5F2" stroke-width="1" opacity="0.45"/>
      </svg>
      <div class="brand-stack">
        <div class="brand-kicker">
          <span class="micro-hazard"></span>
          <span>ENDFIELD INDUSTRIES</span>
        </div>
        <div class="brand-title-row">
          <span class="brand-title" id="hdrServerName">ENDFIELD // PROTOCOL TERMINAL</span>
          <span class="ver-chip" id="hdrVersion">v--</span>
          <span class="live-pill"><span class="dot online"></span><span class="live-word">ONLINE</span> <strong id="statOnline">0</strong></span>
        </div>
      </div>
    </div>

    <nav class="tabs" role="tablist" aria-label="Console Views">
      <button type="button" class="tab active" data-tab="gm" role="tab"><span class="tab-idx">01</span>CONSOLE</button>
      <button type="button" class="tab" data-tab="roster" role="tab"><span class="tab-idx">02</span>ROSTER</button>
      <button type="button" class="tab" data-tab="box" role="tab"><span class="tab-idx">03</span>BOX &amp; SAVE</button>
      <button type="button" class="tab" data-tab="gacha" role="tab"><span class="tab-idx">04</span>GACHA</button>
    </nav>

    <div class="hdr-right">
      <div class="save-anchor">
        <button type="button" class="save-pill-btn" id="btnPlayerDrawer" title="Switch or create active player save">
          <span class="dot online"></span>
          <span class="uid-k">UID</span>
          <span class="uid-val" id="activeUidBadge">NONE</span>
          <span class="caret">&#9662;</span>
        </button>

        <div class="player-popover" id="playerPopover" role="dialog" aria-label="Player Registry">
          <div class="pop-hd">
            <span class="pop-hd-title"><span class="slab-slash">//</span> PLAYER REGISTRY</span>
            <span class="pop-hd-meta" id="onlineUidBar">0 ONLINE</span>
          </div>
          <div class="pop-bd">
            <div class="row-nowrap">
              <input id="newUidInput" class="grow" placeholder="UID (1–16 alnum)" maxlength="16" />
              <button type="button" class="primary sm" id="btnCreateUid">LOAD / NEW</button>
            </div>
            <div class="player-list" id="playerList"></div>
          </div>
        </div>
      </div>

      <button type="button" class="hdr-btn" id="btnCatalogDrawer" title="Open Protocol Catalog drawer">
        <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
          <circle cx="7" cy="7" r="4.5"/>
          <path d="M10.5 10.5L14 14"/>
        </svg>
        <span>CATALOG</span>
      </button>

      <button type="button" class="hdr-btn" id="btnThemeToggle" title="Switch Industrial Daylight / Tactical Dark theme">
        <svg class="icon-sun" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
          <circle cx="8" cy="8" r="3.2"/>
          <path d="M8 1.5V3M8 13V14.5M1.5 8H3M13 8H14.5M3.4 3.4L4.5 4.5M11.5 11.5L12.6 12.6M12.6 3.4L11.5 4.5M4.5 11.5L3.4 12.6"/>
        </svg>
        <svg class="icon-moon" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
          <path d="M12.8 9.8A5.2 5.2 0 1 1 6.2 3.2a4.3 4.3 0 0 0 6.6 6.6Z"/>
        </svg>
        <span id="themeToggleLabel">DAYLIGHT</span>
      </button>

      <button type="button" class="hdr-btn icon-only" id="btnRefreshAll" title="Refresh server status, saves, and telemetry" aria-label="Refresh">
        <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
          <path d="M13.5 8A5.5 5.5 0 1 1 11.8 4.1"/>
          <path d="M12.5 1.8V4.8H9.5"/>
        </svg>
      </button>
    </div>
  </div>
</header>

<!-- Slide-Over Right Protocol Catalog Drawer -->
<div class="drawer-backdrop" id="drawerBackdrop"></div>
<aside class="catalog-drawer" id="catalogDrawer" aria-label="Protocol Catalog">
  <div class="drawer-hd">
    <div>
      <div class="drawer-title"><span class="slab-slash">//</span> PROTOCOL CATALOG</div>
      <div class="drawer-sub">CLICK ANY ENTRY TO INSERT COMMAND / ID</div>
    </div>
    <button type="button" class="drawer-close" id="btnCloseCatalog" aria-label="Close catalog">&times;</button>
  </div>
  <div class="drawer-controls">
    <div class="row-nowrap">
      <input id="catalogQuery" class="grow" placeholder="Search char / wpn / item / msn / fac / tp..." />
      <button type="button" class="btn-dark" id="btnSearchCatalog">FIND</button>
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
  </div>
  <div class="catalog-list" id="catalogResults">
    <div class="catalog-item"><span class="muted">Type a query or click FIND...</span></div>
  </div>
</aside>

<main class="canvas">
  <!-- =========================================================
       TAB 1: 01 CONSOLE — EDITORIAL COMMAND DECK
       ========================================================= -->
  <section class="tab-pane active" id="pane-gm">
    <!-- 1. Signature Split Hero Band -->
    <div class="hero-band">
      <div class="hero-slab">
        <div class="hero-top">
          <span class="hero-kicker"><span class="hero-hazard"></span>ACTIVE DOSSIER // TALOS-II</span>
          <span class="hero-preset" id="sumPresetBadge" style="display:none;">-</span>
        </div>

        <div class="hero-identity">
          <div class="hero-role" id="sumRole">-</div>
          <div class="hero-meta-row">
            <span class="hero-uid-chip"><span>UID</span><strong id="heroUidLabel">NONE</strong></span>
            <span class="hero-scene" id="sumScene">-</span>
          </div>
        </div>

        <div class="hero-stamina">
          <div class="stamina-top">
            <span class="stamina-label">STAMINA // AP</span>
            <span class="stamina-val" id="sumStamina">-</span>
          </div>
          <div class="stamina-track">
            <div class="stamina-fill" id="sumStaminaBar"></div>
          </div>
        </div>
      </div>

      <div class="hero-kpis" id="playerSummary">
        <div class="hero-kpi">
          <span class="hero-kpi-idx">01</span>
          <div class="hero-kpi-k">ADV / WORLD LEVEL</div>
          <div class="hero-kpi-v" id="sumLv">-</div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">02</span>
          <div class="hero-kpi-k">OPERATORS / WEAPONS</div>
          <div class="hero-kpi-v" id="sumRoster">-</div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">03</span>
          <div class="hero-kpi-k">
            <svg viewBox="0 0 12 12" fill="none" aria-hidden="true"><polygon points="6,1 11,6 6,11 1,6" stroke="var(--info)" stroke-width="1.5"/></svg>
            DIAMOND // WALLET
          </div>
          <div class="hero-kpi-v" id="sumDiamond">-</div>
          <div class="hero-kpi-sub"><span class="sub-lbl">GOLD</span><span id="sumGold">-</span></div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">04</span>
          <div class="hero-kpi-k">FACTORY PROTOCOL</div>
          <div class="hero-kpi-v" id="sumFactory">-</div>
        </div>
      </div>
    </div>

    <!-- 2. Single-Row Preset & Quick-Ops Strip -->
    <div class="ops-strip">
      <div class="ops-group">
        <span class="ops-tag">DEPLOY</span>
        <button type="button" class="primary" data-gm="preset endgame">PRESET: ENDGAME</button>
        <button type="button" data-gm="preset story">Preset: Story</button>
        <button type="button" data-gm="unlock all">Unlock All</button>
        <button type="button" data-gm="char max all">Max Chars</button>
        <button type="button" data-gm="weapon max all">Max Weapons</button>
        <button type="button" data-gm="factory unlockall">Factory Tech</button>
      </div>
      <div class="ops-right">
        <button type="button" class="quiet" data-gm="money item_diamond +100000">+100k Diamond</button>
        <button type="button" class="quiet" data-gm="stamina 200">Full AP</button>
        <button type="button" class="quiet" data-gm="gacha reload">Reload Gacha</button>
      </div>
    </div>

    <!-- 3. Spacious 7:5 Workspace -->
    <div class="gm-workspace">
      <!-- Left 7fr: Stark-Black Protocol Terminal -->
      <div class="term-chassis">
        <div class="term-toolbar">
          <span class="term-title"><span class="dot online"></span><span class="slab-slash">//</span>PROTOCOL TERMINAL</span>
          <div class="row-nowrap" style="gap:6px;">
            <button type="button" class="term-btn" data-gm="status">Status</button>
            <button type="button" class="term-btn" data-gm="help">Help</button>
            <button type="button" class="term-btn" id="btnCopyLog">Copy</button>
            <button type="button" class="term-btn" id="btnClearLog">Clear</button>
          </div>
        </div>
        <div class="terminal" id="gmTerminal"></div>
        <div class="term-chips">
          <span class="term-chips-k">QUICK //</span>
          <button type="button" class="term-chip" data-gm="status">status</button>
          <button type="button" class="term-chip" data-gm="help">help</button>
          <button type="button" class="term-chip" data-gm="give item_diamond 100000">give item_diamond 100000</button>
          <button type="button" class="term-chip" data-gm="supply all">supply all</button>
          <button type="button" class="term-chip" data-gm="battle revive">battle revive</button>
          <button type="button" class="term-chip" data-gm="doodad refill">doodad refill</button>
        </div>
        <div class="term-input-bar">
          <span class="term-prompt">&gt;</span>
          <input id="gmCommandInput" class="grow" placeholder="Enter GM command (e.g. give item_diamond 100000, char max all, tp map01_lv001)..." />
          <button type="button" class="primary" id="btnRunGm">EXECUTE</button>
        </div>
      </div>

      <!-- Right 5fr: Sub-Tabbed Control Module -->
      <div class="ctrl-module">
        <div class="subtab-bar" role="tablist" aria-label="Control Modules">
          <button type="button" class="gm-subtab active" data-subtab="prog" role="tab"><span class="st-idx">01</span>进度与战斗</button>
          <button type="button" class="gm-subtab" data-subtab="world" role="tab"><span class="st-idx">02</span>世界与传送</button>
          <button type="button" class="gm-subtab" data-subtab="mail" role="tab"><span class="st-idx">03</span>邮件与遥测</button>
        </div>

        <!-- Sub-Pane 1: Progression & Combat -->
        <div class="subpane active" id="subpane-prog">
          <div class="ctrl-grid-2x2" id="sandboxBar">
            <div class="mini-field">
              <label for="progAdvLv">权限等阶 · ADV LV (1–60)</label>
              <div class="input-join">
                <input id="progAdvLv" type="number" min="1" max="60" value="60" />
                <button type="button" class="btn-dark" id="btnSetAdvLv">SET</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="progWorldLv">探索等级 · WORLD LV (1–7)</label>
              <div class="input-join">
                <input id="progWorldLv" type="number" min="1" max="7" value="7" />
                <button type="button" class="btn-dark" id="btnSetWorldLv">SET</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="sandboxStatMult">属性倍率 · STAT MULT (0.1–100x)</label>
              <div class="input-join">
                <input id="sandboxStatMult" type="number" min="0.1" max="100" step="0.1" value="1" />
                <button type="button" class="btn-dark" id="btnApplyStatMult">APPLY</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="sandboxMonsterLv">怪物等级 · MONSTER LV (0=AUTO)</label>
              <div class="input-join">
                <input id="sandboxMonsterLv" type="number" min="0" max="200" step="1" value="0" />
                <button type="button" class="btn-dark" id="btnApplyMonsterLv">APPLY</button>
              </div>
            </div>
          </div>

          <div class="sub-section">
            <span class="sec-kicker"><span class="slash">//</span>TACTICAL OVERRIDES</span>
            <div class="tac-actions">
              <button type="button" class="sm" data-gm="battle revive">Revive Team</button>
              <button type="button" class="sm" data-gm="battle clearmonsters">Clear Monsters</button>
              <button type="button" class="sm" data-gm="doodad refill" title="Refill all 358 mines">Refill Mines</button>
              <button type="button" class="sm btn-volt-tint" data-gm="supply all" title="Supply all materials">Supply Mats</button>
              <button type="button" class="sm" data-gm="mission completecurrent" title="Complete active missions">Complete Msn</button>
            </div>
          </div>

          <div class="sub-section missions-grow">
            <span class="sec-kicker"><span class="slash">//</span>MISSION DISPATCH</span>
            <div class="row-nowrap" style="gap:6px;">
              <input id="progMissionId" class="grow" placeholder="Mission ID (e.g. e1m1 / e12m6d7)" />
              <div class="seg-group">
                <button type="button" class="sm" id="btnMissionAccept">接取</button>
                <button type="button" class="sm" id="btnMissionComplete">完成</button>
                <button type="button" class="sm" id="btnMissionTrack">追踪</button>
              </div>
            </div>

            <div class="active-missions-box" id="activeMissionsPanel">
              <div class="active-missions-hd">
                <span class="sec-kicker"><span class="slash">//</span>ACTIVE MISSIONS <span class="badge warn" id="activeMissionCount">0</span></span>
                <span class="muted" id="activeMissionTrackLabel">Track: -</span>
              </div>
              <div class="active-missions-list" id="activeMissionList">
                <div class="mission-row"><span class="muted">Select a player to inspect active missions...</span></div>
              </div>
            </div>
          </div>
        </div>

        <!-- Sub-Pane 2: World Explorer & Waypoints -->
        <div class="subpane" id="subpane-world">
          <div class="stack-sm" id="worldExplorerCard">
            <div class="sub-block-hd">
              <span class="sec-kicker"><span class="slash">//</span>WORLD EXPLORER &amp; WAYPOINTS</span>
              <span class="badge" id="worldResultCount">Ready</span>
            </div>

            <div class="pos-pill" id="curPosDisplay">POS: -</div>

            <div class="row-nowrap">
              <input id="bookmarkNameInput" class="grow" placeholder="Bookmark name (e.g. rare_mine_1)" maxlength="64" />
              <button type="button" class="primary sm" id="btnSaveBookmark">SAVE POS</button>
            </div>
            <div class="muted" id="bookmarkStatusMsg" style="font-size:10.5px;"></div>
            <div class="bm-chips" id="bookmarkChips">
              <span class="muted">No saved bookmarks yet.</span>
            </div>

            <div class="row-nowrap" style="gap:6px;">
              <select id="worldEntityType" aria-label="Entity Category" style="width:142px;">
                <option value="teleport">Teleports</option>
                <option value="doodad">Rare Mines &amp; Plants</option>
                <option value="level">Levels</option>
                <option value="dungeon">Dungeons</option>
                <option value="enemy">Enemies</option>
                <option value="mark">Map Marks</option>
              </select>
              <input id="worldLevelFilter" class="grow" placeholder="Level filter (e.g. map01_lv001)" />
            </div>

            <div class="row-nowrap" style="gap:6px;">
              <input id="worldSearchQuery" class="grow" placeholder="Search ID / scene / name / mark template..." />
              <button type="button" class="btn-dark sm" id="btnSearchWorld">SEARCH</button>
            </div>

            <div class="world-table-wrap">
              <table>
                <thead>
                  <tr>
                    <th style="width:74px;">Type</th>
                    <th>ID / Name</th>
                    <th>Scene</th>
                    <th>Coords / Info</th>
                    <th style="width:94px;">Action</th>
                  </tr>
                </thead>
                <tbody id="worldResultsBody">
                  <tr><td colspan="5" class="muted">Click SEARCH to browse teleports, mines, levels, dungeons, enemies, or marks...</td></tr>
                </tbody>
              </table>
            </div>
            <div class="notice" id="worldNotice" style="display:none;"></div>
          </div>
        </div>

        <!-- Sub-Pane 3: Custom Mail & Unhandled Telemetry -->
        <div class="subpane" id="subpane-mail">
          <div class="sub-block" id="mailSenderCard">
            <div class="sub-block-hd">
              <span class="sec-kicker"><span class="slash">//</span>CUSTOM MAIL DISPATCH</span>
              <span class="badge inverted" id="mailTargetBadge">UID: -</span>
            </div>
            <div class="row-nowrap" style="align-items:flex-end;">
              <div class="mini-field grow">
                <label for="mailTitle">TITLE</label>
                <input id="mailTitle" placeholder="Mail title (e.g. Compensation)" maxlength="120" />
              </div>
              <div class="mini-field" style="width:128px;">
                <label for="mailSender">SENDER</label>
                <input id="mailSender" value="Endfield CS" placeholder="Sender" maxlength="64" />
              </div>
            </div>
            <div class="mini-field">
              <label for="mailContent">MESSAGE</label>
              <textarea id="mailContent" rows="2" placeholder="Mail content / message body..."></textarea>
            </div>
            <div class="row-nowrap" style="align-items:flex-end;">
              <div class="mini-field grow">
                <label for="mailAttachItemId">ATTACH ITEM ID</label>
                <input id="mailAttachItemId" placeholder="Optional (e.g. item_diamond)" />
              </div>
              <div class="mini-field" style="width:82px;">
                <label for="mailAttachCount">QTY</label>
                <input id="mailAttachCount" type="number" min="1" value="1000" title="Attachment count" />
              </div>
              <button type="button" class="primary sm" id="btnSendMail" style="height:32px;">SEND MAIL</button>
            </div>
            <div class="notice" id="mailNotice" style="display:none;"></div>
          </div>

          <div class="sub-block" id="unhandledPacketsCard">
            <div class="sub-block-hd">
              <span class="sec-kicker"><span class="slash">//</span>UNHANDLED CS TELEMETRY</span>
              <div class="row-nowrap" style="gap:5px;">
                <span class="badge warn" id="unhandledSummaryBadge">0 / 0</span>
                <button type="button" class="sm" id="btnRefreshUnhandled">Refresh</button>
                <button type="button" class="sm danger" id="btnClearUnhandled">Clear</button>
              </div>
            </div>
            <div class="table-wrap" style="max-height:148px;">
              <table>
                <thead>
                  <tr>
                    <th style="width:54px;">Cnt</th>
                    <th>Msg Name</th>
                    <th style="width:60px;">ID</th>
                    <th style="width:58px;">Bytes</th>
                    <th style="width:74px;">UID</th>
                  </tr>
                </thead>
                <tbody id="unhandledTableBody">
                  <tr><td colspan="5" class="muted">No unhandled CS packets recorded.</td></tr>
                </tbody>
              </table>
            </div>
            <div class="notice" id="unhandledNotice" style="display:none;"></div>
          </div>
        </div>
      </div>
    </div>
  </section>

  <!-- =========================================================
       TAB 2: 02 ROSTER — OPERATORS & ARSENAL
       ========================================================= -->
  <section class="tab-pane" id="pane-roster">
    <!-- 4-Tile Big KPI Header Strip -->
    <div class="roster-kpis">
      <div class="rkpi dark-anchor">
        <div class="rkpi-k">01 // OPERATORS</div>
        <div class="rkpi-main">
          <span class="rkpi-v" id="rosterKpiChars">0</span>
          <span class="badge warn" id="charCountBadge">0 OPS</span>
        </div>
      </div>
      <div class="rkpi">
        <div class="rkpi-k">02 // ARSENAL WEAPONS</div>
        <div class="rkpi-main">
          <span class="rkpi-v" id="rosterKpiWeapons">0</span>
          <span class="badge" id="wpnCountBadge">0 WPNS</span>
        </div>
      </div>
      <div class="rkpi">
        <div class="rkpi-k">03 // RARITY DISTRIBUTION</div>
        <div class="rkpi-rarity-row" id="rosterKpiRarity">
          <span class="rar-stat"><span class="r-pill r6">6★</span><strong>0</strong></span>
          <span class="rar-stat"><span class="r-pill r5">5★</span><strong>0</strong></span>
          <span class="rar-stat"><span class="r-pill r4">4★</span><strong>0</strong></span>
        </div>
        <div class="rar-bar" id="rosterRarityBar">
          <span class="rar-seg-6" style="width:0%"></span>
          <span class="rar-seg-5" style="width:0%"></span>
          <span class="rar-seg-4" style="width:0%"></span>
        </div>
      </div>
      <div class="rkpi">
        <div class="rkpi-k">04 // MAXED OPERATORS</div>
        <div class="rkpi-main">
          <div>
            <span class="rkpi-v" id="rosterKpiMaxed">0</span>
            <span class="muted" id="rosterKpiMaxedSub" style="margin-left:5px;">/ 0 LV90</span>
          </div>
          <button type="button" class="btn-dark sm" data-gm="char max all">MAX ALL</button>
        </div>
      </div>
    </div>

    <!-- Card 1: Operator Roster -->
    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span>OPERATOR ROSTER</span>
        <div class="row" style="gap:8px;">
          <div class="rarity-pills" aria-label="Filter operators by rarity">
            <button type="button" class="rar-pill-btn active" data-char-rarity="ALL">ALL</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="6">6★</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="5">5★</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="4">4★</button>
          </div>
          <input id="rosterCharFilter" class="roster-search" placeholder="Filter charId / objId..." />
          <button type="button" class="btn-dark sm" data-gm="char max all">Max All Chars</button>
        </div>
      </div>

      <div class="roster-toolbar">
        <div class="mini-field grow" style="min-width:220px;">
          <label for="addCharId">OPERATOR CHAR ID</label>
          <input id="addCharId" placeholder="e.g. chr_0026_lastrite" />
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addCharLv">LEVEL</label>
          <input id="addCharLv" type="number" min="1" max="90" value="90" title="Level" />
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addCharPot">POTENTIAL</label>
          <input id="addCharPot" type="number" min="0" max="5" value="5" title="Potential" />
        </div>
        <button type="button" class="primary" id="btnAddChar">ADD / UPDATE CHAR</button>
      </div>

      <div class="table-wrap" style="border:none;">
        <table>
          <thead>
            <tr>
              <th style="width:78px;">Obj</th>
              <th>Operator</th>
              <th style="width:86px;">Level</th>
              <th style="width:74px;">Break</th>
              <th style="width:148px;">Potential</th>
              <th>Equipped Weapon</th>
              <th style="width:236px;">Quick Actions</th>
            </tr>
          </thead>
          <tbody id="charTableBody"></tbody>
        </table>
      </div>
    </section>

    <!-- Card 2: Arsenal & Weapons -->
    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span>ARSENAL &amp; WEAPONS</span>
        <div class="row" style="gap:8px;">
          <div class="rarity-pills" aria-label="Filter weapons by rarity">
            <button type="button" class="rar-pill-btn active" data-wpn-rarity="ALL">ALL</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="6">6★</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="5">5★</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="4">4★</button>
          </div>
          <input id="rosterWpnFilter" class="roster-search" placeholder="Filter weaponId / name / owner..." />
          <button type="button" class="btn-dark sm" data-gm="weapon max all">Max All Weapons</button>
        </div>
      </div>

      <div class="roster-toolbar">
        <div class="mini-field grow" style="min-width:220px;">
          <label for="addWpnId">WEAPON ID</label>
          <input id="addWpnId" placeholder="e.g. wpn_claym_0013" />
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addWpnLv">LEVEL</label>
          <input id="addWpnLv" type="number" min="1" max="90" value="90" title="Level" />
        </div>
        <div class="mini-field" style="width:80px;">
          <label for="addWpnBrk">BREAK</label>
          <input id="addWpnBrk" type="number" min="0" max="4" value="4" title="Break" />
        </div>
        <div class="mini-field" style="width:80px;">
          <label for="addWpnRef">REFINE</label>
          <input id="addWpnRef" type="number" min="0" max="5" value="5" title="Refine" />
        </div>
        <button type="button" class="primary" id="btnAddWpn">ADD WEAPON</button>
      </div>

      <div class="table-wrap" style="border:none;">
        <table>
          <thead>
            <tr>
              <th style="width:78px;">Inst</th>
              <th>Weapon</th>
              <th style="width:86px;">Level</th>
              <th style="width:74px;">Break</th>
              <th style="width:152px;">Refine</th>
              <th>Equipped By</th>
              <th style="width:96px;">Action</th>
            </tr>
          </thead>
          <tbody id="weaponTableBody"></tbody>
        </table>
      </div>
    </section>
  </section>

  <!-- =========================================================
       TAB 3: 03 BOX & SAVE — 60/40 ARCHITECTURAL SPLIT
       ========================================================= -->
  <section class="tab-pane" id="pane-box">
    <div class="box-split">
      <!-- Left 60%: Offline Box Editor -->
      <section class="card">
        <div class="card-hd">
          <div class="row-nowrap" style="gap:10px;">
            <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span>OFFLINE BOX LOADOUT</span>
            <span class="badge">BOX_LOADOUT.JSON</span>
          </div>
          <div class="row-nowrap" style="gap:8px;">
            <span class="muted" id="boxJsonStats">0 lines</span>
            <span class="badge" id="boxJsonState">EMPTY</span>
          </div>
        </div>

        <div class="box-toolbar">
          <div class="seg-group" aria-label="Import Mode">
            <button type="button" class="sm active" id="btnBoxModeMerge" data-box-mode="merge">MERGE</button>
            <button type="button" class="sm" id="btnBoxModeReplace" data-box-mode="replace">REPLACE</button>
          </div>
          <button type="button" class="sm" id="btnLoadBox">Export Current Box</button>
          <button type="button" class="sm" id="btnLoadExampleBox">Load Example Box</button>
          <button type="button" class="quiet sm" id="btnFormatBox">Format</button>
          <span class="grow"></span>
          <button type="button" class="primary" id="btnImportBox">IMPORT BOX JSON</button>
        </div>

        <div class="editor-viewport">
          <textarea id="boxJsonEditor" rows="20" spellcheck="false" placeholder="Paste offline Box JSON here, or click Export Current Box / Load Example Box..."></textarea>
        </div>
        <div class="notice" id="boxNotice" style="display:none;border-left:none;border-right:none;border-bottom:none;"></div>
      </section>

      <!-- Right 40%: Architectural Save I/O Card -->
      <aside class="save-io-card">
        <div class="row-nowrap" style="justify-content:space-between;">
          <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span>FULL SAVE SNAPSHOT I/O</span>
          <span class="badge inverted" id="boxTargetUid">NONE</span>
        </div>

        <p style="margin:0;color:var(--text-2);font-size:12.5px;line-height:1.55;">
          Export or restore a complete Schema v3 offline player save (<span class="mono">.json</span>) directly into the selected UID. Online client sessions synchronize automatically.
        </p>

        <button type="button" class="btn-dark" id="btnDownloadSave" style="width:100%;padding:11px 14px;">
          <svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true">
            <path d="M8 2.5V10.5M4.5 7.5L8 11L11.5 7.5M2.5 13.5H13.5"/>
          </svg>
          DOWNLOAD FULL SAVE (.JSON)
        </button>

        <div class="save-dropzone" id="saveDropzone">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
            <path d="M12 16V4M7.5 8.5L12 4L16.5 8.5"/>
            <path d="M4 15V19H20V15"/>
          </svg>
          <div style="font-weight:800;font-size:13px;color:var(--text);">Drop Schema v3 .save.json here or browse</div>
          <div class="muted" style="font-size:11px;">Replaces active UID save &amp; syncs live session</div>
          <input type="file" id="uploadSaveFile" accept=".json,application/json" style="display:none;" />
          <button type="button" class="btn-volt-tint sm" id="btnUploadSave">IMPORT FULL SAVE (.JSON)</button>
        </div>

        <div class="schema-hints">
          <span class="sec-kicker"><span class="slash">//</span>BOX LOADOUT SCHEMA</span>
          <div class="schema-chips">
            <span class="badge">characters[]</span>
            <span class="badge">extraWeapons[]</span>
            <span class="badge">teams[]</span>
            <span class="badge">wallet</span>
            <span class="badge">items</span>
            <span class="badge">replaceExistingRoster</span>
          </div>
          <span class="muted" style="font-size:10.5px;line-height:1.5;">100% offline JSON import — never touches official client credentials or directories.</span>
        </div>
      </aside>
    </div>
  </section>

  <!-- =========================================================
       TAB 4: 04 GACHA — HEADHUNTING PROTOCOL
       ========================================================= -->
  <section class="tab-pane" id="pane-gacha">
    <!-- Top Switchboard Card -->
    <div class="gacha-switchboard">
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

      <div class="row-nowrap" style="gap:10px;">
        <button type="button" class="btn-dark" id="btnReloadGachaDisk">RELOAD FROM DISK</button>
        <button type="button" class="primary" id="btnSaveGacha">SAVE &amp; HOT-RELOAD</button>
      </div>
    </div>

    <!-- Symmetric 2-Column Rate Matrix Cards -->
    <div class="rates-grid">
      <!-- Character Rates Card -->
      <section class="card">
        <div class="card-hd">
          <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span>CHARACTER HEADHUNTING RATES</span>
          <span class="badge warn" id="charPoolsBadge">-- POOLS</span>
        </div>

        <div class="instrument-strip">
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
      </section>

      <!-- Weapon Rates Card -->
      <section class="card">
        <div class="card-hd">
          <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span>WEAPON ARSENAL RATES</span>
          <span class="badge warn" id="wpnPoolsBadge">-- POOLS</span>
        </div>

        <div class="instrument-strip">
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
      </section>
    </div>

    <!-- Protocol Parameters Footer Card -->
    <section class="gacha-footer">
      <div class="row-nowrap" style="justify-content:space-between;">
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

    <div class="notice" id="gachaNotice" style="display:none;"></div>
  </section>

  <!-- Minimalist Blueprint Footer Strip (houses all 7 server telemetry IDs cleanly) -->
  <footer class="blueprint-footer" aria-label="Server Telemetry">
    <div class="bp-left">
      <span class="micro-hazard"></span>
      <span>ENDFIELD INDUSTRIES // LOCAL PROTOCOL · 127.0.0.1</span>
    </div>
    <div class="telem-strip">
      <span class="telem-cell"><span class="telem-k">SAVES</span><span class="telem-v" id="statSaves">0</span></span>
      <span class="telem-cell"><span class="telem-k">CHARS</span><span class="telem-v" id="statChars">0</span></span>
      <span class="telem-cell"><span class="telem-k">WPNS</span><span class="telem-v" id="statWeapons">0</span></span>
      <span class="telem-cell"><span class="telem-k">ITEMS</span><span class="telem-v" id="statItems">0</span></span>
      <span class="telem-cell"><span class="telem-k">MSN</span><span class="telem-v" id="statMissions">0</span></span>
      <span class="telem-cell"><span class="telem-k">FAC</span><span class="telem-v" id="statFac">0</span></span>
      <span class="telem-cell"><span class="telem-k">POOLS</span><span class="telem-v" id="statPools">0</span></span>
    </div>
  </footer>
</main>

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
    charRarityFilter: 'ALL',
    wpnRarityFilter: 'ALL',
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

  // Theme Toggle (Daylight Paper default, Tactical Dark secondary)
  function syncThemeLabel() {
    const theme = document.documentElement.getAttribute('data-theme') || 'light';
    $('themeToggleLabel').textContent = theme === 'dark' ? 'DARK' : 'DAYLIGHT';
  }
  syncThemeLabel();

  $('btnThemeToggle').addEventListener('click', () => {
    const cur = document.documentElement.getAttribute('data-theme') || 'light';
    const next = cur === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-theme', next);
    try { localStorage.setItem('ef_gm_theme_v2', next); } catch {}
    syncThemeLabel();
  });

  // Popover & Slide-Over Drawer Controls
  function setPlayerPopover(open) {
    $('playerPopover').classList.toggle('open', open);
    $('btnPlayerDrawer').classList.toggle('open', open);
    if (open) setCatalogDrawer(false);
  }

  function setCatalogDrawer(open) {
    $('catalogDrawer').classList.toggle('open', open);
    $('drawerBackdrop').classList.toggle('open', open);
    if (open) {
      setPlayerPopover(false);
      setTimeout(() => { try { $('catalogQuery').focus(); } catch {} }, 80);
    }
  }

  $('btnPlayerDrawer').addEventListener('click', ev => {
    ev.stopPropagation();
    setPlayerPopover(!$('playerPopover').classList.contains('open'));
  });

  $('playerPopover').addEventListener('click', ev => {
    ev.stopPropagation();
  });

  $('btnCatalogDrawer').addEventListener('click', ev => {
    ev.stopPropagation();
    setCatalogDrawer(!$('catalogDrawer').classList.contains('open'));
  });

  $('btnCloseCatalog').addEventListener('click', () => setCatalogDrawer(false));
  $('drawerBackdrop').addEventListener('click', () => setCatalogDrawer(false));

  document.addEventListener('click', () => {
    if ($('playerPopover').classList.contains('open')) setPlayerPopover(false);
  });

  document.addEventListener('keydown', ev => {
    if (ev.key === 'Escape') {
      setPlayerPopover(false);
      setCatalogDrawer(false);
    }
  });

  let boxAutoLoading = false;
  async function autoLoadBoxIfEmpty(force) {
    if (!state.uid || boxAutoLoading) return;
    if (!force && $('boxJsonEditor').value.trim()) return;
    boxAutoLoading = true;
    try {
      const box = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/box');
      if (force || !$('boxJsonEditor').value.trim()) {
        $('boxJsonEditor').value = JSON.stringify(box, null, 2);
        syncBoxEditorState();
      }
    } catch {}
    finally {
      boxAutoLoading = false;
    }
  }

  function switchMainTab(tabKey) {
    document.querySelectorAll('.tab').forEach(b => b.classList.toggle('active', b.dataset.tab === tabKey));
    document.querySelectorAll('.tab-pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + tabKey));
    if (tabKey === 'box') autoLoadBoxIfEmpty(false);
  }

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
    $('hdrServerName').textContent = (st.serverName ? String(st.serverName).toUpperCase() : 'ENDFIELD') + ' // PROTOCOL';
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
      ? ('<span class="ops-tag">STARTERS</span>' + starters.map(id => '<span class="badge">' + esc(id) + '</span>').join(''))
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
      api('/api/admin/catalog?limit=200'),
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
      for (const c of (cat.characters || []).slice(0, f === 'ALL' ? 20 : 60)) {
        rows.push({ kind: 'CHAR', id: c.id, info: c.rarity + '★ / wpn ' + c.weaponType });
      }
    }
    if (f === 'ALL' || f === 'WPN') {
      for (const w of (cat.weapons || []).slice(0, f === 'ALL' ? 20 : 60)) {
        rows.push({ kind: 'WPN', id: w.id, info: w.rarity + '★ ' + (w.engName || '') });
      }
    }
    if (f === 'ALL' || f === 'ITEM') {
      for (const it of (cat.items || []).slice(0, f === 'ALL' ? 20 : 60)) {
        rows.push({ kind: 'ITEM', id: it.id, info: it.name || ('type ' + it.type) });
      }
    }
    if (f === 'ALL' || f === 'MSN') {
      for (const m of (cat.missions || []).slice(0, f === 'ALL' ? 14 : 50)) {
        rows.push({ kind: 'MSN', id: m.id, info: 'T' + m.missionType + (m.levelId ? (' · ' + m.levelId) : '') });
      }
    }
    if (f === 'ALL' || f === 'FAC') {
      for (const fb of (cat.factoryBuildings || []).slice(0, f === 'ALL' ? 14 : 50)) {
        rows.push({ kind: 'FAC', id: fb.id, info: fb.name || ('type ' + fb.type) });
      }
    }
    if (f === 'ALL' || f === 'TP') {
      for (const tp of (cat.teleports || []).slice(0, f === 'ALL' ? 14 : 50)) {
        rows.push({ kind: 'TP', id: tp.id, info: tp.sceneId });
      }
      for (const lv of (cat.levels || []).slice(0, f === 'ALL' ? 12 : 40)) {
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
    $('heroUidLabel').textContent = uid || 'NONE';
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
    if ($('pane-box').classList.contains('active') && !$('boxJsonEditor').value.trim()) {
      autoLoadBoxIfEmpty(false);
    }
  }

  function renderPlayerSummary(s) {
    $('sumRole').textContent = s.base?.roleName ?? '-';
    const presetBadge = $('sumPresetBadge');
    if (s.preset) {
      presetBadge.style.display = 'inline-flex';
      presetBadge.textContent = String(s.preset).toUpperCase();
      presetBadge.className = 'hero-preset' + (String(s.preset).toLowerCase() === 'story' ? ' story' : '');
    } else {
      presetBadge.style.display = 'none';
    }

    $('sumLv').textContent = 'LV ' + (s.adventure?.level ?? 1) + ' · W' + (s.adventure?.worldLevel ?? 1);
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
    $('sumRoster').textContent = (s.charBag?.chars?.length ?? 0) + ' / ' + (s.itemBag?.weapons?.length ?? 0);
    $('sumFactory').textContent = (s.factory?.unlockedTechNodes?.length ?? 0) + 'N · ' + (s.factory?.unlockedFormulas?.length ?? 0) + 'F';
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
        '<span class="row-nowrap" style="gap:4px;">' +
          '<button type="button" class="sm" data-gm="mission track ' + esc(m.id) + '">Track</button>' +
          '<button type="button" class="sm" data-gm="mission skip ' + esc(m.id) + '">Skip</button>' +
        '</span>' +
      '</div>';
    }).join('');
  }

  function renderBookmarks() {
    const box = $('bookmarkChips');
    const list = state.bookmarks || [];
    if (!list.length) {
      box.innerHTML = '<span class="muted">No saved bookmarks yet — enter a name and click SAVE POS.</span>';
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
        '<button type="button" class="sm" data-bm-tp="' + idx + '">TP</button>' +
        '<button type="button" class="sm danger" data-bm-del="' + idx + '" title="Delete bookmark">&times;</button>' +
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
        actions.push('<button type="button" class="sm primary" data-gm="dungeon clear ' + esc(r.clearDungeonId) + '">Clear</button>');
      }
      if (r.tpPayload) {
        actions.push('<button type="button" class="sm" data-world-tp="' + idx + '">' + esc(r.tpBtnText || 'TP') + '</button>');
      }
      return '<tr>' +
        '<td><span class="badge ' + esc(r.badgeClass || '') + '">' + esc(r.badge) + '</span></td>' +
        '<td>' + esc(r.title) + '</td>' +
        '<td>' + esc(r.scene) + '</td>' +
        '<td>' + esc(r.info) + '</td>' +
        '<td class="row-nowrap" style="gap:4px;">' + (actions.join('') || '<span class="muted">-</span>') + '</td>' +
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

    // Update 4-Tile Roster KPI Header Strip
    let r6 = 0, r5 = 0, r4 = 0, rOther = 0, maxedCount = 0;
    for (const c of chars) {
      const rar = state.charMetaByNum[c.templateId]?.rarity || 0;
      if (rar >= 6) r6++;
      else if (rar === 5) r5++;
      else if (rar === 4) r4++;
      else rOther++;
      if (Number(c.level) >= 90) maxedCount++;
    }
    $('rosterKpiChars').textContent = String(chars.length);
    $('rosterKpiWeapons').textContent = String(weapons.length);
    $('rosterKpiMaxed').textContent = String(maxedCount);
    $('rosterKpiMaxedSub').textContent = '/ ' + chars.length + ' LV90';
    $('rosterKpiRarity').innerHTML =
      '<span class="rar-stat"><span class="r-pill r6">6★</span><strong>' + r6 + '</strong></span>' +
      '<span class="rar-stat"><span class="r-pill r5">5★</span><strong>' + r5 + '</strong></span>' +
      '<span class="rar-stat"><span class="r-pill r4">4★</span><strong>' + r4 + '</strong></span>';
    const totalR = Math.max(1, r6 + r5 + r4 + rOther);
    $('rosterRarityBar').innerHTML =
      '<span class="rar-seg-6" style="width:' + ((r6 / totalR) * 100).toFixed(1) + '%"></span>' +
      '<span class="rar-seg-5" style="width:' + ((r5 / totalR) * 100).toFixed(1) + '%"></span>' +
      '<span class="rar-seg-4" style="width:' + ((r4 / totalR) * 100).toFixed(1) + '%"></span>' +
      (rOther ? '<span class="rar-seg-other" style="width:' + ((rOther / totalR) * 100).toFixed(1) + '%"></span>' : '');

    const cFilter = ($('rosterCharFilter').value || '').trim().toLowerCase();
    const cRar = state.charRarityFilter;
    const filteredChars = chars.filter(c => {
      if (cRar !== 'ALL') {
        const rar = state.charMetaByNum[c.templateId]?.rarity || 0;
        if (String(rar) !== cRar) return false;
      }
      if (!cFilter) return true;
      const cid = (state.charNumToStr[c.templateId] || String(c.templateId)).toLowerCase();
      return cid.includes(cFilter) || String(c.objId).includes(cFilter);
    });

    $('charCountBadge').textContent = (cFilter || cRar !== 'ALL')
      ? (filteredChars.length + ' / ' + chars.length + ' OPS')
      : (chars.length + ' OPS');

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
        '<td class="row-nowrap" style="gap:5px;">' +
          '<button type="button" class="sm btn-max-op" data-gm="char max ' + esc(cid) + '">Max</button>' +
          '<button type="button" class="sm" data-gm="char lv ' + esc(cid) + ' 90">Lv90</button>' +
          '<button type="button" class="sm" data-gm="char pot ' + esc(cid) + ' 5">Pot5</button>' +
          '<button type="button" class="sm" data-gm="char skill ' + esc(cid) + ' 12">Sk12</button>' +
        '</td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">No matching operators</td></tr>';

    const wFilter = ($('rosterWpnFilter').value || '').trim().toLowerCase();
    const wRar = state.wpnRarityFilter;
    const filteredWpns = weapons.filter(w => {
      if (wRar !== 'ALL') {
        const rar = state.weaponMetaByNum[w.templateId]?.rarity || 0;
        if (String(rar) !== wRar) return false;
      }
      if (!wFilter) return true;
      const wid = (state.itemNumToStr[w.templateId] || String(w.templateId)).toLowerCase();
      const meta = state.weaponMetaByNum[w.templateId];
      const eng = (meta?.engName || '').toLowerCase();
      const owner = (wpnOwner[w.instId] || '').toLowerCase();
      return wid.includes(wFilter) || eng.includes(wFilter) || owner.includes(wFilter) || String(w.instId).includes(wFilter);
    });

    $('wpnCountBadge').textContent = (wFilter || wRar !== 'ALL')
      ? (filteredWpns.length + ' / ' + weapons.length + ' WPNS')
      : (weapons.length + ' WPNS');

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
        '<td><button type="button" class="sm btn-max-op" data-gm="weapon max ' + esc(w.instId) + '">Max</button></td>' +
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
      $('unhandledSummaryBadge').textContent = total + ' / ' + unique;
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

  // Main Tabs
  document.querySelectorAll('.tab').forEach(btn => {
    btn.addEventListener('click', () => switchMainTab(btn.dataset.tab));
  });

  // Tab 1 Right-Column Sub-Tabs
  document.querySelectorAll('.gm-subtab').forEach(btn => {
    btn.addEventListener('click', () => {
      const target = btn.dataset.subtab;
      document.querySelectorAll('.gm-subtab').forEach(b => b.classList.toggle('active', b === btn));
      document.querySelectorAll('.subpane').forEach(p => p.classList.toggle('active', p.id === 'subpane-' + target));
      if (target === 'mail') refreshUnhandledPackets();
    });
  });

  // Delegated Clicks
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
    const charRarBtn = ev.target.closest('[data-char-rarity]');
    if (charRarBtn) {
      state.charRarityFilter = charRarBtn.getAttribute('data-char-rarity') || 'ALL';
      document.querySelectorAll('[data-char-rarity]').forEach(b => b.classList.toggle('active', b === charRarBtn));
      renderRosterTables(state.currentSave);
      return;
    }
    const wpnRarBtn = ev.target.closest('[data-wpn-rarity]');
    if (wpnRarBtn) {
      state.wpnRarityFilter = wpnRarBtn.getAttribute('data-wpn-rarity') || 'ALL';
      document.querySelectorAll('[data-wpn-rarity]').forEach(b => b.classList.toggle('active', b === wpnRarBtn));
      renderRosterTables(state.currentSave);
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
      setPlayerPopover(false);
      return;
    }
    const cItem = ev.target.closest('.catalog-item[data-id]');
    if (cItem) {
      const id = cItem.getAttribute('data-id');
      const kind = cItem.getAttribute('data-kind');
      const inp = $('gmCommandInput');
      let focusEl = inp;
      if (kind === 'CHAR') {
        $('addCharId').value = id;
        inp.value = 'char add ' + id + ' 90 5';
        if ($('pane-roster').classList.contains('active')) focusEl = $('addCharId');
      } else if (kind === 'WPN') {
        $('addWpnId').value = id;
        inp.value = 'weapon add ' + id + ' 90 4 5';
        if ($('pane-roster').classList.contains('active')) focusEl = $('addWpnId');
      } else if (kind === 'MSN') {
        $('progMissionId').value = id;
        inp.value = 'mission accept ' + id;
      } else if (kind === 'FAC') {
        inp.value = 'factory item ' + id + ' 10';
      } else if (kind === 'TP' || kind === 'LVL') {
        inp.value = 'tp ' + id;
      } else {
        inp.value = 'give ' + id + ' 100';
      }
      setCatalogDrawer(false);
      if (focusEl === inp && !$('pane-gm').classList.contains('active')) {
        switchMainTab('gm');
      }
      focusEl.focus();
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
      setPlayerPopover(false);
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
