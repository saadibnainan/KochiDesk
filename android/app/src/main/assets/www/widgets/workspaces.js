// Desktop mirror: the compositor's workspaces as Sumi cells (the Ryoku Hub's value cells): a mono "WS" label, the
// workspace name in the display serif, how many windows it holds, and the focused window underneath. Tap a cell to
// switch there. The agent (WmControl.cs) reads Hyprland, niri or sway; no compositor means no widget.
import { api, h, haptic, toast } from '../main.js';
import { W } from '../registry.js';

W.workspaces = {
  needs: ['tick'],
  create(box, { o, reflow }) {
    box.classList.add('wsm');
    if (o.title) box.append(h('div', 'w-title', o.title));
    const cells = h('div', 'wsm-cells');
    const active = h('div', 'wsm-active');
    box.append(cells, active);
    let alive = true, busy = false, last = 0, sig = '', data = null, shown = true;

    // unsupported (no compositor, or one whose tool did not answer): the widget gives its cells back to the page
    const show = (yes) => {
      if (yes === shown) return;
      shown = yes;
      box.hidden = !yes;
      try { reflow(); } catch (_) {}
    };

    const focus = async (w) => {
      haptic();
      busy = true;
      try {
        data = await api(`/wm/focus?id=${encodeURIComponent(w.id)}`, 'POST', 10000);
        render(true);
      } catch (e) { toast(e.status === 409 ? 'The workspace did not change' : 'The computer did not answer'); }
      finally { busy = false; last = Date.now(); }
    };

    const cell = (w) => {
      const b = h('button', 'wsm-cell' + (w.focused ? ' on' : ''));
      b.type = 'button';
      b.setAttribute('aria-pressed', String(!!w.focused));
      b.setAttribute('aria-label', `${w.name}, ${w.windows} window${w.windows === 1 ? '' : 's'}`);
      b.append(h('span', 'wsm-k', 'WS'), h('span', 'wsm-c', `${w.windows} W`),
        h('span', 'wsm-n', w.name), h('span', 'wsm-o', w.output || ''));
      b.addEventListener('click', () => { if (!w.focused) focus(w); });
      return b;
    };

    const render = (force) => {
      if (!data) return;
      const key = JSON.stringify(data, (k, v) => (k === 'at' ? undefined : v));
      if (!force && key === sig) return;
      sig = key;
      const list = data.workspaces || [];
      show(data.supported !== false && list.length > 0);
      if (shown) {
        cells.replaceChildren(...list.map(cell));
        const w = data.active;
        active.hidden = !w;
        active.replaceChildren(...(w ? [h('span', 'wsm-app', w.app || 'Window'), h('span', 'wsm-title', w.title || '')] : []));
      }
    };

    return {
      async update() {
        if (!alive || busy || Date.now() - last < 4000) return;
        busy = true;
        try { data = await api('/wm', 'GET', 8000); if (alive) render(false); }
        catch (_) { /* the next tick tries again */ }
        finally { busy = false; last = Date.now(); }
      },
      destroy() { alive = false; },
    };
  },
};
