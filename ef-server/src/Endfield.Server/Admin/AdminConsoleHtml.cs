namespace Endfield.Server.Admin;

public static class AdminConsoleHtml
{
    public const string PageHtml = """"
<!DOCTYPE html>
<html lang="zh-CN" data-theme="light" data-lang="zh">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Endfield GM Console · 终末地协议终端</title>
<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Cpolygon points='5,1 27,1 31,5 31,27 27,31 5,31 1,27 1,5' fill='%23111215' stroke='%23FFE600' stroke-width='1.5'/%3E%3Cpath d='M7 10H23L19 15H11L7 10Z' fill='%23FFE600'/%3E%3Cpath d='M9 17H25L20.5 22H9V17Z' fill='%23FFE600'/%3E%3C/svg%3E" />
<script>
(() => {
  const doc = document.documentElement;
  let theme = 'light';
  let lang = 'zh';
  try {
    const sp = new URLSearchParams(window.location.search);
    const qt = sp.get('theme');
    if (qt === 'dark' || qt === 'light') {
      theme = qt;
    } else {
      const st = localStorage.getItem('ef_gm_theme_v2');
      if (st === 'dark' || st === 'light') theme = st;
    }
    const ql = sp.get('lang');
    if (ql === 'zh' || ql === 'en') {
      lang = ql;
    } else {
      const sl = localStorage.getItem('ef_gm_lang_v2');
      if (sl === 'zh' || sl === 'en') lang = sl;
    }
  } catch {}
  doc.setAttribute('data-theme', theme);
  doc.setAttribute('data-lang', lang);
  doc.setAttribute('lang', lang === 'en' ? 'en' : 'zh-CN');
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
    padding: 0 20px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
  }

  .brand {
    display: flex;
    align-items: center;
    gap: 10px;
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
    gap: 5px;
    font-family: var(--mono);
    font-size: 9px;
    font-weight: 700;
    letter-spacing: 0.09em;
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
    font-size: 12.5px;
    font-weight: 800;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    color: var(--text);
    white-space: nowrap;
  }

  .brand-sub {
    color: var(--text-2);
    font-weight: 700;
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

  /* Center 5-Tab Nav */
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
    gap: 5px;
    height: 100%;
    padding: 0 9.5px;
    background: transparent;
    border: none;
    border-bottom: 3px solid transparent;
    color: var(--text-2);
    font-family: var(--sans);
    font-size: 11.5px;
    font-weight: 700;
    letter-spacing: 0.03em;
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
    gap: 6px;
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
    gap: 5px;
    height: 34px;
    padding: 0 9px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
    color: var(--text);
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 700;
    letter-spacing: 0.05em;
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

  /* Bilingual Toggle Pill (中 / EN) */
  .hdr-btn.lang-btn {
    padding: 3px;
    gap: 2px;
    background: var(--surface-2);
    border: 1px solid var(--border-strong);
  }

  .hdr-btn.lang-btn:hover {
    background: var(--surface-2);
    border-color: var(--border-ink);
    color: var(--text);
  }

  [data-theme="dark"] .hdr-btn.lang-btn:hover {
    background: var(--surface-3);
    border-color: #FFE600;
    color: var(--text);
  }

  .lang-pill-wrap {
    display: inline-flex;
    align-items: center;
    gap: 2px;
    height: 100%;
  }

  .lang-opt {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    height: 26px;
    min-width: 24px;
    padding: 0 6px;
    font-family: var(--mono);
    font-size: 10px;
    font-weight: 800;
    letter-spacing: 0.04em;
    color: var(--muted);
    transition: background 0.14s, color 0.14s;
  }

  [data-lang="zh"] .lang-opt-zh,
  [data-lang="en"] .lang-opt-en {
    background: #111215;
    color: #FFE600;
  }

  [data-theme="dark"][data-lang="zh"] .lang-opt-zh,
  [data-theme="dark"][data-lang="en"] .lang-opt-en {
    background: #FFE600;
    color: #0D0E11;
  }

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

  .cat-name {
    font-family: var(--sans);
    font-size: 12px;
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
    max-width: 210px;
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

  .entity-name {
    font-family: var(--sans);
    font-size: 13px;
    font-weight: 700;
    color: var(--text);
  }

  .entity-code {
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 500;
    color: var(--muted);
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
  [data-lang="zh"] .ef-switch-state::after { content: "关闭"; }
  [data-lang="zh"] .ef-switch input:checked ~ .ef-switch-state::after { content: "开启"; }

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

  /* =========================================================
     TAB 5: 05 ACTIVITIES — ACTIVITY SCHEDULE PROTOCOL
     ========================================================= */
  #pane-activities.active {
    gap: 13px;
  }

  .act-control-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 12px 16px;
    padding: 12px 18px;
    background: var(--surface-1);
    border: 1px solid var(--border);
    box-shadow: var(--shadow-card);
  }

  .act-ctrl-left {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 12px 16px;
    min-width: 0;
  }

  .act-mode-seg button {
    height: 34px;
    padding: 0 12px;
    font-size: 11.5px;
    font-weight: 800;
    letter-spacing: 0.03em;
  }

  .act-divider {
    width: 1px;
    height: 26px;
    background: var(--border);
    flex-shrink: 0;
  }

  .ef-switch.compact {
    gap: 9px;
  }

  .ef-switch.compact .ef-switch-track {
    width: 42px;
    height: 22px;
  }

  .ef-switch.compact .ef-switch-thumb {
    width: 14px;
    height: 14px;
    top: 2.5px;
    left: 2.5px;
  }

  .ef-switch.compact input:checked + .ef-switch-track .ef-switch-thumb {
    transform: translateX(20px);
  }

  .act-days-field {
    display: inline-flex;
    align-items: center;
    gap: 7px;
  }

  .act-days-lbl {
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    letter-spacing: 0.06em;
    color: var(--text-2);
    text-transform: uppercase;
    white-space: nowrap;
  }

  .act-days-join {
    display: inline-flex;
    align-items: stretch;
  }

  .act-days-join input {
    width: 68px;
    height: 32px;
    padding: 4px 8px;
    font-size: 12.5px;
    font-weight: 800;
    text-align: center;
    border-right: none;
  }

  .act-days-sfx {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 0 8px;
    background: var(--sfx-bg);
    color: var(--sfx-ink);
    border: 1px solid var(--border-strong);
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    white-space: nowrap;
  }

  /* Stark-Black Digital Telemetry Strip */
  .act-telem-band {
    display: grid;
    grid-template-columns: repeat(4, minmax(0, 1fr)) minmax(230px, 1.45fr);
    background: var(--slab-bg);
    color: var(--slab-ink);
    border: 1px solid var(--border-ink);
    border-left: 4px solid #FFE600;
    box-shadow: var(--shadow-slab);
  }

  [data-theme="dark"] .act-telem-band {
    border-color: var(--border-strong);
    border-left: 4px solid #FFE600;
  }

  .act-kpi-tile {
    padding: 12px 16px;
    border-right: 1px solid #262932;
    display: flex;
    flex-direction: column;
    justify-content: center;
    gap: 4px;
    min-width: 0;
  }

  .act-kpi-k {
    font-family: var(--mono);
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.09em;
    color: #939AA8;
    text-transform: uppercase;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .act-kpi-v {
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 24px;
    font-weight: 800;
    line-height: 1.05;
    letter-spacing: -0.02em;
    color: #FFFFFF;
  }

  .act-kpi-v.ok { color: #22D38A; }
  .act-kpi-v.acc { color: #FFE600; }
  .act-kpi-v.muted-v { color: #B8BFC9; }
  .act-kpi-v.err { color: #FB4766; }

  .act-clock-tile {
    padding: 10px 16px;
    background: var(--term-foot);
    display: flex;
    flex-direction: column;
    justify-content: center;
    gap: 6px;
    min-width: 0;
  }

  .act-clock-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    font-family: var(--mono);
    font-variant-numeric: tabular-nums;
    font-size: 11px;
  }

  .act-clock-k {
    font-size: 9.5px;
    font-weight: 700;
    letter-spacing: 0.08em;
    color: #848B99;
    white-space: nowrap;
  }

  .act-clock-v {
    font-weight: 800;
    color: #FFE600;
    white-space: nowrap;
  }

  .act-clock-v.white {
    color: #F5F5F2;
  }

  /* Activity Schedule Table Card */
  #actTableCard .card-hd {
    padding: 9px 16px;
    flex-wrap: wrap;
    gap: 8px;
  }

  .act-table-wrap {
    max-height: 454px;
    overflow: auto;
    background: var(--surface-1);
  }

  #actTableCard thead th {
    padding: 8px 14px;
  }

  #actTableCard tbody td {
    padding: 8px 14px;
  }

  .act-name-cell {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }

  .act-name-top {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .act-name-zh {
    font-family: var(--sans);
    font-size: 12.5px;
    font-weight: 800;
    color: var(--text);
  }

  .act-id-sub {
    font-family: var(--mono);
    font-size: 10.5px;
    color: var(--muted);
  }

  .act-mini-tag {
    display: inline-flex;
    align-items: center;
    padding: 1px 5px;
    font-family: var(--mono);
    font-size: 9px;
    font-weight: 800;
    letter-spacing: 0.04em;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    color: var(--text-2);
  }

  .act-mini-tag.v17 {
    border-color: var(--info);
    color: var(--info);
    background: var(--info-dim);
  }

  .act-mini-tag.popup {
    border-color: var(--r4);
    color: var(--r4);
    background: var(--r4-bg);
  }

  .act-mini-tag.pending {
    border-color: #111215;
    background: #FFE600;
    color: #111215;
  }

  [data-theme="dark"] .act-mini-tag.pending {
    border-color: #FFE600;
    background: rgba(255, 230, 0, 0.16);
    color: #FFE600;
  }

  .act-win-cell {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--text-2);
    white-space: nowrap;
  }

  .act-status-pill {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 3px 8px;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 800;
    letter-spacing: 0.02em;
    border: 1px solid var(--border-strong);
    background: var(--surface-2);
    color: var(--muted);
    white-space: nowrap;
  }

  .act-status-pill::before {
    content: "";
    width: 6px;
    height: 6px;
    background: currentColor;
    flex-shrink: 0;
  }

  .act-status-pill.is-active {
    border-color: var(--ok);
    background: var(--ok-dim);
    color: var(--ok);
  }

  .act-status-pill.is-hidden {
    border-color: var(--border-strong);
    background: var(--surface-2);
    color: var(--muted);
  }

  .act-status-pill.is-blocked {
    border-color: var(--err);
    background: var(--err-dim);
    color: var(--err);
  }

  tr.act-row-blocked td {
    background: rgba(217, 30, 70, 0.035);
  }

  [data-theme="dark"] tr.act-row-blocked td {
    background: rgba(251, 71, 102, 0.06);
  }

  tr.act-row-blocked:hover td:first-child {
    box-shadow: inset 3px 0 0 var(--err);
  }

  .act-ovr-seg button {
    padding: 4px 8px;
    font-family: var(--mono);
    font-size: 10.5px;
    font-weight: 700;
    min-width: 46px;
  }

  .act-ovr-seg button.active[data-act-ovr="on"] {
    background: var(--ok);
    border-color: var(--ok);
    color: #FFFFFF;
  }

  [data-theme="dark"] .act-ovr-seg button.active[data-act-ovr="on"] {
    background: var(--ok);
    border-color: var(--ok);
    color: #0D0E11;
  }

  .act-ovr-seg button.active[data-act-ovr="off"] {
    background: var(--err);
    border-color: var(--err);
    color: #FFFFFF;
  }

  .act-ovr-seg.is-locked {
    opacity: 0.55;
    cursor: not-allowed;
  }

  .act-ovr-seg button:disabled {
    cursor: not-allowed;
    background: var(--surface-2);
    color: var(--muted);
    border-color: var(--border);
  }

  .act-ovr-seg button:disabled:hover {
    background: var(--surface-2);
    color: var(--muted);
    border-color: var(--border);
    transform: none;
  }

  .act-lock-wrap {
    display: inline-flex;
    align-items: center;
    gap: 6px;
  }

  .act-lock-ico {
    width: 13px;
    height: 13px;
    color: var(--err);
    flex-shrink: 0;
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
  @media (max-width: 1340px) {
    .hdr-inner { padding: 0 14px; gap: 7px; }
    .canvas { padding: 16px 16px 24px; }
    .brand { gap: 8px; }
    .brand-kicker { font-size: 8.5px; letter-spacing: 0.06em; }
    .brand-title { font-size: 11.5px; letter-spacing: 0.03em; }
    .live-pill .live-word { display: none; }
    .tab { padding: 0 7px; font-size: 11px; gap: 4px; letter-spacing: 0.02em; }
    .hdr-btn { padding: 0 7.5px; font-size: 10px; gap: 4px; }
    .save-pill-btn { padding: 0 7.5px; gap: 5px; }
    .save-pill-btn .uid-k { display: none; }
  }

  @media (max-width: 1160px) {
    .hdr-inner { padding: 0 12px; gap: 6px; }
    .brand { gap: 7px; }
    .brand-mark { width: 28px; height: 28px; }
    .brand-kicker { display: none; }
    .brand-sub { display: none; }
    .brand-title { font-size: 11.5px; letter-spacing: 0.03em; }
    .live-pill { padding: 0 5px; }
    .live-pill .live-word { display: none; }
    .tab { padding: 0 6.5px; font-size: 10.5px; gap: 4px; letter-spacing: 0.02em; }
    .tab-idx { padding: 1px 4px; font-size: 9.5px; }
    .save-pill-btn { padding: 0 7px; gap: 5px; }
    .save-pill-btn .uid-k { display: none; }
    .save-pill-btn .uid-val { max-width: 72px; }
    .hdr-btn { padding: 0 7px; font-size: 10px; gap: 4px; }
    .hdr-btn .hdr-btn-collapse { display: none; }
    .lang-opt { padding: 0 5px; min-width: 21px; }
    .canvas { padding: 16px 14px 22px; }
    .hero-kpi-v { font-size: 20px; }
    .hero-role { font-size: 23px; }
    .ops-right { border-left: none; padding-left: 0; }
    .roster-kpis { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .gacha-foot-metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .act-telem-band { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .act-kpi-tile { border-bottom: 1px solid #262932; }
    .act-clock-tile { grid-column: span 2; }
    .act-divider { display: none; }
  }

  @media (max-width: 960px) {
    header.proto-header { height: auto; }
    .hdr-inner { flex-wrap: wrap; padding: 8px 14px; }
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
          <span data-i18n="brand.kicker">终末地工业 // 塔卫二协议终端</span>
        </div>
        <div class="brand-title-row">
          <span class="brand-title" id="hdrServerName"><span class="brand-main">ENDFIELDCS</span><span class="brand-sub"> // 协议控制台</span></span>
          <span class="ver-chip" id="hdrVersion">v--</span>
          <span class="live-pill"><span class="dot online"></span><span class="live-word" data-i18n="hdr.online">在线</span> <strong id="statOnline">0</strong></span>
        </div>
      </div>
    </div>

    <nav class="tabs" role="tablist" data-i18n-aria="nav.aria" aria-label="控制台视图">
      <button type="button" class="tab active" data-tab="gm" role="tab"><span class="tab-idx">01</span><span data-i18n="tab.gm">控制台</span></button>
      <button type="button" class="tab" data-tab="roster" role="tab"><span class="tab-idx">02</span><span data-i18n="tab.roster">干员武器</span></button>
      <button type="button" class="tab" data-tab="box" role="tab"><span class="tab-idx">03</span><span data-i18n="tab.box">存档导入</span></button>
      <button type="button" class="tab" data-tab="gacha" role="tab"><span class="tab-idx">04</span><span data-i18n="tab.gacha">卡池配置</span></button>
      <button type="button" class="tab" data-tab="activities" role="tab"><span class="tab-idx">05</span><span data-i18n="tab.activities">活动排期</span></button>
    </nav>

    <div class="hdr-right">
      <div class="save-anchor">
        <button type="button" class="save-pill-btn" id="btnPlayerDrawer" data-i18n-title="hdr.saveTitle" title="切换或新建当前玩家存档">
          <span class="dot online"></span>
          <span class="uid-k" data-i18n="hdr.saveLabel">存档</span>
          <span class="uid-val" id="activeUidBadge">未选择</span>
          <span class="caret">&#9662;</span>
        </button>

        <div class="player-popover" id="playerPopover" role="dialog" data-i18n-aria="pop.aria" aria-label="玩家存档管理">
          <div class="pop-hd">
            <span class="pop-hd-title"><span class="slab-slash">//</span> <span data-i18n="pop.title">玩家存档管理</span></span>
            <span class="pop-hd-meta" id="onlineUidBar">0 人在线</span>
          </div>
          <div class="pop-bd">
            <div class="row-nowrap">
              <input id="newUidInput" class="grow" data-i18n-placeholder="pop.uidPh" placeholder="输入 UID（1–16 位字母数字）" maxlength="16" />
              <button type="button" class="primary sm" id="btnCreateUid" data-i18n="pop.loadNew">加载 / 新建</button>
            </div>
            <div class="player-list" id="playerList"></div>
          </div>
        </div>
      </div>

      <button type="button" class="hdr-btn" id="btnCatalogDrawer" data-i18n-title="hdr.catalogTitle" title="打开协议资产目录侧边栏">
        <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
          <circle cx="7" cy="7" r="4.5"/>
          <path d="M10.5 10.5L14 14"/>
        </svg>
        <span class="hdr-btn-collapse" data-i18n="hdr.catalog">目录</span>
      </button>

      <button type="button" class="hdr-btn" id="btnThemeToggle" data-i18n-title="hdr.themeTitle" title="切换工业日间 / 战术暗黑主题">
        <svg class="icon-sun" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
          <circle cx="8" cy="8" r="3.2"/>
          <path d="M8 1.5V3M8 13V14.5M1.5 8H3M13 8H14.5M3.4 3.4L4.5 4.5M11.5 11.5L12.6 12.6M12.6 3.4L11.5 4.5M4.5 11.5L3.4 12.6"/>
        </svg>
        <svg class="icon-moon" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
          <path d="M12.8 9.8A5.2 5.2 0 1 1 6.2 3.2a4.3 4.3 0 0 0 6.6 6.6Z"/>
        </svg>
        <span id="themeToggleLabel">日间</span>
      </button>

      <button type="button" class="hdr-btn lang-btn" id="btnLangToggle" data-i18n-title="hdr.langTitle" title="切换界面语言（中文 / English）">
        <span id="langToggleLabel" class="lang-pill-wrap">
          <span class="lang-opt lang-opt-zh">中</span>
          <span class="lang-opt lang-opt-en">EN</span>
        </span>
      </button>

      <button type="button" class="hdr-btn icon-only" id="btnRefreshAll" data-i18n-title="hdr.refreshTitle" title="刷新服务器状态、存档与活动排期" data-i18n-aria="hdr.refreshAria" aria-label="刷新">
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
<aside class="catalog-drawer" id="catalogDrawer" data-i18n-aria="cat.aria" aria-label="协议资产目录">
  <div class="drawer-hd">
    <div>
      <div class="drawer-title"><span class="slab-slash">//</span> <span data-i18n="cat.title">协议资产目录</span></div>
      <div class="drawer-sub" data-i18n="cat.sub">点击任意条目快速填入指令或 ID</div>
    </div>
    <button type="button" class="drawer-close" id="btnCloseCatalog" data-i18n-aria="cat.closeAria" aria-label="关闭目录">&times;</button>
  </div>
  <div class="drawer-controls">
    <div class="row-nowrap">
      <input id="catalogQuery" class="grow" data-i18n-placeholder="cat.queryPh" placeholder="检索干员 / 武器 / 道具 / 任务 / 工业 / 传送点..." />
      <button type="button" class="btn-dark" id="btnSearchCatalog" data-i18n="cat.find">检索</button>
    </div>
    <div class="cat-filters" id="catalogFilters">
      <button type="button" class="cat-pill active" data-cat-filter="ALL" data-i18n="cat.all">全部</button>
      <button type="button" class="cat-pill" data-cat-filter="CHAR" data-i18n="cat.char">干员</button>
      <button type="button" class="cat-pill" data-cat-filter="WPN" data-i18n="cat.wpn">武器</button>
      <button type="button" class="cat-pill" data-cat-filter="ITEM" data-i18n="cat.item">道具</button>
      <button type="button" class="cat-pill" data-cat-filter="MSN" data-i18n="cat.msn">任务</button>
      <button type="button" class="cat-pill" data-cat-filter="FAC" data-i18n="cat.fac">工业</button>
      <button type="button" class="cat-pill" data-cat-filter="TP" data-i18n="cat.tp">传送点</button>
    </div>
  </div>
  <div class="catalog-list" id="catalogResults">
    <div class="catalog-item"><span class="muted" data-i18n="cat.hint">输入关键词或点击检索...</span></div>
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
          <span class="hero-kicker"><span class="hero-hazard"></span><span data-i18n="hero.kicker">当前档案 // 塔卫二</span></span>
          <span class="hero-preset" id="sumPresetBadge" style="display:none;">-</span>
        </div>

        <div class="hero-identity">
          <div class="hero-role" id="sumRole">-</div>
          <div class="hero-meta-row">
            <span class="hero-uid-chip"><span>UID</span><strong id="heroUidLabel">未选择</strong></span>
            <span class="hero-scene" id="sumScene">-</span>
          </div>
        </div>

        <div class="hero-stamina">
          <div class="stamina-top">
            <span class="stamina-label" data-i18n="hero.stamina">理智 // AP</span>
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
          <div class="hero-kpi-k" data-i18n="hero.kpiLv">权限 / 探索等级</div>
          <div class="hero-kpi-v" id="sumLv">-</div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">02</span>
          <div class="hero-kpi-k" data-i18n="hero.kpiRoster">干员 / 武器</div>
          <div class="hero-kpi-v" id="sumRoster">-</div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">03</span>
          <div class="hero-kpi-k">
            <svg viewBox="0 0 12 12" fill="none" aria-hidden="true"><polygon points="6,1 11,6 6,11 1,6" stroke="var(--info)" stroke-width="1.5"/></svg>
            <span data-i18n="hero.kpiWallet">源石 / 折金票</span>
          </div>
          <div class="hero-kpi-v" id="sumDiamond">-</div>
          <div class="hero-kpi-sub"><span class="sub-lbl" data-i18n="hero.gold">折金票</span><span id="sumGold">-</span></div>
        </div>
        <div class="hero-kpi">
          <span class="hero-kpi-idx">04</span>
          <div class="hero-kpi-k" data-i18n="hero.kpiFac">工业协议</div>
          <div class="hero-kpi-v" id="sumFactory">-</div>
        </div>
      </div>
    </div>

    <!-- 2. Single-Row Preset & Quick-Ops Strip -->
    <div class="ops-strip">
      <div class="ops-group">
        <span class="ops-tag" data-i18n="ops.deploy">一键部署</span>
        <button type="button" class="primary" data-gm="preset endgame" data-i18n="ops.endgame">终局满配预设</button>
        <button type="button" data-gm="preset story" data-i18n="ops.story">主线开荒预设</button>
        <button type="button" data-gm="unlock all" data-i18n="ops.unlockAll">解锁全图</button>
        <button type="button" data-gm="char max all" data-i18n="ops.maxChars">全干员满级</button>
        <button type="button" data-gm="weapon max all" data-i18n="ops.maxWpns">全武器满级</button>
        <button type="button" data-gm="factory unlockall" data-i18n="ops.facTech">工业科技</button>
      </div>
      <div class="ops-right">
        <button type="button" class="quiet" data-gm="money item_diamond +100000" data-i18n="ops.diamond">+10万源石</button>
        <button type="button" class="quiet" data-gm="stamina 200" data-i18n="ops.fullAp">满理智</button>
        <button type="button" class="quiet" data-gm="gacha reload" data-i18n="ops.reloadGacha">重载卡池</button>
      </div>
    </div>

    <!-- 3. Spacious 7:5 Workspace -->
    <div class="gm-workspace">
      <!-- Left 7fr: Stark-Black Protocol Terminal -->
      <div class="term-chassis">
        <div class="term-toolbar">
          <span class="term-title"><span class="dot online"></span><span class="slab-slash">//</span><span data-i18n="term.title">协议命令终端</span></span>
          <div class="row-nowrap" style="gap:6px;">
            <button type="button" class="term-btn" data-gm="status" data-i18n="term.status">状态</button>
            <button type="button" class="term-btn" data-gm="help" data-i18n="term.help">帮助</button>
            <button type="button" class="term-btn" id="btnCopyLog" data-i18n="term.copy">复制</button>
            <button type="button" class="term-btn" id="btnClearLog" data-i18n="term.clear">清空</button>
          </div>
        </div>
        <div class="terminal" id="gmTerminal"></div>
        <div class="term-chips">
          <span class="term-chips-k" data-i18n="term.quick">快捷指令 //</span>
          <button type="button" class="term-chip" data-gm="status">status</button>
          <button type="button" class="term-chip" data-gm="help">help</button>
          <button type="button" class="term-chip" data-gm="give item_diamond 100000">give item_diamond 100000</button>
          <button type="button" class="term-chip" data-gm="supply all">supply all</button>
          <button type="button" class="term-chip" data-gm="battle revive">battle revive</button>
          <button type="button" class="term-chip" data-gm="doodad refill">doodad refill</button>
        </div>
        <div class="term-input-bar">
          <span class="term-prompt">&gt;</span>
          <input id="gmCommandInput" class="grow" data-i18n-placeholder="term.inputPh" placeholder="输入 GM 指令（如 give item_diamond 100000、char max all、tp map01_lv001）..." />
          <button type="button" class="primary" id="btnRunGm" data-i18n="term.exec">执行</button>
        </div>
      </div>

      <!-- Right 5fr: Sub-Tabbed Control Module -->
      <div class="ctrl-module">
        <div class="subtab-bar" role="tablist" data-i18n-aria="ctrl.aria" aria-label="控制模块">
          <button type="button" class="gm-subtab active" data-subtab="prog" role="tab"><span class="st-idx">01</span><span data-i18n="sub.prog">进度与战斗</span></button>
          <button type="button" class="gm-subtab" data-subtab="world" role="tab"><span class="st-idx">02</span><span data-i18n="sub.world">世界与传送</span></button>
          <button type="button" class="gm-subtab" data-subtab="mail" role="tab"><span class="st-idx">03</span><span data-i18n="sub.mail">邮件与遥测</span></button>
        </div>

        <!-- Sub-Pane 1: Progression & Combat -->
        <div class="subpane active" id="subpane-prog">
          <div class="ctrl-grid-2x2" id="sandboxBar">
            <div class="mini-field">
              <label for="progAdvLv" data-i18n="prog.advLv">权限等阶 (1–60)</label>
              <div class="input-join">
                <input id="progAdvLv" type="number" min="1" max="60" value="60" />
                <button type="button" class="btn-dark" id="btnSetAdvLv" data-i18n="common.set">设置</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="progWorldLv" data-i18n="prog.worldLv">探索等级 (1–7)</label>
              <div class="input-join">
                <input id="progWorldLv" type="number" min="1" max="7" value="7" />
                <button type="button" class="btn-dark" id="btnSetWorldLv" data-i18n="common.set">设置</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="sandboxStatMult" data-i18n="prog.statMult">属性倍率 (0.1–100x)</label>
              <div class="input-join">
                <input id="sandboxStatMult" type="number" min="0.1" max="100" step="0.1" value="1" />
                <button type="button" class="btn-dark" id="btnApplyStatMult" data-i18n="common.apply">应用</button>
              </div>
            </div>
            <div class="mini-field">
              <label for="sandboxMonsterLv" data-i18n="prog.monsterLv">怪物等级 (0=自动)</label>
              <div class="input-join">
                <input id="sandboxMonsterLv" type="number" min="0" max="200" step="1" value="0" />
                <button type="button" class="btn-dark" id="btnApplyMonsterLv" data-i18n="common.apply">应用</button>
              </div>
            </div>
          </div>

          <div class="sub-section">
            <span class="sec-kicker"><span class="slash">//</span><span data-i18n="prog.tacTitle">战术覆写指令</span></span>
            <div class="tac-actions">
              <button type="button" class="sm" data-gm="battle revive" data-i18n="prog.revive">全队复活</button>
              <button type="button" class="sm" data-gm="battle clearmonsters" data-i18n="prog.clearMonsters">清理怪物</button>
              <button type="button" class="sm" data-gm="doodad refill" data-i18n="prog.refillMines" data-i18n-title="prog.refillTitle" title="补满全部 358 个矿区采集点">矿区补满</button>
              <button type="button" class="sm btn-volt-tint" data-gm="supply all" data-i18n="prog.supplyMats" data-i18n-title="prog.supplyTitle" title="补给全部养成与合成材料">补给材料</button>
              <button type="button" class="sm" data-gm="mission completecurrent" data-i18n="prog.completeMsn" data-i18n-title="prog.completeMsnTitle" title="一键完成当前进行中任务">完成任务</button>
            </div>
          </div>

          <div class="sub-section missions-grow">
            <span class="sec-kicker"><span class="slash">//</span><span data-i18n="prog.msnDispatch">任务派发与控制</span></span>
            <div class="row-nowrap" style="gap:6px;">
              <input id="progMissionId" class="grow" data-i18n-placeholder="prog.msnPh" placeholder="任务 ID（例如 e1m1 / e12m6d7）" />
              <div class="seg-group">
                <button type="button" class="sm" id="btnMissionAccept" data-i18n="prog.accept">接取</button>
                <button type="button" class="sm" id="btnMissionComplete" data-i18n="prog.complete">完成</button>
                <button type="button" class="sm" id="btnMissionTrack" data-i18n="prog.track">追踪</button>
              </div>
            </div>

            <div class="active-missions-box" id="activeMissionsPanel">
              <div class="active-missions-hd">
                <span class="sec-kicker"><span class="slash">//</span><span data-i18n="prog.activeMsn">进行中任务</span> <span class="badge warn" id="activeMissionCount">0</span></span>
                <span class="muted" id="activeMissionTrackLabel">当前追踪: -</span>
              </div>
              <div class="active-missions-list" id="activeMissionList">
                <div class="mission-row"><span class="muted" data-i18n="prog.selectPlayerMsn">请选择玩家存档以查看进行中任务...</span></div>
              </div>
            </div>
          </div>
        </div>

        <!-- Sub-Pane 2: World Explorer & Waypoints -->
        <div class="subpane" id="subpane-world">
          <div class="stack-sm" id="worldExplorerCard">
            <div class="sub-block-hd">
              <span class="sec-kicker"><span class="slash">//</span><span data-i18n="world.title">世界探索与传送点</span></span>
              <span class="badge" id="worldResultCount">就绪</span>
            </div>

            <div class="pos-pill" id="curPosDisplay">坐标：-</div>

            <div class="row-nowrap">
              <input id="bookmarkNameInput" class="grow" data-i18n-placeholder="world.bmPh" placeholder="坐标书签名称（如 稀有矿点1）" maxlength="64" />
              <button type="button" class="primary sm" id="btnSaveBookmark" data-i18n="world.savePos">保存坐标</button>
            </div>
            <div class="muted" id="bookmarkStatusMsg" style="font-size:10.5px;"></div>
            <div class="bm-chips" id="bookmarkChips">
              <span class="muted" data-i18n="world.noBm">暂无已保存的坐标书签。</span>
            </div>

            <div class="row-nowrap" style="gap:6px;">
              <select id="worldEntityType" data-i18n-aria="world.catAria" aria-label="世界实体类型" style="width:142px;">
                <option value="teleport" data-i18n="world.optTp">传送点</option>
                <option value="doodad" data-i18n="world.optDoodad">稀有矿点与采集物</option>
                <option value="level" data-i18n="world.optLevel">场景地图</option>
                <option value="dungeon" data-i18n="world.optDungeon">副本关卡</option>
                <option value="enemy" data-i18n="world.optEnemy">敌对目标</option>
                <option value="mark" data-i18n="world.optMark">地图标记</option>
              </select>
              <input id="worldLevelFilter" class="grow" data-i18n-placeholder="world.lvPh" placeholder="按场景筛选（如 map01_lv001）" />
            </div>

            <div class="row-nowrap" style="gap:6px;">
              <input id="worldSearchQuery" class="grow" data-i18n-placeholder="world.qPh" placeholder="检索 ID / 场景 / 名称 / 标记模板..." />
              <button type="button" class="btn-dark sm" id="btnSearchWorld" data-i18n="world.search">检索</button>
            </div>

            <div class="world-table-wrap">
              <table>
                <thead>
                  <tr>
                    <th style="width:74px;" data-i18n="world.thType">类型</th>
                    <th data-i18n="world.thName">ID / 名称</th>
                    <th data-i18n="world.thScene">所属场景</th>
                    <th data-i18n="world.thCoords">坐标 / 信息</th>
                    <th style="width:94px;" data-i18n="world.thAction">操作</th>
                  </tr>
                </thead>
                <tbody id="worldResultsBody">
                  <tr><td colspan="5" class="muted" data-i18n="world.emptyHint">点击检索浏览传送点、矿点、场景、副本、敌人或地图标记...</td></tr>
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
              <span class="sec-kicker"><span class="slash">//</span><span data-i18n="mail.title">自定义邮件发送</span></span>
              <span class="badge inverted" id="mailTargetBadge">UID: -</span>
            </div>
            <div class="row-nowrap" style="align-items:flex-end;">
              <div class="mini-field grow">
                <label for="mailTitle" data-i18n="mail.lblTitle">邮件标题</label>
                <input id="mailTitle" data-i18n-placeholder="mail.titlePh" placeholder="邮件标题（例如 系统维护补偿）" maxlength="120" />
              </div>
              <div class="mini-field" style="width:128px;">
                <label for="mailSender" data-i18n="mail.lblSender">发件人</label>
                <input id="mailSender" value="Endfield CS" data-i18n-placeholder="mail.senderPh" placeholder="发件人" maxlength="64" />
              </div>
            </div>
            <div class="mini-field">
              <label for="mailContent" data-i18n="mail.lblMsg">邮件正文</label>
              <textarea id="mailContent" rows="2" data-i18n-placeholder="mail.msgPh" placeholder="输入邮件正文内容..."></textarea>
            </div>
            <div class="row-nowrap" style="align-items:flex-end;">
              <div class="mini-field grow">
                <label for="mailAttachItemId" data-i18n="mail.lblAttach">附件道具 ID</label>
                <input id="mailAttachItemId" data-i18n-placeholder="mail.attachPh" placeholder="选填（例如 item_diamond）" />
              </div>
              <div class="mini-field" style="width:82px;">
                <label for="mailAttachCount" data-i18n="mail.lblQty">数量</label>
                <input id="mailAttachCount" type="number" min="1" value="1000" data-i18n-title="mail.qtyTitle" title="附件数量" />
              </div>
              <button type="button" class="primary sm" id="btnSendMail" style="height:32px;" data-i18n="mail.sendBtn">发送邮件</button>
            </div>
            <div class="notice" id="mailNotice" style="display:none;"></div>
          </div>

          <div class="sub-block" id="unhandledPacketsCard">
            <div class="sub-block-hd">
              <span class="sec-kicker"><span class="slash">//</span><span data-i18n="telem.title">未处理 CS 协议遥测</span></span>
              <div class="row-nowrap" style="gap:5px;">
                <span class="badge warn" id="unhandledSummaryBadge">0 / 0</span>
                <button type="button" class="sm" id="btnRefreshUnhandled" data-i18n="common.refresh">刷新</button>
                <button type="button" class="sm danger" id="btnClearUnhandled" data-i18n="common.clear">清空</button>
              </div>
            </div>
            <div class="table-wrap" style="max-height:148px;">
              <table>
                <thead>
                  <tr>
                    <th style="width:54px;" data-i18n="telem.thCnt">次数</th>
                    <th data-i18n="telem.thName">协议名称</th>
                    <th style="width:60px;" data-i18n="telem.thId">协议号</th>
                    <th style="width:58px;" data-i18n="telem.thBytes">字节</th>
                    <th style="width:74px;">UID</th>
                  </tr>
                </thead>
                <tbody id="unhandledTableBody">
                  <tr><td colspan="5" class="muted" data-i18n="telem.empty">暂无未处理的 CS 协议包记录。</td></tr>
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
        <div class="rkpi-k" data-i18n="roster.kpi1">01 // 干员总数</div>
        <div class="rkpi-main">
          <span class="rkpi-v" id="rosterKpiChars">0</span>
          <span class="badge warn" id="charCountBadge">0 位</span>
        </div>
      </div>
      <div class="rkpi">
        <div class="rkpi-k" data-i18n="roster.kpi2">02 // 武器总数</div>
        <div class="rkpi-main">
          <span class="rkpi-v" id="rosterKpiWeapons">0</span>
          <span class="badge" id="wpnCountBadge">0 把</span>
        </div>
      </div>
      <div class="rkpi">
        <div class="rkpi-k" data-i18n="roster.kpi3">03 // 稀有度分布</div>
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
        <div class="rkpi-k" data-i18n="roster.kpi4">04 // 满级干员</div>
        <div class="rkpi-main">
          <div>
            <span class="rkpi-v" id="rosterKpiMaxed">0</span>
            <span class="muted" id="rosterKpiMaxedSub" style="margin-left:5px;">/ 0 满级</span>
          </div>
          <button type="button" class="btn-dark sm" data-gm="char max all" data-i18n="roster.maxAllShort">全员满级</button>
        </div>
      </div>
    </div>

    <!-- Card 1: Operator Roster -->
    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span><span data-i18n="roster.charTitle">干员列表</span></span>
        <div class="row" style="gap:8px;">
          <div class="rarity-pills" data-i18n-aria="roster.filterCharAria" aria-label="按稀有度筛选干员">
            <button type="button" class="rar-pill-btn active" data-char-rarity="ALL" data-i18n="common.all">全部</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="6">6★</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="5">5★</button>
            <button type="button" class="rar-pill-btn" data-char-rarity="4">4★</button>
          </div>
          <input id="rosterCharFilter" class="roster-search" data-i18n-placeholder="roster.charFilterPh" placeholder="筛选干员名称 / ID / 编号..." />
          <button type="button" class="btn-dark sm" data-gm="char max all" data-i18n="roster.maxAllChars">全干员满级</button>
        </div>
      </div>

      <div class="roster-toolbar">
        <div class="mini-field grow" style="min-width:220px;">
          <label for="addCharId" data-i18n="roster.addCharLbl">干员名称 / ID</label>
          <input id="addCharId" list="charCatalogDatalist" data-i18n-placeholder="roster.addCharPh" placeholder="输入干员名或 ID（如 别礼 / chr_0026_lastrite）" />
          <datalist id="charCatalogDatalist"></datalist>
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addCharLv" data-i18n="roster.lv">等级</label>
          <input id="addCharLv" type="number" min="1" max="90" value="90" data-i18n-title="roster.lv" title="等级" />
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addCharPot" data-i18n="roster.pot">潜能</label>
          <input id="addCharPot" type="number" min="0" max="5" value="5" data-i18n-title="roster.pot" title="潜能" />
        </div>
        <button type="button" class="primary" id="btnAddChar" data-i18n="roster.addCharBtn">添加 / 更新干员</button>
      </div>

      <div class="table-wrap" style="border:none;">
        <table>
          <thead>
            <tr>
              <th style="width:78px;" data-i18n="roster.thObj">编号</th>
              <th data-i18n="roster.thOp">干员</th>
              <th style="width:86px;" data-i18n="roster.lv">等级</th>
              <th style="width:74px;" data-i18n="roster.brk">突破</th>
              <th style="width:148px;" data-i18n="roster.pot">潜能</th>
              <th data-i18n="roster.thEqWpn">已装备武器</th>
              <th style="width:236px;" data-i18n="roster.thActions">快捷操作</th>
            </tr>
          </thead>
          <tbody id="charTableBody"></tbody>
        </table>
      </div>
    </section>

    <!-- Card 2: Arsenal & Weapons -->
    <section class="card">
      <div class="card-hd">
        <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span><span data-i18n="roster.wpnTitle">武器库</span></span>
        <div class="row" style="gap:8px;">
          <div class="rarity-pills" data-i18n-aria="roster.filterWpnAria" aria-label="按稀有度筛选武器">
            <button type="button" class="rar-pill-btn active" data-wpn-rarity="ALL" data-i18n="common.all">全部</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="6">6★</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="5">5★</button>
            <button type="button" class="rar-pill-btn" data-wpn-rarity="4">4★</button>
          </div>
          <input id="rosterWpnFilter" class="roster-search" data-i18n-placeholder="roster.wpnFilterPh" placeholder="筛选武器名称 / ID / 持有者..." />
          <button type="button" class="btn-dark sm" data-gm="weapon max all" data-i18n="roster.maxAllWpns">全武器满级</button>
        </div>
      </div>

      <div class="roster-toolbar">
        <div class="mini-field grow" style="min-width:220px;">
          <label for="addWpnId" data-i18n="roster.addWpnLbl">武器名称 / ID</label>
          <input id="addWpnId" list="weaponCatalogDatalist" data-i18n-placeholder="roster.addWpnPh" placeholder="输入武器名或 ID（如 遗忘 / wpn_funnel_0009）" />
          <datalist id="weaponCatalogDatalist"></datalist>
        </div>
        <div class="mini-field" style="width:84px;">
          <label for="addWpnLv" data-i18n="roster.lv">等级</label>
          <input id="addWpnLv" type="number" min="1" max="90" value="90" data-i18n-title="roster.lv" title="等级" />
        </div>
        <div class="mini-field" style="width:80px;">
          <label for="addWpnBrk" data-i18n="roster.brk">突破</label>
          <input id="addWpnBrk" type="number" min="0" max="4" value="4" data-i18n-title="roster.brk" title="突破" />
        </div>
        <div class="mini-field" style="width:80px;">
          <label for="addWpnRef" data-i18n="roster.ref">精炼</label>
          <input id="addWpnRef" type="number" min="0" max="5" value="5" data-i18n-title="roster.ref" title="精炼" />
        </div>
        <button type="button" class="primary" id="btnAddWpn" data-i18n="roster.addWpnBtn">添加武器</button>
      </div>

      <div class="table-wrap" style="border:none;">
        <table>
          <thead>
            <tr>
              <th style="width:78px;" data-i18n="roster.thInst">实例</th>
              <th data-i18n="roster.thWpn">武器</th>
              <th style="width:86px;" data-i18n="roster.lv">等级</th>
              <th style="width:74px;" data-i18n="roster.brk">突破</th>
              <th style="width:152px;" data-i18n="roster.ref">精炼</th>
              <th data-i18n="roster.thOwner">装备者</th>
              <th style="width:96px;" data-i18n="roster.thAction">操作</th>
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
            <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span><span data-i18n="box.title">离线 Box 阵容编辑</span></span>
            <span class="badge">BOX_LOADOUT.JSON</span>
          </div>
          <div class="row-nowrap" style="gap:8px;">
            <span class="muted" id="boxJsonStats">0 行</span>
            <span class="badge" id="boxJsonState">空</span>
          </div>
        </div>

        <div class="box-toolbar">
          <div class="seg-group" data-i18n-aria="box.modeAria" aria-label="导入模式">
            <button type="button" class="sm active" id="btnBoxModeMerge" data-box-mode="merge" data-i18n="box.merge">合并导入</button>
            <button type="button" class="sm" id="btnBoxModeReplace" data-box-mode="replace" data-i18n="box.replace">覆盖导入</button>
          </div>
          <button type="button" class="sm" id="btnLoadBox" data-i18n="box.loadCur">读取当前 Box</button>
          <button type="button" class="sm" id="btnLoadExampleBox" data-i18n="box.loadEx">载入示例</button>
          <button type="button" class="quiet sm" id="btnFormatBox" data-i18n="box.format">格式化</button>
          <span class="grow"></span>
          <button type="button" class="primary" id="btnImportBox" data-i18n="box.importBtn">导入 Box</button>
        </div>

        <div class="editor-viewport">
          <textarea id="boxJsonEditor" rows="20" spellcheck="false" data-i18n-placeholder="box.editorPh" placeholder="在此粘贴离线 Box JSON，或点击上方「读取当前 Box」/「载入示例」..."></textarea>
        </div>
        <div class="notice" id="boxNotice" style="display:none;border-left:none;border-right:none;border-bottom:none;"></div>
      </section>

      <!-- Right 40%: Architectural Save I/O Card -->
      <aside class="save-io-card">
        <div class="row-nowrap" style="justify-content:space-between;">
          <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span><span data-i18n="save.title">完整存档快照 I/O</span></span>
          <span class="badge inverted" id="boxTargetUid">未选择</span>
        </div>

        <p style="margin:0;color:var(--text-2);font-size:12.5px;line-height:1.55;" data-i18n-html="save.desc">
          将当前选定 UID 的完整 Schema v3 离线存档（<span class="mono">.json</span>）导出备份或一键还原。若客户端在线，更改将自动实时同步。
        </p>

        <button type="button" class="btn-dark" id="btnDownloadSave" style="width:100%;padding:11px 14px;">
          <svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true">
            <path d="M8 2.5V10.5M4.5 7.5L8 11L11.5 7.5M2.5 13.5H13.5"/>
          </svg>
          <span data-i18n="save.download">导出完整存档 (.JSON)</span>
        </button>

        <div class="save-dropzone" id="saveDropzone">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true">
            <path d="M12 16V4M7.5 8.5L12 4L16.5 8.5"/>
            <path d="M4 15V19H20V15"/>
          </svg>
          <div style="font-weight:800;font-size:13px;color:var(--text);" data-i18n="save.dropTitle">拖拽 Schema v3 .save.json 到此处或点击浏览</div>
          <div class="muted" style="font-size:11px;" data-i18n="save.dropSub">覆盖当前 UID 存档并实时同步在线会话</div>
          <input type="file" id="uploadSaveFile" accept=".json,application/json" style="display:none;" />
          <button type="button" class="btn-volt-tint sm" id="btnUploadSave" data-i18n="save.uploadBtn">导入完整存档</button>
        </div>

        <div class="schema-hints">
          <span class="sec-kicker"><span class="slash">//</span><span data-i18n="save.schemaTitle">BOX 阵容数据结构参考</span></span>
          <div class="schema-chips">
            <span class="badge">characters[]</span>
            <span class="badge">extraWeapons[]</span>
            <span class="badge">teams[]</span>
            <span class="badge">wallet</span>
            <span class="badge">items</span>
            <span class="badge">replaceExistingRoster</span>
          </div>
          <span class="muted" style="font-size:10.5px;line-height:1.5;" data-i18n="save.schemaNote">100% 纯本地离线 JSON 导入——绝不触碰官方客户端凭据或目录。</span>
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
            <span class="ef-switch-title" data-i18n="gacha.sysSwitch">寻访系统总开关</span>
            <span class="ef-switch-key">enabled</span>
          </span>
          <span class="ef-switch-state"></span>
        </label>

        <label class="ef-switch">
          <input type="checkbox" id="gcUnlockAll" />
          <span class="ef-switch-track"><span class="ef-switch-thumb"></span></span>
          <span class="ef-switch-meta">
            <span class="ef-switch-title" data-i18n="gacha.unlockAll">全干员解锁</span>
            <span class="ef-switch-key">unlock_all_chars</span>
          </span>
          <span class="ef-switch-state"></span>
        </label>
      </div>

      <div class="row-nowrap" style="gap:10px;">
        <button type="button" class="btn-dark" id="btnReloadGachaDisk" data-i18n="gacha.reloadDisk">重载磁盘配置</button>
        <button type="button" class="primary" id="btnSaveGacha" data-i18n="gacha.saveHot">保存并热重载</button>
      </div>
    </div>

    <!-- Symmetric 2-Column Rate Matrix Cards -->
    <div class="rates-grid">
      <!-- Character Rates Card -->
      <section class="card">
        <div class="card-hd">
          <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span><span data-i18n="gacha.charTitle">干员寻访概率矩阵</span></span>
          <span class="badge warn" id="charPoolsBadge">-- 卡池</span>
        </div>

        <div class="instrument-strip">
          <div class="kpi-strip">
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpi6Base">6★ 基础</div>
              <div class="kpi-v r6" id="kpiCr6Base">0.80%</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpiSoft">软保底</div>
              <div class="kpi-v acc" id="kpiCrSoft">@65 +5.0%</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpiHard">硬保底</div>
              <div class="kpi-v" id="kpiCrHard">80</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpiGuar">大保底</div>
              <div class="kpi-v ok" id="kpiCrGuar">120</div>
            </div>
          </div>

          <div class="pity-bar-wrap">
            <div class="pity-bar-labels">
              <span data-i18n="gacha.pityZero">0 抽</span>
              <span id="pityCrMidLabel">软保底 65 → 硬保底 80</span>
              <span id="pityCrEndLabel">大保底 120</span>
            </div>
            <div class="pity-bar-track">
              <div class="pity-seg-base" id="pityCrSegBase" style="width:54%;"></div>
              <div class="pity-seg-soft" id="pityCrSegSoft" style="width:13%;"></div>
              <div class="pity-seg-guar" id="pityCrSegGuar" style="width:33%;"></div>
            </div>
            <div class="pity-legend">
              <span class="legend-item"><span class="legend-dot base"></span><span data-i18n="gacha.legBase">基础概率</span></span>
              <span class="legend-item"><span class="legend-dot soft"></span><span data-i18n="gacha.legSoft">软保底递增</span></span>
              <span class="legend-item"><span class="legend-dot guar"></span><span data-i18n="gacha.legGuar">UP 保底</span></span>
            </div>
          </div>
        </div>

        <div class="param-grid">
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p6Base">6★ 基础概率</span><span class="param-key">star6_base_rate</span></div>
            <div class="param-input-wrap"><input type="number" id="cr6Base" /><span class="param-suffix" id="sfxCr6Base">0.80%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p5Base">5★ 基础概率</span><span class="param-key">star5_base_rate</span></div>
            <div class="param-input-wrap"><input type="number" id="cr5Base" /><span class="param-suffix" id="sfxCr5Base">8.00%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p6Hard">6★ 硬保底</span><span class="param-key">star6_hard_pity</span></div>
            <div class="param-input-wrap"><input type="number" id="cr6Hard" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPulls">抽</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pSoftStart">软保底起始</span><span class="param-key">star6_soft_pity_start</span></div>
            <div class="param-input-wrap"><input type="number" id="cr6SoftStart" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPull">抽</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pSoftStep">软保底递增</span><span class="param-key">star6_soft_pity_step</span></div>
            <div class="param-input-wrap"><input type="number" id="cr6SoftStep" /><span class="param-suffix" id="sfxCr6SoftStep">+5.00%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pGuar">UP 大保底</span><span class="param-key">featured_hard_guarantee</span></div>
            <div class="param-input-wrap"><input type="number" id="crFeatHard" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPulls">抽</span></div>
          </div>
        </div>
      </section>

      <!-- Weapon Rates Card -->
      <section class="card">
        <div class="card-hd">
          <span class="card-title"><span class="idx-prefix">02</span><span class="slash">//</span><span data-i18n="gacha.wpnTitle">武器申领概率矩阵</span></span>
          <span class="badge warn" id="wpnPoolsBadge">-- 卡池</span>
        </div>

        <div class="instrument-strip">
          <div class="kpi-strip">
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpi6Base">6★ 基础</div>
              <div class="kpi-v r6" id="kpiWr6Base">4.00%</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpi5Base">5★ 基础</div>
              <div class="kpi-v acc" id="kpiWr5Base">15.00%</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpiHard">硬保底</div>
              <div class="kpi-v" id="kpiWrHard">40</div>
            </div>
            <div class="kpi-tile">
              <div class="kpi-k" data-i18n="gacha.kpiGuar">大保底</div>
              <div class="kpi-v ok" id="kpiWrGuar">80</div>
            </div>
          </div>

          <div class="pity-bar-wrap">
            <div class="pity-bar-labels">
              <span data-i18n="gacha.pityZero">0 抽</span>
              <span id="pityWrMidLabel">硬保底 40</span>
              <span id="pityWrEndLabel">大保底 80</span>
            </div>
            <div class="pity-bar-track">
              <div class="pity-seg-base" id="pityWrSegBase" style="width:50%;"></div>
              <div class="pity-seg-soft" id="pityWrSegSoft" style="width:0%;"></div>
              <div class="pity-seg-guar" id="pityWrSegGuar" style="width:50%;"></div>
            </div>
            <div class="pity-legend">
              <span class="legend-item"><span class="legend-dot base"></span><span data-i18n="gacha.legBase">基础概率</span></span>
              <span class="legend-item"><span class="legend-dot soft"></span><span data-i18n="gacha.legSoft">软保底递增</span></span>
              <span class="legend-item"><span class="legend-dot guar"></span><span data-i18n="gacha.legGuar">UP 保底</span></span>
            </div>
          </div>
        </div>

        <div class="param-grid">
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p6Base">6★ 基础概率</span><span class="param-key">star6_base_rate</span></div>
            <div class="param-input-wrap"><input type="number" id="wr6Base" /><span class="param-suffix" id="sfxWr6Base">4.00%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p5Base">5★ 基础概率</span><span class="param-key">star5_base_rate</span></div>
            <div class="param-input-wrap"><input type="number" id="wr5Base" /><span class="param-suffix" id="sfxWr5Base">15.00%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.p6Hard">6★ 硬保底</span><span class="param-key">star6_hard_pity</span></div>
            <div class="param-input-wrap"><input type="number" id="wr6Hard" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPulls">抽</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pSoftStart">软保底起始</span><span class="param-key">star6_soft_pity_start</span></div>
            <div class="param-input-wrap"><input type="number" id="wr6SoftStart" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPull">抽</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pSoftStep">软保底递增</span><span class="param-key">star6_soft_pity_step</span></div>
            <div class="param-input-wrap"><input type="number" id="wr6SoftStep" /><span class="param-suffix" id="sfxWr6SoftStep">+0.00%</span></div>
          </div>
          <div class="param-field">
            <div class="param-label-row"><span class="param-human" data-i18n="gacha.pGuar">UP 大保底</span><span class="param-key">featured_hard_guarantee</span></div>
            <div class="param-input-wrap"><input type="number" id="wrFeatHard" /><span class="param-suffix muted-sfx" data-i18n="gacha.unitPulls">抽</span></div>
          </div>
        </div>
      </section>
    </div>

    <!-- Protocol Parameters Footer Card -->
    <section class="gacha-footer">
      <div class="row-nowrap" style="justify-content:space-between;">
        <span class="sec-kicker"><span class="slash">//</span><span data-i18n="gacha.footTitle">协议参数与初始干员</span></span>
        <span class="badge ok" data-i18n="gacha.hotBadge">热重载已启用</span>
      </div>
      <div class="gacha-foot-metrics">
        <div class="gacha-foot-cell">
          <div class="gacha-foot-k" data-i18n="gacha.footScale">概率刻度 (万分比)</div>
          <div class="gacha-foot-v">10,000 = 100.00%</div>
        </div>
        <div class="gacha-foot-cell">
          <div class="gacha-foot-k" data-i18n="gacha.footPools">生效卡池数</div>
          <div class="gacha-foot-v" id="gachaTotalPools">--（-- 干员 / -- 武器）</div>
        </div>
        <div class="gacha-foot-cell">
          <div class="gacha-foot-k" data-i18n="gacha.footSource">配置文件</div>
          <div class="gacha-foot-v">GachaConfig.json</div>
        </div>
        <div class="gacha-foot-cell">
          <div class="gacha-foot-k" data-i18n="gacha.footStarters">初始干员</div>
          <div class="gacha-foot-v" id="gachaStarterCount">0 位</div>
        </div>
      </div>
      <div class="starter-row" id="gachaStarterChips">
        <span class="muted" data-i18n="gacha.noStarters">未配置初始干员 (starter_char_ids)。</span>
      </div>
    </section>

    <div class="notice" id="gachaNotice" style="display:none;"></div>
  </section>

  <!-- =========================================================
       TAB 5: 05 ACTIVITIES — ACTIVITY SCHEDULE PROTOCOL
       ========================================================= -->
  <section class="tab-pane" id="pane-activities">
    <!-- 1. Top Control Strip (White Elevated Card) -->
    <div class="act-control-strip">
      <div class="act-ctrl-left">
        <div class="seg-group act-mode-seg" role="group" data-i18n-aria="act.modeAria" aria-label="活动排期模式">
          <button type="button" class="active" id="actModeOfficial" data-act-mode="official" data-i18n="act.modeOfficial">官服真实排期</button>
          <button type="button" id="actModeV17" data-act-mode="version_1_7" data-i18n="act.modeV17">1.7 版本冻龄</button>
          <button type="button" id="actModeCustom" data-act-mode="custom" data-i18n="act.modeCustom">自定义白名单</button>
        </div>

        <span class="act-divider" aria-hidden="true"></span>

        <label class="ef-switch compact">
          <input type="checkbox" id="actDisablePopups" />
          <span class="ef-switch-track"><span class="ef-switch-thumb"></span></span>
          <span class="ef-switch-meta">
            <span class="ef-switch-title" data-i18n="act.disablePopups">屏蔽签到弹窗</span>
            <span class="ef-switch-key">disable_checkin_popups</span>
          </span>
          <span class="ef-switch-state"></span>
        </label>

        <span class="act-divider" aria-hidden="true"></span>

        <div class="act-days-field">
          <label class="act-days-lbl" for="actMockDays" data-i18n="act.mockDays">模拟天数</label>
          <div class="act-days-join">
            <input type="number" id="actMockDays" min="1" max="3650" value="30" />
            <span class="act-days-sfx" data-i18n="act.unitDays">天</span>
          </div>
        </div>
      </div>

      <div class="row-nowrap" style="gap:9px;">
        <button type="button" class="btn-dark" id="btnReloadActivityDisk" data-i18n="act.reloadDisk">重载磁盘配置</button>
        <button type="button" class="primary" id="btnSaveActivityConfig" data-i18n="act.saveHot">保存并热重载</button>
      </div>
    </div>

    <!-- 2. Stark-Black Digital Telemetry Strip -->
    <div class="act-telem-band">
      <div class="act-kpi-tile">
        <div class="act-kpi-k" data-i18n="act.kpiActive">当前生效 ACTIVE</div>
        <div class="act-kpi-v ok" id="actKpiActive">0</div>
      </div>
      <div class="act-kpi-tile">
        <div class="act-kpi-k" data-i18n="act.kpiPerm">常驻活动 PERMANENT</div>
        <div class="act-kpi-v acc" id="actKpiPerm">0</div>
      </div>
      <div class="act-kpi-tile">
        <div class="act-kpi-k" data-i18n="act.kpiExpired">已过期隐藏 EXPIRED</div>
        <div class="act-kpi-v muted-v" id="actKpiExpired">0</div>
      </div>
      <div class="act-kpi-tile">
        <div class="act-kpi-k" data-i18n="act.kpiBlocked">坏资源硬拦截 BLOCKED</div>
        <div class="act-kpi-v err" id="actKpiBlocked">0</div>
      </div>
      <div class="act-clock-tile">
        <div class="act-clock-row">
          <span class="act-clock-k" data-i18n="act.clockLbl">服务器时钟 UTC+8</span>
          <span class="act-clock-v" id="actServerClock">--</span>
        </div>
        <div class="act-clock-row">
          <span class="act-clock-k" data-i18n="act.trLbl">时间表 TimeRangeTable</span>
          <span class="act-clock-v white" id="actTimeRangeCount">--</span>
        </div>
      </div>
    </div>

    <!-- 3. Activity Schedule Table Card -->
    <section class="card" id="actTableCard">
      <div class="card-hd">
        <div class="row-nowrap" style="gap:8px;">
          <span class="card-title"><span class="idx-prefix">01</span><span class="slash">//</span><span data-i18n="act.tableTitle">签到与弹窗活动排期</span></span>
          <span class="badge" id="actFilteredBadge">0 / 0</span>
          <span class="badge warn" id="actDirtyBadge" style="display:none;" data-i18n="act.unsaved">未保存修改</span>
        </div>
        <div class="row" style="gap:8px;">
          <div class="rarity-pills" data-i18n-aria="act.filterAria" aria-label="按状态筛选活动">
            <button type="button" class="rar-pill-btn active" data-act-filter="ALL" data-i18n="act.fltAll">全部</button>
            <button type="button" class="rar-pill-btn" data-act-filter="ACTIVE" data-i18n="act.fltActive">生效中</button>
            <button type="button" class="rar-pill-btn" data-act-filter="HIDDEN" data-i18n="act.fltHidden">已隐藏</button>
            <button type="button" class="rar-pill-btn" data-act-filter="V17" data-i18n="act.fltV17">1.7 当期</button>
            <button type="button" class="rar-pill-btn" data-act-filter="BLOCKED" data-i18n="act.fltBlocked">已拦截</button>
          </div>
          <input id="actSearchFilter" class="roster-search" data-i18n-placeholder="act.searchPh" placeholder="筛选活动名称 / ID / 弹窗..." />
        </div>
      </div>

      <div class="act-table-wrap">
        <table>
          <thead>
            <tr>
              <th data-i18n="act.thName">活动名称 / ID</th>
              <th style="width:76px;" data-i18n="act.thStages">阶段</th>
              <th style="width:228px;" data-i18n="act.thWindow">官服排期窗口</th>
              <th style="width:186px;" data-i18n="act.thStatus">当前生效状态</th>
              <th style="width:182px;" data-i18n="act.thOverride">单活动覆写</th>
            </tr>
          </thead>
          <tbody id="actTableBody">
            <tr><td colspan="5" class="muted" data-i18n="act.loading">正在加载活动排期配置...</td></tr>
          </tbody>
        </table>
      </div>
    </section>

    <div class="notice" id="activityNotice" style="display:none;"></div>
  </section>

  <!-- Minimalist Blueprint Footer Strip (houses all 7 server telemetry IDs cleanly) -->
  <footer class="blueprint-footer" data-i18n-aria="foot.aria" aria-label="服务器遥测">
    <div class="bp-left">
      <span class="micro-hazard"></span>
      <span data-i18n="foot.brand">终末地工业 // 本地协议终端 · 127.0.0.1</span>
    </div>
    <div class="telem-strip">
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.saves">存档</span><span class="telem-v" id="statSaves">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.chars">干员</span><span class="telem-v" id="statChars">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.wpns">武器</span><span class="telem-v" id="statWeapons">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.items">道具</span><span class="telem-v" id="statItems">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.msn">任务</span><span class="telem-v" id="statMissions">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.fac">工业</span><span class="telem-v" id="statFac">0</span></span>
      <span class="telem-cell"><span class="telem-k" data-i18n="foot.pools">卡池</span><span class="telem-v" id="statPools">0</span></span>
    </div>
  </footer>
</main>

<script>
(() => {
  const I18N = {
    zh: {
      docTitle: 'Endfield GM Console · 终末地协议终端',
      'brand.kicker': '终末地工业 // 塔卫二协议终端',
      'brand.sub': ' // 协议控制台',
      'hdr.online': '在线',
      'nav.aria': '控制台视图',
      'tab.gm': '控制台',
      'tab.roster': '干员武器',
      'tab.box': '存档导入',
      'tab.gacha': '卡池配置',
      'tab.activities': '活动排期',
      'hdr.saveTitle': '切换或新建当前玩家存档',
      'hdr.saveLabel': '存档',
      'hdr.catalogTitle': '打开协议资产目录侧边栏',
      'hdr.catalog': '目录',
      'hdr.themeTitle': '切换工业日间 / 战术暗黑主题',
      'hdr.langTitle': '切换界面语言（中文 / English）',
      'hdr.refreshTitle': '刷新服务器状态、存档与活动排期',
      'hdr.refreshAria': '刷新',
      'theme.light': '日间',
      'theme.dark': '暗黑',
      'common.none': '未选择',
      'common.all': '全部',
      'common.set': '设置',
      'common.apply': '应用',
      'common.refresh': '刷新',
      'common.clear': '清空',
      'pop.aria': '玩家存档管理',
      'pop.title': '玩家存档管理',
      'pop.uidPh': '输入 UID（1–16 位字母数字）',
      'pop.loadNew': '加载 / 新建',
      'pop.onlineCount': '{n} 人在线',
      'pop.onlineList': '在线: {uids}',
      'pop.empty': '暂无玩家存档，请在上方输入 UID 创建',
      'pop.metaFmt': '{c} 干员 · {w} 武器',
      'cat.aria': '协议资产目录',
      'cat.title': '协议资产目录',
      'cat.sub': '点击任意条目快速填入指令或 ID',
      'cat.closeAria': '关闭目录',
      'cat.queryPh': '检索干员 / 武器 / 道具 / 任务 / 工业 / 传送点...',
      'cat.find': '检索',
      'cat.all': '全部',
      'cat.char': '干员',
      'cat.wpn': '武器',
      'cat.item': '道具',
      'cat.msn': '任务',
      'cat.fac': '工业',
      'cat.tp': '传送点',
      'cat.hint': '输入关键词或点击检索...',
      'cat.noMatches': '未找到匹配条目',
      'cat.kindCHAR': '干员',
      'cat.kindWPN': '武器',
      'cat.kindITEM': '道具',
      'cat.kindMSN': '任务',
      'cat.kindFAC': '工业',
      'cat.kindTP': '传送',
      'cat.kindLVL': '场景',
      'cat.wpnType': '{rar}★ / 武器类 {wt}',
      'cat.typeNum': '类型 {t}',
      'hero.kicker': '当前档案 // 塔卫二',
      'hero.stamina': '理智 // AP',
      'hero.kpiLv': '权限 / 探索等级',
      'hero.kpiRoster': '干员 / 武器',
      'hero.kpiWallet': '源石 / 折金票',
      'hero.gold': '折金票',
      'hero.kpiFac': '工业协议',
      'hero.presetEndgame': '终局满配',
      'hero.presetStory': '主线开荒',
      'hero.lvFmt': 'Lv.{lv} · 探索 {wl}',
      'hero.facFmt': '{n} 科技 · {f} 配方',
      'ops.deploy': '一键部署',
      'ops.endgame': '终局满配预设',
      'ops.story': '主线开荒预设',
      'ops.unlockAll': '解锁全图',
      'ops.maxChars': '全干员满级',
      'ops.maxWpns': '全武器满级',
      'ops.facTech': '工业科技',
      'ops.diamond': '+10万源石',
      'ops.fullAp': '满理智',
      'ops.reloadGacha': '重载卡池',
      'term.title': '协议命令终端',
      'term.status': '状态',
      'term.help': '帮助',
      'term.copy': '复制',
      'term.copied': '已复制',
      'term.clear': '清空',
      'term.quick': '快捷指令 //',
      'term.inputPh': '输入 GM 指令（如 give item_diamond 100000、char max all、tp map01_lv001）...',
      'term.exec': '执行',
      'term.bootOk': '已连接本地终末地 GM 协议终端，输入 "help" 查看全部指令。',
      'term.bootErr': '初始化失败：{msg}',
      'ctrl.aria': '控制模块',
      'sub.prog': '进度与战斗',
      'sub.world': '世界与传送',
      'sub.mail': '邮件与遥测',
      'prog.advLv': '权限等阶 (1–60)',
      'prog.worldLv': '探索等级 (1–7)',
      'prog.statMult': '属性倍率 (0.1–100x)',
      'prog.monsterLv': '怪物等级 (0=自动)',
      'prog.tacTitle': '战术覆写指令',
      'prog.revive': '全队复活',
      'prog.clearMonsters': '清理怪物',
      'prog.refillMines': '矿区补满',
      'prog.refillTitle': '补满全部 358 个矿区采集点',
      'prog.supplyMats': '补给材料',
      'prog.supplyTitle': '补给全部养成与合成材料',
      'prog.completeMsn': '完成任务',
      'prog.completeMsnTitle': '一键完成当前进行中任务',
      'prog.msnDispatch': '任务派发与控制',
      'prog.msnPh': '任务 ID（例如 e1m1 / e12m6d7）',
      'prog.accept': '接取',
      'prog.complete': '完成',
      'prog.track': '追踪',
      'prog.activeMsn': '进行中任务',
      'prog.selectPlayerMsn': '请选择玩家存档以查看进行中任务...',
      'prog.trackFmt': '当前追踪: {id}',
      'prog.noActive': '当前无进行中任务（state=2）。',
      'prog.badgeTracked': '追踪中',
      'prog.badgeMain': '主线',
      'prog.badgePaused': '已暂停',
      'prog.btnTrack': '追踪',
      'prog.btnSkip': '跳过',
      'world.title': '世界探索与传送点',
      'world.ready': '就绪',
      'world.posPrefix': '坐标：',
      'world.bmPh': '坐标书签名称（如 稀有矿点1）',
      'world.savePos': '保存坐标',
      'world.noBm': '暂无已保存的坐标书签。',
      'world.noBmHint': '暂无已保存的坐标书签，输入名称后点击「保存坐标」。',
      'world.catAria': '世界实体类型',
      'world.optTp': '传送点',
      'world.optDoodad': '稀有矿点与采集物',
      'world.optLevel': '场景地图',
      'world.optDungeon': '副本关卡',
      'world.optEnemy': '敌对目标',
      'world.optMark': '地图标记',
      'world.lvPh': '按场景筛选（如 map01_lv001）',
      'world.qPh': '检索 ID / 场景 / 名称 / 标记模板...',
      'world.search': '检索',
      'world.thType': '类型',
      'world.thName': 'ID / 名称',
      'world.thScene': '所属场景',
      'world.thCoords': '坐标 / 信息',
      'world.thAction': '操作',
      'world.emptyHint': '点击检索浏览传送点、矿点、场景、副本、敌人或地图标记...',
      'world.noMatches': '未找到匹配的世界实体。',
      'world.resultCount': '共 {n} 条（{type}）',
      'world.badgeTp': '传送点',
      'world.badgeRareMine': '稀有矿点',
      'world.badgeRarePlant': '稀有植株',
      'world.badgeMine': '采集点',
      'world.badgeLevel': '场景',
      'world.badgeDungeon': '副本',
      'world.badgeEnemy': '敌对',
      'world.badgeMark': '标记',
      'world.noCoords': '无地图坐标',
      'world.recLv': '推荐 Lv.{lv} · 理智 {ap}',
      'world.btnTp': '传送',
      'world.btnTpScene': '传至场景',
      'world.btnClear': '通关',
      'world.delBmTitle': '删除书签',
      'world.errNoUid': '请先选择或新建玩家存档 UID。',
      'world.errNoBmName': '请先输入坐标书签名称。',
      'world.msgTpOk': '已传送至 {label}',
      'world.msgTpFail': '传送失败：{msg}',
      'world.msgBmSaved': '已保存书签「{name}」@ {scene} ({x}, {y}, {z})',
      'world.msgBmSaveFail': '保存书签失败：{msg}',
      'world.msgBmDel': '已删除书签「{name}」。',
      'world.msgBmNotFound': '未找到书签「{name}」。',
      'world.msgBmDelFail': '删除书签失败：{msg}',
      'world.msgQueryFail': '世界数据查询失败：{msg}',
      'mail.title': '自定义邮件发送',
      'mail.lblTitle': '邮件标题',
      'mail.titlePh': '邮件标题（例如 系统维护补偿）',
      'mail.lblSender': '发件人',
      'mail.senderPh': '发件人',
      'mail.lblMsg': '邮件正文',
      'mail.msgPh': '输入邮件正文内容...',
      'mail.lblAttach': '附件道具 ID',
      'mail.attachPh': '选填（例如 item_diamond）',
      'mail.lblQty': '数量',
      'mail.qtyTitle': '附件数量',
      'mail.sendBtn': '发送邮件',
      'mail.errNoTitle': '请先填写邮件标题。',
      'mail.errQty': '附件数量必须为正整数。',
      'mail.modeLive': '在线实时推送',
      'mail.modeOffline': '离线入队保存',
      'mail.msgSent': '已向 UID {uid} 发送邮件 #{id}（「{title}」{attach}，{mode}）。',
      'mail.msgFail': '发送邮件失败：{msg}',
      'telem.title': '未处理 CS 协议遥测',
      'telem.thCnt': '次数',
      'telem.thName': '协议名称',
      'telem.thId': '协议号',
      'telem.thBytes': '字节',
      'telem.empty': '暂无未处理的 CS 协议包记录。',
      'telem.unknown': '(未知协议)',
      'telem.msgQueryFail': '遥测查询失败：{msg}',
      'telem.msgCleared': '已清空未处理协议包遥测记录。',
      'telem.msgClearFail': '清空失败：{msg}',
      'roster.kpi1': '01 // 干员总数',
      'roster.kpi2': '02 // 武器总数',
      'roster.kpi3': '03 // 稀有度分布',
      'roster.kpi4': '04 // 满级干员',
      'roster.maxAllShort': '全员满级',
      'roster.charTitle': '干员列表',
      'roster.filterCharAria': '按稀有度筛选干员',
      'roster.charFilterPh': '筛选干员名称 / ID / 编号...',
      'roster.maxAllChars': '全干员满级',
      'roster.addCharLbl': '干员名称 / ID',
      'roster.addCharPh': '输入干员名或 ID（如 别礼 / chr_0026_lastrite）',
      'roster.lv': '等级',
      'roster.brk': '突破',
      'roster.pot': '潜能',
      'roster.ref': '精炼',
      'roster.addCharBtn': '添加 / 更新干员',
      'roster.thObj': '编号',
      'roster.thOp': '干员',
      'roster.thEqWpn': '已装备武器',
      'roster.thActions': '快捷操作',
      'roster.wpnTitle': '武器库',
      'roster.filterWpnAria': '按稀有度筛选武器',
      'roster.wpnFilterPh': '筛选武器名称 / ID / 持有者...',
      'roster.maxAllWpns': '全武器满级',
      'roster.addWpnLbl': '武器名称 / ID',
      'roster.addWpnPh': '输入武器名或 ID（如 遗忘 / wpn_funnel_0009）',
      'roster.addWpnBtn': '添加武器',
      'roster.thInst': '实例',
      'roster.thWpn': '武器',
      'roster.thOwner': '装备者',
      'roster.thAction': '操作',
      'roster.opsFmt': '{n} 位',
      'roster.opsFilterFmt': '{f} / {n} 位',
      'roster.wpnsFmt': '{n} 把',
      'roster.wpnsFilterFmt': '{f} / {n} 把',
      'roster.maxedSubFmt': '/ {n} 满级',
      'roster.potTitle': '潜能 {n}/5',
      'roster.refTitle': '精炼 {n}/5',
      'roster.btnMax': '全满',
      'roster.btnLv90': '满级',
      'roster.btnPot5': '满潜',
      'roster.btnSk12': '满技',
      'roster.noChars': '无匹配的干员',
      'roster.noWpns': '无匹配的武器',
      'box.title': '离线 Box 阵容编辑',
      'box.modeAria': '导入模式',
      'box.merge': '合并导入',
      'box.replace': '覆盖导入',
      'box.loadCur': '读取当前 Box',
      'box.loadEx': '载入示例',
      'box.format': '格式化',
      'box.importBtn': '导入 Box',
      'box.editorPh': '在此粘贴离线 Box JSON，或点击上方「读取当前 Box」/「载入示例」...',
      'box.linesFmt': '{n} 行',
      'box.stateEmpty': '空',
      'box.stateValid': 'JSON 有效',
      'box.stateErr': '语法错误',
      'box.msgFormatted': '已格式化 Box JSON。',
      'box.msgInvalidJson': 'JSON 格式无效：{msg}',
      'box.msgExported': '已读取 UID {uid} 当前 Box 阵容。',
      'box.msgExampleLoaded': '已载入示例 Box JSON。',
      'save.title': '完整存档快照 I/O',
      'save.desc': '将当前选定 UID 的完整 Schema v3 离线存档（<span class="mono">.json</span>）导出备份或一键还原。若客户端在线，更改将自动实时同步。',
      'save.download': '导出完整存档 (.JSON)',
      'save.dropTitle': '拖拽 Schema v3 .save.json 到此处或点击浏览',
      'save.dropSub': '覆盖当前 UID 存档并实时同步在线会话',
      'save.uploadBtn': '导入完整存档',
      'save.schemaTitle': 'BOX 阵容数据结构参考',
      'save.schemaNote': '100% 纯本地离线 JSON 导入——绝不触碰官方客户端凭据或目录。',
      'save.msgImported': '已导入完整存档：{res}',
      'save.msgImportFail': '存档导入失败：{msg}',
      'gacha.sysSwitch': '寻访系统总开关',
      'gacha.unlockAll': '全干员解锁',
      'gacha.reloadDisk': '重载磁盘配置',
      'gacha.saveHot': '保存并热重载',
      'gacha.charTitle': '干员寻访概率矩阵',
      'gacha.wpnTitle': '武器申领概率矩阵',
      'gacha.kpi6Base': '6★ 基础',
      'gacha.kpi5Base': '5★ 基础',
      'gacha.kpiSoft': '软保底',
      'gacha.kpiHard': '硬保底',
      'gacha.kpiGuar': '大保底',
      'gacha.pityZero': '0 抽',
      'gacha.legBase': '基础概率',
      'gacha.legSoft': '软保底递增',
      'gacha.legGuar': 'UP 保底',
      'gacha.p6Base': '6★ 基础概率',
      'gacha.p5Base': '5★ 基础概率',
      'gacha.p6Hard': '6★ 硬保底',
      'gacha.pSoftStart': '软保底起始',
      'gacha.pSoftStep': '软保底递增',
      'gacha.pGuar': 'UP 大保底',
      'gacha.unitPulls': '抽',
      'gacha.unitPull': '抽',
      'gacha.footTitle': '协议参数与初始干员',
      'gacha.hotBadge': '热重载已启用',
      'gacha.footScale': '概率刻度 (万分比)',
      'gacha.footPools': '生效卡池数',
      'gacha.footSource': '配置文件',
      'gacha.footStarters': '初始干员',
      'gacha.noStarters': '未配置初始干员 (starter_char_ids)。',
      'gacha.poolsFmt': '{n} 个卡池',
      'gacha.totalPoolsFmt': '{total}（{c} 干员 / {w} 武器）',
      'gacha.starterCountFmt': '{n} 位',
      'gacha.startersTag': '初始干员',
      'gacha.softNone': '无',
      'gacha.pitySoftHard': '软保底 {s} → 硬保底 {h}',
      'gacha.pityHardOnly': '硬保底 {h}',
      'gacha.pityGuar': '大保底 {g}',
      'gacha.msgSaved': '已保存并热重载 GachaConfig.json（enabled={en}，unlock_all_chars={ua}，卡池数={pools}）。',
      'gacha.msgReloaded': '已从磁盘重载 GachaConfig.json（卡池数={pools}）。',
      'act.modeAria': '活动排期模式',
      'act.modeOfficial': '官服真实排期',
      'act.modeV17': '1.7 版本冻龄',
      'act.modeCustom': '自定义白名单',
      'act.disablePopups': '屏蔽签到弹窗',
      'act.mockDays': '模拟天数',
      'act.unitDays': '天',
      'act.reloadDisk': '重载磁盘配置',
      'act.saveHot': '保存并热重载',
      'act.kpiActive': '当前生效 ACTIVE',
      'act.kpiPerm': '常驻活动 PERMANENT',
      'act.kpiExpired': '已过期隐藏 EXPIRED',
      'act.kpiBlocked': '坏资源硬拦截 BLOCKED',
      'act.clockLbl': '服务器时钟 UTC+8',
      'act.trLbl': '时间表 TimeRangeTable',
      'act.trCountFmt': '{n} 条排期',
      'act.tableTitle': '签到与弹窗活动排期',
      'act.unsaved': '未保存修改',
      'act.filterAria': '按状态筛选活动',
      'act.fltAll': '全部',
      'act.fltActive': '生效中',
      'act.fltHidden': '已隐藏',
      'act.fltV17': '1.7 当期',
      'act.fltBlocked': '已拦截',
      'act.searchPh': '筛选活动名称 / ID / 弹窗...',
      'act.thName': '活动名称 / ID',
      'act.thStages': '阶段',
      'act.thWindow': '官服排期窗口',
      'act.thStatus': '当前生效状态',
      'act.thOverride': '单活动覆写',
      'act.loading': '正在加载活动排期配置...',
      'act.empty': '无匹配的活动记录。',
      'act.stageFmt': '{n} 天',
      'act.winPerm': '永久',
      'act.tagV17': '1.7',
      'act.tagPopup': '弹窗',
      'act.tagStaged': '待保存',
      'act.stActivePerm': '生效中 · 常驻',
      'act.stActiveWindow': '生效中 · 当期',
      'act.stActiveV17': '生效中 · 1.7 冻龄',
      'act.stActiveForced': '生效中 · 手动开启',
      'act.stActiveCustom': '生效中 · 白名单',
      'act.stHiddenWindow': '已隐藏 · 非当期',
      'act.stHiddenForced': '已隐藏 · 手动关闭',
      'act.stHiddenCustom': '已隐藏 · 未在白名单',
      'act.stHiddenPopup': '已隐藏 · 已屏蔽弹窗',
      'act.stHiddenReflow': '已隐藏 · 回流活动',
      'act.stBlocked': '已硬拦截 · 缺 Prefab',
      'act.ovrAuto': '跟随',
      'act.ovrOn': '开启',
      'act.ovrOff': '隐藏',
      'act.lockTip': '客户端缺失此活动 Prefab 资源，为防止弹窗白屏/卡死已由服务端硬拦截',
      'act.msgSaved': '已保存并热重载 ActivityConfig.json（当前生效 {active} 项，已实时推包给 {pushed} 位在线玩家）。',
      'act.msgReloaded': '已从磁盘重载 ActivityConfig.json（共 {total} 项活动，当前生效 {active} 项，已推包 {pushed} 位在线玩家）。',
      'act.msgLoadFail': '无法加载活动排期配置：{msg}',
      'act.msgSaveFail': '保存活动排期配置失败：{msg}',
      'foot.aria': '服务器遥测',
      'foot.brand': '终末地工业 // 本地协议终端 · 127.0.0.1',
      'foot.saves': '存档',
      'foot.chars': '干员',
      'foot.wpns': '武器',
      'foot.items': '道具',
      'foot.msn': '任务',
      'foot.fac': '工业',
      'foot.pools': '卡池',
      'err.uidInvalid': 'UID 必须为 1–16 位 ASCII 字母或数字。',
      'msg.uidLoaded': '已加载 / 初始化玩家存档 UID {uid}。'
    },
    en: {
      docTitle: 'Endfield GM Console // Protocol Terminal',
      'brand.kicker': 'ENDFIELD INDUSTRIES // TALOS-II',
      'brand.sub': ' // PROTOCOL',
      'hdr.online': 'ONLINE',
      'nav.aria': 'Console Views',
      'tab.gm': 'CONSOLE',
      'tab.roster': 'ROSTER',
      'tab.box': 'BOX & SAVE',
      'tab.gacha': 'GACHA',
      'tab.activities': 'ACTIVITIES',
      'hdr.saveTitle': 'Switch or create active player save',
      'hdr.saveLabel': 'UID',
      'hdr.catalogTitle': 'Open Protocol Catalog drawer',
      'hdr.catalog': 'CATALOG',
      'hdr.themeTitle': 'Switch Industrial Daylight / Tactical Dark theme',
      'hdr.langTitle': 'Switch UI language (中文 / English)',
      'hdr.refreshTitle': 'Refresh server status, saves, and activity schedule',
      'hdr.refreshAria': 'Refresh',
      'theme.light': 'DAYLIGHT',
      'theme.dark': 'DARK',
      'common.none': 'NONE',
      'common.all': 'ALL',
      'common.set': 'SET',
      'common.apply': 'APPLY',
      'common.refresh': 'Refresh',
      'common.clear': 'Clear',
      'pop.aria': 'Player Registry',
      'pop.title': 'PLAYER REGISTRY',
      'pop.uidPh': 'UID (1–16 alnum)',
      'pop.loadNew': 'LOAD / NEW',
      'pop.onlineCount': '{n} ONLINE',
      'pop.onlineList': 'ON: {uids}',
      'pop.empty': 'No players yet — create a UID above',
      'pop.metaFmt': '{c}C · {w}W',
      'cat.aria': 'Protocol Catalog',
      'cat.title': 'PROTOCOL CATALOG',
      'cat.sub': 'CLICK ANY ENTRY TO INSERT COMMAND / ID',
      'cat.closeAria': 'Close catalog',
      'cat.queryPh': 'Search char / wpn / item / msn / fac / tp...',
      'cat.find': 'FIND',
      'cat.all': 'ALL',
      'cat.char': 'CHAR',
      'cat.wpn': 'WPN',
      'cat.item': 'ITEM',
      'cat.msn': 'MSN',
      'cat.fac': 'FAC',
      'cat.tp': 'TP',
      'cat.hint': 'Type a query or click FIND...',
      'cat.noMatches': 'No matches',
      'cat.kindCHAR': 'CHAR',
      'cat.kindWPN': 'WPN',
      'cat.kindITEM': 'ITEM',
      'cat.kindMSN': 'MSN',
      'cat.kindFAC': 'FAC',
      'cat.kindTP': 'TP',
      'cat.kindLVL': 'LVL',
      'cat.wpnType': '{rar}★ / wpn {wt}',
      'cat.typeNum': 'type {t}',
      'hero.kicker': 'ACTIVE DOSSIER // TALOS-II',
      'hero.stamina': 'STAMINA // AP',
      'hero.kpiLv': 'ADV / WORLD LEVEL',
      'hero.kpiRoster': 'OPERATORS / WEAPONS',
      'hero.kpiWallet': 'DIAMOND // WALLET',
      'hero.gold': 'GOLD',
      'hero.kpiFac': 'FACTORY PROTOCOL',
      'hero.presetEndgame': 'ENDGAME',
      'hero.presetStory': 'STORY',
      'hero.lvFmt': 'LV {lv} · W{wl}',
      'hero.facFmt': '{n}N · {f}F',
      'ops.deploy': 'DEPLOY',
      'ops.endgame': 'PRESET: ENDGAME',
      'ops.story': 'Preset: Story',
      'ops.unlockAll': 'Unlock All',
      'ops.maxChars': 'Max Chars',
      'ops.maxWpns': 'Max Weapons',
      'ops.facTech': 'Factory Tech',
      'ops.diamond': '+100k Diamond',
      'ops.fullAp': 'Full AP',
      'ops.reloadGacha': 'Reload Gacha',
      'term.title': 'PROTOCOL TERMINAL',
      'term.status': 'Status',
      'term.help': 'Help',
      'term.copy': 'Copy',
      'term.copied': 'Copied',
      'term.clear': 'Clear',
      'term.quick': 'QUICK //',
      'term.inputPh': 'Enter GM command (e.g. give item_diamond 100000, char max all, tp map01_lv001)...',
      'term.exec': 'EXECUTE',
      'term.bootOk': 'Connected to local Endfield GM Console. Type "help" for commands.',
      'term.bootErr': 'Initialization error: {msg}',
      'ctrl.aria': 'Control Modules',
      'sub.prog': 'Progress & Combat',
      'sub.world': 'World & Teleport',
      'sub.mail': 'Mail & Telemetry',
      'prog.advLv': 'ADV LV (1–60)',
      'prog.worldLv': 'WORLD LV (1–7)',
      'prog.statMult': 'STAT MULT (0.1–100x)',
      'prog.monsterLv': 'MONSTER LV (0=AUTO)',
      'prog.tacTitle': 'TACTICAL OVERRIDES',
      'prog.revive': 'Revive Team',
      'prog.clearMonsters': 'Clear Monsters',
      'prog.refillMines': 'Refill Mines',
      'prog.refillTitle': 'Refill all 358 mines',
      'prog.supplyMats': 'Supply Mats',
      'prog.supplyTitle': 'Supply all materials',
      'prog.completeMsn': 'Complete Msn',
      'prog.completeMsnTitle': 'Complete active missions',
      'prog.msnDispatch': 'MISSION DISPATCH',
      'prog.msnPh': 'Mission ID (e.g. e1m1 / e12m6d7)',
      'prog.accept': 'Accept',
      'prog.complete': 'Done',
      'prog.track': 'Track',
      'prog.activeMsn': 'ACTIVE MISSIONS',
      'prog.selectPlayerMsn': 'Select a player to inspect active missions...',
      'prog.trackFmt': 'Track: {id}',
      'prog.noActive': 'No active (state=2) missions.',
      'prog.badgeTracked': 'TRACKED',
      'prog.badgeMain': 'MAIN',
      'prog.badgePaused': 'PAUSED',
      'prog.btnTrack': 'Track',
      'prog.btnSkip': 'Skip',
      'world.title': 'WORLD EXPLORER & WAYPOINTS',
      'world.ready': 'Ready',
      'world.posPrefix': 'POS: ',
      'world.bmPh': 'Bookmark name (e.g. rare_mine_1)',
      'world.savePos': 'SAVE POS',
      'world.noBm': 'No saved bookmarks yet.',
      'world.noBmHint': 'No saved bookmarks yet — enter a name and click SAVE POS.',
      'world.catAria': 'Entity Category',
      'world.optTp': 'Teleports',
      'world.optDoodad': 'Rare Mines & Plants',
      'world.optLevel': 'Levels',
      'world.optDungeon': 'Dungeons',
      'world.optEnemy': 'Enemies',
      'world.optMark': 'Map Marks',
      'world.lvPh': 'Level filter (e.g. map01_lv001)',
      'world.qPh': 'Search ID / scene / name / mark template...',
      'world.search': 'SEARCH',
      'world.thType': 'Type',
      'world.thName': 'ID / Name',
      'world.thScene': 'Scene',
      'world.thCoords': 'Coords / Info',
      'world.thAction': 'Action',
      'world.emptyHint': 'Click SEARCH to browse teleports, mines, levels, dungeons, enemies, or marks...',
      'world.noMatches': 'No matching world entities found.',
      'world.resultCount': '{n} result(s) ({type})',
      'world.badgeTp': 'TP',
      'world.badgeRareMine': 'RARE MINE',
      'world.badgeRarePlant': 'RARE PLANT',
      'world.badgeMine': 'MINE',
      'world.badgeLevel': 'LEVEL',
      'world.badgeDungeon': 'DUNGEON',
      'world.badgeEnemy': 'ENEMY',
      'world.badgeMark': 'MARK',
      'world.noCoords': 'no map coords',
      'world.recLv': 'Rec Lv{lv} · AP {ap}',
      'world.btnTp': 'TP',
      'world.btnTpScene': 'TP Scene',
      'world.btnClear': 'Clear',
      'world.delBmTitle': 'Delete bookmark',
      'world.errNoUid': 'Select or create a player UID first.',
      'world.errNoBmName': 'Enter a bookmark name first.',
      'world.msgTpOk': 'Teleported to {label}',
      'world.msgTpFail': 'Teleport failed: {msg}',
      'world.msgBmSaved': 'Saved bookmark "{name}" @ {scene} ({x}, {y}, {z})',
      'world.msgBmSaveFail': 'Save bookmark failed: {msg}',
      'world.msgBmDel': 'Deleted bookmark "{name}".',
      'world.msgBmNotFound': 'Bookmark "{name}" not found.',
      'world.msgBmDelFail': 'Delete bookmark failed: {msg}',
      'world.msgQueryFail': 'World query failed: {msg}',
      'mail.title': 'CUSTOM MAIL DISPATCH',
      'mail.lblTitle': 'TITLE',
      'mail.titlePh': 'Mail title (e.g. Compensation)',
      'mail.lblSender': 'SENDER',
      'mail.senderPh': 'Sender',
      'mail.lblMsg': 'MESSAGE',
      'mail.msgPh': 'Mail content / message body...',
      'mail.lblAttach': 'ATTACH ITEM ID',
      'mail.attachPh': 'Optional (e.g. item_diamond)',
      'mail.lblQty': 'QTY',
      'mail.qtyTitle': 'Attachment count',
      'mail.sendBtn': 'SEND MAIL',
      'mail.errNoTitle': 'Enter a mail title first.',
      'mail.errQty': 'Attachment count must be a positive integer.',
      'mail.modeLive': 'live push',
      'mail.modeOffline': 'offline queued',
      'mail.msgSent': 'Sent mail #{id} ("{title}"{attach}) to UID {uid} ({mode}).',
      'mail.msgFail': 'Send mail failed: {msg}',
      'telem.title': 'UNHANDLED CS TELEMETRY',
      'telem.thCnt': 'Cnt',
      'telem.thName': 'Msg Name',
      'telem.thId': 'ID',
      'telem.thBytes': 'Bytes',
      'telem.empty': 'No unhandled CS packets recorded.',
      'telem.unknown': '(unknown)',
      'telem.msgQueryFail': 'Telemetry query failed: {msg}',
      'telem.msgCleared': 'Cleared unhandled packet telemetry.',
      'telem.msgClearFail': 'Clear failed: {msg}',
      'roster.kpi1': '01 // OPERATORS',
      'roster.kpi2': '02 // ARSENAL WEAPONS',
      'roster.kpi3': '03 // RARITY DISTRIBUTION',
      'roster.kpi4': '04 // MAXED OPERATORS',
      'roster.maxAllShort': 'MAX ALL',
      'roster.charTitle': 'OPERATOR ROSTER',
      'roster.filterCharAria': 'Filter operators by rarity',
      'roster.charFilterPh': 'Filter operator name / ID / objId...',
      'roster.maxAllChars': 'Max All Chars',
      'roster.addCharLbl': 'OPERATOR NAME / ID',
      'roster.addCharPh': 'Name or ID (e.g. Last Rite / chr_0026_lastrite)',
      'roster.lv': 'LEVEL',
      'roster.brk': 'BREAK',
      'roster.pot': 'POTENTIAL',
      'roster.ref': 'REFINE',
      'roster.addCharBtn': 'ADD / UPDATE CHAR',
      'roster.thObj': 'Obj',
      'roster.thOp': 'Operator',
      'roster.thEqWpn': 'Equipped Weapon',
      'roster.thActions': 'Quick Actions',
      'roster.wpnTitle': 'ARSENAL & WEAPONS',
      'roster.filterWpnAria': 'Filter weapons by rarity',
      'roster.wpnFilterPh': 'Filter weapon name / ID / owner...',
      'roster.maxAllWpns': 'Max All Weapons',
      'roster.addWpnLbl': 'WEAPON NAME / ID',
      'roster.addWpnPh': 'Name or ID (e.g. Oblivion / wpn_funnel_0009)',
      'roster.addWpnBtn': 'ADD WEAPON',
      'roster.thInst': 'Inst',
      'roster.thWpn': 'Weapon',
      'roster.thOwner': 'Equipped By',
      'roster.thAction': 'Action',
      'roster.opsFmt': '{n} OPS',
      'roster.opsFilterFmt': '{f} / {n} OPS',
      'roster.wpnsFmt': '{n} WPNS',
      'roster.wpnsFilterFmt': '{f} / {n} WPNS',
      'roster.maxedSubFmt': '/ {n} LV90',
      'roster.potTitle': 'Potential {n}/5',
      'roster.refTitle': 'Refine {n}/5',
      'roster.btnMax': 'Max',
      'roster.btnLv90': 'Lv90',
      'roster.btnPot5': 'Pot5',
      'roster.btnSk12': 'Sk12',
      'roster.noChars': 'No matching operators',
      'roster.noWpns': 'No matching weapons',
      'box.title': 'OFFLINE BOX LOADOUT',
      'box.modeAria': 'Import Mode',
      'box.merge': 'MERGE',
      'box.replace': 'REPLACE',
      'box.loadCur': 'Export Current Box',
      'box.loadEx': 'Load Example Box',
      'box.format': 'Format',
      'box.importBtn': 'IMPORT BOX JSON',
      'box.editorPh': 'Paste offline Box JSON here, or click Export Current Box / Load Example Box...',
      'box.linesFmt': '{n} lines',
      'box.stateEmpty': 'EMPTY',
      'box.stateValid': 'VALID JSON',
      'box.stateErr': 'SYNTAX ERR',
      'box.msgFormatted': 'Formatted Box JSON.',
      'box.msgInvalidJson': 'Invalid JSON: {msg}',
      'box.msgExported': 'Exported current box for UID {uid}.',
      'box.msgExampleLoaded': 'Loaded example box JSON.',
      'save.title': 'FULL SAVE SNAPSHOT I/O',
      'save.desc': 'Export or restore a complete Schema v3 offline player save (<span class="mono">.json</span>) directly into the selected UID. Online client sessions synchronize automatically.',
      'save.download': 'DOWNLOAD FULL SAVE (.JSON)',
      'save.dropTitle': 'Drop Schema v3 .save.json here or browse',
      'save.dropSub': 'Replaces active UID save & syncs live session',
      'save.uploadBtn': 'IMPORT FULL SAVE (.JSON)',
      'save.schemaTitle': 'BOX LOADOUT SCHEMA',
      'save.schemaNote': '100% offline JSON import — never touches official client credentials or directories.',
      'save.msgImported': 'Imported full save: {res}',
      'save.msgImportFail': 'Save import failed: {msg}',
      'gacha.sysSwitch': 'HEADHUNTING SYSTEM',
      'gacha.unlockAll': 'UNLOCK ALL OPERATORS',
      'gacha.reloadDisk': 'RELOAD FROM DISK',
      'gacha.saveHot': 'SAVE & HOT-RELOAD',
      'gacha.charTitle': 'CHARACTER HEADHUNTING RATES',
      'gacha.wpnTitle': 'WEAPON ARSENAL RATES',
      'gacha.kpi6Base': '6★ BASE',
      'gacha.kpi5Base': '5★ BASE',
      'gacha.kpiSoft': 'SOFT PITY',
      'gacha.kpiHard': 'HARD PITY',
      'gacha.kpiGuar': 'GUARANTEE',
      'gacha.pityZero': '0 PULLS',
      'gacha.legBase': 'Base Rate',
      'gacha.legSoft': 'Soft Pity Ramp',
      'gacha.legGuar': 'Featured Guarantee',
      'gacha.p6Base': '6★ Base Rate',
      'gacha.p5Base': '5★ Base Rate',
      'gacha.p6Hard': '6★ Hard Pity',
      'gacha.pSoftStart': 'Soft Pity Start',
      'gacha.pSoftStep': 'Soft Pity Step',
      'gacha.pGuar': 'Featured Guarantee',
      'gacha.unitPulls': 'pulls',
      'gacha.unitPull': 'pull',
      'gacha.footTitle': 'PROTOCOL PARAMETERS & STARTER ROSTER',
      'gacha.hotBadge': 'HOT-RELOAD ACTIVE',
      'gacha.footScale': 'RATE SCALE (BPS)',
      'gacha.footPools': 'ACTIVE POOLS',
      'gacha.footSource': 'CONFIG SOURCE',
      'gacha.footStarters': 'STARTER OPERATORS',
      'gacha.noStarters': 'No starter_char_ids configured.',
      'gacha.poolsFmt': '{n} POOLS',
      'gacha.totalPoolsFmt': '{total} ({c} CHAR / {w} WPN)',
      'gacha.starterCountFmt': '{n} OPS',
      'gacha.startersTag': 'STARTERS',
      'gacha.softNone': 'NONE',
      'gacha.pitySoftHard': 'SOFT {s} → HARD {h}',
      'gacha.pityHardOnly': 'HARD {h}',
      'gacha.pityGuar': 'GUAR {g}',
      'gacha.msgSaved': 'Saved & hot-reloaded GachaConfig.json (enabled={en}, unlock_all_chars={ua}, pools={pools}).',
      'gacha.msgReloaded': 'Reloaded GachaConfig.json from disk (pools={pools}).',
      'act.modeAria': 'Activity Schedule Mode',
      'act.modeOfficial': 'Official Schedule',
      'act.modeV17': 'v1.7 Freeze',
      'act.modeCustom': 'Custom Whitelist',
      'act.disablePopups': 'Suppress Check-in Popups',
      'act.mockDays': 'Mock Days',
      'act.unitDays': 'd',
      'act.reloadDisk': 'RELOAD DISK',
      'act.saveHot': 'SAVE & HOT-RELOAD',
      'act.kpiActive': 'ACTIVE NOW',
      'act.kpiPerm': 'PERMANENT',
      'act.kpiExpired': 'EXPIRED / HIDDEN',
      'act.kpiBlocked': 'BROKEN PREFAB BLOCKED',
      'act.clockLbl': 'SERVER CLOCK UTC+8',
      'act.trLbl': 'TimeRangeTable',
      'act.trCountFmt': '{n} RANGES',
      'act.tableTitle': 'CHECK-IN & POPUP SCHEDULE',
      'act.unsaved': 'UNSAVED',
      'act.filterAria': 'Filter activities by status',
      'act.fltAll': 'ALL',
      'act.fltActive': 'ACTIVE',
      'act.fltHidden': 'HIDDEN',
      'act.fltV17': 'v1.7',
      'act.fltBlocked': 'BLOCKED',
      'act.searchPh': 'Filter name / ID / popup...',
      'act.thName': 'Activity / ID',
      'act.thStages': 'Stages',
      'act.thWindow': 'Official Window',
      'act.thStatus': 'Effective Status',
      'act.thOverride': 'Override',
      'act.loading': 'Loading activity schedule config...',
      'act.empty': 'No matching activities found.',
      'act.stageFmt': '{n}d',
      'act.winPerm': 'Permanent',
      'act.tagV17': 'v1.7',
      'act.tagPopup': 'POPUP',
      'act.tagStaged': 'STAGED',
      'act.stActivePerm': 'ACTIVE · Permanent',
      'act.stActiveWindow': 'ACTIVE · In Window',
      'act.stActiveV17': 'ACTIVE · v1.7 Freeze',
      'act.stActiveForced': 'ACTIVE · Forced ON',
      'act.stActiveCustom': 'ACTIVE · Whitelisted',
      'act.stHiddenWindow': 'HIDDEN · Out of Window',
      'act.stHiddenForced': 'HIDDEN · Forced OFF',
      'act.stHiddenCustom': 'HIDDEN · Not Listed',
      'act.stHiddenPopup': 'HIDDEN · Popups Off',
      'act.stHiddenReflow': 'HIDDEN · Reflow',
      'act.stBlocked': 'BLOCKED · Missing Prefab',
      'act.ovrAuto': 'AUTO',
      'act.ovrOn': 'ON',
      'act.ovrOff': 'OFF',
      'act.lockTip': 'Client lacks this activity prefab asset; hard-blocked by server to prevent popup freeze/softlock',
      'act.msgSaved': 'Saved & hot-reloaded ActivityConfig.json ({active} active, live-pushed to {pushed} online player(s)).',
      'act.msgReloaded': 'Reloaded ActivityConfig.json from disk ({total} total, {active} active, pushed to {pushed} online player(s)).',
      'act.msgLoadFail': 'Failed to load activity config: {msg}',
      'act.msgSaveFail': 'Failed to save activity config: {msg}',
      'foot.aria': 'Server Telemetry',
      'foot.brand': 'ENDFIELD INDUSTRIES // LOCAL PROTOCOL · 127.0.0.1',
      'foot.saves': 'SAVES',
      'foot.chars': 'CHARS',
      'foot.wpns': 'WPNS',
      'foot.items': 'ITEMS',
      'foot.msn': 'MSN',
      'foot.fac': 'FAC',
      'foot.pools': 'POOLS',
      'err.uidInvalid': 'UID must be 1..16 ASCII alphanumeric characters.',
      'msg.uidLoaded': 'Loaded/initialized save for UID {uid}.'
    }
  };

  const state = {
    uid: '',
    players: [],
    currentSave: null,
    status: null,
    charNumToStr: {},
    itemNumToStr: {},
    charMetaByNum: {},
    charMetaById: {},
    weaponMetaByNum: {},
    weaponMetaById: {},
    levelNumToStr: {},
    levelStrSet: {},
    lastCatalog: null,
    catalogFilter: 'ALL',
    charRarityFilter: 'ALL',
    wpnRarityFilter: 'ALL',
    boxReplaceMode: false,
    bookmarks: [],
    worldRows: [],
    lastWorldQuery: null,
    lastUnhandled: null,
    activityConfig: null,
    actFilter: 'ALL',
    actDraft: {
      mode: 'official',
      disable_checkin_popups: false,
      mock_duration_days: 30,
      overrides: {}
    },
    actServerOverrides: {},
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

  function getLang() {
    return document.documentElement.getAttribute('data-lang') === 'en' ? 'en' : 'zh';
  }

  function t(key, vars) {
    const dict = I18N[getLang()] || I18N.zh;
    let str = (dict[key] !== undefined ? dict[key] : I18N.zh[key]);
    if (str === undefined) str = key;
    if (vars) {
      for (const [k, v] of Object.entries(vars)) {
        str = str.replaceAll('{' + k + '}', String(v ?? ''));
      }
    }
    return str;
  }

  function getWeaponTypeLabel(wt) {
    const isEn = getLang() === 'en';
    switch (Number(wt)) {
      case 1: return isEn ? 'Sword' : '单手剑';
      case 2: return isEn ? 'Arts Unit' : '施术单元';
      case 3: return isEn ? 'Greatsword' : '双手剑';
      case 5: return isEn ? 'Polearm' : '长柄武器';
      case 6: return isEn ? 'Handcannon' : '手铳';
      default: return wt ? ('Wpn#' + wt) : '';
    }
  }

  function getCharMeta(ref) {
    if (ref === null || ref === undefined || ref === '') return null;
    if (typeof ref === 'number' || /^\d+$/.test(String(ref))) {
      const m = state.charMetaByNum[Number(ref)];
      if (m) return m;
    }
    return state.charMetaById[String(ref)] || null;
  }

  function getWpnMeta(ref) {
    if (ref === null || ref === undefined || ref === '') return null;
    if (typeof ref === 'number' || /^\d+$/.test(String(ref))) {
      const m = state.weaponMetaByNum[Number(ref)];
      if (m) return m;
    }
    return state.weaponMetaById[String(ref)] || null;
  }

  function getCharDisplayName(ref) {
    const m = getCharMeta(ref);
    if (m) {
      return getLang() === 'en' ? (m.engName || m.name || m.id) : (m.name || m.engName || m.id);
    }
    return state.charNumToStr[ref] || String(ref || '');
  }

  function getCharOtherName(ref) {
    const m = getCharMeta(ref);
    if (!m) return '';
    return getLang() === 'en' ? (m.name || '') : (m.engName || '');
  }

  function getWpnDisplayName(ref) {
    const m = getWpnMeta(ref);
    if (m) {
      return getLang() === 'en' ? (m.engName || m.name || m.id) : (m.name || m.engName || m.id);
    }
    return state.itemNumToStr[ref] || String(ref || '');
  }

  function getWpnOtherName(ref) {
    const m = getWpnMeta(ref);
    if (!m) return '';
    return getLang() === 'en' ? (m.name || '') : (m.engName || '');
  }

  function resolveEntityInput(raw, metaById) {
    const q = String(raw || '').trim();
    if (!q) return '';
    if (metaById[q]) return q;
    const ql = q.toLowerCase();
    const vals = Object.values(metaById);
    for (const m of vals) {
      if ((m.id || '').toLowerCase() === ql ||
          (m.name || '').toLowerCase() === ql ||
          (m.engName || '').toLowerCase() === ql) {
        return m.id;
      }
    }
    const partials = vals.filter(m =>
      (m.id || '').toLowerCase().includes(ql) ||
      (m.name || '').toLowerCase().includes(ql) ||
      (m.engName || '').toLowerCase().includes(ql));
    return partials.length === 1 ? partials[0].id : q;
  }

  function resolveCharInput(raw) {
    return resolveEntityInput(raw, state.charMetaById);
  }

  function resolveWpnInput(raw) {
    return resolveEntityInput(raw, state.weaponMetaById);
  }

  function populateCatalogDatalists() {
    const charList = $('charCatalogDatalist');
    if (charList) {
      charList.innerHTML = Object.values(state.charMetaById)
        .sort((a, b) => (a.id || '').localeCompare(b.id || ''))
        .map(c => {
          const pri = getCharDisplayName(c.id);
          const alt = getCharOtherName(c.id);
          const parts = [pri];
          if (alt && alt !== pri) parts.push(alt);
          if (c.rarity) parts.push(c.rarity + '★');
          return '<option value="' + esc(c.id) + '">' + esc(parts.join(' · ')) + '</option>';
        }).join('');
    }
    const wpnList = $('weaponCatalogDatalist');
    if (wpnList) {
      wpnList.innerHTML = Object.values(state.weaponMetaById)
        .sort((a, b) => (a.id || '').localeCompare(b.id || ''))
        .map(w => {
          const pri = getWpnDisplayName(w.id);
          const alt = getWpnOtherName(w.id);
          const parts = [pri];
          if (alt && alt !== pri) parts.push(alt);
          if (w.rarity) parts.push(w.rarity + '★');
          return '<option value="' + esc(w.id) + '">' + esc(parts.join(' · ')) + '</option>';
        }).join('');
    }
  }

  // Theme Toggle (Daylight Paper default, Tactical Dark secondary)
  function syncThemeLabel() {
    const theme = document.documentElement.getAttribute('data-theme') || 'light';
    $('themeToggleLabel').textContent = theme === 'dark' ? t('theme.dark') : t('theme.light');
  }

  function renderBrandHeader() {
    const st = state.status;
    const srv = (st && st.serverName) ? String(st.serverName).toUpperCase() : 'ENDFIELDCS';
    $('hdrServerName').innerHTML =
      '<span class="brand-main">' + esc(srv) + '</span>' +
      '<span class="brand-sub">' + esc(t('brand.sub')) + '</span>';
  }

  function renderStatusDynamicLabels() {
    const st = state.status;
    if (!st) return;
    const onlineText = (st.onlineUids && st.onlineUids.length)
      ? t('pop.onlineList', { uids: st.onlineUids.join(', ') })
      : t('pop.onlineCount', { n: 0 });
    $('onlineUidBar').textContent = onlineText;
    $('onlineUidBar').title = onlineText;

    const charPools = st.tables?.gachaCharPools ?? 0;
    const wpnPools = st.tables?.gachaWeaponPools ?? 0;
    const totalPools = st.tables?.gachaPools ?? (charPools + wpnPools);
    $('charPoolsBadge').textContent = t('gacha.poolsFmt', { n: charPools });
    $('wpnPoolsBadge').textContent = t('gacha.poolsFmt', { n: wpnPools });
    $('gachaTotalPools').textContent = t('gacha.totalPoolsFmt', { total: totalPools, c: charPools, w: wpnPools });

    const gc = st.gachaConfig || {};
    const starters = Array.isArray(gc.starter_char_ids) ? gc.starter_char_ids : [];
    $('gachaStarterCount').textContent = t('gacha.starterCountFmt', { n: starters.length });
    $('gachaStarterChips').innerHTML = starters.length
      ? ('<span class="ops-tag">' + esc(t('gacha.startersTag')) + '</span>' + starters.map(id => '<span class="badge" title="' + esc(id) + '">' + esc(getCharDisplayName(id)) + '</span>').join(''))
      : '<span class="muted">' + esc(t('gacha.noStarters')) + '</span>';
  }

  function applyI18n() {
    const lang = getLang();
    document.documentElement.setAttribute('lang', lang === 'en' ? 'en' : 'zh-CN');
    document.title = t('docTitle');

    document.querySelectorAll('[data-i18n]').forEach(el => {
      el.textContent = t(el.getAttribute('data-i18n'));
    });
    document.querySelectorAll('[data-i18n-html]').forEach(el => {
      el.innerHTML = t(el.getAttribute('data-i18n-html'));
    });
    document.querySelectorAll('[data-i18n-placeholder]').forEach(el => {
      el.setAttribute('placeholder', t(el.getAttribute('data-i18n-placeholder')));
    });
    document.querySelectorAll('[data-i18n-title]').forEach(el => {
      el.setAttribute('title', t(el.getAttribute('data-i18n-title')));
    });
    document.querySelectorAll('[data-i18n-aria]').forEach(el => {
      el.setAttribute('aria-label', t(el.getAttribute('data-i18n-aria')));
    });

    $('langToggleLabel').setAttribute('data-active-lang', lang);
    syncThemeLabel();
    renderBrandHeader();
    renderStatusDynamicLabels();
    syncGachaVisuals();
    syncBoxEditorState();

    if (!state.uid) {
      $('activeUidBadge').textContent = t('common.none');
      $('heroUidLabel').textContent = t('common.none');
      $('boxTargetUid').textContent = t('common.none');
      $('curPosDisplay').textContent = t('world.posPrefix') + '-';
      $('activeMissionTrackLabel').textContent = t('prog.trackFmt', { id: '-' });
    }
    if (!state.lastWorldQuery) {
      $('worldResultCount').textContent = t('world.ready');
    }
    if (state.players.length || state.status) renderPlayers();
    if (state.currentSave) {
      renderPlayerSummary(state.currentSave);
      renderActiveMissions(state.currentSave);
      renderBookmarks();
      renderRosterTables(state.currentSave);
    }
    if (state.lastCatalog) {
      populateCatalogDatalists();
      renderCatalogList(state.lastCatalog);
    }
    if (state.lastWorldQuery) renderWorldEntities(state.lastWorldQuery.type, state.lastWorldQuery.data);
    if (state.lastUnhandled) renderUnhandledTable(state.lastUnhandled);
    if (state.activityConfig) renderActivityConfig();
  }

  function setLang(next) {
    const normalized = next === 'en' ? 'en' : 'zh';
    document.documentElement.setAttribute('data-lang', normalized);
    try { localStorage.setItem('ef_gm_lang_v2', normalized); } catch {}
    applyI18n();
  }

  $('btnLangToggle').addEventListener('click', () => {
    setLang(getLang() === 'zh' ? 'en' : 'zh');
  });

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
    if (tabKey === 'activities') refreshActivityConfig(false);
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
    $('kpiCrSoft').textContent = crStep > 0 ? ('@' + crSoft + ' +' + fmtPct(crStep, 1)) : t('gacha.softNone');
    $('kpiCrHard').textContent = String(crHard);
    $('kpiCrGuar').textContent = String(crGuar);

    const crBasePct = Math.min(100, (Math.min(crSoft, crHard) / crGuar) * 100);
    const crSoftPct = Math.max(0, Math.min(100 - crBasePct, ((crHard - Math.min(crSoft, crHard)) / crGuar) * 100));
    const crGuarPct = Math.max(0, 100 - crBasePct - crSoftPct);
    $('pityCrSegBase').style.width = crBasePct.toFixed(1) + '%';
    $('pityCrSegSoft').style.width = crSoftPct.toFixed(1) + '%';
    $('pityCrSegGuar').style.width = crGuarPct.toFixed(1) + '%';
    $('pityCrMidLabel').textContent = crStep > 0 ? t('gacha.pitySoftHard', { s: crSoft, h: crHard }) : t('gacha.pityHardOnly', { h: crHard });
    $('pityCrEndLabel').textContent = t('gacha.pityGuar', { g: crGuar });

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
    $('pityWrMidLabel').textContent = wrStep > 0 ? t('gacha.pitySoftHard', { s: wrSoft, h: wrHard }) : t('gacha.pityHardOnly', { h: wrHard });
    $('pityWrEndLabel').textContent = t('gacha.pityGuar', { g: wrGuar });
  }

  function syncBoxEditorState() {
    const raw = $('boxJsonEditor').value;
    const lines = raw ? raw.split(/\r?\n/).length : 0;
    $('boxJsonStats').textContent = t('box.linesFmt', { n: lines });
    const stEl = $('boxJsonState');
    if (!raw.trim()) {
      stEl.className = 'badge';
      stEl.textContent = t('box.stateEmpty');
      return;
    }
    try {
      const parsed = JSON.parse(raw);
      stEl.className = 'badge ok';
      stEl.textContent = t('box.stateValid');
      if (parsed && typeof parsed === 'object' && typeof parsed.replaceExistingRoster === 'boolean') {
        state.boxReplaceMode = parsed.replaceExistingRoster;
        updateBoxModeButtons();
      }
    } catch {
      stEl.className = 'badge err';
      stEl.textContent = t('box.stateErr');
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
    renderBrandHeader();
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

    renderStatusDynamicLabels();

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
      state.charMetaById[c.id] = c;
    }
    for (const w of (cat.weapons || [])) {
      state.itemNumToStr[w.numId] = w.id;
      state.weaponMetaByNum[w.numId] = w;
      state.weaponMetaById[w.id] = w;
    }
    for (const lv of ((lvData && lvData.levels) || cat.levels || [])) {
      if (lv.numId) state.levelNumToStr[lv.numId] = lv.id;
      if (lv.id) state.levelStrSet[lv.id] = true;
    }
    state.lastCatalog = cat;
    populateCatalogDatalists();
    renderStatusDynamicLabels();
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
        const display = getLang() === 'en' ? (c.engName || c.name || c.id) : (c.name || c.engName || c.id);
        const wt = getWeaponTypeLabel(c.weaponType);
        const parts = [];
        if (display !== c.id) parts.push(c.id);
        parts.push(c.rarity + '★' + (wt ? (' ' + wt) : ''));
        rows.push({ kind: 'CHAR', id: c.id, label: display, info: parts.join(' · '), isName: display !== c.id });
      }
    }
    if (f === 'ALL' || f === 'WPN') {
      for (const w of (cat.weapons || []).slice(0, f === 'ALL' ? 20 : 60)) {
        const display = getLang() === 'en' ? (w.engName || w.name || w.id) : (w.name || w.engName || w.id);
        const wt = getWeaponTypeLabel(w.weaponType);
        const parts = [];
        if (display !== w.id) parts.push(w.id);
        parts.push(w.rarity + '★' + (wt ? (' ' + wt) : ''));
        rows.push({ kind: 'WPN', id: w.id, label: display, info: parts.join(' · '), isName: display !== w.id });
      }
    }
    if (f === 'ALL' || f === 'ITEM') {
      for (const it of (cat.items || []).slice(0, f === 'ALL' ? 20 : 60)) {
        const hasName = !!it.name;
        rows.push({ kind: 'ITEM', id: it.id, label: it.name || it.id, info: hasName ? it.id : t('cat.typeNum', { t: it.type }), isName: hasName });
      }
    }
    if (f === 'ALL' || f === 'MSN') {
      for (const m of (cat.missions || []).slice(0, f === 'ALL' ? 14 : 50)) {
        rows.push({ kind: 'MSN', id: m.id, label: m.id, info: 'T' + m.missionType + (m.levelId ? (' · ' + m.levelId) : ''), isName: false });
      }
    }
    if (f === 'ALL' || f === 'FAC') {
      for (const fb of (cat.factoryBuildings || []).slice(0, f === 'ALL' ? 14 : 50)) {
        const hasName = !!fb.name;
        rows.push({ kind: 'FAC', id: fb.id, label: fb.name || fb.id, info: hasName ? fb.id : t('cat.typeNum', { t: fb.type }), isName: hasName });
      }
    }
    if (f === 'ALL' || f === 'TP') {
      for (const tp of (cat.teleports || []).slice(0, f === 'ALL' ? 14 : 50)) {
        rows.push({ kind: 'TP', id: tp.id, label: tp.id, info: tp.sceneId, isName: false });
      }
      for (const lv of (cat.levels || []).slice(0, f === 'ALL' ? 12 : 40)) {
        rows.push({ kind: 'LVL', id: lv.id, label: lv.id, info: '#' + lv.numId, isName: false });
      }
    }

    if (!rows.length) {
      box.innerHTML = '<div class="catalog-item"><span class="muted">' + esc(t('cat.noMatches')) + '</span></div>';
      return;
    }
    box.innerHTML = rows.map(r => {
      const kindLbl = t('cat.kind' + r.kind);
      const lblCls = r.isName ? 'cat-name' : 'cat-id';
      return '<div class="catalog-item" data-id="' + esc(r.id) + '" data-kind="' + esc(r.kind) + '" title="' + esc(r.label + ' (' + r.id + ') — ' + r.info) + '">' +
        '<span class="cat-main"><span class="kind-tag ' + esc(r.kind) + '">' + esc(kindLbl) + '</span><span class="' + lblCls + '">' + esc(r.label) + '</span></span>' +
        '<span class="cat-info">' + esc(r.info) + '</span>' +
      '</div>';
    }).join('');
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
      list.innerHTML = '<div class="player-item"><span class="muted">' + esc(t('pop.empty')) + '</span></div>';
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
          '<span class="player-meta">' + esc(t('pop.metaFmt', { c: p.charCount, w: p.weaponCount })) + '</span>' +
        '</div>' +
      '</div>';
    }).join('');
  }

  async function selectPlayer(uid) {
    state.uid = uid;
    const noneTxt = t('common.none');
    $('activeUidBadge').textContent = uid || noneTxt;
    $('heroUidLabel').textContent = uid || noneTxt;
    $('mailTargetBadge').textContent = 'UID: ' + (uid || '-');
    $('boxTargetUid').textContent = uid || noneTxt;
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
      const pLow = String(s.preset).toLowerCase();
      presetBadge.style.display = 'inline-flex';
      presetBadge.textContent = pLow === 'endgame'
        ? t('hero.presetEndgame')
        : (pLow === 'story' ? t('hero.presetStory') : String(s.preset).toUpperCase());
      presetBadge.className = 'hero-preset' + (pLow === 'story' ? ' story' : '');
    } else {
      presetBadge.style.display = 'none';
    }

    $('sumLv').textContent = t('hero.lvFmt', { lv: s.adventure?.level ?? 1, wl: s.adventure?.worldLevel ?? 1 });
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
    $('sumFactory').textContent = t('hero.facFmt', {
      n: s.factory?.unlockedTechNodes?.length ?? 0,
      f: s.factory?.unlockedFormulas?.length ?? 0
    });
    if (s.adventure?.level) $('progAdvLv').value = s.adventure.level;
    if (s.adventure?.worldLevel) $('progWorldLv').value = s.adventure.worldLevel;

    const sb = s.sandbox || s.Sandbox || {};
    const mult = Number(sb.charStatMultiplier ?? sb.CharStatMultiplier);
    const mlv = Number(sb.monsterLevelOverride ?? sb.MonsterLevelOverride);
    $('sandboxStatMult').value = (Number.isFinite(mult) && mult > 0) ? mult : 1;
    $('sandboxMonsterLv').value = Number.isFinite(mlv) ? Math.max(0, Math.round(mlv)) : 0;

    const pos = Array.isArray(s.scene?.position) ? s.scene.position : [0, 0, 0];
    $('curPosDisplay').textContent = t('world.posPrefix') + sceneLabel + ' @ (' + fmtNum(pos[0]) + ', ' + fmtNum(pos[1]) + ', ' + fmtNum(pos[2]) + ')';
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
    $('activeMissionTrackLabel').textContent = t('prog.trackFmt', { id: trackId || '-' });

    if (!active.length) {
      listEl.innerHTML = '<div class="mission-row"><span class="muted">' + esc(t('prog.noActive')) + '</span></div>';
      return;
    }

    listEl.innerHTML = active.map(m => {
      const badges = [];
      if (m.id === trackId) badges.push('<span class="badge warn">' + esc(t('prog.badgeTracked')) + '</span>');
      if (m.id === curMainId) badges.push('<span class="badge ok">' + esc(t('prog.badgeMain')) + '</span>');
      if (m.isPaused) badges.push('<span class="badge">' + esc(t('prog.badgePaused')) + '</span>');
      return '<div class="mission-row">' +
        '<span><strong>' + esc(m.id) + '</strong> ' + badges.join(' ') + '</span>' +
        '<span class="row-nowrap" style="gap:4px;">' +
          '<button type="button" class="sm" data-gm="mission track ' + esc(m.id) + '">' + esc(t('prog.btnTrack')) + '</button>' +
          '<button type="button" class="sm" data-gm="mission skip ' + esc(m.id) + '">' + esc(t('prog.btnSkip')) + '</button>' +
        '</span>' +
      '</div>';
    }).join('');
  }

  function renderBookmarks() {
    const box = $('bookmarkChips');
    const list = state.bookmarks || [];
    if (!list.length) {
      box.innerHTML = '<span class="muted">' + esc(t('world.noBmHint')) + '</span>';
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
        '<button type="button" class="sm" data-bm-tp="' + idx + '">' + esc(t('world.btnTp')) + '</button>' +
        '<button type="button" class="sm danger" data-bm-del="' + idx + '" title="' + esc(t('world.delBmTitle')) + '">&times;</button>' +
      '</span>';
    }).join('');
  }

  async function teleportPlayer(payload, label) {
    if (!state.uid) {
      const msg = t('world.errNoUid');
      showNotice('worldNotice', false, msg);
      appendLog('teleport', false, msg);
      return;
    }
    try {
      const res = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/teleport', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });
      const msg = res.message || t('world.msgTpOk', { label: label || 'target' });
      showNotice('worldNotice', true, msg);
      appendLog('tp ' + (label || JSON.stringify(payload)), true, msg);
      await Promise.all([refreshStatus(), refreshPlayers()]);
    } catch (e) {
      showNotice('worldNotice', false, t('world.msgTpFail', { msg: e.message }));
      appendLog('tp ' + (label || ''), false, e.message);
    }
  }

  async function saveCurrentBookmark() {
    if (!state.uid) {
      showNotice('worldNotice', false, t('world.errNoUid'));
      return;
    }
    const name = $('bookmarkNameInput').value.trim();
    if (!name) {
      showNotice('worldNotice', false, t('world.errNoBmName'));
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
      const msg = t('world.msgBmSaved', {
        name,
        scene: bm.sceneId || ('#' + (bm.levelId ?? 0)),
        x: fmtNum(bm.x),
        y: fmtNum(bm.y),
        z: fmtNum(bm.z)
      });
      $('bookmarkStatusMsg').textContent = msg;
      showNotice('worldNotice', true, msg);
      appendLog('bookmark save ' + name, true, msg);
    } catch (e) {
      showNotice('worldNotice', false, t('world.msgBmSaveFail', { msg: e.message }));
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
      const msg = res.removed ? t('world.msgBmDel', { name }) : t('world.msgBmNotFound', { name });
      $('bookmarkStatusMsg').textContent = msg;
      showNotice('worldNotice', true, msg);
      appendLog('bookmark del ' + name, true, msg);
    } catch (e) {
      showNotice('worldNotice', false, t('world.msgBmDelFail', { msg: e.message }));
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
      state.lastWorldQuery = { type, data };
      renderWorldEntities(type, data);
    } catch (e) {
      showNotice('worldNotice', false, t('world.msgQueryFail', { msg: e.message }));
    }
  }

  function renderWorldEntities(type, data) {
    const tbody = $('worldResultsBody');
    const rows = [];

    if (type === 'teleport') {
      for (const tp of (data.teleports || [])) {
        rows.push({
          badge: t('world.badgeTp'),
          badgeClass: 'info',
          title: tp.id,
          scene: (tp.sceneId || '-') + (tp.levelNumId ? ' (#' + tp.levelNumId + ')' : ''),
          info: '(' + fmtNum(tp.x) + ', ' + fmtNum(tp.y) + ', ' + fmtNum(tp.z) + ')',
          tpPayload: { tpPosId: tp.id },
          tpLabel: tp.id
        });
      }
    } else if (type === 'doodad') {
      for (const d of (data.doodads || [])) {
        const isRareMine = d.doodadGroupType === 3;
        const isRarePlant = d.doodadGroupType === 2;
        const badge = isRareMine ? t('world.badgeRareMine') : (isRarePlant ? t('world.badgeRarePlant') : t('world.badgeMine'));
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
          info: d.hasPos ? ('(' + fmtNum(d.x) + ', ' + fmtNum(d.y) + ', ' + fmtNum(d.z) + ')') : t('world.noCoords'),
          tpPayload,
          tpLabel: d.mapMarkInstId || String(d.groupId),
          tpBtnText: d.hasPos ? t('world.btnTp') : t('world.btnTpScene')
        });
      }
    } else if (type === 'level') {
      for (const l of (data.levels || [])) {
        rows.push({
          badge: t('world.badgeLevel'),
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
          badge: t('world.badgeDungeon'),
          badgeClass: 'warn',
          title: dg.id + (dg.name ? (' — ' + dg.name) : ''),
          scene: (dg.levelId || '-') + (dg.category ? (' · ' + dg.category) : ''),
          info: t('world.recLv', { lv: dg.recommendLv ?? 0, ap: dg.costStamina ?? 0 }),
          clearDungeonId: dg.id,
          tpPayload: canTp ? { levelId: dg.levelId } : null,
          tpLabel: dg.levelId || dg.id
        });
      }
    } else if (type === 'enemy') {
      for (const e of (data.enemies || [])) {
        rows.push({
          badge: t('world.badgeEnemy'),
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
          badge: t('world.badgeMark'),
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
    const typeOptKey = {
      teleport: 'world.optTp',
      doodad: 'world.optDoodad',
      level: 'world.optLevel',
      dungeon: 'world.optDungeon',
      enemy: 'world.optEnemy',
      mark: 'world.optMark'
    }[type] || type;
    $('worldResultCount').textContent = t('world.resultCount', { n: rows.length, type: t(typeOptKey) });

    if (!rows.length) {
      tbody.innerHTML = '<tr><td colspan="5" class="muted">' + esc(t('world.noMatches')) + '</td></tr>';
      return;
    }

    tbody.innerHTML = rows.map((r, idx) => {
      const actions = [];
      if (r.clearDungeonId) {
        actions.push('<button type="button" class="sm primary" data-gm="dungeon clear ' + esc(r.clearDungeonId) + '">' + esc(t('world.btnClear')) + '</button>');
      }
      if (r.tpPayload) {
        actions.push('<button type="button" class="sm" data-world-tp="' + idx + '">' + esc(r.tpBtnText || t('world.btnTp')) + '</button>');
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
    let html = '<span class="pot-pips" title="' + esc(t('roster.potTitle', { n })) + '">';
    for (let i = 0; i < 5; i++) {
      html += '<span class="pot-diamond' + (i < n ? ' on' : '') + '"></span>';
    }
    html += '<span class="pip-lbl">P' + n + '</span></span>';
    return html;
  }

  function renderRefinePips(ref) {
    const n = Math.max(0, Math.min(5, Number(ref) || 0));
    let html = '<span class="ref-pips" title="' + esc(t('roster.refTitle', { n })) + '">';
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
    const wpnOwnerId = {};
    const wpnByInst = {};
    for (const w of weapons) {
      wpnByInst[w.instId] = w.templateId;
    }
    for (const c of chars) {
      if (c.weaponInstId) wpnOwnerId[c.weaponInstId] = c.templateId;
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
    $('rosterKpiMaxedSub').textContent = t('roster.maxedSubFmt', { n: chars.length });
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
      const meta = state.charMetaByNum[c.templateId];
      const cName = (meta?.name || '').toLowerCase();
      const cEng = (meta?.engName || '').toLowerCase();
      const eqWpnTpl = c.weaponInstId ? wpnByInst[c.weaponInstId] : null;
      const eqWpnMeta = eqWpnTpl ? state.weaponMetaByNum[eqWpnTpl] : null;
      const eqWpnId = eqWpnTpl ? (state.itemNumToStr[eqWpnTpl] || String(eqWpnTpl)).toLowerCase() : '';
      const eqWpnName = (eqWpnMeta?.name || '').toLowerCase();
      const eqWpnEng = (eqWpnMeta?.engName || '').toLowerCase();
      return cid.includes(cFilter) || cName.includes(cFilter) || cEng.includes(cFilter) ||
        eqWpnId.includes(cFilter) || eqWpnName.includes(cFilter) || eqWpnEng.includes(cFilter) ||
        String(c.objId).includes(cFilter);
    });

    $('charCountBadge').textContent = (cFilter || cRar !== 'ALL')
      ? t('roster.opsFilterFmt', { f: filteredChars.length, n: chars.length })
      : t('roster.opsFmt', { n: chars.length });

    $('charTableBody').innerHTML = filteredChars.map(c => {
      const cid = state.charNumToStr[c.templateId] || String(c.templateId);
      const meta = state.charMetaByNum[c.templateId];
      const displayName = getCharDisplayName(c.templateId);
      const rar = meta?.rarity || 0;
      const rCls = rar >= 6 ? 'r6' : (rar === 5 ? 'r5' : (rar === 4 ? 'r4' : (rar === 3 ? 'r3' : '')));
      const lvCls = Number(c.level) >= 90 ? ' max' : '';
      const brk = c.talents?.charBreak ?? 0;
      const eqWpnTpl = c.weaponInstId ? wpnByInst[c.weaponInstId] : null;
      const eqWpnId = eqWpnTpl ? (state.itemNumToStr[eqWpnTpl] || ('#' + eqWpnTpl)) : '';
      const eqWpnName = eqWpnTpl ? getWpnDisplayName(eqWpnTpl) : '';
      const eqWpnAlt = eqWpnTpl ? getWpnOtherName(eqWpnTpl) : '';
      const eqWpnTip = eqWpnAlt && eqWpnAlt !== eqWpnName ? (eqWpnId + ' · ' + eqWpnAlt) : eqWpnId;
      const wpnStr = c.weaponInstId
        ? ('<span class="wpn-chip" title="' + esc(eqWpnTip) + '"><span class="muted">#' + esc(c.weaponInstId) + '</span> ' + esc(eqWpnName) + '</span>')
        : '<span class="muted">—</span>';
      const codeHtml = displayName !== cid ? ('<span class="entity-code">' + esc(cid) + '</span>') : '';
      return '<tr>' +
        '<td class="muted">#' + esc(c.objId) + '</td>' +
        '<td><div class="entity-cell"><span class="rarity-bar ' + rCls + '"></span><span class="entity-name">' + esc(displayName) + '</span>' + (rar ? '<span class="r-pill ' + rCls + '">' + rar + '★</span>' : '') + codeHtml + '</div></td>' +
        '<td><span class="lv-badge' + lvCls + '">LV ' + esc(c.level) + '</span></td>' +
        '<td><span class="brk-badge">B' + esc(brk) + '</span></td>' +
        '<td>' + renderPotentialPips(c.potentialLevel) + '</td>' +
        '<td>' + wpnStr + '</td>' +
        '<td class="row-nowrap" style="gap:5px;">' +
          '<button type="button" class="sm btn-max-op" data-gm="char max ' + esc(cid) + '">' + esc(t('roster.btnMax')) + '</button>' +
          '<button type="button" class="sm" data-gm="char lv ' + esc(cid) + ' 90">' + esc(t('roster.btnLv90')) + '</button>' +
          '<button type="button" class="sm" data-gm="char pot ' + esc(cid) + ' 5">' + esc(t('roster.btnPot5')) + '</button>' +
          '<button type="button" class="sm" data-gm="char skill ' + esc(cid) + ' 12">' + esc(t('roster.btnSk12')) + '</button>' +
        '</td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">' + esc(t('roster.noChars')) + '</td></tr>';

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
      const wName = (meta?.name || '').toLowerCase();
      const wEng = (meta?.engName || '').toLowerCase();
      const ownerTpl = wpnOwnerId[w.instId];
      const ownerMeta = ownerTpl ? state.charMetaByNum[ownerTpl] : null;
      const ownerId = ownerTpl ? (state.charNumToStr[ownerTpl] || String(ownerTpl)).toLowerCase() : '';
      const ownerName = (ownerMeta?.name || '').toLowerCase();
      const ownerEng = (ownerMeta?.engName || '').toLowerCase();
      return wid.includes(wFilter) || wName.includes(wFilter) || wEng.includes(wFilter) ||
        ownerId.includes(wFilter) || ownerName.includes(wFilter) || ownerEng.includes(wFilter) ||
        String(w.instId).includes(wFilter);
    });

    $('wpnCountBadge').textContent = (wFilter || wRar !== 'ALL')
      ? t('roster.wpnsFilterFmt', { f: filteredWpns.length, n: weapons.length })
      : t('roster.wpnsFmt', { n: weapons.length });

    $('weaponTableBody').innerHTML = filteredWpns.map(w => {
      const wid = state.itemNumToStr[w.templateId] || String(w.templateId);
      const meta = state.weaponMetaByNum[w.templateId];
      const displayName = getWpnDisplayName(w.templateId);
      const rar = meta?.rarity || 0;
      const rCls = rar >= 6 ? 'r6' : (rar === 5 ? 'r5' : (rar === 4 ? 'r4' : (rar === 3 ? 'r3' : '')));
      const codeHtml = displayName !== wid ? ('<span class="entity-code">' + esc(wid) + '</span>') : '';
      const lvCls = Number(w.weaponLv) >= 90 ? ' max' : '';
      const ownerTpl = wpnOwnerId[w.instId];
      const ownerId = ownerTpl ? (state.charNumToStr[ownerTpl] || ('#' + ownerTpl)) : '';
      const ownerName = ownerTpl ? getCharDisplayName(ownerTpl) : '';
      const ownerHtml = ownerTpl
        ? ('<span class="wpn-chip" title="' + esc(ownerId) + '">' + esc(ownerName) + '</span>')
        : '<span class="muted">—</span>';
      return '<tr>' +
        '<td class="muted">#' + esc(w.instId) + '</td>' +
        '<td><div class="entity-cell"><span class="rarity-bar ' + rCls + '"></span><span class="entity-name">' + esc(displayName) + '</span>' + (rar ? '<span class="r-pill ' + rCls + '">' + rar + '★</span>' : '') + codeHtml + '</div></td>' +
        '<td><span class="lv-badge' + lvCls + '">LV ' + esc(w.weaponLv) + '</span></td>' +
        '<td><span class="brk-badge">B' + esc(w.breakthroughLv) + '</span></td>' +
        '<td>' + renderRefinePips(w.refineLv) + '</td>' +
        '<td>' + ownerHtml + '</td>' +
        '<td><button type="button" class="sm btn-max-op" data-gm="weapon max ' + esc(w.instId) + '">' + esc(t('roster.btnMax')) + '</button></td>' +
      '</tr>';
    }).join('') || '<tr><td colspan="7" class="muted">' + esc(t('roster.noWpns')) + '</td></tr>';
  }

  async function sendCustomMail() {
    if (!state.uid) {
      showNotice('mailNotice', false, t('world.errNoUid'));
      return;
    }
    const title = $('mailTitle').value.trim();
    if (!title) {
      showNotice('mailNotice', false, t('mail.errNoTitle'));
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
        showNotice('mailNotice', false, t('mail.errQty'));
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
      const mode = res.online ? t('mail.modeLive') : t('mail.modeOffline');
      const attachMsg = attachments.length ? (' + ' + attachments[0].count + 'x ' + attachments[0].itemId) : '';
      const msg = t('mail.msgSent', { id: res.mailId, title, attach: attachMsg, uid: state.uid, mode });
      showNotice('mailNotice', true, msg);
      appendLog('mail "' + title + '"' + (itemId ? (' ' + itemId + ' ' + count) : ''), true, msg);
    } catch (e) {
      showNotice('mailNotice', false, t('mail.msgFail', { msg: e.message }));
      appendLog('mail', false, e.message);
    }
  }

  function renderUnhandledTable(snap) {
    if (!snap) return;
    const total = snap.totalUnhandledCount ?? 0;
    const unique = snap.uniqueMsgTypes ?? 0;
    const list = snap.byMessage || [];
    $('unhandledSummaryBadge').textContent = total + ' / ' + unique;
    const tbody = $('unhandledTableBody');
    if (!list.length) {
      tbody.innerHTML = '<tr><td colspan="5" class="muted">' + esc(t('telem.empty')) + '</td></tr>';
      return;
    }
    tbody.innerHTML = list.map(row =>
      '<tr>' +
        '<td><strong>' + esc(row.count) + '</strong></td>' +
        '<td>' + esc(row.msgName || t('telem.unknown')) + '</td>' +
        '<td>' + esc(row.msgId) + '</td>' +
        '<td>' + esc(row.lastPayloadBytes) + '</td>' +
        '<td>' + esc(row.lastUid || '-') + '</td>' +
      '</tr>'
    ).join('');
  }

  async function refreshUnhandledPackets() {
    try {
      const snap = await api('/api/admin/diagnostics/unhandled-packets');
      state.lastUnhandled = snap;
      renderUnhandledTable(snap);
    } catch (e) {
      showNotice('unhandledNotice', false, t('telem.msgQueryFail', { msg: e.message }));
    }
  }

  async function clearUnhandledPackets() {
    try {
      await api('/api/admin/diagnostics/unhandled-packets/clear', { method: 'POST' });
      showNotice('unhandledNotice', true, t('telem.msgCleared'));
      await refreshUnhandledPackets();
    } catch (e) {
      showNotice('unhandledNotice', false, t('telem.msgClearFail', { msg: e.message }));
    }
  }

  // =========================================================
  // TAB 5: ACTIVITY SCHEDULE MANAGEMENT (/api/admin/activity-config)
  // =========================================================
  function normalizeActMode(raw) {
    const m = String(raw || 'official').toLowerCase();
    if (m === 'version_1_7' || m === 'v17') return 'version_1_7';
    if (m === 'custom') return 'custom';
    return 'official';
  }

  function normalizeActOverride(act, forceEnSet, forceDisSet) {
    if (forceEnSet.has(act.id)) return 'on';
    if (forceDisSet.has(act.id)) return 'off';
    const raw = String(act.override || 'auto').toLowerCase();
    if (raw === 'on' || raw === 'enable' || raw === 'enabled' || raw === 'force_enabled') return 'on';
    if (raw === 'off' || raw === 'disable' || raw === 'disabled' || raw === 'force_disabled') return 'off';
    return 'auto';
  }

  function syncActivityDraftFromServer(cfg) {
    const forceEnSet = new Set(Array.isArray(cfg.force_enabled_ids) ? cfg.force_enabled_ids : []);
    const forceDisSet = new Set(Array.isArray(cfg.force_disabled_ids) ? cfg.force_disabled_ids : []);
    const overrides = {};
    const serverOverrides = {};
    for (const act of (cfg.activities || [])) {
      const ov = normalizeActOverride(act, forceEnSet, forceDisSet);
      overrides[act.id] = ov;
      serverOverrides[act.id] = ov;
    }
    state.actDraft = {
      mode: normalizeActMode(cfg.mode),
      disable_checkin_popups: !!cfg.disable_checkin_popups,
      mock_duration_days: Math.max(1, Number(cfg.mock_duration_days) || 30),
      overrides
    };
    state.actServerOverrides = serverOverrides;
  }

  function isActivityDraftDirty() {
    const cfg = state.activityConfig;
    if (!cfg) return false;
    if (state.actDraft.mode !== normalizeActMode(cfg.mode)) return true;
    if (!!state.actDraft.disable_checkin_popups !== !!cfg.disable_checkin_popups) return true;
    if ((Number(state.actDraft.mock_duration_days) || 30) !== (Number(cfg.mock_duration_days) || 30)) return true;
    for (const [id, ov] of Object.entries(state.actDraft.overrides || {})) {
      if ((state.actServerOverrides[id] || 'auto') !== ov) return true;
    }
    return false;
  }

  function fmtActDateShort(raw) {
    const s = String(raw || '').trim();
    if (!s) return '';
    return s.split(/\s+/)[0];
  }

  function fmtActWindow(act) {
    const open = fmtActDateShort(act.open_time);
    const close = fmtActDateShort(act.close_time);
    if (act.is_permanent || (open && !close)) {
      return {
        text: (open || '—') + ' ~ ' + t('act.winPerm'),
        title: (act.open_time || '—') + ' ~ ' + t('act.winPerm')
      };
    }
    if (open && close) {
      return {
        text: open + ' ~ ' + close,
        title: act.open_time + ' ~ ' + act.close_time
      };
    }
    if (close) {
      return { text: '~ ' + close, title: '~ ' + act.close_time };
    }
    return { text: '—', title: '' };
  }

  function getActStatusMeta(act, isBlocked) {
    const reason = String(act.effective_reason || '').toLowerCase();
    if (isBlocked || reason === 'blocked' || reason === 'blocked_broken_prefab' || reason === 'broken_prefab') {
      return { cls: 'is-blocked', text: t('act.stBlocked') };
    }
    if (act.effective_active) {
      if (reason === 'permanent') return { cls: 'is-active', text: t('act.stActivePerm') };
      if (reason === 'force_enabled' || reason === 'forced_on' || reason === 'manual_on') return { cls: 'is-active', text: t('act.stActiveForced') };
      if (reason === 'version_1_7' || reason === 'v17' || reason === 'v17_freeze' || reason === 'v17_active') return { cls: 'is-active', text: t('act.stActiveV17') };
      if (reason === 'custom' || reason === 'custom_whitelist') return { cls: 'is-active', text: t('act.stActiveCustom') };
      return { cls: 'is-active', text: t('act.stActiveWindow') };
    }
    if (reason === 'force_disabled' || reason === 'forced_off' || reason === 'manual_off') {
      return { cls: 'is-hidden', text: t('act.stHiddenForced') };
    }
    if (reason === 'custom_not_whitelisted' || reason === 'not_whitelisted' || reason === 'custom_excluded') {
      return { cls: 'is-hidden', text: t('act.stHiddenCustom') };
    }
    if (reason === 'popups_disabled' || reason === 'popup_disabled') {
      return { cls: 'is-hidden', text: t('act.stHiddenPopup') };
    }
    if (reason === 'reflow_inactive' || reason === 'reflow') {
      return { cls: 'is-hidden', text: t('act.stHiddenReflow') };
    }
    return { cls: 'is-hidden', text: t('act.stHiddenWindow') };
  }

  function syncActivityControlsFromDraft() {
    const m = state.actDraft.mode;
    $('actModeOfficial').classList.toggle('active', m === 'official');
    $('actModeV17').classList.toggle('active', m === 'version_1_7');
    $('actModeCustom').classList.toggle('active', m === 'custom');
    $('actDisablePopups').checked = !!state.actDraft.disable_checkin_popups;
    $('actMockDays').value = String(state.actDraft.mock_duration_days || 30);
    $('actDirtyBadge').style.display = isActivityDraftDirty() ? 'inline-flex' : 'none';
  }

  function renderActivityConfig() {
    syncActivityControlsFromDraft();
    const cfg = state.activityConfig;
    const tbody = $('actTableBody');
    if (!cfg) {
      tbody.innerHTML = '<tr><td colspan="5" class="muted">' + esc(t('act.loading')) + '</td></tr>';
      return;
    }

    const sum = cfg.summary || {};
    const list = Array.isArray(cfg.activities) ? cfg.activities : [];
    const blockedSet = new Set(Array.isArray(cfg.blocked_broken_prefab_ids) ? cfg.blocked_broken_prefab_ids : []);

    $('actKpiActive').textContent = String(sum.active ?? list.filter(a => a.effective_active).length);
    $('actKpiPerm').textContent = String(sum.permanent ?? list.filter(a => a.is_permanent).length);
    $('actKpiExpired').textContent = String(sum.expired ?? list.filter(a => !a.effective_active && !(a.is_broken_prefab || blockedSet.has(a.id))).length);
    $('actKpiBlocked').textContent = String(sum.blocked ?? list.filter(a => a.is_broken_prefab || blockedSet.has(a.id)).length);
    $('actServerClock').textContent = cfg.server_time_utc8 || '--';
    $('actTimeRangeCount').textContent = cfg.time_range_count !== undefined
      ? t('act.trCountFmt', { n: cfg.time_range_count })
      : '--';

    const flt = state.actFilter || 'ALL';
    const q = ($('actSearchFilter').value || '').trim().toLowerCase();
    const filtered = list
      .map((act, idx) => ({ act, idx }))
      .filter(({ act }) => {
        const isBlocked = !!act.is_broken_prefab || blockedSet.has(act.id);
        if (flt === 'ACTIVE' && !act.effective_active) return false;
        if (flt === 'HIDDEN' && (act.effective_active || isBlocked)) return false;
        if (flt === 'V17' && !act.is_v17) return false;
        if (flt === 'BLOCKED' && !isBlocked) return false;
        if (!q) return true;
        return (
          String(act.name || '').toLowerCase().includes(q) ||
          String(act.id || '').toLowerCase().includes(q) ||
          String(act.popup_panel_id || '').toLowerCase().includes(q) ||
          String(act.time_id || '').toLowerCase().includes(q)
        );
      })
      .sort((a, b) => {
        const rank = item => {
          const isBlocked = !!item.is_broken_prefab || blockedSet.has(item.id);
          if (item.effective_active) return 0;
          if (item.is_v17) return 1;
          if (isBlocked) return 2;
          return 3;
        };
        const dr = rank(a.act) - rank(b.act);
        return dr !== 0 ? dr : (a.idx - b.idx);
      })
      .map(x => x.act);

    $('actFilteredBadge').textContent = filtered.length + ' / ' + list.length;

    if (!filtered.length) {
      tbody.innerHTML = '<tr><td colspan="5" class="muted">' + esc(t('act.empty')) + '</td></tr>';
      return;
    }

    const lockTip = t('act.lockTip');
    const lockSvg = '<svg class="act-lock-ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><rect x="3" y="7.2" width="10" height="7" rx="0.5"/><path d="M5.2 7.2V5.2a2.8 2.8 0 0 1 5.6 0v2"/></svg>';

    tbody.innerHTML = filtered.map(act => {
      const isBlocked = !!act.is_broken_prefab || blockedSet.has(act.id);
      const ov = state.actDraft.overrides[act.id] || 'auto';
      const serverOv = state.actServerOverrides[act.id] || 'auto';
      const rowDirty = !isBlocked && ov !== serverOv;
      const win = fmtActWindow(act);
      const stMeta = getActStatusMeta(act, isBlocked);
      const tags = [];
      if (act.is_v17) tags.push('<span class="act-mini-tag v17">' + esc(t('act.tagV17')) + '</span>');
      if (act.popup_panel_id) tags.push('<span class="act-mini-tag popup" title="' + esc(act.popup_panel_id) + '">' + esc(t('act.tagPopup')) + '</span>');
      if (rowDirty) tags.push('<span class="act-mini-tag pending">' + esc(t('act.tagStaged')) + '</span>');

      const stagesTxt = (Number(act.stages) > 0) ? t('act.stageFmt', { n: act.stages }) : '—';

      const ovrHtml = isBlocked
        ? ('<div class="act-lock-wrap" title="' + esc(lockTip) + '">' +
            lockSvg +
            '<div class="seg-group act-ovr-seg is-locked" title="' + esc(lockTip) + '">' +
              '<button type="button" disabled>' + esc(t('act.ovrAuto')) + '</button>' +
              '<button type="button" disabled>' + esc(t('act.ovrOn')) + '</button>' +
              '<button type="button" disabled>' + esc(t('act.ovrOff')) + '</button>' +
            '</div>' +
          '</div>')
        : ('<div class="seg-group act-ovr-seg" data-act-id="' + esc(act.id) + '">' +
            '<button type="button" class="' + (ov === 'auto' ? 'active' : '') + '" data-act-ovr="auto">' + esc(t('act.ovrAuto')) + '</button>' +
            '<button type="button" class="' + (ov === 'on' ? 'active' : '') + '" data-act-ovr="on">' + esc(t('act.ovrOn')) + '</button>' +
            '<button type="button" class="' + (ov === 'off' ? 'active' : '') + '" data-act-ovr="off">' + esc(t('act.ovrOff')) + '</button>' +
          '</div>');

      return '<tr class="' + (isBlocked ? 'act-row-blocked' : '') + '">' +
        '<td>' +
          '<div class="act-name-cell">' +
            '<div class="act-name-top"><span class="act-name-zh">' + esc(act.name || act.id) + '</span>' + tags.join('') + '</div>' +
            '<span class="act-id-sub">' + esc(act.id) + '</span>' +
          '</div>' +
        '</td>' +
        '<td><span class="badge">' + esc(stagesTxt) + '</span></td>' +
        '<td class="act-win-cell" title="' + esc(win.title) + '">' + esc(win.text) + '</td>' +
        '<td><span class="act-status-pill ' + stMeta.cls + '">' + esc(stMeta.text) + '</span></td>' +
        '<td>' + ovrHtml + '</td>' +
      '</tr>';
    }).join('');
  }

  async function refreshActivityConfig(silentError = true) {
    try {
      const cfg = await api('/api/admin/activity-config');
      state.activityConfig = cfg;
      syncActivityDraftFromServer(cfg);
      renderActivityConfig();
    } catch (e) {
      if (!silentError) {
        showNotice('activityNotice', false, t('act.msgLoadFail', { msg: e.message }));
      }
    }
  }

  async function saveActivityConfig() {
    const cfg = state.activityConfig;
    const blockedSet = new Set(Array.isArray(cfg?.blocked_broken_prefab_ids) ? cfg.blocked_broken_prefab_ids : []);
    const brokenMap = {};
    for (const act of (cfg?.activities || [])) {
      if (act.is_broken_prefab || blockedSet.has(act.id)) brokenMap[act.id] = true;
    }

    const forceEnabled = [];
    const forceDisabled = [];
    for (const [id, ov] of Object.entries(state.actDraft.overrides || {})) {
      if (brokenMap[id]) continue;
      if (ov === 'on') forceEnabled.push(id);
      else if (ov === 'off') forceDisabled.push(id);
    }
    const days = Math.max(1, Math.min(3650, parseInt($('actMockDays').value, 10) || 30));
    state.actDraft.mock_duration_days = days;

    try {
      const res = await api('/api/admin/activity-config', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          mode: state.actDraft.mode,
          disable_checkin_popups: !!state.actDraft.disable_checkin_popups,
          mock_duration_days: days,
          force_enabled_ids: forceEnabled,
          force_disabled_ids: forceDisabled
        })
      });
      state.activityConfig = res;
      syncActivityDraftFromServer(res);
      renderActivityConfig();
      const activeCount = res.summary?.active ?? (res.activities || []).filter(a => a.effective_active).length;
      const pushed = res.pushed_online_count ?? 0;
      showNotice('activityNotice', true, t('act.msgSaved', { active: activeCount, pushed }));
    } catch (e) {
      showNotice('activityNotice', false, t('act.msgSaveFail', { msg: e.message }));
    }
  }

  async function reloadActivityConfigFromDisk() {
    try {
      const res = await api('/api/admin/activity-config', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: '{}'
      });
      state.activityConfig = res;
      syncActivityDraftFromServer(res);
      renderActivityConfig();
      const total = res.summary?.total ?? (res.activities || []).length;
      const activeCount = res.summary?.active ?? (res.activities || []).filter(a => a.effective_active).length;
      const pushed = res.pushed_online_count ?? 0;
      showNotice('activityNotice', true, t('act.msgReloaded', { total, active: activeCount, pushed }));
    } catch (e) {
      showNotice('activityNotice', false, t('act.msgLoadFail', { msg: e.message }));
    }
  }

  async function runGm(command) {
    const cmd = (command || '').trim();
    if (!cmd) return;
    if (!state.uid) {
      appendLog(cmd, false, t('world.errNoUid'));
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
      if (!state.uid) showNotice('boxNotice', false, t('world.errNoUid'));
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
      showNotice('boxNotice', true, t('save.msgImported', { res: JSON.stringify(res) }));
      await refreshPlayers();
    } catch (e) {
      showNotice('boxNotice', false, t('save.msgImportFail', { msg: e.message }));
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
    const actModeBtn = ev.target.closest('[data-act-mode]');
    if (actModeBtn) {
      state.actDraft.mode = normalizeActMode(actModeBtn.getAttribute('data-act-mode'));
      syncActivityControlsFromDraft();
      return;
    }
    const actFltBtn = ev.target.closest('[data-act-filter]');
    if (actFltBtn) {
      state.actFilter = actFltBtn.getAttribute('data-act-filter') || 'ALL';
      document.querySelectorAll('[data-act-filter]').forEach(b => b.classList.toggle('active', b === actFltBtn));
      renderActivityConfig();
      return;
    }
    const actOvrBtn = ev.target.closest('[data-act-ovr]');
    if (actOvrBtn && !actOvrBtn.disabled) {
      const seg = actOvrBtn.closest('[data-act-id]');
      const id = seg && seg.getAttribute('data-act-id');
      if (id) {
        state.actDraft.overrides[id] = actOvrBtn.getAttribute('data-act-ovr') || 'auto';
        renderActivityConfig();
      }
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
      await Promise.all([refreshStatus(), refreshPlayers(), refreshUnhandledPackets(), refreshActivityConfig(true)]);
    } catch (e) {
      appendLog('refresh', false, e.message);
    }
  });

  $('btnCreateUid').addEventListener('click', async () => {
    const uid = $('newUidInput').value.trim();
    if (!/^[A-Za-z0-9]{1,16}$/.test(uid)) {
      appendLog('load ' + uid, false, t('err.uidInvalid'));
      return;
    }
    try {
      await selectPlayer(uid);
      await refreshPlayers();
      $('newUidInput').value = '';
      setPlayerPopover(false);
      appendLog('load ' + uid, true, t('msg.uidLoaded', { uid }));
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
      btn.textContent = t('term.copied');
      setTimeout(() => { btn.textContent = t('term.copy'); }, 1200);
    } catch {
      btn.textContent = t('term.copy');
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
    const id = resolveCharInput($('addCharId').value);
    if (!id) return;
    runGm('char add ' + id + ' ' + ($('addCharLv').value || 1) + ' ' + ($('addCharPot').value || 0));
  });

  $('btnAddWpn').addEventListener('click', () => {
    const id = resolveWpnInput($('addWpnId').value);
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
      showNotice('boxNotice', true, t('box.msgFormatted'));
    } catch (e) {
      showNotice('boxNotice', false, t('box.msgInvalidJson', { msg: e.message }));
    }
  });

  $('btnLoadBox').addEventListener('click', async () => {
    if (!state.uid) return showNotice('boxNotice', false, t('world.errNoUid'));
    try {
      const box = await api('/api/admin/players/' + encodeURIComponent(state.uid) + '/box');
      $('boxJsonEditor').value = JSON.stringify(box, null, 2);
      syncBoxEditorState();
      showNotice('boxNotice', true, t('box.msgExported', { uid: state.uid }));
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
    showNotice('boxNotice', true, t('box.msgExampleLoaded'));
  });

  $('btnImportBox').addEventListener('click', async () => {
    if (!state.uid) return showNotice('boxNotice', false, t('world.errNoUid'));
    let payload;
    try {
      payload = JSON.parse($('boxJsonEditor').value);
    } catch (e) {
      return showNotice('boxNotice', false, t('box.msgInvalidJson', { msg: e.message }));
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
    if (!state.uid) return showNotice('boxNotice', false, t('world.errNoUid'));
    window.location.href = '/api/admin/players/' + encodeURIComponent(state.uid) + '/export';
  });

  $('btnUploadSave').addEventListener('click', ev => {
    ev.stopPropagation();
    if (!state.uid) return showNotice('boxNotice', false, t('world.errNoUid'));
    $('uploadSaveFile').click();
  });

  const dropzone = $('saveDropzone');
  dropzone.addEventListener('click', () => {
    if (!state.uid) return showNotice('boxNotice', false, t('world.errNoUid'));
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
      showNotice('gachaNotice', true, t('gacha.msgSaved', { en: res.enabled, ua: res.unlock_all_chars, pools: res.pool_count }));
      await refreshStatus();
    } catch (e) {
      showNotice('gachaNotice', false, e.message);
    }
  });

  $('btnReloadGachaDisk').addEventListener('click', async () => {
    try {
      const res = await api('/api/admin/gacha-config', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
      showNotice('gachaNotice', true, t('gacha.msgReloaded', { pools: res.pool_count }));
      await refreshStatus();
    } catch (e) {
      showNotice('gachaNotice', false, e.message);
    }
  });

  // Tab 5 Activity Schedule Controls
  $('actDisablePopups').addEventListener('change', () => {
    state.actDraft.disable_checkin_popups = $('actDisablePopups').checked;
    syncActivityControlsFromDraft();
  });
  $('actMockDays').addEventListener('input', () => {
    state.actDraft.mock_duration_days = Math.max(1, parseInt($('actMockDays').value, 10) || 30);
    syncActivityControlsFromDraft();
  });
  $('actSearchFilter').addEventListener('input', () => renderActivityConfig());
  $('btnSaveActivityConfig').addEventListener('click', saveActivityConfig);
  $('btnReloadActivityDisk').addEventListener('click', reloadActivityConfigFromDisk);

  $('btnSendMail').addEventListener('click', sendCustomMail);
  $('btnRefreshUnhandled').addEventListener('click', refreshUnhandledPackets);
  $('btnClearUnhandled').addEventListener('click', clearUnhandledPackets);

  // Synchronous initial language & theme sync (zero paint flash)
  applyI18n();

  // Boot
  (async () => {
    try {
      await Promise.all([refreshStatus(), loadBaseCatalog(), refreshActivityConfig(true)]);
      await Promise.all([refreshPlayers(), searchWorldEntities(), refreshUnhandledPackets()]);
      appendLog('init', true, t('term.bootOk'));
    } catch (e) {
      appendLog('init', false, t('term.bootErr', { msg: e.message }));
    }
  })();
})();
</script>
</body>
</html>
"""";
}
