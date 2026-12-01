# Changelog

## Unreleased

- **Weather:** night icons for partly cloudy, drizzle, light rain and showers (moon instead of sun after dark), on
  StandBy, the weather widgets and the hourly forecast.
- **StandBy:** the weather pill shows the feels-like temperature (thermometer icon, °C/°F) instead of today's high
  and low, also beside the media panel. The name tag is styled like the date (same font, size and grey) on the same line.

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
