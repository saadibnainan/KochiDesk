# Windows and macOS (experimental)

`scripts/build.sh --release` also builds `agent-win-x64`, `agent-osx-arm64` and `agent-osx-x64`. They come from the same
code PhoneBox ships for those systems, but **KochiDesk has not been tested on them**. Expect rough edges and report back.

Windows
1. Install adb ("SDK Platform Tools" from developer.android.com, add the folder to PATH).
2. Unzip `agent-win-x64` somewhere permanent, run `KochiDeskAgent.exe`; it lives in the tray.
3. `adb install -r KochiDesk-<version>.apk`. The settings page opens from the tray icon (it hands over the local key).

macOS
1. `brew install android-platform-tools`.
2. Copy `agent-osx-arm64` (Apple silicon) or `agent-osx-x64` (Intel) to a folder; the binary is not notarised, so the
   first start needs System Settings › Privacy & Security › *Open Anyway*.
3. `adb install -r KochiDesk-<version>.apk`; settings from the menu-bar icon.

The Linux helpers (kochidesk command, trackpad daemon, shims, services) are Linux-only.
