#!/usr/bin/env bash
# Build KochiDesk locally: the agent and the phone app. Nothing is downloaded except the .NET and Gradle packages the
# build itself needs.
#
#   scripts/build.sh                 Linux agent (x64) + phone app → dist/
#   scripts/build.sh --release       also the experimental Windows and macOS agents, SHA256SUMS and a shareable zip
#   scripts/build.sh --private-fonts include fonts from private-fonts/ in the phone app (personal builds only: those
#                                    fonts may not be shared, so never hand this APK to anyone)
#
# The phone app is signed with the key in $KOCHIDESK_KEY_DIR (default ~/.local/share/kochidesk-build: keystore.p12 +
# password; made on the first build). Keep that folder: an app signed with another key cannot update this one.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
dist="$root/dist"
proj="$root/agent/KochiDesk.Agent/KochiDesk.Agent.csproj"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$proj" | head -1)"
keydir="${KOCHIDESK_KEY_DIR:-$HOME/.local/share/kochidesk-build}"
release=0 private=0
for a in "$@"; do
  case "$a" in --release) release=1 ;; --private-fonts) private=1 ;; -h|--help) sed -n 2,12p "$0"; exit 0 ;;
    *) echo "build.sh: unknown option $a" >&2; exit 2 ;; esac
done
need() { command -v "$1" >/dev/null || { echo "build.sh: $1 is needed ($2)" >&2; exit 1; }; }
need dotnet ".NET 10 SDK with the ASP.NET Core targeting pack; Arch: pacman -S dotnet-sdk aspnet-targeting-pack"
need keytool "JDK 17; Arch: pacman -S jdk17-openjdk"
need python3 "Python 3"
export JAVA_HOME="${JAVA_HOME:-/usr/lib/jvm/java-17-openjdk}"
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Android/Sdk}"
[ -d "$ANDROID_HOME" ] || { echo "build.sh: Android SDK not found at $ANDROID_HOME (set ANDROID_HOME)" >&2; exit 1; }

# ---- signing key (made once, kept outside the repository)
if [ ! -f "$keydir/keystore.p12" ]; then
  echo "• making the signing key in $keydir (back this folder up)"
  mkdir -p "$keydir"; chmod 700 "$keydir"
  (umask 077; head -c 32 /dev/urandom | base64 | tr -d '/+=\n' | head -c 32 > "$keydir/password")
  keytool -genkeypair -keystore "$keydir/keystore.p12" -storetype PKCS12 -alias kochidesk -keyalg RSA -keysize 4096 \
    -validity 36500 -dname "CN=KochiDesk" -storepass "$(cat "$keydir/password")" -keypass "$(cat "$keydir/password")" >/dev/null
  chmod 600 "$keydir/keystore.p12"
fi
export KOCHIDESK_STORE_FILE="$keydir/keystore.p12" KOCHIDESK_KEY_ALIAS=kochidesk
KOCHIDESK_STORE_PASSWORD="$(cat "$keydir/password")"; export KOCHIDESK_STORE_PASSWORD KOCHIDESK_KEY_PASSWORD="$KOCHIDESK_STORE_PASSWORD"

rm -rf "$dist"; mkdir -p "$dist"

# ---- phone app
fonts="$root/android/app/src/main/assets/www/fonts"
added=()
cleanup() { local f; for f in "${added[@]:-}"; do if [ -n "$f" ]; then rm -f "$f"; fi; done; return 0; }
trap cleanup EXIT
if [ "$private" = 1 ]; then
  for f in "$root"/private-fonts/*; do [ -e "$f" ] || continue; [ -e "$fonts/$(basename "$f")" ] && continue; cp "$f" "$fonts/"; added+=("$fonts/$(basename "$f")"); done
  echo "• personal build: ${#added[@]} private font(s) included — do not share this APK"
fi
echo "• phone app $version"
(cd "$root/android" && ./gradlew -q --no-daemon assembleRelease)
apk="$dist/KochiDesk-$version.apk"
cp "$root/android/app/build/outputs/apk/release/app-release.apk" "$apk"
cleanup; added=()

# ---- agent
publish() { # publish <rid>
  local rid="$1" out="$dist/agent-$1"
  echo "• agent $version ($rid)"
  dotnet publish "$proj" -c Release -f net10.0 -r "$rid" --self-contained true -p:PublishSingleFile=true \
    -o "$out" --nologo -v q --disable-build-servers >/dev/null
  rm -f "$out"/*.pdb
  cp "$apk" "$out/"
}
publish linux-x64
if [ "$release" = 1 ]; then
  publish linux-arm64; publish win-x64; publish osx-arm64; publish osx-x64
  for d in "$dist"/agent-win-x64 "$dist"/agent-osx-*; do
    printf 'EXPERIMENTAL: built on Linux, not tested on this system. See docs/OTHER-SYSTEMS.md.\n' > "$d/EXPERIMENTAL.txt"
  done
fi

# ---- fingerprint of the signing certificate (published in the docs so a copy can be checked)
fp=$(keytool -list -keystore "$keydir/keystore.p12" -storepass "$KOCHIDESK_STORE_PASSWORD" -alias kochidesk -v 2>/dev/null \
  | awk -F': ' '/SHA256:/ {print $2; exit}')
echo "$fp" > "$dist/SIGNING-CERT-SHA256.txt"

if [ "$release" = 1 ]; then
  [ "$private" = 0 ] || { echo "build.sh: a --release bundle is for sharing; build it without --private-fonts" >&2; exit 1; }
  echo "• shareable bundle"
  bundle="$dist/KochiDesk-$version"
  mkdir -p "$bundle"
  cp -r "$dist"/agent-* "$apk" "$dist/SIGNING-CERT-SHA256.txt" "$bundle/"
  cp -r "$root/linux" "$root/docs" "$root/scripts" "$root/README.md" "$root/AGENTS.md" "$root/SECURITY.md" "$root/LICENSE" "$root/NOTICE" "$bundle/"
  (cd "$bundle" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
  # python's zipfile keeps the executable bits (zip is not always installed)
  (cd "$dist" && python3 - "KochiDesk-$version" <<'PY'
import os, sys, zipfile
root = sys.argv[1]
with zipfile.ZipFile(root + ".zip", "w", zipfile.ZIP_DEFLATED) as z:
    for d, _, files in os.walk(root):
        for f in sorted(files):
            p = os.path.join(d, f)
            info = zipfile.ZipInfo.from_file(p)
            info.compress_type = zipfile.ZIP_DEFLATED
            with open(p, "rb") as fh: z.writestr(info, fh.read())
PY
  )
  (cd "$dist" && sha256sum "KochiDesk-$version.zip" > "KochiDesk-$version.zip.sha256")
fi
echo "done → $dist"
ls -1 "$dist"
