# Linux details

## What the installer puts where

| Path | What |
|---|---|
| `~/.local/share/KochiDesk/app/` | the agent (`KochiDeskAgent`) and the phone app's APK |
| `~/.local/share/KochiDesk/bin/` | `kochidesk` (also linked into `~/.local/bin`), `kochidesk-input`, `kochidesk-key`, `kochidesk-adb-reconnect`, Hyprland helpers |
| `~/.local/share/KochiDesk/shims/` | `xdotool` and `xset` stand-ins, first on the agent's PATH only |
| `~/.local/share/KochiDesk/agent.log` | the log (`kochidesk logs`) |
| `~/.config/KochiDesk/` | `config.json` (settings), `local-key` (0600), certificates |
| `~/.config/systemd/user/kochidesk*.service` | the user services |

## Services

- `kochidesk` — the agent. Starts with the graphical session (`graphical-session.target`), so it always has
  `WAYLAND_DISPLAY`/`DISPLAY`. `KillMode=process`: apps you open from the panel survive an agent restart.
- `kochidesk-input` — virtual trackpad and keyboard (uinput). Optional.
- `kochidesk-adb` — reconnects a Wireless-debugging phone. Harmless with USB only.

## Trackpad and remote keys

The agent moves the pointer through `xdotool`, which does not work on Wayland. KochiDesk ships a stand-in that hands
each move to `kochidesk-input`, a small daemon with its own high-resolution virtual pointer (smooth scrolling like a
laptop touchpad) and a keyboard for the arrow, backspace, delete, home and end keys (held keys repeat at your desktop's
rate). It needs, once, as root:

```sh
# python-evdev
sudo pacman -S python-evdev          # Arch / CachyOS
sudo apt install python3-evdev       # Debian / Ubuntu
sudo dnf install python3-evdev       # Fedora
# write access to /dev/uinput for the person at the seat
echo 'KERNEL=="uinput", TAG+="uaccess"' | sudo tee /etc/udev/rules.d/70-kochidesk-uinput.rules
sudo udevadm control --reload && sudo udevadm trigger /dev/uinput
```
Then `systemctl --user enable --now kochidesk-input`. Without it everything else works.

Three-finger swipe left/right switches desktops on **Hyprland** (`kochidesk-ws-step`, works with both hyprland.conf and
Lua configs). On other desktops it does nothing; add your own shortcut with the desktop's command if you want it.

## Screen off

The *Screen off* key calls `xset dpms force off`; the shim turns that into what your session understands: Ryoku's
`ryoku-idle`, Hyprland's `dpms`, niri's `power-off-monitors`, KDE's *Turn Off Screen*, or real `xset` on X11.

## Updating

There is no update server. Build the new version (`kochidesk build`, or get a new bundle) and run `scripts/install.sh`
again; your settings in `~/.config/KochiDesk` are kept. The phone app updates with `kochidesk install-apk`.

## Uninstall

`scripts/uninstall.sh` removes the agent, services and helpers (settings kept); `--phone` also removes the app from
connected phones, `--purge` also deletes the settings.

## Voice typing with the phone's microphone

The Phone mic widget can type what you say into the window in front. The computer does the speech to text with a program
you choose, so this is off until you set one up. With [faster-whisper](https://github.com/SYSTRAN/faster-whisper):

```sh
python3 -m venv ~/.local/share/kochidesk-dictate
~/.local/share/kochidesk-dictate/bin/pip install faster-whisper 'av<17'
```

Save this as `~/.local/share/kochidesk-dictate/transcribe.py`. The first run downloads the model; after that it works
offline. `small.en` is English only, `small` knows many languages.

```python
import sys
from faster_whisper import WhisperModel

model = WhisperModel("small.en", device="cpu", compute_type="int8")
segments, _ = model.transcribe(sys.argv[1], vad_filter=True)
print(" ".join(s.text.strip() for s in segments))
```

Run it once by hand on any audio file, so the model is there. Then set the command in `~/.config/KochiDesk/config.json`
(full paths; `{wav}` is the recording):

```json
"phoneMic": { "dictateCommand": ["/home/you/.local/share/kochidesk-dictate/bin/python", "/home/you/.local/share/kochidesk-dictate/transcribe.py", "{wav}"] }
```

Last, turn on "Type what I say" in the Phone mic widget's settings. Click where the text should go, tap **Type by voice**
on the phone, speak, and tap again. Leaving the page while it listens throws the recording away.
