// AI usage, retro: one analog VU meter per limit (5-hour session, weekly …). A cream-ink scale from 0 to 100 with a
// red zone past 80, a needle that swings to the used percentage, the reset time under it. Sumi tokens, so it follows
// the theme. Same data as the Quotas widget (D.quotas).
import { D, fmtReset, h, quotaProviders, quotaText } from '../main.js';
import { W } from '../registry.js';

const NS = 'http://www.w3.org/2000/svg';
const svg = (tag, attrs) => { const e = document.createElementNS(NS, tag); for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v); return e; };
const A0 = -50, A1 = 50; // the needle's sweep in degrees
const ang = (p) => A0 + ((A1 - A0) * Math.max(0, Math.min(100, p))) / 100;
const pt = (deg, r) => { const a = ((deg - 90) * Math.PI) / 180; return [100 + r * Math.cos(a), 110 + r * Math.sin(a)]; };

function face() {
  const s = svg('svg', { viewBox: '6 14 188 104', class: 'vu-face' });
  const arc = (p0, p1, r, cls) => { const [x0, y0] = pt(ang(p0), r), [x1, y1] = pt(ang(p1), r); s.append(svg('path', { d: `M${x0} ${y0} A${r} ${r} 0 0 1 ${x1} ${y1}`, class: cls })); };
  arc(0, 80, 86, 'vu-arc'); arc(80, 100, 86, 'vu-arc vu-red');
  for (let p = 0; p <= 100; p += 5) {
    const major = p % 20 === 0, [x0, y0] = pt(ang(p), 86), [x1, y1] = pt(ang(p), major ? 74 : 79);
    s.append(svg('line', { x1: x0, y1: y0, x2: x1, y2: y1, class: 'vu-tick' + (p >= 80 ? ' vu-red' : '') }));
    if (major) { const [tx, ty] = pt(ang(p), 64); const t = svg('text', { x: tx, y: ty + 3, class: 'vu-num' + (p >= 80 ? ' vu-red' : '') }); t.textContent = p; s.append(t); }
  }
  const vu = svg('text', { x: 100, y: 92, class: 'vu-mark' }); vu.textContent = 'VU'; s.append(vu);
  const needle = svg('g', { class: 'vu-needle' });
  needle.append(svg('line', { x1: 100, y1: 110, x2: 100, y2: 22 }), svg('circle', { cx: 100, cy: 110, r: 5 }));
  s.append(needle);
  return { s, needle };
}

W['quota-vu'] = {
  needs: ['quotas', 'tick'],
  create(box, { o }) {
    box.classList.add('vu');
    const head = h('div', 'vu-head');
    const meters = h('div', 'vu-meters');
    box.append(head, meters);
    const cells = new Map();
    let sig = '';
    return {
      update() {
        const list = quotaProviders().filter((p) => !o.providers?.length || o.providers.includes(p.id)).filter((p) => p.limits?.length);
        const lim = list.flatMap((p) => p.limits.map((l, i) => ({ key: p.id + i, p, l })));
        const s = lim.map((x) => x.key).join('|');
        if (s !== sig) {
          sig = s; cells.clear();
          meters.replaceChildren(...lim.map(({ key }) => {
            const { s: dial, needle } = face();
            const pct = h('b', 'vu-pct'), label = h('span', 'vu-k'), reset = h('span', 'vu-reset');
            const el = h('div', 'vu-cell', h('div', 'vu-glass', dial), h('div', 'vu-read', label, pct), reset);
            cells.set(key, { el, needle, pct, label, reset });
            return el;
          }));
        }
        const p0 = list[0];
        head.replaceChildren(h('span', 'vu-k', '// AI usage' + (p0 ? ' · ' + p0.name + (p0.plan ? ' ' + p0.plan : '') : '')),
          h('span', 'vu-k', p0?.updatedAt ? new Date(p0.updatedAt).toTimeString().slice(0, 5) : ''));
        if (!lim.length) { meters.replaceChildren(h('div', 'vu-k', D.quotas ? 'No usage limits reported' : 'Waiting for usage…')); sig = ''; return; }
        for (const { key, l } of lim) {
          const c = cells.get(key); if (!c) continue;
          c.needle.style.transform = `rotate(${ang(l.percent)}deg)`;
          c.el.classList.toggle('hot', l.percent >= 80);
          c.pct.textContent = Math.round(l.percent) + '%';
          c.label.textContent = quotaText(l.label);
          c.reset.textContent = l.resetsAt ? fmtReset(l.resetsAt) : '';
        }
      },
    };
  },
};
