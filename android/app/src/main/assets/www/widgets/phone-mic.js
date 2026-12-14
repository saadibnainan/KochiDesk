// Phone mic: the phone's microphone as the computer's microphone (calls, voice typing, recording). Tap to turn it on
// or off; while on, a live level shows it is heard and Mute keeps the line open but silent. On Linux the agent makes
// a "KochiDesk Phone Mic" input and selects it as the default while on.
// "Type by voice" (options.control, and phoneMic.dictateCommand on the computer): tap, speak, tap again, and the computer
// turns the recording into text and types it into the app in front. It turns the mic on first if it is off, and off
// again after. Leaving the page while it listens throws the recording away.
import { api, curPage, h, haptic, pages, toast } from '../main.js';
import { W } from '../registry.js';
import { themeIcon } from '../retro-icons.js';

W['phone-mic'] = {
  needs: ['tick'],
  create(box, { page, w }) {
    const key = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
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
    const say = h('button', 'pmic-say', 'Type by voice');
    say.type = 'button'; say.hidden = true;
    box.append(h('div', 'pmic-head', h('span', 'pmic-k', '// Microphone')), big, say, meter, h('div', 'pmic-row', note, mute));
    let mic = null, busy = false, last = 0;
    // voice typing: voice = the computer's state, run = this widget's own session (its timer also keeps it alive there)
    let voice = null, run = null, told = '', toldUntil = 0;
    const SAY = { starting: 'Starting…', recording: 'Tap to finish', transcribing: 'Writing…' };
    const tell = (text) => { told = text; toldUntil = Date.now() + 5000; };

    const show = () => {
      const on = !!mic && mic.state !== 'off';
      box.classList.toggle('on', on);
      box.classList.toggle('muted', !!mic?.muted);
      state.textContent = !on ? 'Off' : mic.muted ? 'Muted' : mic.state === 'live' || mic.state === 'playing' ? 'Live' : (mic.text || mic.state);
      mute.hidden = !on;
      mute.textContent = mic?.muted ? 'Unmute' : 'Mute';
      const db = Math.max(-60, Math.min(0, mic?.level ?? -90));
      level.style.transform = `scaleX(${on && !mic.muted ? (db + 60) / 60 : 0})`;
      const s = run ? (run.started ? voice?.state || 'recording' : 'starting') : 'idle';
      say.hidden = !voice && !run;
      say.dataset.s = s;
      say.textContent = SAY[s] || 'Type by voice';
      note.textContent = (Date.now() < toldUntil && told) || mic?.problem || mic?.outputProblem || (on ? 'Apps see it as “KochiDesk Phone Mic”' : 'Use your phone as the computer’s microphone');
    };
    const poll = async () => {
      try { const r = await api('/phone-mic?' + key, 'GET', 4000); mic = r.mic; voice = r.voice; show(); return true; } catch (_) { return false; }
    };
    const dictate = (action) => api(`/phone-mic/dictate?${key}&action=${action}`, 'POST', 5000);
    const visible = () => !document.hidden && !document.body.classList.contains('night') && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const finish = async (r, text) => {
      if (run !== r) return;
      run = null; clearInterval(r.timer);
      if (text) tell(text);
      show();
      if (r.turnedOn) { try { mic = (await api('/phone-mic/enable?on=false', 'POST', 8000)).mic; } catch (_) {} }
      poll();
    };
    const step = async (r) => {
      if (run !== r || r.stepping) return;
      r.stepping = true;
      try {
        if (!visible() && (!r.started || voice?.state === 'recording')) {
          if (r.started) { try { await dictate('cancel'); } catch (_) {} }
          await finish(r); return;
        }
        if (!await poll()) { if (Date.now() - r.heard > 15000) await finish(r, 'The computer did not answer'); return; }
        r.heard = Date.now();
        if (run !== r) return;
        if (!r.started) {
          if (mic?.state === 'live') { voice = (await dictate('start')).voice; r.started = true; haptic(); show(); }
          else if (Date.now() - r.at > 20000) await finish(r, 'The phone mic did not start');
          return;
        }
        const s = voice?.state;
        if (s === 'typed') await finish(r, 'Typed on the computer');
        else if (s === 'nothing') await finish(r, 'Nothing heard. Try again');
        else if (s === 'error') await finish(r, voice.error || 'Could not type it');
        else if (s !== 'recording' && s !== 'transcribing') await finish(r);
      } catch (e) { await finish(r, e.status === 429 ? 'Still busy, try again' : 'Voice typing could not start'); }
      finally { r.stepping = false; }
    };
    say.addEventListener('click', async () => {
      haptic();
      if (run) {
        if (run.started && voice?.state === 'recording') {
          voice = { state: 'transcribing' }; show();
          try { await dictate('stop'); } catch (_) {}
        }
        return;
      }
      if (busy) return;
      const r = run = { at: Date.now(), heard: Date.now(), started: false, turnedOn: !box.classList.contains('on'), stepping: true, timer: 0 };
      r.timer = setInterval(() => step(r), 400);
      show();
      if (r.turnedOn) {
        try { mic = (await api('/phone-mic/enable?on=true', 'POST', 60000)).mic; } catch (_) { r.stepping = false; finish(r, 'Phone mic could not start'); return; }
      }
      r.stepping = false;
      step(r);
    });
    big.addEventListener('click', async () => {
      if (busy || run) return; busy = true; haptic();
      try {
        const r = await api('/phone-mic/enable?on=' + (box.classList.contains('on') ? 'false' : 'true'), 'POST', 8000);
        mic = r.mic; show(); setTimeout(poll, 1500);
      } catch (e) { toast(e.status === 409 ? 'Phone mic could not start (see the computer’s settings)' : 'The computer did not answer'); }
      finally { busy = false; }
    });
    mute.addEventListener('click', async () => { haptic(); try { await api('/phone-mic/mute', 'POST'); poll(); } catch (_) {} });

    return {
      destroy() { const r = run; if (r) { if (r.started) dictate('cancel').catch(() => {}); finish(r); } },
      update() { if (!run && Date.now() - last > (box.classList.contains('on') ? 400 : 3000)) { last = Date.now(); poll(); } },
    };
  },
};
