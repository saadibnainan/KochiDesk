# Privacy

KochiDesk keeps everything on your computer and your phone. There is no account, no analytics, no crash reporting and no
update server.

## What leaves your devices — only after you turn it on

| Setting (Settings › Internet) | Who is contacted | What they see |
|---|---|---|
| Weather | `api.open-meteo.com`, `air-quality-api.open-meteo.com` (from the phone) | your IP address and the location you entered |
| AI usage | `api.anthropic.com` (Claude, with your Claude Code login), and the Codex, Grok, Cursor or Antigravity tools you use | what those services already know about your account |
| Internet radio | each station's stream server; `radio-browser.info` for the directory and station logos | your IP address and the station |

Things you add yourself also reach the network: the GitHub widget (through your `gh` login), web/HTML widgets you write,
Home Assistant on your own network, shortcuts that open websites. KochiDesk never adds such a widget by itself.

## What stays local

Settings (`~/.config/KochiDesk/config.json`), the log, your AI session names and prompts, clipboard sharing, pairing
keys and certificates. Voice typing (off by default) records only between your two taps, hands the recording to the
program you chose in `phoneMic.dictateCommand`, then deletes it; the text is not logged. With a local program nothing
leaves the computer. The phone keeps its own small preferences (StandBy face, colours, focus history) in the app.

Pairing over Wi-Fi uses a `kochidesk://` link straight into the app — no web page is involved.
