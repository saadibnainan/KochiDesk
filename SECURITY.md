# Security

KochiDesk is a local tool: the phone and the computer talk over a USB cable or your own network. This page says who can
reach what, so you can decide whether the setup fits you.

## Threat model in plain words

| Who | What they can do |
|---|---|
| **Programs running as you** | Everything you can: they can read your files, including the local key. KochiDesk does not try to protect you from your own account. |
| **Other accounts on the same computer** | Nothing. They can reach `127.0.0.1:8775`, but every request needs the key in `~/.config/KochiDesk/local-key` (mode 0600). |
| **Web pages in your browser** | Nothing. Requests from other sites are refused (Origin and Sec-Fetch checks), the Host header blocks DNS rebinding, and the browser's key is an HttpOnly, SameSite=Strict cookie no script can read. |
| **Other apps on the phone** | Nothing useful. The USB tunnel needs TLS with a certificate pinned by the KochiDesk app and a key the app hands to the agent through adb only. |
| **Devices on your Wi-Fi** | Nothing while Wi-Fi is off (the default). When on: pairing (a one-time code shown on your screen), TLS with a pinned certificate, a per-phone key, and only the phone API. Revoke a phone in Settings › Phones. |
| **The internet** | Nothing comes in. Going out only happens for the features you switch on in Settings › Internet (see docs/PRIVACY.md). |

## Things you should know

- **USB debugging and Wireless debugging give the paired computer full control of the phone.** Pair only with your own
  computer, turn them off on a phone you also use for other things when you are not using KochiDesk, and never accept
  a debugging prompt you did not expect.
- **Shortcuts run commands.** The phone can only trigger shortcuts you made on the computer; it cannot send its own
  command. Treat anyone who can edit your settings as someone who can run commands as you.
- **The AI permission hooks** (`/api/hooks/...`) need no key: they only put a question on the phone and wait for your
  answer. The worst another local account can do with them is show you a fake prompt — read prompts before approving.
- **The trackpad and keys** go through `kochidesk-input`, whose pipe (`$XDG_RUNTIME_DIR/kochidesk-input.fifo`) only your
  account can write; a key held longer than 8 s is released automatically.
- **The signing key** (`~/.local/share/kochidesk-build`) never goes into the repository. A genuine APK has the
  certificate fingerprint printed in README.md.

## Reporting a problem

Please report security problems privately through GitHub: **Security › Report a vulnerability** on
[the repository](https://github.com/saadibnainan/KochiDesk/security/advisories/new). Do not open a public issue for
them. You will get an answer as soon as possible; a fix is released before details are made public.
