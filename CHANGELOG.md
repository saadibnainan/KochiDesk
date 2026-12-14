# Changelog

## Unreleased

- **Voice typing:** the Phone mic widget can have a **Type by voice** button: tap, speak, tap again, and what you said is
  typed into the app in front. The computer does the speech to text itself with a program you choose, for example a local
  Whisper: set `phoneMic.dictateCommand` in `config.json` (program and arguments, `{wav}` is the recording, its output
  the text) and turn on "Type what I say" in the widget's settings. Off by default; the recording is deleted right away.
- **StandBy lyrics:** going back from the lyrics to the clock no longer leaves the lyrics drawn over it, and a tap on the
  clock brings them back again.

## 2.0.1 — 2026-12-09

Connection fixes: the panel no longer drops out every few minutes on wireless debugging.

- **No tunnel over wireless debugging:** when the phone is reached over Wi-Fi adb and Wi-Fi is on, the agent no longer
  sets an `adb reverse` rule there; the paired app talks to the agent directly on the Wi-Fi port, and adb is kept for
  phone control only. A Wi-Fi adb link stalls now and then, and each stall took the panel down for about two minutes.
  A USB cable still carries the panel as before.
- **Stale Wi-Fi adb links:** a link that is listed but stops answering is disconnected and connected again after three
  timed-out rounds.
- Make sure your firewall lets the phone reach the Wi-Fi port (8776 by default) from your local network.

## 2.0.0 — 2026-12-04

**Sumi** — the panel now speaks the Ryoku desktop's design language: rice-paper black, warm bone ink, one seal-red
accent, hairline panels, tracked mono labels and the display serif for the values that matter.

- **Design tokens:** `tokens.css` holds every colour role, font, radius, duration and easing; `sumi.css` restyles the
  shared panel pieces, so all widgets follow one look without being rewritten. Fraunces, Space Grotesk and JetBrains
  Mono ship with the panel.
- **Desktop theme sync:** the agent reads the desktop's palette (Ryoku, matugen and pywal files) and the phone follows
  it, contrast-safe. Seven looks to pick from: Sumi (ink black), Bone, Neon, Paper, Aizome, Matcha and Kinari; light
  looks flip the panel's ink. The old PhoneBox theme names migrate to "desktop".
- **StandBy:** the Sumi face is the default — a Fraunces clock with a gliding seconds rule, kanji date and weekday,
  labelled pills, the media column and its PAUSE block, all on true-black OLED with a slimmer page rail.
- **Page rail:** a full-width strip of mono page names with the 机 seal on the content edge; the seal, launcher icon,
  favicon and lockup are the new KochiDesk mark.
- **Settings:** a Hub-style rail with the 机 mark and grouped sections, search over every setting (Ctrl K or /), and a
  pending-changes panel that shows each change as "was → now" before Save or Revert. The layout editor is a ruled sheet.
- **Desk Control:** Bluetooth with its devices, Wi-Fi, night light, do not disturb, keep awake and the power profile,
  as Sumi value cells. A tile whose desktop tool is missing simply hides; actions go through the desktop's own tools.
- **Desktop mirror:** the compositor's workspaces (Hyprland, niri or sway) with the focused window, as Sumi cells; tap
  one to switch there. No compositor means no widget.
- **Notifications:** the agent mirrors the last twenty desktop notifications (read-only, through `dbus-monitor`) to the
  phone, as Sumi cards with app, summary, body and age; dismiss a card locally. No monitor means no widget.
- **Command palette:** pages and the computer's applications in one fuzzy search, opened with Ctrl/Cmd K or from the
  page rail. Linux now reads the XDG `.desktop` entries, so apps and their icons work there too.
- **Ambient mode:** after the set idle time the panel rests as a true-black face — the time, the date and a hairline
  foot with the next timer or countdown and the AI sessions waiting.
- **Weather:** night icons for partly cloudy, drizzle, light rain and showers (moon instead of sun after dark), on
  StandBy, the weather widgets and the hourly forecast.
- **StandBy:** the weather pill shows the feels-like temperature (thermometer icon, °C/°F) instead of today's high and
  low, also beside the media panel. The name tag is styled like the date (same font, size and grey) on the same line.
- **Branding:** PhoneBox branding is gone from the app and the panel; the upstream project's MIT attribution stays in
  `NOTICE`, `LICENSE` and the README.

## 1.1.0 — 2026-12-01

- **StandBy:** weather pill beside AI usage (now, today's high and low; opens the World page). The Dial face's date
  sits in the top-right corner, level with the name tag, instead of on the pill row.
- **Radio:** in grid view, a short widget's rows share its height, so no station is cut off.
- **Linux:** `kochidesk-adb-reconnect` restarts the adb server when a phone on USB exposes an ADB interface that adb does
  not list (boot race: adb started before udev granted access to a slow-enumerating phone).
- **Repository:** the `linux/bin` scripts are now tracked (an ignore rule for .NET `bin/` hid them); CI; contributing
  guide; private security reporting.

## 1.0.0 — 2026-12-01

First KochiDesk release, forked from PhoneBox v0.9.32 (plus local patches) by Ersin KOÇ. Upstream history up to the fork
is in docs/UPSTREAM-CHANGELOG.md.

- **Local only:** no update server; Settings › Internet gates weather, AI usage and radio (all off by default); no ping
  target by default; Wi-Fi pairing QR opens `kochidesk://pair` directly (no web page).
- **Security:** every local API request needs the 0600 `local-key` (header for scripts, HttpOnly cookie for the browser).
- **Trimmed:** Discord, Steam, OBS, Plex, Spotify, calendars, feeds, photos, cameras, stocks, Docker, lyrics and the
  iOS app removed; 435 dead CSS rules dropped.
- **StandBy:** new Dial and Blocks faces; face and name tag selectable in Settings.
- **Linux:** `kochidesk` command, `kochidesk-input` (smooth trackpad, real key repeat), Hyprland desktop swipe, screen-off
  shim for Wayland desktops, Wireless-debugging auto-reconnect, user services that start with the graphical session.
- **Defaults:** the screen stays on only while the app is open.
- Renamed: app id `io.github.saadibnainan.kochidesk`, ports 8775 (local) / 8776 (Wi-Fi), folders `KochiDesk`.
