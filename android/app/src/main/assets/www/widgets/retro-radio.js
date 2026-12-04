// Radio, retro view (option view: "retro"): a tuning dial with the stations along the scale, a needle that glides to
// the tuned one, and a rotating knob. Turn the knob to tune (snaps to a station; while playing it switches over), tap
// it to play or stop. Drawn with the Sumi tokens, so it follows the current theme.
import { h, haptic, store, toast } from '../main.js';
import { deckCommand, deckState } from './controls.js';

const SWEEP = 270; // the knob's travel in degrees, -135 … +135
const LO = 87.5, HI = 108; // the FM band the dial is printed with
// real FM frequencies for stations whose name does not carry one (Bangladesh); a station with neither gets a free
// spot on the band, so every station sits somewhere on the dial and the knob still moves in frequency order
const KNOWN = { 'radio foorti': 88.0, 'radio amar': 88.4, 'bangladesh betar': 88.8, 'abc radio': 89.2, 'radio today': 89.6,
  'dhaka fm': 90.4, 'peoples radio': 91.6, 'radio shadhin': 92.4, 'radio bhumi': 92.8, 'radio din raat': 93.6, 'jago fm': 94.4,
  'capital fm': 94.8, 'spice fm': 96.4, 'colours fm': 101.6 };
const pct = (f) => 4 + (92 * (f - LO)) / (HI - LO);
function withFreqs(list) {
  const taken = [];
  const known = list.map((it) => {
    const m = /\b(8[7-9]|9\d|10[0-8])[.,](\d)\b/.exec(it.name);
    const k = Object.keys(KNOWN).find((n) => it.name.toLowerCase().startsWith(n));
    const f = m ? +`${m[1]}.${m[2]}` : k ? KNOWN[k] : null;
    if (f != null) taken.push(f);
    return f;
  });
  // the rest: spread over the band's free stretches, on the 0.2 MHz grid, away from the stations already placed
  const free = known.filter((f) => f == null).length;
  let slot = 0;
  return list.map((it, n) => {
    let f = known[n];
    if (f == null) {
      f = Math.round((LO + 0.6 + ((HI - LO - 1.2) * (slot++ + 0.5)) / Math.max(1, free)) * 5) / 5;
      while (taken.some((t) => Math.abs(t - f) < 0.15)) f = Math.round((f + 0.2) * 5) / 5;
      taken.push(f);
    }
    return { ...it, freq: f };
  }).sort((a, b) => a.freq - b.freq);
}

export function retroRadio(box, o) {
  box.classList.add('rr');
  const lamp = h('i', 'rr-lamp');
  const head = h('div', 'rr-head', h('span', 'rr-k', '// Radio' + (o.title ? ' · ' + o.title : '')), h('span', 'rr-air', lamp, h('span', 'rr-k', 'On air')));
  const scale = h('div', 'rr-scale');
  const needle = h('i', 'rr-needle');
  const dial = h('div', 'rr-dial', scale, needle);
  const name = h('div', 'rr-name', '—');
  const sub = h('div', 'rr-k rr-sub', '');
  const freqEl = h('b', null, '—');
  const freq = h('div', 'rr-freq', freqEl, h('small', null, 'MHz'));
  const grip = h('div', 'rr-grip', h('i', 'rr-dot'));
  const knob = h('button', 'rr-knob', grip);
  knob.type = 'button';
  knob.setAttribute('aria-label', 'Tuning knob: turn to tune, tap to play or stop');
  const hint = h('div', 'rr-k rr-hint', 'Turn · tap');
  box.append(head, dial, h('div', 'rr-body', h('div', 'rr-info', freq, name, sub), h('div', 'rr-knob-box', knob, hint)));

  const key = 'rr-tuned-' + (o.title || 'radio');
  let items = [], tuned = store.get(key, ''), playing = '', busy = false, sig = '';

  const index = () => Math.max(0, items.findIndex((i) => i.id === tuned));
  const angleOf = (i) => (items.length < 2 ? 0 : -SWEEP / 2 + (SWEEP * i) / (items.length - 1));
  const place = (deg) => { grip.style.transform = `rotate(${deg}deg)`; };
  const show = () => {
    const i = index(), it = items[i];
    name.textContent = it?.name || '—';
    freqEl.textContent = it ? it.freq.toFixed(1) : '—';
    sub.textContent = items.length ? `FM · CH ${String(i + 1).padStart(2, '0')} / ${String(items.length).padStart(2, '0')}` : '';
    const on = !!playing && playing === it?.id;
    box.classList.toggle('on', on);
    needle.style.left = it ? pct(it.freq) + '%' : '50%';
    // a crowded dial names only the tuned station; the rest stay as marks you can still tap
    for (const [n, el] of [...scale.querySelectorAll('.rr-st')].entries()) el.classList.toggle('at', n === i);
    place(angleOf(i));
  };

  const send = async (id) => {
    if (busy) return;
    busy = true;
    try { await deckCommand('action', { id, op: 'toggle' }); render(await deckState(true)); }
    catch (e) { toast(e.message || 'The radio did not answer'); }
    finally { busy = false; }
  };
  const tune = (i, fromDrag) => {
    const it = items[i];
    if (!it || it.id === tuned) return show();
    tuned = it.id; store.set(key, tuned); haptic(); show();
    if (playing && fromDrag) send(it.id); // switching over while on air
  };

  // knob: drag to turn (snaps to the nearest station), tap to play/stop
  let drag = null;
  knob.addEventListener('pointerdown', (e) => {
    const r = knob.getBoundingClientRect();
    drag = { cx: r.left + r.width / 2, cy: r.top + r.height / 2, moved: false, start: Math.atan2(e.clientY - r.top - r.height / 2, e.clientX - r.left - r.width / 2), base: angleOf(index()) };
    knob.setPointerCapture(e.pointerId);
    grip.style.transition = 'none';
  });
  knob.addEventListener('pointermove', (e) => {
    if (!drag) return;
    let d = (Math.atan2(e.clientY - drag.cy, e.clientX - drag.cx) - drag.start) * 180 / Math.PI;
    if (d > 180) d -= 360; if (d < -180) d += 360;
    if (Math.abs(d) > 6) drag.moved = true;
    if (!drag.moved) return;
    const deg = Math.max(-SWEEP / 2, Math.min(SWEEP / 2, drag.base + d));
    place(deg);
    if (items.length > 1) {
      const i = Math.round(((deg + SWEEP / 2) / SWEEP) * (items.length - 1));
      if (items[i] && items[i].id !== tuned) { tuned = items[i].id; haptic(); name.textContent = items[i].name; }
    }
  });
  const end = () => {
    if (!drag) return;
    const moved = drag.moved;
    drag = null;
    grip.style.transition = '';
    if (moved) { store.set(key, tuned); show(); if (playing) send(tuned); }
    else if (items[index()]) { haptic(); send(items[index()].id); }
  };
  knob.addEventListener('pointerup', end);
  knob.addEventListener('pointercancel', end);

  const render = (data) => {
    const list = (data.actions || []).filter((i) => i.kind === 'radio');
    items = withFreqs(o.ids?.length ? o.ids.map((id) => list.find((i) => i.id === id)).filter(Boolean) : list);
    playing = items.find((i) => i.state === 'Playing')?.id || '';
    if (playing && !drag) tuned = playing;
    if (!items.some((i) => i.id === tuned)) tuned = items[0]?.id || '';
    const s = items.map((i) => i.id + i.name).join('|');
    if (s !== sig) {
      sig = s;
      // the printed band: MHz numerals every 4, then one mark per station at its frequency (tap one to tune it)
      const nums = [88, 92, 96, 100, 104, 108].map((f) => { const e = h('span', 'rr-num', String(f)); e.style.left = pct(f) + '%'; return e; });
      scale.replaceChildren(...nums, ...items.map((it, n) => {
        const b = h('button', 'rr-st');
        b.type = 'button';
        b.title = `${it.freq.toFixed(1)} · ${it.name}`;
        b.setAttribute('aria-label', b.title);
        b.style.left = pct(it.freq) + '%';
        b.onclick = () => tune(n, true);
        return b;
      }));
    }
    if (!drag) show();
  };
  return render;
}
