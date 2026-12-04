// Desk Control: the computer's quick settings as Sumi cells (after the Ryoku Hub's value cells): Bluetooth with its
// devices, Wi-Fi, night light, do not disturb, keep awake and the power profile. The agent (DeskControl.cs) reads and
// sets them through the desktop's own tools; a tile whose tool is missing is not shown.
import { api, h, haptic, icon, toast } from '../main.js';
import { W } from '../registry.js';

const ICON = { bluetooth: 'bluetooth', wifi: 'wifi', night: 'moon', dnd: 'bell-off', awake: 'coffee' };
const LABEL = { bluetooth: 'Bluetooth', wifi: 'Wi-Fi', night: 'Night light', dnd: 'Do not disturb', awake: 'Keep awake' };
const POWER = { 'power-saver': 'Saver', balanced: 'Balanced', performance: 'Performance' };
const devIcon = (i) => (/headset|headphone|audio/.test(i) ? 'headphones' : /mouse/.test(i) ? 'mouse' : /keyboard/.test(i) ? 'keyboard' : /phone/.test(i) ? 'smartphone' : 'bluetooth');

W.desk = {
  needs: ['tick'],
  create(box, { o }) {
    box.classList.add('desk');
    if (o.title) box.append(h('div', 'w-title', o.title));
    const tiles = h('div', 'desk-tiles');
    const power = h('div', 'desk-power');
    const devs = h('div', 'desk-devs');
    box.append(tiles, power, devs);
    let alive = true, busy = false, last = 0, sig = '', data = null;

    const act = async (action, value) => {
      haptic();
      busy = true;
      try {
        data = await api(`/desk/${action}?value=${encodeURIComponent(value)}`, 'POST', 12000);
        render(true);
      } catch (e) { toast(e.status === 409 ? 'That did not go through' : 'The computer did not answer'); }
      finally { busy = false; last = Date.now(); }
    };

    const tile = (key, t) => {
      const b = h('button', 'desk-tile' + (t.on ? ' on' : ''));
      b.type = 'button';
      b.setAttribute('aria-pressed', String(!!t.on));
      b.append(h('span', 'desk-k', LABEL[key]), h('span', 'desk-ic', icon(ICON[key])),
        h('span', 'desk-v', t.on ? 'On' : 'Off'), h('span', 'desk-d', t.detail || ''));
      b.addEventListener('click', () => { b.classList.toggle('on'); act(key, t.on ? 'off' : 'on'); });
      return b;
    };

    const render = (force) => {
      if (!data) return;
      const key = JSON.stringify(data, (k, v) => (k === 'at' ? undefined : v));
      if (!force && key === sig) return;
      sig = key;
      tiles.replaceChildren(...['bluetooth', 'wifi', 'night', 'dnd', 'awake'].filter((k) => data[k]?.supported).map((k) => tile(k, data[k])));
      power.hidden = !data.powers?.length;
      power.replaceChildren(h('span', 'desk-k', 'Power'), ...(data.powers || []).map((p) => {
        const b = h('button', 'desk-seg' + (p === data.power ? ' on' : ''), POWER[p] || p);
        b.type = 'button';
        b.addEventListener('click', () => { if (p !== data.power) act('power', p); });
        return b;
      }));
      devs.hidden = !data.bluetooth?.on || !data.devices?.length;
      devs.replaceChildren(h('span', 'desk-k', 'Devices'), ...(data.devices || []).map((d) => {
        const b = h('button', 'desk-dev' + (d.connected ? ' on' : ''));
        b.type = 'button';
        b.append(h('span', 'desk-dev-ic', icon(devIcon(d.icon))), h('span', 'desk-dev-n', d.name),
          h('span', 'desk-dev-s', d.connected ? (d.battery != null ? `${d.battery}%` : 'Connected') : 'Connect'));
        b.addEventListener('click', () => { b.classList.add('wait'); act(d.connected ? 'bt-disconnect' : 'bt-connect', d.mac); });
        return b;
      }));
    };

    return {
      async update() {
        if (!alive || busy || Date.now() - last < 4000) return;
        busy = true;
        try { data = await api('/desk', 'GET', 8000); if (alive) render(false); }
        catch (_) { /* the next tick tries again */ }
        finally { busy = false; last = Date.now(); }
      },
      destroy() { alive = false; },
    };
  },
};
