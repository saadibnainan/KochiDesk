# Phone over USB

The most reliable setup: the phone charges and talks to the computer over one cable.

1. **Developer options** — Settings › About phone › tap *Build number* 7 times (on some phones: Settings › About phone ›
   Software information › Build number).
2. **USB debugging** — Settings › System › Developer options › *USB debugging* on.
3. **Cable** — a *data* cable (charge-only cables show nothing). Plug it in, unlock the phone, accept
   **Allow USB debugging?** and tick *Always allow from this computer*.
4. **Check** — `adb devices` shows the phone as `device`.
5. **Install** — `scripts/install.sh --usb` (or `kochidesk install-apk` if the computer side is already installed).

How it works: the agent runs `adb reverse tcp:8775 tcp:<its USB port>`, so the app reaches the computer at
`127.0.0.1:8775` on the phone. The link is TLS with a certificate the app pins, and the agent reads the app's key over adb.

Tips
- Some phones need *Developer options › Default USB configuration › File transfer* for adb to stay connected.
- Keep the phone on the charger: Settings › Internet stays off, so the panel uses little power, and the screen stays on
  only while KochiDesk is in front (normal screen timeout otherwise).
- Linux without the `android-udev` rules: adb shows `no permissions` — install `android-udev` (Arch) or your distro's
  equivalent and replug.
