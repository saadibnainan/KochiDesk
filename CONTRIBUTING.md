# Contributing

Thanks for wanting to help. KochiDesk is a small project, so keep changes focused and explain the why in the pull request.

## Layout

| Path | What it is |
|---|---|
| `agent/KochiDesk.Agent` | The computer side (.NET 10): HTTP API, adb tunnel, settings page, data collectors. |
| `agent/KochiDesk.Agent.Tests` | Agent tests (xUnit). |
| `android/` | The phone app: a thin Kotlin shell around the panel in `app/src/main/assets/www` (plain ES modules, no build step). |
| `linux/` | The `kochidesk` CLI, input daemon, systemd user units, Hyprland helpers and Wayland shims. |
| `scripts/` | `build.sh`, `install.sh`, `uninstall.sh`. |
| `tools/` | Web demo server, smoke tests, Playwright UI tests (`tools/ui-tests`), locale sync. |
| `docs/` | User guides; `AGENTS.md` is the setup runbook for AI coding agents. |

## Build and test

```sh
scripts/build.sh                              # agent + APK into dist/ (see docs/BUILD.md for the SDKs)
dotnet test agent/KochiDesk.Agent.Tests       # agent tests
python3 tools/demo-server.py 8791             # the panel in a browser with made-up data
(cd tools/ui-tests && npm ci && npx playwright test)   # browser tests against the demo
```

Smoke-test an agent build on a spare port without touching your real setup:
`KochiDeskAgent --port 18775 --config /tmp/kd-test/config.json`.

## Guidelines

- **Offline by default.** Anything that reaches the internet must sit behind a switch in Settings › Internet and be off
  by default. Document it in `docs/PRIVACY.md`.
- **Phone performance matters.** The panel runs for hours on old phones: no endless CSS animations (use the stepped
  `beat-N` classes in `main.js`), no work for hidden widgets, write the DOM only when a value changed.
- **Never commit** signing keys, `local-key`, personal configs or fonts you may not redistribute (`private-fonts/` is
  ignored for that reason).
- **Tests:** add or update agent tests for API and settings changes; a removed route must not silently drop others.
- **Commits:** imperative, scoped subject (`StandBy: …`, `Agent: …`, `Linux: …`), body for the why.

## Licence

By contributing you agree that your contribution is released under the MIT licence of this project.
