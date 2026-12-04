// Phone mic: the phone's microphone as the computer's microphone (calls, voice typing, recording). Tap to turn it on
// or off; while on, a live level shows it is heard and Mute keeps the line open but silent. On Linux the agent makes
// a "KochiDesk Phone Mic" input and selects it as the default while on.
import { api, h, haptic, icon, toast } from '../main.js';
import { W } from '../registry.js';
import { themeIcon } from '../retro-icons.js';

W['phone-mic'] = {
  needs: ['tick'],
  create(box) {
    box.classList.add('pmic');
    const state = h('span', 'pmic-k', 'Off');
    const big = h('button', 'pmic-main', h('span', 'pmic-ic'), h('span', 'pmic-name', 'Phone mic'), state);
    big.type = 'button';
    big.querySelector('.pmic-ic').replaceChildren(themeIcon('mic'));
    const level = h('i', 'pmic-fill');
    const meter = h('div', 'pmic-meter', level);
    const mute = h('button', 'pmic-mute', 'Mute');
    mute.type = 'button';
    const note = h('div', 'pmic-note', 'Use your phone as the computer’s microphone');
    box.append(h('div', 'pmic-head', h('span', 'pmic-k', '// Microphone')), big, meter, h('div', 'pmic-row', note, mute));
    let mic = null, busy = false, last = 0;

    const show = () => {
      const on = !!mic && mic.state !== 'off';
      box.classList.toggle('on', on);
      box.classList.toggle('muted', !!mic?.muted);
      state.textContent = !on ? 'Off' : mic.muted ? 'Muted' : mic.state === 'live' || mic.state === 'playing' ? 'Live' : (mic.text || mic.state);
      mute.hidden = !on;
      mute.textContent = mic?.muted ? 'Unmute' : 'Mute';
      const db = Math.max(-60, Math.min(0, mic?.level ?? -90));
      level.style.transform = `scaleX(${on && !mic.muted ? (db + 60) / 60 : 0})`;
      note.textContent = mic?.problem || mic?.outputProblem || (on ? 'Apps see it as “KochiDesk Phone Mic”' : 'Use your phone as the computer’s microphone');
    };
    const poll = async () => {
      try { mic = (await api('/phone-mic', 'GET', 4000)).mic; show(); } catch (_) {}
    };
    big.addEventListener('click', async () => {
      if (busy) return; busy = true; haptic();
      try {
        const r = await api('/phone-mic/enable?on=' + (box.classList.contains('on') ? 'false' : 'true'), 'POST', 8000);
        mic = r.mic; show(); setTimeout(poll, 1500);
      } catch (e) { toast(e.status === 409 ? 'Phone mic could not start (see the computer’s settings)' : 'The computer did not answer'); }
      finally { busy = false; }
    });
    mute.addEventListener('click', async () => { haptic(); try { await api('/phone-mic/mute', 'POST'); poll(); } catch (_) {} });

    return {
      update() { if (Date.now() - last > (box.classList.contains('on') ? 400 : 3000)) { last = Date.now(); poll(); } },
    };
  },
};
