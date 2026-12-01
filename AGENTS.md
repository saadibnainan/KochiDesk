# AGENTS.md — setting up KochiDesk for a user

You are an AI coding agent helping someone install or fix KochiDesk: an Android phone as a desk panel for their computer,
over USB or local Wi-Fi. Follow these steps in order. Each step has a command, what success looks like, and what to do
when it fails. Linux is the supported system; for Windows or macOS read docs/OTHER-SYSTEMS.md first and tell the user
those builds are experimental.

## Rules

1. **Never run `sudo` yourself.** Commands that need root are listed below; show them to the user and let them run them
   (in Claude Code: ask them to type `! <command>`). A `sudo` from an agent without a terminal can lock the account.
2. **Ask before** changing the firewall, installing system packages, or uninstalling anything.
3. **Never inject keystrokes** (ydotool/xdotool key presses) to test the Remote keyboard — it can wedge the user's
   keyboard session. Test the trackpad with a small mouse move only, and only if the user agrees.
4. **Do not print the local key** (`~/.config/KochiDesk/local-key`) or the settings link that contains it into logs,
   issues or chat. Use `kochidesk api …`, which sends it for you.
5. KochiDesk is offline by default. Turn on an internet feature (Settings › Internet: weather, AI usage, radio) only when
   the user asks for it.

## What to ask the user first

- Phone model and Android version (Settings › About phone). Android 11+ can use Wi-Fi without a cable.
- USB cable or Wi-Fi? (USB is the most reliable; Wi-Fi needs both devices on the same network.)
- Their Linux distribution and desktop (Hyprland, GNOME, KDE, …) — only the trackpad's desktop swipe is Hyprland-specific.
- Whether they have a built `dist/` or a `KochiDesk-<version>` bundle, or need to build from source.

## Step 1 — prerequisites

```sh
command -v adb curl jq python3 systemctl
```
Missing `adb` → user runs one of: `sudo pacman -S android-tools android-udev` (Arch) · `sudo apt install adb`
(Debian/Ubuntu) · `sudo dnf install android-tools` (Fedora). Missing curl/jq → install those packages the same way.

## Step 2 — the build

If the folder has `agent-linux-x64/KochiDeskAgent` (a bundle) or `dist/agent-linux-x64/KochiDeskAgent`, skip to step 3.
Otherwise build (docs/BUILD.md lists the SDKs):
```sh
scripts/build.sh
```
Success: it ends with `done → …/dist` and lists `KochiDesk-<version>.apk` and `agent-linux-x64`.

## Step 3 — phone preparation (the user does this on the phone)

1. Settings › About phone › tap **Build number** 7 times.
2. Settings › Developer options › **USB debugging** on (cable), or **Wireless debugging** on (Wi-Fi).
3. Cable: plug in with a *data* cable, accept **Allow USB debugging?** and tick *Always allow*.

Check: `adb devices` lists the phone as `device`. `unauthorized` = the prompt was not accepted yet. Nothing listed =
charge-only cable, or (Linux) missing udev rules (`android-udev` package).

## Step 4 — install

```sh
scripts/install.sh --yes            # USB
scripts/install.sh --yes --wifi     # Wi-Fi: interactive (needs the pairing code from the phone)
scripts/install.sh --yes --no-phone # computer side only
```
Each step prints `==> …` then `OK`/`FAIL`. On FAIL, the line says what to do. The installer prints any root-only steps
(python-evdev and a udev rule for the trackpad) — pass them to the user.

For Wi-Fi without the installer: `kochidesk pair` (asks for the IP:port and six-digit code from *Wireless debugging ›
Pair device with pairing code*), then `kochidesk connect`.

## Step 5 — verify

```sh
kochidesk doctor
```
Every line is `OK`, `WARN` (works, optional part missing) or `FAIL` (with the fix). Expect: agent running, local key
0600, the phone has the app, a USB tunnel `tcp:8775` (USB only).

Then ask the user to look at the phone: the panel should show a clock page within a few seconds. Open the settings for
them with `kochidesk settings` (it hands the browser the local key once; do not copy the URL anywhere).

## Common fixes

| Symptom | Fix |
|---|---|
| `adb: device unauthorized` | Unlock the phone, accept the prompt; if it never shows: Developer options › Revoke USB debugging authorisations, replug. |
| Panel says it cannot reach the computer | `kochidesk status`; `kochidesk restart`; on USB check `adb reverse --list` shows `tcp:8775`. |
| Keys/links do nothing, panel looks connected | The agent started before the desktop session: `kochidesk restart` (the unit waits for `graphical-session.target`). |
| Trackpad does nothing | `kochidesk doctor` → trackpad line; needs `/dev/uinput` access + python-evdev (root steps from the installer). |
| `install failed … signatures do not match` | A differently signed KochiDesk is installed: `adb uninstall io.github.saadibnainan.kochidesk`, then `kochidesk install-apk`. |
| Wi-Fi phone drops | `systemctl --user status kochidesk-adb` (it reconnects over mDNS every 15 s); re-pair with `kochidesk pair` after a phone reset. |

More: docs/TROUBLESHOOTING.md. Logs: `kochidesk logs`.

## Useful API calls (local key sent for you)

```sh
kochidesk api GET /api/info                 # version, connected, paths
kochidesk api GET /api/settings             # full settings (JSON)
kochidesk notify "Title" "text"             # a note on the phone
kochidesk profile export layout.json        # back up the layout
```
