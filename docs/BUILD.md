# Building from source

Needs: **.NET 10 SDK** with the ASP.NET Core targeting pack, **JDK 17**, the **Android SDK** (platform 36, build-tools),
and `zip` for bundles. On Arch/CachyOS: `sudo pacman -S dotnet-sdk aspnet-targeting-pack aspnet-runtime jdk17-openjdk`
and the Android command-line tools (or Android Studio) with `ANDROID_HOME` set (default `~/Android/Sdk`).

```sh
scripts/build.sh                  # Linux agent + phone app → dist/
scripts/build.sh --release        # + experimental Windows/macOS agents, SHA256SUMS, dist/KochiDesk-<version>.zip
scripts/build.sh --private-fonts  # personal build with fonts from private-fonts/ (never share that APK)
```

The first build makes the signing key in `~/.local/share/kochidesk-build` (`keystore.p12` + `password`). **Back it up**:
an APK signed with another key cannot update the installed app (it has to be uninstalled first, which loses its local
settings such as the StandBy face and colours).

Tests:
```sh
dotnet test agent/KochiDesk.Agent.Tests        # ~2600 agent tests
(cd android && ./gradlew testDebugUnitTest)    # app unit tests
```
See [CONTRIBUTING.md](../CONTRIBUTING.md) for the release, smoke and Kotlin checks in `tools/`.
