// KochiDesk settings, Sumi layer (after the Ryoku Hub): the desktop's palette, a rail with the 机 mark, search over every
// setting (Ctrl K), and a pending-changes panel that shows each change as "was → now" before it is saved.
// It only adds to settings.html: every control, save and revert path there stays as it is.
(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const el = (tag, cls, ...kids) => { const e = document.createElement(tag); if (cls) e.className = cls; for (const k of kids) if (k != null) e.append(k); return e; };
  const root = document.documentElement;
  root.classList.add('sumi');

  // ---- the palette: the same roles the phone uses (state.theme), re-read every few seconds so a wallpaper change shows
  const rgb = (hex) => { const m = /^#?([0-9a-f]{6})$/i.exec(hex || ''); if (!m) return null; const n = parseInt(m[1], 16); return `${n >> 16 & 255}, ${n >> 8 & 255}, ${n & 255}`; };
  let rev = '';
  const applyTheme = (t) => {
    if (!t || t.rev === rev) return;
    rev = t.rev;
    const map = { paper: t.paper, lift: t.paperLift, high: t.paperHigh, ink: t.ink, 'ink-dim': t.inkDim, accent: t.accent, 'on-accent': t.onAccent, alert: t.alert, ok: t.ok };
    for (const [k, v] of Object.entries(map)) { const c = rgb(v); if (c) root.style.setProperty(`--${k}-rgb`, c); }
    root.toggleAttribute('data-light', t.dark === false);
  };
  const pollTheme = async () => { try { const s = await (await fetch('/api/state')).json(); applyTheme(s.theme); } catch (_) { } };
  pollTheme(); setInterval(pollTheme, 4000);

  const ready = (fn) => (document.readyState === 'loading' ? document.addEventListener('DOMContentLoaded', fn) : fn());
  ready(() => {
    // ---- the rail: the mark, grouped links, the phone's status at the foot
    const nav = $('nav');
    if (nav) {
      const mark = el('a', 'sm-brand');
      mark.href = '#'; mark.addEventListener('click', (e) => e.preventDefault());
      const img = new Image(); img.src = '/panel/brand-mark.svg'; img.alt = ''; img.width = img.height = 28;
      mark.append(img, el('span', 'sm-brand-name', 'KochiDesk'));
      const ver = $('ver'); if (ver) mark.append(ver);
      nav.prepend(mark);
      const group = (label, before) => { const g = el('span', 'sm-group', label); before ? nav.insertBefore(g, before) : nav.append(g); };
      const link = (h) => nav.querySelector(`a[href="${h}"]:not(.sm-brand)`);
      group('// Panel', link('#pages'));
      group('// System', link('#general'));
      const status = el('div', 'sm-status');
      const phone = $('phone'); if (phone) status.append(phone);
      nav.append(status);
    }

    // ---- search: every card of every section, by its text; Ctrl K / "/" focuses, Esc clears
    const hdr = $('hdr');
    const box = el('label', 'sm-search');
    const input = el('input');
    input.type = 'search'; input.placeholder = 'Search settings'; input.setAttribute('aria-label', 'Search settings');
    box.append(input, el('kbd', '', 'Ctrl K'));
    hdr?.insertBefore(box, hdr.querySelector('.spacer'));
    const empty = el('p', 'sm-empty', 'Nothing matches.');
    empty.hidden = true;
    document.querySelector('main')?.prepend(empty);
    const run = () => {
      const q = input.value.trim().toLowerCase();
      document.body.classList.toggle('sm-searching', !!q);
      let hits = 0;
      for (const card of document.querySelectorAll('main section .card')) {
        const hit = !q || card.textContent.toLowerCase().includes(q)
          || [...card.querySelectorAll('input,select,textarea')].some((f) => (f.value || '').toString().toLowerCase().includes(q));
        card.classList.toggle('sm-miss', !hit);
        if (hit && q) hits++;
      }
      empty.hidden = !q || hits > 0;
    };
    input.addEventListener('input', run);
    input.addEventListener('keydown', (e) => { if (e.key === 'Escape') { input.value = ''; run(); input.blur(); } });
    document.addEventListener('keydown', (e) => {
      const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName || '');
      if ((e.key === 'k' && (e.ctrlKey || e.metaKey)) || (e.key === '/' && !typing)) { e.preventDefault(); input.focus(); input.select(); }
    });

    // ---- pending changes: each changed setting as "was → now", with Save and Revert
    const aside = el('aside', 'sm-diff');
    aside.setAttribute('aria-live', 'polite');
    const head = el('span', 'sm-diff-head');
    const list = el('div', 'sm-diff-list');
    const saveB = el('button', 'sm-btn primary', 'Save'); saveB.type = 'button';
    const revB = el('button', 'sm-btn', 'Revert'); revB.type = 'button';
    saveB.onclick = () => $('save')?.click();
    revB.onclick = () => $('revert')?.click();
    aside.append(head, list, el('div', 'sm-diff-actions', saveB, revB));
    aside.hidden = true;
    document.body.append(aside);

    const short = (v) => {
      if (v === undefined) return '—';
      const s = typeof v === 'string' ? v : JSON.stringify(v);
      return s.length > 42 ? s.slice(0, 40) + '…' : s;
    };
    const diff = (a, b, path, out) => {
      if (out.length > 60) return;
      const obj = (x) => x && typeof x === 'object' && !Array.isArray(x);
      if (obj(a) && obj(b)) {
        for (const k of new Set([...Object.keys(a), ...Object.keys(b)])) diff(a[k], b[k], path ? `${path}.${k}` : k, out);
        return;
      }
      if (JSON.stringify(a) === JSON.stringify(b)) return;
      if (Array.isArray(a) || Array.isArray(b)) {
        const n = (x) => (Array.isArray(x) ? x.length : 0);
        out.push([path, `${n(a)} items`, n(a) === n(b) ? 'edited' : `${n(b)} items`]);
        return;
      }
      out.push([path, short(a), short(b)]);
    };
    globalThis.kdSumi = {
      changed(cfg, savedJson) {
        let before = {};
        try { before = JSON.parse(savedJson || '{}'); } catch (_) { }
        const out = [];
        diff(before, cfg, '', out);
        aside.hidden = out.length === 0;
        head.textContent = `// Pending write · ${out.length}`;
        list.replaceChildren(...out.slice(0, 8).map(([p, was, now]) =>
          el('div', 'sm-diff-row', el('div', 'sm-diff-path', p), el('div', 'sm-diff-val', el('s', '', was), ' → ', el('b', '', now)))));
        if (out.length > 8) list.append(el('div', 'sm-diff-more', `+ ${out.length - 8} more`));
      },
    };
  });
})();
