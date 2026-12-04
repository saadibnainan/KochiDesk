// Radio, retro view (option view: "retro"): a tuning dial with the stations along the scale, a needle that glides to
// the tuned one, and a rotating knob. Turn the knob to tune (snaps to a station; while playing it switches over), tap
// it to play or stop. Drawn with the Sumi tokens, so it follows the current theme.
import { h, haptic, store, toast } from '../main.js';
import { deckCommand, deckState } from './controls.js';

const SWEEP = 270; // the knob's travel in degrees, -135 … +135

export function retroRadio(box, o) {
  box.classList.add('rr');
  const lamp = h('i', 'rr-lamp');
  const head = h('div', 'rr-head', h('span', 'rr-k', '// Radio' + (o.title ? ' · ' + o.title : '')), h('span', 'rr-air', lamp, h('span', 'rr-k', 'On air')));
  const scale = h('div', 'rr-scale');
  const needle = h('i', 'rr-needle');
  const dial = h('div', 'rr-dial', scale, needle);
  const name = h('div', 'rr-name', '—');
  const sub = h('div', 'rr-k rr-sub', '');
  const grip = h('div', 'rr-grip', h('i', 'rr-dot'));
  const knob = h('button', 'rr-knob', grip);
  knob.type = 'button';
  knob.setAttribute('aria-label', 'Tuning knob: turn to tune, tap to play or stop');
  const hint = h('div', 'rr-k rr-hint', 'Turn · tap');
  box.append(head, dial, h('div', 'rr-body', h('div', 'rr-info', name, sub), h('div', 'rr-knob-box', knob, hint)));

  const key = 'rr-tuned-' + (o.title || 'radio');
  let items = [], tuned = store.get(key, ''), playing = '', busy = false, sig = '';

  const index = () => Math.max(0, items.findIndex((i) => i.id === tuned));
  const angleOf = (i) => (items.length < 2 ? 0 : -SWEEP / 2 + (SWEEP * i) / (items.length - 1));
  const place = (deg) => { grip.style.transform = `rotate(${deg}deg)`; };
  const show = () => {
    const i = index(), it = items[i];
    name.textContent = it?.name || '—';
    sub.textContent = items.length ? `CH ${String(i + 1).padStart(2, '0')} / ${String(items.length).padStart(2, '0')}` : '';
    const on = !!playing && playing === it?.id;
    box.classList.toggle('on', on);
    needle.style.left = items.length < 2 ? '50%' : `${12 + (76 * i) / (items.length - 1)}%`;
    // a crowded dial names only the tuned station and its neighbours; the rest stay as marks you can still tap
    const crowded = items.length > 6;
    for (const [n, el] of [...scale.children].entries()) { el.classList.toggle('at', n === i); el.classList.toggle('far', crowded && Math.abs(n - i) > 1); }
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
    items = o.ids?.length ? o.ids.map((id) => list.find((i) => i.id === id)).filter(Boolean) : list;
    playing = items.find((i) => i.state === 'Playing')?.id || '';
    if (playing && !drag) tuned = playing;
    if (!items.some((i) => i.id === tuned)) tuned = items[0]?.id || '';
    const s = items.map((i) => i.id + i.name).join('|');
    if (s !== sig) {
      sig = s;
      scale.replaceChildren(...items.map((it, n) => {
        const b = h('button', 'rr-st', it.name);
        b.type = 'button';
        b.style.left = items.length < 2 ? '50%' : `${12 + (76 * n) / (items.length - 1)}%`;
        b.onclick = () => tune(n, true);
        return b;
      }));
    }
    if (!drag) show();
  };
  return render;
}
