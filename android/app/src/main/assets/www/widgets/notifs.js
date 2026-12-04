// Desktop notifications mirror: the last twenty notices from the computer as Sumi cards (agent:
// NotificationMirror.cs, a read-only dbus-monitor listener). Each card carries the app, the summary, the body and
// when it arrived; the dismiss button hides a card only on this phone. No monitor (or no notifications) hides the
// widget and gives its cells back to the page.
import { ago, api, h, haptic, icon, labelled } from '../main.js';
import { W } from '../registry.js';

const dismissed = new Set(); // local to the panel: the computer's notification is never touched

W['desk-notifs'] = {
  needs: ['tick'],
  create(box, { o, reflow }) {
    box.classList.add('dn');
    if (o.title) box.append(h('div', 'w-title', o.title));
    const list = h('div', 'dn-list');
    box.append(list);
    let alive = true, busy = false, last = 0, sig = '', data = null, shown = true, minute = -1;

    // unsupported (no dbus-monitor / session bus) or nothing left to show: give the cells back to the page
    const show = (yes) => {
      if (yes === shown) return;
      shown = yes;
      box.hidden = !yes;
      try { reflow(); } catch (_) {}
    };

    const keyOf = (n) => `${n.at}|${n.app}|${n.summary}`;

    const card = (n) => {
      const close = labelled(h('button', 'dn-x', icon('circle-x')), 'Dismiss');
      close.type = 'button';
      close.addEventListener('click', (e) => {
        e.stopPropagation();
        dismissed.add(keyOf(n));
        haptic();
        render(true);
      });
      return h('article', 'dn-card',
        h('div', 'dn-head', h('span', 'dn-app', n.app || 'Notification'), h('time', 'dn-time', ago(n.at)), close),
        n.summary ? h('div', 'dn-sum', n.summary) : null,
        n.body ? h('div', 'dn-body', n.body) : null);
    };

    const render = (force) => {
      if (!data) return;
      const items = data.items || [];
      // forget hides whose notification has left the mirror, so the set cannot grow for the life of the app
      for (const k of dismissed) if (!items.some((n) => keyOf(n) === k)) dismissed.delete(k);
      const all = items.filter((n) => !dismissed.has(keyOf(n)));
      const nowMinute = Math.floor(Date.now() / 60_000);
      const key = JSON.stringify([all.map(keyOf), data.supported]);
      if (!force && key === sig && nowMinute === minute) return;
      sig = key;
      minute = nowMinute;
      const supported = data.supported !== false;
      show(supported && all.length > 0);
      if (shown) list.replaceChildren(...all.slice(0, 20).map(card));
    };

    return {
      async update() {
        if (!alive || busy || Date.now() - last < 4000) return;
        busy = true;
        try { data = await api('/wm/notifications', 'GET', 8000); if (alive) render(false); }
        catch (_) { /* the next tick tries again */ }
        finally { busy = false; last = Date.now(); }
      },
      destroy() { alive = false; },
    };
  },
};
