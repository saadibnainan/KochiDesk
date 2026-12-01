# Troubleshooting

Start with `kochidesk doctor` — it checks each part and prints a fix. Then `kochidesk logs`.

| Problem | What to do |
|---|---|
| Phone not in `adb devices` | Data cable (not charge-only); USB debugging on; Linux: `android-udev` rules; try another port. |
| `unauthorized` | Unlock the phone and accept the prompt. Never shown? Developer options › Revoke USB debugging authorisations, replug. |
| Panel: "cannot reach the computer" | `kochidesk status`. USB: `adb reverse --list` must show `tcp:8775` (the agent adds it within seconds). Wi-Fi: same network, firewall rule for 8776, or `kochidesk connect`. |
| Panel connected but keys, links and shortcuts do nothing | The agent started before your desktop: `kochidesk restart`. |
| Settings page says it needs the key | Open it with `kochidesk settings` (the address carries the key once, then a cookie). |
| Trackpad does nothing | See LINUX.md › Trackpad (python-evdev + /dev/uinput). `systemctl --user status kochidesk-input`. |
| Weather says unavailable | Weather is off by default: Settings › Internet › Weather, then set the location under Weather. |
| AI limits missing | Settings › Internet › AI usage. Sessions and approvals work without it. |
| Radio refuses to play | Settings › Internet › Internet radio. |
| Phone screen never turns off | KochiDesk keeps it on only while the app is in front. If it stays on everywhere: `adb shell settings get global stay_on_while_plugged_in` should be `0` (`adb shell settings put global stay_on_while_plugged_in 0`). |
| `INSTALL_FAILED_UPDATE_INCOMPATIBLE` | A copy signed with another key is installed: `adb uninstall io.github.saadibnainan.kochidesk`, then install again. |
