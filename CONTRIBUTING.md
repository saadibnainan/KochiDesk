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
| `tools/` | Agent smoke test, release metadata check, Kotlin JVM checks for the phone bridge, locale sync. |
| `docs/` | User guides; `AGENTS.md` is the setup runbook for AI coding agents. |

## Build and test

```sh
scripts/build.sh                              # agent + APK into dist/ (see docs/BUILD.md for the SDKs)
dotnet test agent/KochiDesk.Agent.Tests       # agent tests (xUnit)
python3 tools/check-release.py                # versions, changelog, widget catalog, translations
python3 tools/smoke-agent.py dist/agent-linux-x64/KochiDeskAgent --version <version>   # the built agent's real API
python3 tools/test-agent-stream.py            # phone link checks (after one Android build)
python3 tools/test-bridge-checks.py
```

The smoke test runs the agent on a spare port with a throwaway config, so it never touches your real setup.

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
