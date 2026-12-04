// Desk Control, after the Sumi mockup: a Fraunces "Control" header, an audio panel (output volume, microphone, the
// Bluetooth devices) on the left and a 4 × 2 grid of quick-setting tiles on the right. The agent (DeskControl.cs) reads
// and sets them through the desktop's own tools; a tile whose tool is missing is not shown.
import { api, D, h, haptic, toast } from '../main.js';
import { W } from '../registry.js';

const TILES = [
  ['wifi', 'Wi-Fi'], ['bluetooth', 'Bluetooth'], ['night', 'Night light'], ['awake', 'Keep awake'],
  ['dnd', 'Do not disturb'], ['perf', 'Performance'], ['shot', 'Screenshot'], ['record', 'Record'],
];
const DETAIL = { awake: 'idle inhibit', dnd: 'notifications', perf: 'power profile' };

W.desk = {
  needs: ['tick', 'state'],
  create(box) {
    box.classList.add('desk');
    const head = h('header', 'desk-head', h('h2', 'desk-title', 'Control'), h('span', 'desk-k', '// Quick settings · tap to toggle'));
    const audio = h('section', 'desk-audio');
    const tiles = h('div', 'desk-tiles');
    box.append(head, h('div', 'desk-body', audio, tiles));

    // audio panel: built once, values update in place so a drag is never interrupted
    const outName = h('div', 'desk-line');
    const vol = h('input', 'desk-range'); vol.type = 'range'; vol.min = 0; vol.max = 100;
    const big = h('div', 'desk-big', h('b', null, '—'), h('small', null, '%'));
    const micName = h('div', 'desk-line');
    const mic = h('input', 'desk-range'); mic.type = 'range'; mic.min = 0; mic.max = 100;
    const btHead = h('div', 'desk-k desk-sub', '// Bluetooth');
    const bt = h('div', 'desk-bt');
    audio.append(h('div', 'desk-k', '// Audio'), outName, vol, big, micName, mic, btHead, bt);
    let volTimer = 0, micTimer = 0, volHold = null, alive = true, busy = false, last = 0, sig = '', data = null;

    const act = async (action, value, quiet) => {
      if (!quiet) haptic();
      busy = true;
      try {
        data = await api(`/desk/${action}?value=${encodeURIComponent(value)}`, 'POST', 12000);
        render(true);
        if (action === 'shot') toast('Screenshot saved to Pictures/KochiDesk');
      } catch (e) { toast(e.status === 409 ? 'That did not go through' : 'The computer did not answer'); }
      finally { busy = false; last = Date.now(); }
    };
    vol.addEventListener('input', () => {
      big.firstChild.textContent = vol.value;
      clearTimeout(volTimer);
      volTimer = setTimeout(() => { volHold = { level: Number(vol.value), until: Date.now() + 4000 }; api('/volume?level=' + vol.value, 'POST').catch(() => {}); }, 120);
    });
    mic.addEventListener('input', () => { clearTimeout(micTimer); micTimer = setTimeout(() => act('mic', mic.value, true), 160); });

    const stateOf = (key) => {
      if (key === 'perf') return data.powers?.includes('performance') ? { supported: true, on: data.power === 'performance' } : null;
      return data[key];
    };
    const tile = (key, label, t) => {
      const b = h('button', 'desk-tile' + (t.on ? ' on' : ''));
      b.type = 'button';
      b.setAttribute('aria-pressed', String(!!t.on));
      b.append(h('span', 'desk-k desk-state', key === 'shot' ? 'Tap' : t.on ? 'On' : 'Off'), h('span', 'desk-name', label),
        h('span', 'desk-d', t.detail || DETAIL[key] || ''));
      b.addEventListener('click', () => {
        if (key === 'shot') return act('shot', 'on');
        b.classList.toggle('on');
        if (key === 'perf') return act('power', t.on ? (data.powers.includes('balanced') ? 'balanced' : data.powers[0]) : 'performance');
        act(key, t.on ? 'off' : 'on');
      });
      return b;
    };

    const render = (force) => {
      const a = D.state?.audio;
      if (volHold && a && (Date.now() > volHold.until || a.volume === volHold.level)) volHold = null;
      if (a && document.activeElement !== vol && !volHold) { vol.value = a.volume; big.firstChild.textContent = a.volume; }
      vol.disabled = !a || a.canControl === false;
      if (!data) return;
      const key = JSON.stringify(data, (k, v) => (k === 'at' ? undefined : v));
      if (!force && key === sig) return;
      sig = key;
      const s = data.sound;
      outName.textContent = 'Output · ' + (s?.output || 'Default');
      micName.textContent = 'Microphone · ' + (s?.input || 'Default');
      mic.hidden = micName.hidden = s?.mic == null;
      if (s?.mic != null && document.activeElement !== mic) mic.value = s.mic;
      tiles.replaceChildren(...TILES.map(([k, l]) => [k, l, stateOf(k)]).filter(([, , t]) => t?.supported).map(([k, l, t]) => tile(k, l, t)));
      const devs = data.bluetooth?.on ? data.devices || [] : [];
      btHead.hidden = bt.hidden = !devs.length;
      bt.replaceChildren(...devs.map((d) => {
        const row = h('button', 'desk-bt-row' + (d.connected ? ' on' : ''), h('span', null, d.name),
          h('span', 'desk-k', d.connected ? (d.battery != null ? `${d.battery}%` : 'Connected') : 'Connect'));
        row.type = 'button';
        row.addEventListener('click', () => { row.classList.add('wait'); act(d.connected ? 'bt-disconnect' : 'bt-connect', d.mac); });
        return row;
      }));
    };

    return {
      async update() {
        render(false);
        if (!alive || busy || Date.now() - last < 4000) return;
        busy = true;
        try { data = await api('/desk', 'GET', 8000); if (alive) render(false); }
        catch (_) { /* the next tick tries again */ }
        finally { busy = false; last = Date.now(); }
      },
      destroy() { alive = false; clearTimeout(volTimer); clearTimeout(micTimer); },
    };
  },
};
