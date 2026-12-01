#!/usr/bin/env bash
# Install KochiDesk on Linux for the current user and set up the phone. Run it from the source checkout (after
# scripts/build.sh) or from an unzipped KochiDesk-<version> bundle. It never uses sudo: anything that needs root is
# printed for you to run, once.
#
#   scripts/install.sh            agent + helpers + services; then the phone over USB if one is plugged in
#   scripts/install.sh --usb      wait for a phone on USB, install the app
#   scripts/install.sh --wifi     pair a phone over Wi-Fi (Wireless debugging), install the app
#   scripts/install.sh --yes      do not ask before each step (for AI agents and scripts)
#   scripts/install.sh --no-phone only the computer side
#
# Every step prints "==> what it does" first and "OK"/"FAIL" after, so a person or an AI agent can follow along.
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
mode=auto yes=0
for a in "$@"; do
  case "$a" in --usb) mode=usb ;; --wifi) mode=wifi ;; --no-phone) mode=none ;; --yes|-y) yes=1 ;;
    -h|--help) sed -n 2,13p "$0"; exit 0 ;; *) echo "install.sh: unknown option $a" >&2; exit 2 ;; esac
done
KD_HOME="$HOME/.local/share/KochiDesk"
UNITS="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
step() { echo; echo "==> $*"; }
ok() { echo "OK    $*"; }
fail() { echo "FAIL  $*" >&2; exit 1; }
ask() { [ "$yes" = 1 ] && return 0; local r; read -r -p "$1 [Y/n] " r; [ -z "$r" ] || [[ "$r" =~ ^[Yy] ]]; }

# ---- where the build is: a bundle has agent-linux-<arch>/ at its top, a checkout has it in dist/
arch=$(uname -m); case "$arch" in x86_64) rid=linux-x64 ;; aarch64|arm64) rid=linux-arm64 ;; *) fail "unsupported CPU $arch" ;; esac
agent=""
for d in "$here/agent-$rid" "$here/dist/agent-$rid"; do [ -x "$d/KochiDeskAgent" ] && agent="$d" && break; done
[ -n "$agent" ] || fail "no built agent for $rid — run scripts/build.sh first (or use a KochiDesk bundle)"
apk=$(ls -t "$agent"/KochiDesk-*.apk 2>/dev/null | head -1 || true)

step "checking what this computer has"
command -v adb >/dev/null && ok "adb" || fail "adb is missing. Install it once, then run this again:
      Arch/CachyOS: sudo pacman -S android-tools android-udev
      Debian/Ubuntu: sudo apt install adb
      Fedora: sudo dnf install android-tools"
for t in curl jq; do command -v $t >/dev/null && ok "$t" || fail "$t is missing (install the '$t' package)"; done
command -v systemctl >/dev/null && systemctl --user show-environment >/dev/null 2>&1 && ok "systemd user session" \
  || fail "no systemd user session: start $KD_HOME/app/KochiDeskAgent from your desktop's autostart instead (docs/LINUX.md)"

step "installing the agent and helpers into $KD_HOME"
ask "Install KochiDesk for $(id -un)?" || exit 0
systemctl --user stop kochidesk 2>/dev/null || true
mkdir -p "$KD_HOME"/{app,bin,shims,docs} "$UNITS" "$HOME/.local/bin"
rm -rf "$KD_HOME/app.new"; cp -r "$agent" "$KD_HOME/app.new"; rm -rf "$KD_HOME/app"; mv "$KD_HOME/app.new" "$KD_HOME/app"
find "$here/linux/bin" "$here/linux/hyprland" -maxdepth 1 -type f -exec install -m 755 -t "$KD_HOME/bin/" {} +
find "$here/linux/shims" -maxdepth 1 -type f -exec install -m 755 -t "$KD_HOME/shims/" {} +
cp -r "$here"/docs/. "$KD_HOME/docs/" 2>/dev/null || true
cp "$here/README.md" "$KD_HOME/docs/README.md" 2>/dev/null || true
ln -sf "$KD_HOME/bin/kochidesk" "$HOME/.local/bin/kochidesk"
[ -d "$here/.git" ] && echo "$here" > "$KD_HOME/source"
install -m 644 "$here"/linux/systemd/*.service "$UNITS/"
ok "agent $(basename "$(dirname "$agent/x")") → $KD_HOME/app; command: kochidesk"
case ":$PATH:" in *":$HOME/.local/bin:"*) ;; *) echo "NOTE  add ~/.local/bin to your PATH to use the kochidesk command" ;; esac

step "starting the services"
systemctl --user daemon-reload
systemctl --user enable kochidesk.service kochidesk-adb.service >/dev/null 2>&1
if [ -w /dev/uinput ] && python3 -c 'import evdev' 2>/dev/null; then
  systemctl --user enable --now kochidesk-input.service >/dev/null 2>&1 && ok "trackpad and remote keys (kochidesk-input)"
else
  echo "NOTE  the Trackpad and remote arrow keys need a one-time root step (everything else works without it):"
  echo "        python-evdev:   Arch: sudo pacman -S python-evdev · Debian/Ubuntu: sudo apt install python3-evdev"
  echo "        /dev/uinput:    echo 'KERNEL==\"uinput\", TAG+=\"uaccess\"' | sudo tee /etc/udev/rules.d/70-kochidesk-uinput.rules"
  echo "                        sudo udevadm control --reload && sudo udevadm trigger /dev/uinput"
  echo "        then:           systemctl --user enable --now kochidesk-input"
fi
systemctl --user start kochidesk-adb.service
# the desktop session may already be running: start now as well as at every login
systemctl --user start kochidesk.service
for i in $(seq 1 30); do [ -r "${XDG_CONFIG_HOME:-$HOME/.config}/KochiDesk/local-key" ] && "$KD_HOME/bin/kochidesk" api GET /api/info >/dev/null 2>&1 && break; sleep 1; done
"$KD_HOME/bin/kochidesk" api GET /api/info >/dev/null 2>&1 && ok "agent running on http://127.0.0.1:8775" || fail "the agent did not start — kochidesk logs"

[ "$mode" = none ] && { step "done (computer side). Next: kochidesk doctor"; exit 0; }

phones() { adb devices | awk 'NR>1 && $2=="device" {print $1}'; }
if [ "$mode" = wifi ]; then
  step "pairing a phone over Wi-Fi"
  "$KD_HOME/bin/kochidesk" pair
elif [ "$mode" = usb ] || [ -z "$(phones)" ]; then
  step "waiting for a phone on USB"
  cat <<'EOF'
On the phone (once):
  1. Settings › About phone › tap "Build number" 7 times (Developer options appear).
  2. Settings › Developer options › turn on "USB debugging".
  3. Plug the phone into this computer with a data cable and accept "Allow USB debugging?" (tick "Always allow").
EOF
  for i in $(seq 1 120); do [ -n "$(phones)" ] && break; adb devices | grep -q unauthorized && [ $((i % 10)) = 1 ] && echo "…accept the prompt on the phone"; sleep 2; done
  [ -n "$(phones)" ] || fail "no phone appeared on USB (check the cable: charge-only cables do not work). Run this again when ready."
fi
[ -n "$(phones)" ] || fail "no phone connected"
ok "phone: $(phones | tr '\n' ' ')"

step "installing the phone app"
[ -n "$apk" ] || fail "no APK next to the agent — run scripts/build.sh"
"$KD_HOME/bin/kochidesk" install-apk "$apk"
sleep 5
step "checking"
"$KD_HOME/bin/kochidesk" doctor || true
echo
echo "Done. Open the settings with:  kochidesk settings"
