<p align="center"><img src="docs/brand/kochidesk-lockup.png" alt="KochiDesk" width="520"></p>

# KochiDesk

[![CI](https://github.com/saadibnainan/KochiDesk/actions/workflows/ci.yml/badge.svg)](https://github.com/saadibnainan/KochiDesk/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**Turn a spare Android phone into a desk panel for your computer** — an iPhone-StandBy-style clock, your AI coding
sessions and limits, system meters, a trackpad and keyboard, and one-tap shortcuts. The phone talks to a small agent on
your computer over a **USB cable** or **your own Wi-Fi**. Nothing goes through the internet unless you turn a feature on.

| | |
|---|---|
| **Works offline** | No account, no cloud, no telemetry, no update server. Weather, AI usage and radio are off until you switch them on (Settings › Internet). |
| **Phone** | Android 7 or newer. USB debugging (cable) or Wireless debugging (Android 11+, Wi-Fi). |
| **Computer** | Linux (tested: Arch/CachyOS, Hyprland). Windows and macOS builds are experimental — see [docs/OTHER-SYSTEMS.md](docs/OTHER-SYSTEMS.md). |
| **Voice typing** | Tap the phone, speak, and the text lands in the window in front; speech to text runs on your own computer. Off until you [set it up](docs/LINUX.md#voice-typing-with-the-phones-microphone). |
| **AI agents** | [AGENTS.md](AGENTS.md) is a step-by-step runbook any coding agent (Claude Code, Codex, …) can follow to set it up for you. |

## Quick start (Linux)

1. **Get the files** — download a `KochiDesk-<version>.zip` from [Releases](https://github.com/saadibnainan/KochiDesk/releases), or build from source:
   `scripts/build.sh` (needs .NET 10 SDK, JDK 17 and the Android SDK — see [docs/BUILD.md](docs/BUILD.md)).
2. **On the phone** — Settings › About phone › tap *Build number* 7 times, then Settings › Developer options › turn on
   **USB debugging** (or **Wireless debugging** for Wi-Fi).
3. **Install** — plug the phone in and run:
   ```sh
   scripts/install.sh          # USB (accept "Allow USB debugging?" on the phone)
   scripts/install.sh --wifi   # or over Wi-Fi: it walks you through pairing
   ```
   Then `kochidesk settings` opens the settings page, and `kochidesk doctor` checks everything.

Prefer to do it by hand? [docs/MANUAL-INSTALL.md](docs/MANUAL-INSTALL.md) covers each step with plain `adb` commands.

## What's on the panel

- **StandBy** — a big clock with seven faces (Playful, Tall, Flip, Vapor, Flip-disk, Dial, Blocks). Swipe up/down to
  change the face, hold the clock to pick a colour. Media playback slides in beside it; a red night tone in a dark room;
  a Pomodoro focus timer.
- **AI** — Claude Code / Codex / OpenCode sessions, and approve or deny their permission prompts from the phone.
  Plan usage limits need *Settings › Internet › AI usage*. Add the *Internet radio* widget (sliding station cards) to
  any page; stations are found in the radio-browser.info directory from the settings page.
- **System** — CPU, GPU, memory, network and disk meters and charts.
- **Remote** — trackpad (two-finger scroll, three-finger desktop swipe on Hyprland) and a keyboard with real key repeat.
- **Deck** — shortcuts for apps, commands, media, screen off, and more.
- Plus pages you build yourself in the layout editor: dozens of widgets, rules (“when an AI session waits, show the AI
  page”), webhooks for your own scripts, internet radio, Home Assistant (on your network).

## Everyday commands

```sh
kochidesk status          # agent, phone and versions
kochidesk doctor          # checks everything and prints a fix for each problem
kochidesk settings        # open the settings page
kochidesk notify "Build done" "all tests passed"   # a note on the phone
kochidesk profile export my-layout.json            # save / restore your layout
kochidesk logs -f
```

## Security and privacy in one paragraph

The agent listens on `127.0.0.1` only. Every local request needs a key stored in a file only your account can read
(`~/.config/KochiDesk/local-key`); the phone's USB link is TLS with a certificate the app pins and a key read over adb;
Wi-Fi is off until you turn it on and then needs pairing, TLS and a per-phone key. **USB and Wireless debugging give a
paired computer full control of the phone** — only pair with your own computer. Details: [SECURITY.md](SECURITY.md) and
[docs/PRIVACY.md](docs/PRIVACY.md).

## Docs

[USB setup](docs/USB.md) · [Wi-Fi setup](docs/WIFI.md) · [Linux details](docs/LINUX.md) ·
[Manual install](docs/MANUAL-INSTALL.md) · [Build from source](docs/BUILD.md) ·
[Troubleshooting](docs/TROUBLESHOOTING.md) · [Other systems](docs/OTHER-SYSTEMS.md) · [Privacy](docs/PRIVACY.md) ·
[For AI agents](AGENTS.md)

The phone app is signed with the KochiDesk key; a genuine build has this certificate SHA-256 fingerprint:
`CB:C1:56:E6:EE:19:F7:D6:A0:8B:B6:7B:B5:7B:FA:EB:97:49:B5:7C:21:87:04:1A:87:C1:67:53:20:E2:1E:BC`
(check with `apksigner verify --print-certs KochiDesk-*.apk`).

## Fonts

The app ships free fonts only (Fraunces, Space Grotesk, JetBrains Mono, Inter, Nunito, Oswald, Fredoka, all SIL OFL). The StandBy and font-picker styles can
also use fonts you are licensed to use yourself (for example Nothing's NType/Ndot): put the files in `private-fonts/`
(git-ignored) and build with `scripts/build.sh --private-fonts`. Such a build is for you only; never share it.

## Contributing

Bug reports and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). Security problems: see
[SECURITY.md](SECURITY.md).

## Licence

MIT — see [LICENSE](LICENSE) and [NOTICE](NOTICE).

## Thanks

KochiDesk began as a fork of [**PhoneBox**](https://github.com/ersinkoc/phonebox) by **Ersin KOÇ**, and it is inspired by
it. The desk-panel idea, the agent and app design and the years of groundwork are his — KochiDesk only trims, renames
and tunes it to run fully local. Thank you, Ersin, for building PhoneBox and sharing it with everyone under the MIT
licence. 🙏
