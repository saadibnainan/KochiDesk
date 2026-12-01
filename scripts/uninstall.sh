#!/usr/bin/env bash
# Remove KochiDesk from this computer (and, with --phone, the app from connected phones).
# Your settings stay in ~/.config/KochiDesk unless you pass --purge.
set -euo pipefail
phone=0 purge=0
for a in "$@"; do case "$a" in --phone) phone=1 ;; --purge) purge=1 ;; *) echo "usage: uninstall.sh [--phone] [--purge]" >&2; exit 2 ;; esac; done
UNITS="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
systemctl --user disable --now kochidesk.service kochidesk-input.service kochidesk-adb.service 2>/dev/null || true
rm -f "$UNITS"/kochidesk.service "$UNITS"/kochidesk-input.service "$UNITS"/kochidesk-adb.service
systemctl --user daemon-reload
if [ "$phone" = 1 ] && command -v adb >/dev/null; then
  for p in $(adb devices | awk 'NR>1 && $2=="device" {print $1}'); do
    adb -s "$p" reverse --remove tcp:8775 2>/dev/null || true
    adb -s "$p" uninstall io.github.saadibnainan.kochidesk && echo "removed the app from $p"
  done
fi
rm -f "$HOME/.local/bin/kochidesk"
rm -rf "$HOME/.local/share/KochiDesk"
[ "$purge" = 1 ] && rm -rf "${XDG_CONFIG_HOME:-$HOME/.config}/KochiDesk"
echo "KochiDesk removed${purge:+}. $([ "$purge" = 1 ] && echo "Settings deleted." || echo "Settings kept in ~/.config/KochiDesk.")"
