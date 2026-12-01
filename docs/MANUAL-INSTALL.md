# Manual install (no scripts)

Everything `scripts/install.sh` does, by hand. Paths assume Linux x64; use `agent-linux-arm64` on ARM.

1. **Phone app**
   ```sh
   adb devices                                    # the phone must say "device"
   adb install -r KochiDesk-<version>.apk
   adb shell am start -n io.github.saadibnainan.kochidesk/.MainActivity
   ```
   Or copy the APK to the phone and open it (allow "Install unknown apps" for your file manager once).

2. **Agent**
   ```sh
   mkdir -p ~/.local/share/KochiDesk
   cp -r agent-linux-x64 ~/.local/share/KochiDesk/app
   ~/.local/share/KochiDesk/app/KochiDeskAgent      # runs in the foreground; Ctrl+C stops it
   ```
   It opens nothing by itself; the settings page is at `http://127.0.0.1:8775/?key=$(cat ~/.config/KochiDesk/local-key)`.

3. **Start at login** — copy `linux/systemd/kochidesk.service` to `~/.config/systemd/user/`, then
   `systemctl --user daemon-reload && systemctl --user enable --now kochidesk`. Without systemd, add the agent to your
   desktop's autostart.

4. **Helpers (optional)** — copy `linux/bin/*`, `linux/hyprland/*` to `~/.local/share/KochiDesk/bin/` and
   `linux/shims/*` to `~/.local/share/KochiDesk/shims/`; see LINUX.md for the trackpad service.

5. **Check** — `adb reverse --list` shows `tcp:8775` a few seconds after the agent sees the phone, and the panel shows
   its first page.
