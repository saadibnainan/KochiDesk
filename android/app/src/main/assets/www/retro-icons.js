// Shortcut icons in the panel's own style: the Sumi line icons (thin ink strokes), so every key matches the theme
// whatever app it opens. A key is matched by its id, then by words in its label; unknown keys get a neutral mark.
import { icon } from './main.js';

const BY_ID = { terminal: 'terminal', files: 'folder', vscode: 'code', browser: 'globe', youtube: 'video', sigsys: 'trending-up',
  settings: 'settings', monitor: 'activity', mute: 'volume-x', monitoroff: 'moon', lock: 'lock' };
const WORDS = [[/term|shell|console/i, 'terminal'], [/file|folder|nautilus|dolphin/i, 'folder'], [/code|vim|editor/i, 'code'],
  [/browser|firefox|chrome|web/i, 'globe'], [/youtube|video|vlc|mpv|play/i, 'video'], [/chart|signal|graph|stock/i, 'trending-up'],
  [/setting|config|prefer/i, 'settings'], [/monitor|htop|btop|system/i, 'activity'], [/mute|silen/i, 'volume-x'],
  [/screen off|sleep|night|moon/i, 'moon'], [/lock/i, 'lock'], [/mic/i, 'mic'], [/^key |ctrl|keyboard/i, 'keyboard'],
  [/next|prev|desktop|workspace/i, 'arrow-right']];

export const themeIcon = (name) => icon(name, 'kx');
const pick = (id, label) => BY_ID[id] || WORDS.find(([re]) => re.test(label || ''))?.[1] || 'app-window';

function paint(root) {
  for (const k of root.querySelectorAll('.deck-grid .key')) {
    const ic = k.querySelector('.k-icon');
    if (!ic || ic.querySelector(':scope > .kx')) continue;
    ic.classList.add('k-theme');
    ic.replaceChildren(themeIcon(pick(k.dataset.id, k.querySelector('.k-label')?.textContent)));
  }
}
new MutationObserver(() => paint(document)).observe(document.documentElement, { childList: true, subtree: true });
queueMicrotask(() => paint(document));
