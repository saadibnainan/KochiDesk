// StandBy : an iOS StandBy-style full-screen clock.
// Faces: "playful" (big rounded digits overlapping in two tones) and "tall" (condensed digits with a side column:
// day + date, temperature, Claude session quota). Swipe up/down on the clock to change face (remembered per widget).
// Focus: a pomodoro (25/5/15 × 4 with a long break after every fourth block). Tap the Focus pill to start; while it runs the
// big digits count down, a tap pauses/resumes and a long press stops it. Under the clock one line of motivation in
// a chosen tone (options.tone: brutal | honest | encouraging), about blocks done today vs options.goal.
// Colours: hold the clock for the editor (swipe ← → colour, ↑ ↓ face, or tap a swatch); options.color sets the default.
// While something plays on the computer the clock glides left and a frosted media panel (30 % wide) slides in on the
// right; it leaves again after playback has been stopped for a short while. With Settings › Internet › Lyrics on (and
// options.lyrics, on by default) the song's timed lyrics take the clock's place while it plays, the sung line lit in the
// middle as in Ryoku's lyric sheet; a tap on them brings the clock back for that song, a tap on the clock the lyrics.
import { D, LOCALE, cfg, chime, fmtClock, darkRoom, clockPeriod, emo, gotoPageRef, h, haptic, hour12, icon, media, pad, quotaProviders, store, t, wxDeg, wxLines } from '../main.js';
import { W } from '../registry.js';
import { EXTRA_FACES } from './standby-faces.js';

const FACES = ['sumi', 'playful', 'tall', 'flip', 'vapor', 'disk', 'dial', 'blocks'];
const FACE_NAME = { playful: 'Playful', tall: 'Tall', flip: 'Flip', vapor: 'Vapor', disk: 'Flip-disk', dial: 'Dial', blocks: 'Blocks' };
// Colour choices per face (iOS system colours). playful: [main, overlap tone]; tall: [digits].
const PALETTES = {
  // sumi: [colon and seconds rule]; seal is Sumi's accent red
  sumi: [
    { id: 'seal', name: 'Seal', c: ['#e2342a'] },
    { id: 'bone', name: 'Bone', c: ['#cdc4ba'] },
    { id: 'blue', name: 'Blue', c: ['#7aacf4'] },
    { id: 'green', name: 'Green', c: ['#7ee05a'] },
    { id: 'amber', name: 'Amber', c: ['#f5a524'] },
    { id: 'rose', name: 'Rose', c: ['#c4746e'] },
  ],
  playful: [
    { id: 'coral', name: 'Coral', c: ['#eb6a59', '#f08f84'] },
    { id: 'blue', name: 'Blue', c: ['#0a62c0', '#52a2ea'] },
    { id: 'green', name: 'Green', c: ['#30d158', '#7fe39a'] },
    { id: 'purple', name: 'Purple', c: ['#bf5af2', '#d996ff'] },
    { id: 'yellow', name: 'Yellow', c: ['#ffcc00', '#ffe066'] },
    { id: 'pink', name: 'Pink', c: ['#ff375f', '#ff8aa1'] },
    { id: 'white', name: 'White', c: ['#e5e5ea', '#aeaeb2'] },
  ],
  tall: [
    { id: 'blue', name: 'Blue', c: ['#7aacf4'] },
    { id: 'coral', name: 'Coral', c: ['#f08f84'] },
    { id: 'green', name: 'Green', c: ['#7fe39a'] },
    { id: 'purple', name: 'Purple', c: ['#c99bff'] },
    { id: 'yellow', name: 'Yellow', c: ['#ffd60a'] },
    { id: 'red', name: 'Red', c: ['#ff6961'] },
    { id: 'white', name: 'White', c: ['#f2f2f7'] },
  ],
  // flip: [digits]
  flip: [
    { id: 'white', name: 'White', c: ['#f2f2f7'] },
    { id: 'amber', name: 'Amber', c: ['#ffd60a'] },
    { id: 'blue', name: 'Blue', c: ['#64b5ff'] },
    { id: 'coral', name: 'Coral', c: ['#f08f84'] },
    { id: 'green', name: 'Green', c: ['#7fe39a'] },
    { id: 'purple', name: 'Purple', c: ['#c99bff'] },
    { id: 'red', name: 'Red', c: ['#ff6961'] },
  ],
  // vapor: [glow, core]
  vapor: [
    { id: 'cyan', name: 'Cyan', c: ['#64d2ff', '#e6f6ff'] },
    { id: 'lavender', name: 'Lavender', c: ['#b794ff', '#efe6ff'] },
    { id: 'coral', name: 'Coral', c: ['#ff8a7a', '#ffe9e5'] },
    { id: 'green', name: 'Green', c: ['#30d158', '#e0ffe8'] },
    { id: 'amber', name: 'Amber', c: ['#ffb340', '#fff3dd'] },
    { id: 'pink', name: 'Pink', c: ['#ff6aa1', '#ffe6ef'] },
    { id: 'white', name: 'White', c: ['#d1d1d6', '#ffffff'] },
  ],
  // dial: [current numbers and window]
  dial: [
    { id: 'orange', name: 'Orange', c: ['#ff9f0a', '#ffd60a'] },
    { id: 'blue', name: 'Blue', c: ['#64b5ff', '#9fd0ff'] },
    { id: 'green', name: 'Green', c: ['#30d158', '#7fe39a'] },
    { id: 'pink', name: 'Pink', c: ['#ff375f', '#ff8aa1'] },
    { id: 'purple', name: 'Purple', c: ['#bf5af2', '#d996ff'] },
    { id: 'white', name: 'White', c: ['#f2f2f7', '#aeaeb2'] },
    { id: 'red', name: 'Red', c: ['#ff6961', '#ff9f99'] },
  ],
  // blocks: [lit tile, highlight]
  blocks: [
    { id: 'mint', name: 'Mint', c: ['#63e6be', '#c3fae8'] },
    { id: 'amber', name: 'Amber', c: ['#ffb340', '#ffe0a3'] },
    { id: 'blue', name: 'Blue', c: ['#4dabf7', '#a5d8ff'] },
    { id: 'coral', name: 'Coral', c: ['#ff8a7a', '#ffd0c8'] },
    { id: 'purple', name: 'Purple', c: ['#b197fc', '#e5dbff'] },
    { id: 'white', name: 'White', c: ['#e9ecef', '#ffffff'] },
    { id: 'red', name: 'Red', c: ['#ff6b6b', '#ffc9c9'] },
  ],
  // disk: [disc colour]; lime is the original flip-disk-matrix colour
  disk: [
    { id: 'lime', name: 'Lime', c: ['#e5fd52'] },
    { id: 'blue', name: 'Blue', c: ['#52a2ea'] },
    { id: 'coral', name: 'Coral', c: ['#f08f84'] },
    { id: 'green', name: 'Green', c: ['#30d158'] },
    { id: 'amber', name: 'Amber', c: ['#ffd60a'] },
    { id: 'white', name: 'White', c: ['#f2f2f7'] },
    { id: 'purple', name: 'Purple', c: ['#bf5af2'] },
  ],
};
const BREAK = { std: ['#30d158', '#7fe39a'], alt: ['#64d2ff', '#9be4ff'] }; // breaks are green; teal when green is chosen
// Night (iOS StandBy's night mode): only in a dark room (the phone's light sensor: under 3 lux for 30 s, back above
// 15 lux) the StandBy page alone goes deep red on black; in a lit room it keeps its normal colours whatever the time.
// No brightness change and no wake timeout; the accent of the other pages stays the day colour. options.night:false = off.
const NIGHT = { std: ['#b3261e', '#6e1712'], vapor: ['#8a1c14', '#d0352a'], brk: ['#1f7a3a', '#145227'] };
// Burn-in drift: every 2 minutes the whole StandBy page steps along a small loop (up to 1.2 % of its size), so the colon,
// the pills, the tag and the date don't sit on the same OLED pixels all day. It jumps (one repaint), it doesn't glide.
const DRIFT = [[0, 0], [0.6, -0.8], [1.2, 0], [0.6, 0.8], [0, 1.2], [-0.6, 0.8], [-1.2, 0], [-0.6, -0.8], [0, -1.2], [0.6, -0.4]];
const DRIFT_MS = 120_000;

const EDIT_IDLE_MS = 8000;
// Font picker (the whole app): stored on the phone, applied as html[data-font] (style.css "font picker"). The default is
// the iPhone look (Inter, the free stand-in for SF Pro); the picker sits in the StandBy editor ("Aa").
const FONTS = [['sumi', 'Sumi'], ['iphone', 'iPhone'], ['nothing', 'Nothing'], ['rounded', 'Rounded'], ['android', 'Android']];
// localStorage directly, not main.js's store: this module runs before main.js has finished initialising (it imports us)
// Sumi (the app's own type: tokens.css) is the default; "iphone" was the default before it, so a phone still on it moves
// over once — a font picked on purpose (Nothing, Rounded, Android) stays
const fontNow = () => {
  let f = 'sumi';
  try {
    f = JSON.parse(localStorage.getItem('pb-font')) || f;
    if (f === 'iphone' && !localStorage.getItem('pb-font-sumi')) { f = 'sumi'; localStorage.setItem('pb-font', '"sumi"'); }
    localStorage.setItem('pb-font-sumi', '1');
    // 2.0.0: the redesign is the mockup's type, so every phone starts on Sumi once; the "Aa" picker can change it again
    if (!localStorage.getItem('pb-font-sumi-2')) { f = 'sumi'; localStorage.setItem('pb-font', '"sumi"'); localStorage.setItem('pb-font-sumi-2', '1'); }
  } catch (_) {}
  return FONTS.some(([id]) => id === f) ? f : 'sumi';
};
const saveFont = (f) => { try { localStorage.setItem('pb-font', JSON.stringify(f)); } catch (_) {} };
export function applyFont(id = fontNow()) {
  document.documentElement.dataset.font = id;
  try { window.dispatchEvent(new CustomEvent('pb-font', { detail: id })); } catch (_) {}
}
applyFont();
const MEDIA_LINGER_MS = 20000; // paused/stopped media keeps its place this long (track changes, short pauses)
const MIN = 60_000;
const MAX_RUN_MS = 12 * 3_600_000; // a focus run left running ends after 12 h
// writes only when the text changed: an equal write still replaces the text node and costs the panel a repaint
const setText = (el, s) => { if (el.textContent !== s) el.textContent = s; };

// ---------------------------------------------------------------- pomodoro
// Phase i: even = work block i/2; odd = the break after it, long after every `cycles`-th work block.
const kindOf = (i, cycles) => (i % 2 === 0 ? 'work' : ((i - 1) / 2 + 1) % cycles === 0 ? 'long_break' : 'short_break');
const lengthOf = (kind, c) => (kind === 'work' ? c.workMin : kind === 'short_break' ? c.shortMin : c.longMin) * MIN;
const PHASE_LABEL = { work: 'Focus', short_break: 'Short break', long_break: 'Long break' };

const dayKey = (d = new Date()) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
function durWords(ms) {
  const hrs = Math.floor(ms / 3_600_000);
  if (hrs < 48) return `${hrs} ${hrs === 1 ? 'hour' : 'hours'}`;
  return `${Math.floor(hrs / 24)} days`;
}

// accountability lines, scoped to what the panel knows: blocks done here and today's
// goal. Copy is about what was done, never about the person. Several lines per state; the line changes every 5 min.
function motive(tone, s) {
  const slot = Math.floor(Date.now() / 300_000);
  const pick = (m) => { const v = m[tone] || m.brutal; return Array.isArray(v) ? v[slot % v.length] : v; };
  const left = s.goal - s.today;
  const b = (n) => `${n} ${n === 1 ? 'block' : 'blocks'}`;
  if (s.paused) return pick({
    brutal: ['Paused. The block is still waiting.', 'Paused. Your goal is not.', 'Paused. Finish what you started.'],
    honest: 'Timer paused.',
    encouraging: 'Paused. Pick it back up when you are ready.',
  });
  if (s.running && s.kind === 'work') return pick({
    brutal: ['Timer running. Finish the block before you touch your phone.', 'Block in progress. Phone down.', 'Stay on it. The block is not done.'],
    honest: 'Timer running.',
    encouraging: "You're studying. Keep going.",
  });
  if (s.running) return pick({
    brutal: ['Break. Stand up, then get back to it.', 'Break, not the end of the day.', `Break. ${b(Math.max(left, 0))} still open today.`],
    honest: 'Break.',
    encouraging: 'Break. You earned it.',
  });
  if (!s.lastEnd) return pick({
    brutal: ['Not a single minute logged yet.', 'Zero blocks so far. Start the first one.'],
    honest: 'No study time logged yet.',
    encouraging: 'Your first session starts here.',
  });
  const idleMs = Date.now() - s.lastEnd;
  if (s.today === 0 && idleMs >= 20 * 3_600_000) {
    const idle = durWords(idleMs);
    return pick({
      brutal: [`${idle} without studying.`, `Last block: ${idle} ago.`, `${idle} without studying. One block ends that.`],
      honest: `Last study session: ${idle} ago.`,
      encouraging: `It's been ${idle}. A short session today restarts the habit.`,
    });
  }
  // the evening check: late, nothing or too little done
  const late = new Date().getHours() >= 21;
  if (late && left > 0) return pick({
    brutal: s.today === 0
      ? ['Not one minute today. One 25 min block before bed.', 'Nothing studied today. One block before bed.']
      : [`${b(s.today)} today. ${b(left)} short. One more block before bed.`, `Your plan needed ${b(s.goal)} today. ${b(left)} short.`],
    honest: `${s.today} of ${s.goal} blocks today. One block still fits in tonight.`,
    encouraging: `Still time today. ${b(left)} to go, one short block helps.`,
  });
  if (left > 0) return pick({
    brutal: s.today === 0
      ? ['Nothing studied today.', `Zero blocks today. Your goal is ${s.goal}.`, `${b(s.goal)} planned. ${b(s.goal)} still open.`]
      : [`${b(left)} short of your own goal today.`, `${s.today} of ${s.goal} blocks. The rest will not do themselves.`, `${b(left)} left. Start the next one now.`],
    honest: `${s.today} of ${s.goal} blocks today.`,
    encouraging: `${b(left)} to go today. One at a time.`,
  });
  return pick({
    brutal: ["Goal done. Don't get comfortable.", `${b(s.today)} today. One more puts you ahead.`, 'Goal met. Tomorrow counts too.'],
    honest: `Goal done: ${s.today} blocks today.`,
    encouraging: `Goal done: ${s.today} blocks today. Well played.`,
  });
}

W.standby = {
  bare: true,
  needs: ['tick', 'state', 'fast', 'media', 'weather', 'quotas'],
  create(box, ctx) {
    const o = ctx.o || {};
    const id = ctx.w?.id || 'standby';
    const faceKey = `standby-face:${id}`, pomoKey = `standby-pomo:${id}`, logKey = `standby-log:${id}`;
    let face = FACES.includes(store.get(faceKey, null)) ? store.get(faceKey, null) : (FACES.includes(o.face) ? o.face : 'sumi');
    // the Sumi redesign: move every panel to the Sumi face once; a face picked after that stays
    if (!store.get('pb-face-sumi', false)) { store.set('pb-face-sumi', true); face = 'sumi'; store.set(faceKey, 'sumi'); }
    const tone = ['brutal', 'honest', 'encouraging'].includes(o.tone) ? o.tone : 'brutal';
    const conf = {
      workMin: Math.max(1, +o.workMin || 25), shortMin: Math.max(1, +o.shortMin || 5),
      longMin: Math.max(1, +o.longMin || 15), cycles: Math.max(1, +o.cycles || 4),
    };
    const goal = Math.max(1, +o.goal || 4);

    // pomo: { index, phaseStart, pausedAt|null } while running; log: { day, today, lastEnd }
    const colorKey = (f) => `standby-color:${id}:${f}`;
    const colorOf = (f) => {
      const want = store.get(colorKey(f), null) ?? (f === face ? o.color : null);
      return PALETTES[f].find((x) => x.id === want) || PALETTES[f][0];
    };
    let pomo = store.get(pomoKey, null);
    let log = store.get(logKey, { day: dayKey(), today: 0, lastEnd: 0 });
    const saveLog = () => store.set(logKey, log);
    const savePomo = () => store.set(pomoKey, pomo);

    const root = h('div', 'sbx');
    const stage = h('div', 'sbx-stage');
    const main = h('div', 'sbx-main');
    const clock = h('div', 'sbx-clock');
    const digits = [0, 1, 2, 3].map((i) => h('span', `sbx-d sbx-d${i}`));
    const colon = h('span', 'sbx-colon', h('i'), h('i'));
    const ap = h('span', 'sbx-ap');
    clock.append(digits[0], digits[1], colon, digits[2], digits[3], ap);
    const phaseEl = h('div', 'sbx-phase');
    const motiveEl = h('div', 'sbx-motive');
    // the extra faces (flip, vapor, disk) render into this instead of the text clock
    const alt = h('div', 'sbx-alt');
    let altFace = null, lastStr = '    ';
    // the date, small, under the clock's bottom-right edge (where Apple's StandBy puts its one line)
    const dateLine = h('div', 'sbx-date');
    main.append(phaseEl, clock, alt, dateLine);

    const dayEl = h('b'), dateEl = h('span');
    const tempEl = h('div', 'sbx-temp');
    const blocksN = h('span', '');
    const blocksEl = h('div', 'sbx-blocks', h('span', 'sbx-b-ic', '◉'), blocksN);
    const side = h('div', 'sbx-side', h('div', 'sbx-day', dayEl, dateEl), tempEl, h('div', 'sbx-spacer'), blocksEl);
    stage.append(main, side);

    const focusBtn = h('button', 'sbx-focus');
    focusBtn.type = 'button';
    // AI usage: one frosted pill bottom right (mirrors Focus); tap opens the AI quotas page
    const aiBtn = h('button', 'sbx-ai');
    aiBtn.type = 'button';
    aiBtn.setAttribute('aria-label', 'AI usage');
    aiBtn.addEventListener('click', () => { haptic(); gotoPageRef('ai'); });
    // Weather: a frosted pill beside AI usage (icon, now, feels like); tap opens the World page with the forecast
    const wxIc = h('span', 'sbx-wx-ic'), wxNow = h('b', ''), wxFeelsN = h('span', ''), wxFeels = h('span', 'sbx-wx-feels', icon('thermometer'), wxFeelsN);
    const wxBtn = h('button', 'sbx-wx', wxIc, wxNow, wxFeels);
    wxBtn.type = 'button';
    wxBtn.hidden = true;
    wxBtn.addEventListener('click', () => { haptic(); gotoPageRef('world'); });

    // the media player: a real media widget on frosted glass, created once and kept, so it slides instead of rebuilding
    const mediaBox = h('div', 'w w-media sbx-media');
    // the album-art glow: the art blurred once per track into a small canvas that the panel stretches (no CSS filter,
    // which would blur it again on every repaint of the panel)
    const glass = h('canvas', 'sbx-glass');
    glass.width = glass.height = 64;
    const gctx = glass.getContext('2d');
    let glassSrc = '';
    let mediaInst = {};
    try { mediaInst = W.media.create(mediaBox, { ...ctx, w: { ...ctx.w, id: `${id}:media`, type: 'media', options: {} }, o: {}, box: mediaBox }) || {}; } catch (e) { console.warn('standby media', e); }
    mediaBox.prepend(glass);
    const art = mediaBox.querySelector('.art');
    const syncGlass = () => {
      const ok = !!art && art.classList.contains('on') && art.complete && art.naturalWidth > 0;
      const src = ok ? art.src : '';
      if (src === glassSrc) return;
      glassSrc = src;
      if (!ok) { glass.classList.remove('on'); return; }
      try {
        gctx.clearRect(0, 0, 64, 64);
        gctx.filter = 'blur(6px) saturate(1.4) brightness(.8)';
        gctx.drawImage(art, -12, -12, 88, 88); // drawn past the edges so the blur doesn't fade them to black
        gctx.filter = 'none';
        glass.classList.add('on');
      } catch (_) { glass.classList.remove('on'); }
    };
    art?.addEventListener('load', syncGlass);
    art?.addEventListener('error', syncGlass);
    const mediaNeeds = mediaInst.needs || W.media.needs;

    // synced lyrics in the clock's place: the Synced lyrics widget itself, made the first time a song plays with the
    // lookup on, and shown only while it follows timed lines (no lyrics, plain ones or none found: the clock stays)
    const lyricsBox = h('div', 'w w-lyrics sbx-lyrics');
    const lyTime = h('div', 'sbx-ly-time');
    lyricsBox.inert = true;
    let lyricsInst = null, lyricsOn = false, lyTrack = '', preferClock = false, lyBackAt = 0;
    const lyricsWanted = () => o.lyrics !== false && cfg.internet?.lyrics === true && !!W.lyrics;
    const lyricsUpdate = (kind) => { try { lyricsInst?.update?.(kind); } catch (e) { console.warn('standby lyrics', e); } };
    const syncLyrics = () => {
      const want = !!shown && lyricsWanted() && !pomo && !editing;
      if (want && !lyricsInst) {
        try { lyricsInst = W.lyrics.create(lyricsBox, { ...ctx, w: { ...ctx.w, id: `${id}:lyrics`, type: 'lyrics', options: {} }, o: { plain: false }, box: lyricsBox }) || null; } catch (e) { console.warn('standby lyrics', e); }
        lyricsUpdate('state');
      }
      const track = media && !media.phone ? [media.app, media.title, media.artist].join('\n') : '';
      if (track !== lyTrack) { lyTrack = track; preferClock = false; } // a new song starts with its lyrics again
      const on = want && !!lyricsInst?.timed && !preferClock;
      if (on !== lyricsOn) {
        lyricsOn = on; root.classList.toggle('with-lyrics', on); lyricsBox.inert = !on;
        if (on) { const d = new Date(); lyTime.textContent = fmtClock(d.getHours(), d.getMinutes()); }
      }
    };
    // the tap on the clock that brings the lyrics back ends in a click on them, as they are under the finger by then
    lyricsBox.addEventListener('click', () => { if (!lyricsOn || Date.now() - lyBackAt < 500) return; haptic(); preferClock = true; syncLyrics(); });
    const mediaUpdate = (kind, background) => { try { mediaInst.update?.(kind, background); } catch (e) { console.warn('standby media', e); } };
    let lastFastSec = -1, lastStateKey = '', lastStateAt = 0;
    // what the media panel shows from a state update: the panel is redrawn only when one of these changed (or every
    // 10 s, for the rarer things it also reads), not on every once-a-second state frame
    const stateKey = () => {
      const m = media, a = D.state?.audio;
      return JSON.stringify([m && [m.phone, m.app, m.title, m.artist, m.album, m.durMs, m.playing, m.canSeek, m.artId], a && [a.volume, a.muted, a.canControl]]);
    };

    // colour editor (hold the clock): frosted bar with the face name, swatches and Done
    const edName = h('div', 'sbx-ed-name');
    const edHint = h('div', 'sbx-ed-hint', 'Swipe ← → colour · ↑ ↓ style');
    const swatches = h('div', 'sbx-swatches');
    const doneBtn = h('button', 'sbx-ed-done', 'Done');
    doneBtn.type = 'button';
    const fontBtn = h('button', 'sbx-ed-font');
    fontBtn.type = 'button';
    fontBtn.setAttribute('aria-label', 'Font');
    const editor = h('div', 'sbx-editor', h('div', 'sbx-ed-text', edName, edHint), swatches, fontBtn, doneBtn);
    editor.inert = true;

    // the row under the clock, spanning the clock's width: Focus | motive | AI usage
    const row = h('div', 'sbx-row', focusBtn, motiveEl, wxBtn, aiBtn);
    const tag = h('div', 'sbx-tag'); tag.textContent = (o.tag || '').slice(0, 24); tag.hidden = !tag.textContent; // name tag (options.tag), top-left
    root.append(stage, lyricsBox, row, mediaBox, editor, tag, lyTime);
    box.append(root);

    let isBreak = false, isNight = false;
    const nightNow = () => o.night !== false && darkRoom;
    const applyColor = () => {
      const pal = colorOf(face);
      const red = isNight && !editing; // the colour editor shows the real colours, also at night
      const c = red ? (isBreak ? NIGHT.brk : face === 'vapor' ? NIGHT.vapor : NIGHT.std)
        : isBreak ? (pal.id === 'green' ? BREAK.alt : BREAK.std) : pal.c;
      root.classList.toggle('sbx-night', red);
      root.style.setProperty('--sb-a', c[0]);
      root.style.setProperty('--sb-b', c[1] || c[0]);
      root.style.setProperty('--sb-tall', face === 'tall' ? (isBreak ? c[1] : c[0]) : c[1] || c[0]);
      altFace?.color(c[0], face === 'vapor' ? (red ? c[1] : isBreak ? '#ffffff' : pal.c[1]) : c[1]);
      // the app's accent comes from the theme (tokens.css, state.theme): the StandBy colour stays on StandBy
    };
    let editing = false, editTimer = 0;
    const renderEditor = () => {
      const pal = colorOf(face);
      edName.textContent = `${FACE_NAME[face]} · ${pal.name}`;
      fontBtn.textContent = `Aa ${(FONTS.find(([id]) => id === fontNow()) || FONTS[0])[1]}`;
      swatches.replaceChildren(...PALETTES[face].map((x) => {
        const b = h('button', `sbx-sw${x.id === pal.id ? ' on' : ''}`);
        b.type = 'button';
        b.setAttribute('aria-label', x.name);
        b.style.background = x.c.length > 1 ? `linear-gradient(135deg, ${x.c[0]} 50%, ${x.c[1]} 50%)` : x.c[0];
        b.addEventListener('click', (e) => { e.stopPropagation(); pickColor(x.id); });
        return b;
      }));
    };
    const bumpEdit = () => { clearTimeout(editTimer); editTimer = setTimeout(() => exitEdit(), EDIT_IDLE_MS); };
    const pickColor = (cid) => { haptic(); store.set(colorKey(face), cid); applyColor(); renderEditor(); bumpEdit(); };
    const stepColor = (dir) => {
      const list = PALETTES[face], i = list.indexOf(colorOf(face));
      pickColor(list[(i + dir + list.length) % list.length].id);
    };
    const enterEdit = () => {
      if (editing) return;
      editing = true; haptic(); renderEditor(); if (isNight) applyColor();
      root.classList.add('sbx-editing'); editor.inert = false; bumpEdit();
    };
    function exitEdit() {
      if (!editing) return;
      editing = false; clearTimeout(editTimer); if (isNight) applyColor();
      root.classList.remove('sbx-editing'); editor.inert = true;
    }
    doneBtn.addEventListener('click', (e) => { e.stopPropagation(); haptic(); exitEdit(); });
    fontBtn.addEventListener('click', (e) => {
      e.stopPropagation(); haptic();
      const i = FONTS.findIndex(([id]) => id === fontNow());
      const next = FONTS[(i + 1) % FONTS.length][0];
      saveFont(next); applyFont(next); renderEditor(); bumpEdit();
    });
    editor.addEventListener('pointerdown', (e) => e.stopPropagation());

    const mountAlt = (f) => {
      try { altFace?.destroy(); } catch (_) {}
      alt.replaceChildren();
      altFace = EXTRA_FACES[f] ? EXTRA_FACES[f]() : null;
      if (altFace) { alt.append(altFace.el); altFace.set(lastStr, false); }
    };
    // the dial fills the stage down to the pill row: its date goes to the top-right corner, level with the name tag
    // the text that differs per face (Sumi's labels), redone after create() has defined render/renderQuota
    const refreshText = () => queueMicrotask(() => { try { lastMinute = -1; render(); renderQuota(); } catch (_) {} });
    const placeDate = (f) => {
      const corner = f === 'dial' || f === 'sumi';
      dateLine.classList.toggle('sbx-date-corner', corner);
      const home = corner ? root : main;
      if (dateLine.parentNode !== home) home.append(dateLine);
    };
    const setFace = (f, animate) => {
      face = f;
      if (!animate) { root.dataset.face = f; refreshText(); placeDate(f); mountAlt(f); applyColor(); if (editing) renderEditor(); return; }
      root.classList.add('sbx-swap');
      setTimeout(() => { root.dataset.face = f; refreshText(); placeDate(f); mountAlt(f); applyColor(); if (editing) renderEditor(); root.classList.remove('sbx-swap'); }, 220);
    };
    setFace(face, false);

    // ------------------------------------------------ pomodoro
    const phaseNow = () => {
      if (!pomo) return null;
      const kind = kindOf(pomo.index, conf.cycles);
      const len = lengthOf(kind, conf);
      const elapsed = (pomo.pausedAt ?? Date.now()) - pomo.phaseStart;
      return { kind, len, left: Math.max(0, len - elapsed), block: Math.floor(pomo.index / 2) % conf.cycles + 1 };
    };
    const rollDay = () => { if (log.day !== dayKey()) { log = { ...log, day: dayKey(), today: 0 }; saveLog(); } };
    const advance = () => {
      // finish every phase that has ended (the panel may have been off for a while)
      let p = phaseNow();
      let rang = false;
      // a run is capped at 12 h: a session left running counts only the blocks that ended before that
      const cap = pomo ? (pomo.runStart ?? pomo.phaseStart) + MAX_RUN_MS : 0;
      while (pomo && !pomo.pausedAt && p && p.left <= 0 && pomo.phaseStart + p.len <= cap) {
        if (p.kind === 'work') { rollDay(); log.today += 1; log.lastEnd = pomo.phaseStart + p.len; saveLog(); }
        pomo = { index: pomo.index + 1, phaseStart: pomo.phaseStart + p.len, pausedAt: null, runStart: pomo.runStart };
        rang = true; p = phaseNow();
      }
      if (pomo && Date.now() >= cap) { pomo = null; savePomo(); return; }
      if (rang) { savePomo(); try { chime(0.7, true); } catch (_) {} haptic(); }
    };
    const start = () => { const now = Date.now(); pomo = { index: 0, phaseStart: now, pausedAt: null, runStart: now }; savePomo(); haptic(); render(); };
    const stop = () => { pomo = null; savePomo(); haptic(); render(); };
    const togglePause = () => {
      if (!pomo) return;
      if (pomo.pausedAt) pomo = { ...pomo, phaseStart: pomo.phaseStart + (Date.now() - pomo.pausedAt), pausedAt: null };
      else pomo = { ...pomo, pausedAt: Date.now() };
      savePomo(); haptic(); render();
    };
    focusBtn.addEventListener('click', () => (pomo ? stop() : start()));

    // gestures on the clock:
    //   hold = colour editor;  vertical swipe = face;  tap = pause/resume a running pomodoro
    //   in the editor: horizontal swipe = colour, vertical swipe = face, tap = done
    let y0 = null, x0 = 0, t0 = 0, holdTimer = 0, held = false;
    stage.addEventListener('pointerdown', (e) => {
      y0 = e.clientY; x0 = e.clientX; t0 = Date.now(); held = false;
      clearTimeout(holdTimer);
      if (!editing) holdTimer = setTimeout(() => { held = true; enterEdit(); }, 550);
    });
    stage.addEventListener('pointermove', (e) => {
      if (y0 != null && Math.hypot(e.clientX - x0, e.clientY - y0) > 12) clearTimeout(holdTimer);
    });
    stage.addEventListener('pointerup', (e) => {
      clearTimeout(holdTimer);
      if (y0 == null || held) { y0 = null; return; }
      const dy = e.clientY - y0, dx = e.clientX - x0; y0 = null;
      const vertical = Math.abs(dy) >= 40 && Math.abs(dy) >= Math.abs(dx) * 1.3;
      const horizontal = Math.abs(dx) >= 40 && Math.abs(dx) >= Math.abs(dy) * 1.3;
      const tap = Math.abs(dx) < 12 && Math.abs(dy) < 12 && Date.now() - t0 < 500;
      if (vertical) {
        const next = FACES[(FACES.indexOf(face) + (dy < 0 ? 1 : FACES.length - 1)) % FACES.length];
        haptic(); store.set(faceKey, next); setFace(next, true);
        if (editing) bumpEdit();
      } else if (editing && horizontal) stepColor(dx < 0 ? 1 : -1);
      else if (editing && tap) { haptic(); exitEdit(); }
      else if (!editing && pomo && tap) togglePause();
      else if (!editing && tap && preferClock && lyricsInst?.timed) { haptic(); preferClock = false; lyBackAt = Date.now(); syncLyrics(); }
    });
    stage.addEventListener('pointercancel', () => { y0 = null; clearTimeout(holdTimer); });

    // ------------------------------------------------ media
    let lastPlaying = 0, shown = null, lastTouch = Date.now(), lastTrack = '';
    const CALM_MS = 120000; // playing and untouched this long: the column calms down to artwork and title
    // any touch on StandBy wakes the column at once
    root.addEventListener('pointerdown', () => { lastTouch = Date.now(); root.classList.remove('m-calm'); }, { capture: true, passive: true });
    const syncMedia = () => {
      const now = Date.now();
      if (media && media.playing) lastPlaying = now;
      // behaviour rules, as classes the stylesheet animates: paused, calm, a focus timer leading, a new track
      root.classList.toggle('m-paused', !!media && !media.playing);
      root.classList.toggle('m-calm', !!media?.playing && now - lastTouch > CALM_MS);
      root.classList.toggle('m-focus', !!pomo && !pomo.pausedAt);
      root.classList.toggle('m-night', !!isNight);
      const track = media ? `${media.app}\n${media.title}` : '';
      if (track && track !== lastTrack && lastTrack) { root.classList.remove('m-new'); void root.offsetWidth; root.classList.add('m-new'); }
      lastTrack = track;
      const show = !!media && (media.playing || now - lastPlaying < MEDIA_LINGER_MS) && o.media !== false;
      if (show !== shown) {
        // the hidden panel gets no updates (see update()): bring it up to date before it slides in
        if (show) { lastStateKey = stateKey(); lastStateAt = Date.now(); mediaUpdate('state'); lastFastSec = -1; mediaUpdate('fast'); }
        shown = show; root.classList.toggle('with-media', show); mediaBox.inert = !show; syncGlass();
      }
      syncLyrics();
    };

    // ------------------------------------------------ render
    // iOS numeric-text transition: a changed digit rolls — the old glyph rises, blurs and fades, the new one comes up
    // from below with a little spring. Only digits that change move; the first paint and reduced motion don't animate.
    const glyphs = digits.map(() => null);
    const reduceMotion = () => { try { return matchMedia('(prefers-reduced-motion: reduce)').matches; } catch (_) { return false; } };
    const setDigits = (s, animate = true) => {
      lastStr = s;
      if (altFace) { try { altFace.set(s, animate); } catch (e) { console.warn('standby face', e); } }
      for (let i = 0; i < 4; i++) {
        const c = s[i] === ' ' ? '' : s[i];
        digits[i].hidden = c === '';
        const cur = glyphs[i];
        if (cur && cur.textContent === c) continue;
        const g = h('b', 'sbx-g', c);
        if (cur && animate && c !== '' && !reduceMotion() && !document.hidden) {
          cur.classList.add('sbx-out');
          g.classList.add('sbx-in');
          digits[i].append(g);
          const old = cur;
          setTimeout(() => old.remove(), 700);
          requestAnimationFrame(() => requestAnimationFrame(() => g.classList.remove('sbx-in')));
        } else {
          digits[i].replaceChildren(g);
        }
        glyphs[i] = g;
      }
    };
    let lastMinute = -1, driftStep = -1;
    const drift = () => {
      if (o.drift === false || editing) return; // the editor holds the page still
      const step = Math.floor(Date.now() / DRIFT_MS) % DRIFT.length;
      if (step === driftStep) return;
      driftStep = step;
      root.style.setProperty('--sbx-dx', `${DRIFT[step][0]}%`);
      root.style.setProperty('--sbx-dy', `${DRIFT[step][1]}%`);
    };
    const render = () => {
      drift();
      advance(); rollDay();
      const now = new Date();
      const p = phaseNow();
      root.classList.toggle('pomo', !!p);
      root.classList.toggle('pomo-break', !!p && p.kind !== 'work');
      const night = nightNow();
      if (isBreak !== (!!p && p.kind !== 'work') || isNight !== night) { isBreak = !!p && p.kind !== 'work'; isNight = night; applyColor(); }
      root.classList.toggle('pomo-paused', !!pomo?.pausedAt);
      if (p) {
        const secs = Math.ceil(p.left / 1000);
        const mm = Math.floor(secs / 60), ss = secs % 60;
        setDigits((mm < 10 ? ' ' : '') + String(Math.min(mm, 99)) + pad(ss));
        setText(ap, '');
        setText(phaseEl, pomo.pausedAt ? 'Paused · tap to resume'
          : `${PHASE_LABEL[p.kind]}${p.kind === 'work' ? ` · ${p.block}/${conf.cycles}` : ''}`);
        setText(focusBtn, root.dataset.face === 'sumi' ? 'stop' : '■ Stop');
      } else {
        const H = now.getHours(), h12 = hour12();
        const hh = h12 ? String(H % 12 || 12) : pad(H);
        setDigits((hh.length === 1 ? ' ' : '') + hh + pad(now.getMinutes()));
        setText(ap, h12 ? clockPeriod(now) : '');
        setText(phaseEl, '');
        setText(focusBtn, root.dataset.face === 'sumi' ? `${conf.workMin} min` : `▶ Focus ${conf.workMin}`);
      }
      // a running session keeps the panel out of the night screen until it ends or is paused
      globalThis.__sbxFocusing = !!p && !pomo.pausedAt;
      setText(blocksN, `${log.today}/${goal}`);
      // no motive line any more; the row keeps an empty spacer between Focus and AI
      // the date only changes with the minute (the clock itself sets the pace of everything else)
      const minute = Math.floor(now.getTime() / MIN);
      if (minute !== lastMinute) {
        lastMinute = minute;
        setText(dayEl, now.toLocaleDateString(LOCALE, { weekday: 'short' }).replace('.', '').toUpperCase());
        setText(dateEl, ' ' + now.getDate());
        setText(dateLine, root.dataset.face === 'sumi'
          ? `${now.toLocaleDateString(LOCALE, { weekday: 'short' }).replace('.', '')} ${pad(now.getDate())} ${now.toLocaleDateString(LOCALE, { month: 'short' }).replace('.', '')} · ${'日月火水木金土'[now.getDay()]}`
          : now.toLocaleDateString(LOCALE, { weekday: 'short', day: 'numeric', month: 'short' }));
      }
    };
    let wxIconKey = null;
    const renderWeather = () => {
      const l = wxLines();
      setText(tempEl, l ? l.temp : '');
      wxBtn.hidden = !l;
      if (!l) return;
      if (wxIconKey !== l.icon) { wxIconKey = l.icon; wxIc.replaceChildren(emo(l.icon)); }
      setText(wxNow, l.temp);
      wxBtn.dataset.label = String(cfg.weather?.city || '').split(',')[0].toUpperCase();
      const feels = D.weather?.current?.apparent_temperature;
      wxFeels.hidden = feels == null;
      setText(wxFeelsN, feels != null ? `${wxDeg(feels)}°` : '');
      wxBtn.setAttribute('aria-label', `Weather ${l.temp}, ${feels != null ? t('wx.feelsLike', { deg: wxDeg(feels) }) + ', ' : ''}${l.desc}`);
    };
    const ring = (pct, color) => {
      const r = 15.9155, c = Math.max(0, Math.min(100, pct));
      const el = h('span', 'sbx-ring');
      el.innerHTML = `<svg viewBox="0 0 36 36" aria-hidden="true"><circle cx="18" cy="18" r="${r}" class="bg"/>` +
        `<circle cx="18" cy="18" r="${r}" class="fg" stroke="${color}" stroke-dasharray="${c} 100" transform="rotate(-90 18 18)"/></svg>`;
      return el;
    };
    const untilWords = (ms) => {
      if (!(ms > 0)) return '';
      const m = Math.round(ms / MIN);
      return m < 60 ? `${m}m` : m < 48 * 60 ? `${Math.floor(m / 60)}h ${pad(m % 60)}m` : `${Math.round(m / 1440)}d`;
    };
    const renderQuota = () => {
      const items = quotaProviders().filter((x) => !x.error && x.limits?.length).slice(0, 2).map((p) => {
        const lim = p.limits[0];
        const pct = Math.round(lim.percent);
        const color = pct >= 90 ? '#ff453a' : pct >= 70 ? '#ff9f0a' : '#30d158';
        const name = String(p.id).split('@')[0] === 'claude' ? '✳' : (p.name || p.id).slice(0, 1);
        if (root.dataset.face === 'sumi') {
          const bar = h('span', 'sbx-ai-bar', h('i'));
          bar.firstChild.style.width = `${Math.max(0, Math.min(100, pct))}%`;
          return h('span', 'sbx-ai-item', h('span', 'sbx-lbl', String(p.name || p.id).split('@')[0].toUpperCase()), h('b', '', `${pct}%`), bar);
        }
        return h('span', 'sbx-ai-item', ring(pct, color), h('span', 'sbx-ai-ic', name), h('b', '', `${pct}%`),
          h('span', 'sbx-ai-reset', untilWords((lim.resetsAt || 0) - Date.now())));
      });
      aiBtn.hidden = items.length === 0;
      aiBtn.replaceChildren(...items);
    };

    render(); renderWeather(); renderQuota(); syncMedia();
    return {
      needs: W.standby.needs,
      update(kind, background) {
        if (kind === 'tick') {
          render(); syncMedia(); if (new Date().getSeconds() === 0) renderQuota();
          if (lyricsOn) { const d = new Date(); lyTime.textContent = fmtClock(d.getHours(), d.getMinutes()); }
        }
        else if (kind === 'state') syncMedia();
        else if (kind === 'weather') renderWeather();
        else if (kind === 'quotas') renderQuota();
        // the media panel: nothing while it is hidden, and its position at most once a second while it shows (the time
        // on it only changes once a second); the 250 ms refresh and the once-a-second state were repainting it all the time
        if (mediaNeeds.includes(kind)) {
          if (kind === 'fast') {
            const sec = Math.floor(Date.now() / 1000);
            if (shown && sec !== lastFastSec) { lastFastSec = sec; mediaUpdate(kind, background); }
          } else if (kind === 'state') {
            const key = stateKey(), now = Date.now();
            if (shown && (key !== lastStateKey || now - lastStateAt > 10_000)) { lastStateKey = key; lastStateAt = now; mediaUpdate(kind, background); }
          } else mediaUpdate(kind, background);
        }
        // the lyrics follow the position on every refresh (cheap: only a new line touches the page) while media shows
        if (lyricsInst && shown && (kind === 'state' || kind === 'fast' || kind === 'media')) { lyricsUpdate(kind); syncLyrics(); }
      },
      destroy() { try { altFace?.destroy(); } catch (_) {} globalThis.__sbxFocusing = false; clearTimeout(holdTimer); clearTimeout(editTimer); try { mediaInst.destroy?.(); } catch (_) {} },
    };
  },
};

// The agent keeps only widget types it knows (its catalog), so StandBy rides on the clock widget:
// a clock with options.face = "playful" | "tall" becomes the StandBy clock; any other clock is unchanged.
const plainClock = W.clock.create;
W.clock.create = function (box, ctx) {
  if (FACES.includes(ctx?.o?.face)) {
    box.classList.add('w-standby');
    // StandBy stays on true black (OLED) whatever the theme's paper is: the page around it too
    requestAnimationFrame(() => box.closest('.page')?.classList.add('oled'));
    return W.standby.create(box, ctx);
  }
  return plainClock.call(this, box, ctx);
};
