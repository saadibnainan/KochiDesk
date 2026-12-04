// Command palette: opened from the page rail (or Ctrl/Cmd K), it fuzzy-searches the panel's pages and the computer's
// applications (AppCatalog through /api/apps) and runs the first match. A page is a goto; an app opens through the
// existing launch endpoint (POST /api/apps/open, by id only). Escape or a tap outside closes it.
import { $, api, gotoPageRef, h, haptic, icon, pages, toast } from './main.js';

const MAX = 9;
const STALE_MS = 60_000;
let items = [], sel = 0, open = false, apps = null, appsCanOpen = false, appsAt = 0, appsBusy = false;

/** Fuzzy match: every character of the needle in order, with a bonus for word starts and unbroken runs (-1: no match). */
export function fuzzyScore(needle, text) {
  const q = needle.trim().toLowerCase();
  if (!q) return 0;
  const hay = text.toLowerCase();
  let i = 0, score = 0, run = 0;
  for (let j = 0; j < hay.length && i < q.length; j++) {
    if (hay[j] === q[i]) {
      score += 1 + run * 2 + (j === 0 || /[\s\-_./·]/.test(hay[j - 1]) ? 6 : 0);
      i++; run++;
    } else run = 0;
  }
  if (i < q.length) return -1;
  return score - Math.min(20, hay.length / 12);
}

const pageItems = () => pages.map((p, i) => ({
  kind: 'page', name: p.title || `${i + 1}`, sub: p.id, text: `${p.title || ''} ${p.id || ''}`,
  run: () => gotoPageRef(p.id),
}));

const appItems = () => (apps || []).map((a) => ({
  kind: 'app', name: a.name, sub: appsCanOpen ? 'Desktop app' : 'Add an All apps widget', text: a.name,
  run: () => openApp(a),
}));

async function openApp(a) {
  if (!appsCanOpen) { toast('Add an All apps widget to a page to open apps from the phone'); return; }
  try { await api(`/apps/open?id=${encodeURIComponent(a.id)}`, 'POST', 12000); haptic(); }
  catch (_) { toast(`${a.name} did not open`); }
}

async function loadApps() {
  if (appsBusy || Date.now() - appsAt < STALE_MS) return;
  appsBusy = true;
  try {
    const r = await api('/apps', 'GET', 6000);
    apps = r?.supported ? r.apps || [] : [];
    appsCanOpen = r?.supported === true && r?.canOpen === true;
    appsAt = Date.now();
    if (open) render();
  } catch (_) { apps = apps || []; if (open) render(); } // no catalog: pages alone
  finally { appsBusy = false; }
}

function matches(query) {
  // an empty query lists the pages in their own order, then the apps
  if (!query.trim()) return [...pageItems(), ...appItems()].slice(0, MAX);
  return [...pageItems(), ...appItems()]
    .map((it) => ({ it, score: fuzzyScore(query, `${it.name} ${it.sub || ''} ${it.text || ''}`) }))
    .filter((x) => x.score >= 0)
    .map((x) => ({ ...x, rank: x.score + (x.it.kind === 'page' ? 3 : 0) }))
    .sort((a, b) => b.rank - a.rank || a.it.name.localeCompare(b.it.name))
    .slice(0, MAX)
    .map((x) => x.it);
}

function render() {
  const list = $('palList');
  if (!list) return;
  items = matches($('palInput')?.value || '');
  if (sel >= items.length) sel = Math.max(0, items.length - 1);
  if (!items.length) {
    list.replaceChildren(h('div', 'pal-empty', apps === null ? 'Searching…' : 'No match'));
    return;
  }
  list.replaceChildren(...items.map((it, i) => {
    const b = h('button', 'pal-row' + (i === sel ? ' on' : ''));
    b.type = 'button';
    b.setAttribute('role', 'option');
    b.setAttribute('aria-selected', String(i === sel));
    b.append(h('span', 'pal-k', it.kind === 'page' ? 'Page' : 'App'), h('span', 'pal-n', it.name),
      h('span', 'pal-s', it.sub || ''), icon('chevron-right', 'pal-go'));
    b.addEventListener('click', () => run(i));
    return b;
  }));
  list.querySelector('.pal-row.on')?.scrollIntoView({ block: 'nearest' });
}

function run(i) {
  const it = items[i];
  if (!it) return;
  closePalette();
  try { it.run(); } catch (_) {}
}

export const paletteOpen = () => open;

export function openPalette() {
  const box = $('palette');
  if (!box || open) return;
  open = true;
  box.hidden = false;
  sel = 0;
  const input = $('palInput');
  if (input) { input.value = ''; setTimeout(() => { try { input.focus(); } catch (_) {} }, 40); }
  render();
  loadApps();
}

export function closePalette() {
  const box = $('palette');
  if (!box || !open) return;
  open = false;
  box.hidden = true;
  items = [];
  try { $('palInput')?.blur(); } catch (_) {}
}

export function initPalette() {
  const input = $('palInput');
  if (!input) return;
  input.addEventListener('input', () => { sel = 0; render(); });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closePalette(); }
    else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!items.length) return;
      sel = (sel + (e.key === 'ArrowDown' ? 1 : items.length - 1)) % items.length;
      render();
    } else if (e.key === 'Enter') { e.preventDefault(); run(sel); }
    else if (e.key === 'Tab') e.preventDefault();
  });
  $('palClose')?.addEventListener('click', () => closePalette());
  $('palette')?.addEventListener('pointerdown', (e) => { if (e.target === $('palette')) closePalette(); });
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.key === 'k' || e.key === 'K')) {
      e.preventDefault();
      if (open) closePalette(); else openPalette();
    }
  });
}

