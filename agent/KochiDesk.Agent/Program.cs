using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using KochiDesk.Agent;

var endpoint = AgentEndpoint.FromArgs(args);
var Port = endpoint.Port;
string[] SameOrigins = [$"http://127.0.0.1:{Port}", $"http://localhost:{Port}"];

// Older installers expect one line. The paired flag lets new installers ask even an old agent without starting it.
if (args.Contains("--print-install-dir"))
{
    var ignoreAt = Array.IndexOf(args, "--write-ignored-usb");
    if (ignoreAt >= 0 && (ignoreAt + 1 >= args.Length || !AppPaths.TryWriteIgnoredUsb(args[ignoreAt + 1])))
    {
        Environment.ExitCode = 1;
        return;
    }
    Console.WriteLine(AppPaths.InstallDir);
    return;
}

// Single instance: a second launch opens the running instance's settings page and exits.
// After a restart the previous instance may still be shutting down, so wait for it briefly.
var single = new Mutex(false, endpoint.MutexName);
var waitMs = args.Contains("--restart") ? 15_000 : 0;
bool firstInstance;
try { firstInstance = single.WaitOne(waitMs); }
catch (AbandonedMutexException) { firstInstance = true; }
if (!firstInstance)
{
    // the running instance's key is in the file beside the config; with it the browser is let in once (see LocalKey)
    var openUrl = $"http://127.0.0.1:{Port}/";
    try { var k = File.ReadAllText(LocalKey.PathFor(AppPaths.ConfigPath)).Trim(); if (k.Length >= 32) openUrl += "?key=" + k; } catch { }
    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(openUrl) { UseShellExecute = true }); } catch { }
    return;
}

if (!args.Contains("--config")) AppPaths.EnsureConfig();
// absolute from here on: a bare file name ("--config profile.json") has no folder, and the files kept next to the
// config (the Spotify login, backups) need one
var configPath = Path.GetFullPath(args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault() ?? AppPaths.ConfigPath);
var configDir = Path.GetDirectoryName(configPath) ?? AppPaths.ConfigDir;
AppPaths.RestrictConfig(configPath);
var configStore = new ConfigStore(configPath);
var localKey = LocalKey.Current = LocalKey.LoadOrCreate(LocalKey.PathFor(configPath));
configStore.PersistGenerated(); // keep the Wi-Fi token stable across restarts
var lanCfg = configStore.Get().Lan;
// a port Windows reserves or another program holds would stop the whole agent when it starts listening: Wi-Fi stays off
// instead, and Settings says why (/api/lan "portProblem")
var lanPortProblem = lanCfg.Enabled && lanCfg.Port != Port ? Lan.PortProblem(lanCfg.Port) : null;
var lanCert = lanCfg.Enabled && lanCfg.Port != Port && lanPortProblem is null ? Lan.Certificate(configDir) : null;
var activeLanPort = lanCert is not null ? lanCfg.Port : (int?)null;
// USB uses the same certificate as Wi-Fi; the agent hands its fingerprint to the app over adb (see UsbLink.cs)
var usbCert = lanCert ?? Lan.Certificate(configDir);
var usb = new UsbLink(UsbLink.FreeLoopbackPort(), Lan.Fingerprint(usbCert));

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.ConfigureKestrel(k =>
{
    // a dictation travels in the query (the phone's transport sends no request bodies): 1000 characters of any script,
    // percent-encoded, fit in 16 KB
    k.Limits.MaxRequestLineSize = 16 * 1024;
    k.Listen(IPAddress.Loopback, Port);
    // USB: the end of the phone's adb reverse tunnel, on a port of its own, over TLS the app pins, with the app's key
    k.Listen(IPAddress.Loopback, usb.Port, l => l.UseHttps(usbCert));
    // Wi-Fi / Tailscale: HTTPS with a pinned self-signed certificate, token required (see Lan.cs).
    if (lanCert is not null) k.Listen(IPAddress.Any, lanCfg.Port, l => l.UseHttps(lanCert));
});
builder.Logging.ClearProviders();
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddProvider(new FileLoggerProvider());
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

builder.Services.AddSingleton(configStore);
builder.Services.AddSingleton(sp => new LyricsService(sp.GetRequiredService<ConfigStore>(), sp.GetRequiredService<ILogger<LyricsService>>()));
builder.Services.AddSingleton(endpoint);
builder.Services.AddSingleton(usb);
builder.Services.AddSingleton<AudioControl>();
builder.Services.AddSingleton<AppCatalog>();
builder.Services.AddSingleton(_ => new ShortcutIconUploads(Path.Combine(configDir, "icons")));
builder.Services.AddSingleton(_ => new WallpaperStore(configDir));
builder.Services.AddSingleton<PairingCodes>();
builder.Services.AddSingleton<ControlDeck>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ControlDeck>());
builder.Services.AddSingleton<PushStore>();
// Phone bridge (macOS only): clipboard sharing with the paired phone. Every switch is off until Settings turns it on.
builder.Services.AddSingleton<BridgeStream>();
#if !WINDOWS
if (OperatingSystem.IsMacOS())
{
    // created on first use: a Mac whose pasteboard cannot be reached (no window server) must still start the agent, and a
    // switch that is off never touches the pasteboard at all
    builder.Services.AddSingleton<ITextPasteboard>(sp => new LazyPasteboard(() => new MacPasteboard(), sp.GetRequiredService<ILogger<LazyPasteboard>>()));
    // internal constructor, so the container cannot pick it: build it here
    builder.Services.AddSingleton(sp => new ClipboardBridge(sp.GetRequiredService<ITextPasteboard>(), sp.GetRequiredService<ConfigStore>(),
        sp.GetRequiredService<BridgeStream>(), sp.GetRequiredService<ILogger<ClipboardBridge>>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ClipboardBridge>());
    // the KochiDesk icon and the phone app's icon when the small notifier program can be built here, osascript's plain one otherwise
    builder.Services.AddSingleton<IMacNotifier>(sp => new FallbackNotifier(
        MacAppNotifier.Create(Path.Combine(configDir, "notifier"), sp.GetRequiredService<ILoggerFactory>().CreateLogger("KochiDesk.Agent.MacAppNotifier")),
        new OsaScriptNotifier()));
    builder.Services.AddSingleton(sp => new NotificationBridge(sp.GetRequiredService<IMacNotifier>(), sp.GetRequiredService<ConfigStore>(),
        sp.GetService<ClipboardBridge>(), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sp.GetRequiredService<ILogger<NotificationBridge>>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationBridge>());
}
#endif
builder.Services.AddSingleton<CommandRunner>();
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddSingleton<HomeAssistant>();
builder.Services.AddSingleton<AppConsole>();
builder.Services.AddSingleton<Dictation>();
builder.Services.AddSingleton<VoiceTyping>();
builder.Services.AddSingleton<SpectrumAnalyzer>();
builder.Services.AddSingleton<ThemeSource>();
builder.Services.AddSingleton<DeskControl>();
builder.Services.AddSingleton<WmControl>();
// Desktop notifications mirror: a passive dbus-monitor listener, reaped when the agent stops
builder.Services.AddSingleton<NotificationMirror>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationMirror>());
AddMonitor<SystemMonitor>(builder.Services);
AddMonitor<MediaMonitor>(builder.Services);
AddMonitor<QuotaMonitor>(builder.Services);
AddMonitor<ProcessMonitor>(builder.Services);
AddMonitor<SessionMonitor>(builder.Services);
AddMonitor<OpenCodeApprovals>(builder.Services);
AddMonitor<GitHubMonitor>(builder.Services);
AddMonitor<PingMonitor>(builder.Services);
AddMonitor<AdbReverse>(builder.Services);
AddMonitor<SessionLockMonitor>(builder.Services);
AddMonitor<UpdateService>(builder.Services);
AddMonitor<PrivacyMonitor>(builder.Services);
AddMonitor<BatteryMonitor>(builder.Services);
AddMonitor<RuleEngine>(builder.Services);
AddMonitor<ChargeGuard>(builder.Services);
// the phone's microphone into a virtual cable (off by default)
AddMonitor<PhoneMic>(builder.Services);
builder.Services.AddHostedService<Tray>();

var app = builder.Build();
{
    // the phone acts on it through a shortcut command and reads it in /api/state (see PhoneDevices)
    PhoneDevices.Mic = app.Services.GetRequiredService<PhoneMic>();
}

var adbReverse = app.Services.GetRequiredService<AdbReverse>();
Shortcuts.OnLocked = cfgNow =>
{
    if (cfgNow.Display.LockPhoneWithShortcut)
    {
        _ = Task.Run(() => adbReverse.SleepPhonesAsync());
    }
};

app.MapGet("/api/controls/state", async (ControlDeck deck, CancellationToken ct) => Results.Json(await deck.Snapshot(ct)));
app.MapPost("/api/controls/command/{kind}", async (string kind, string? id, string? op, int? value, bool? muted,
    string? lease, ControlDeck deck, CancellationToken ct) => Results.Json(await deck.Act(kind, id, op, value, muted, lease, ct)));
app.MapGet("/api/controls/listen", async (HttpResponse response, ControlDeck deck, CancellationToken ct) => await deck.Listen(response, ct));
// Desk Control: the computer's quick settings (Bluetooth, Wi-Fi, night light, do not disturb, keep awake, power profile)
app.MapGet("/api/desk", async (bool? fresh, DeskControl desk, CancellationToken ct) => Results.Json(await desk.GetAsync(fresh == true, ct)));
app.MapPost("/api/desk/{action}", async (string action, string? value, DeskControl desk, CancellationToken ct) =>
{
    var error = await desk.ApplyAsync(action, value, ct);
    return error is null ? Results.Json(await desk.GetAsync(true, ct)) : Results.Json(new { error }, statusCode: 409);
});
// Desktop mirror: the compositor's workspaces (Hyprland, niri, sway) and switching to one
app.MapGet("/api/wm", async (bool? fresh, WmControl wm, CancellationToken ct) => Results.Json(await wm.GetAsync(fresh == true, ct)));
app.MapPost("/api/wm/focus", async (string? id, WmControl wm, CancellationToken ct) =>
{
    var error = await wm.FocusAsync(id, ct);
    return error is null ? Results.Json(await wm.GetAsync(true, ct)) : Results.Json(new { error }, statusCode: 409);
});
// Desktop notifications: the last twenty Notify calls on the session bus (read-only)
app.MapGet("/api/wm/notifications", (NotificationMirror mirror) => Results.Json(mirror.Get()));
app.MapPost("/api/controls/capture", (ControlDeck deck) => Results.Json(deck.CaptureProfile()));
app.MapGet("/api/controls/task-output/{id}", (string id, ControlDeck deck) => Results.Text(deck.TaskOutput(id), "text/plain"));
app.MapGet("/api/controls/radio-logo", async (string? id, ControlDeck deck, HttpContext ctx, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(id)) return Results.NotFound();
    var logo = await deck.RadioLogoAsync(id, ct);
    if (logo is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = logo.Value.IsFallback ? "no-store" : "public, max-age=3600";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";
    return Results.Bytes(logo.Value.Bytes, logo.Value.Mime);
});
app.MapGet("/api/controls/radio-directory/countries", async (CancellationToken ct) =>
{
    try { return Results.Json(new { countries = await RadioBrowserDirectory.GetCountriesAsync(ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapGet("/api/controls/radio-directory/stations", async (string? country, int? limit, CancellationToken ct) =>
{
    try { return Results.Json(new { stations = await RadioBrowserDirectory.GetStationsByCountryAsync(country ?? "", limit ?? 40, ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapPost("/api/controls/radio-directory/check", async (HttpRequest req, CancellationToken ct) =>
{
    var body = await req.ReadFromJsonAsync<RadioCheckRequest>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
    var results = await RadioBrowserDirectory.CheckStreamsAsync(body?.Stations ?? [], ct);
    return Results.Json(new { results });
});

// The panel in a desktop browser (the layout editor's live preview, /panel/) calls the API as /agent/api/..., the same
// path the phone uses; on the local port that is simply /api/... Routing runs after this, so it sees the new path.
app.Use((ctx, next) =>
{
    if (ctx.Connection.LocalPort == Port && ctx.Request.Path.StartsWithSegments("/agent/api", out var rest))
        ctx.Request.Path = "/api" + rest;
    return next(ctx);
});

// How long each kind of request takes (GET /api/latency, local only), and a log line for the slow ones: tells a slow
// control action (osascript on a busy computer...) from a slow phone or network. The live stream is long by design.
var timings = new RequestTimings();
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/api/stream") || ctx.Request.Path == "/api/bridge/stream") { await next(ctx); return; }
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    try { await next(ctx); }
    finally
    {
        var ms = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // only a request that matched an endpoint (routing has run by now), so unknown paths cannot add rows
        if (RequestTimings.RouteOf(ctx.GetEndpoint(), ctx.Request.Method) is { } route)
        {
            timings.Add(route, ms);
            if (ms >= RequestTimings.SlowMs && ctx.Request.Method != "GET") app.Logger.LogInformation("slow request: {Route} took {Ms} ms", route, ms);
        }
    }
});
app.MapGet("/api/latency", () => Results.Json(timings.Summary()));

// Security: who may reach what, by the port a request came in on (local, the phone's USB tunnel, the optional Wi-Fi
// port). See RequestGate.
var gate = new RequestGate(Port, SameOrigins, usb, activeLanPort, configStore, localKey,
    app.Logger);
app.UseWebSockets();
app.UseRouting();
app.Use(gate.InvokeAsync);
// Internet radio is off until Settings › Internet turns it on: the directory and the station logos live on the internet.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if ((path.StartsWithSegments("/api/controls/radio-directory") || path.StartsWithSegments("/api/controls/radio-logo"))
        && !configStore.Get().Internet.Radio)
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Internet radio is off (Settings › Internet)" });
        return;
    }
    await next(ctx);
});

app.Map("/api/trackpad", TrackpadHandler.HandleEndpoint);

// ---------------------------------------------------------------- Wi-Fi pairing (local / USB only)
// The phone calls this through the USB tunnel and stores everything it needs to connect over Wi-Fi.
app.MapGet("/api/pair", (HttpRequest req, ConfigStore cfg) =>
{
    var connection = req.HttpContext.Connection;
    if (connection.LocalPort != usb.Port ||
        !gate.PhoneAllowed(connection.LocalPort, req.IsHttps, req.Method, req.Path, req.Headers.Origin.ToString(), req.Headers.Authorization))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var lan = cfg.Get().Lan;
    if (!lan.Enabled || lanCert is null) return Results.Json(new { enabled = false, pc = Environment.MachineName });
    return Results.Json(new
    {
        enabled = true,
        pc = Environment.MachineName,
        port = lanCfg.Port,
        token = lan.Token,
        fingerprint = Lan.Fingerprint(lanCert),
        hosts = Lan.Addresses(),
        macs = WakeOnLan.LocalMacs(),
    });
});

// The MAC addresses of this computer's LAN adapters: the phone keeps them to wake this PC while the agent is not running.
app.MapGet("/api/wake/macs", () => Results.Json(new { macs = WakeOnLan.LocalMacs() }));

// Pairing without USB (see PairingCodes). Start and cancel are local only (settings page); the phone claims over Wi-Fi.
app.MapPost("/api/pair/start", (ConfigStore cfg, PairingCodes codes) =>
{
    if (!cfg.Get().Lan.Enabled || lanCert is null)
        return Results.Json(new { enabled = false, configured = cfg.Get().Lan.Enabled });
    var (code, expiresAt, attempt) = codes.Start(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    var hosts = Lan.Addresses();
    var fingerprint = Lan.Fingerprint(lanCert);
    var link = PairingCodes.Link(Environment.MachineName, fingerprint, lanCfg.Port, hosts, code);
    var apk = $"https://github.com/saadibnainan/KochiDesk/releases/download/v{AppPaths.Version}/KochiDesk-{AppPaths.Version}.apk";
    return Results.Json(new
    {
        enabled = true,
        pc = Environment.MachineName,
        hosts,
        port = lanCfg.Port,
        expiresAt,
        claims = codes.Claims,
        attempt,
        check = PairingCodes.Check(fingerprint),
        link,
        qr = PairingCodes.Svg(link),
        app = apk,
        appQr = PairingCodes.Svg(apk),
    });
});
app.MapPost("/api/pair/cancel", (long attempt, PairingCodes codes) => { codes.Cancel(attempt); return Results.Ok(); });
app.MapGet("/api/pair/status", (PairingCodes codes) => Results.Json(new { claims = codes.Claims }));
app.MapPost("/api/pair/claim", (HttpRequest req, ConfigStore cfg, PairingCodes codes) =>
    ClaimPairingAsync(req, cfg, codes, lanCert, lanCfg.Port, app.Logger));

app.MapGet("/api/lan", (ConfigStore cfg) => Results.Json(new
{
    configured = cfg.Get().Lan.Enabled,
    active = lanCert is not null,
    port = lanCfg.Port,
    // with a port that could not be opened, only a new port (or turning Wi-Fi on again later) needs a restart
    restartNeeded = lanPortProblem is not null
        ? cfg.Get().Lan.Enabled && cfg.Get().Lan.Port != lanCfg.Port
        : cfg.Get().Lan.Enabled != (lanCert is not null) || (lanCert is not null && cfg.Get().Lan.Port != lanCfg.Port),
    portProblem = lanPortProblem,
    hosts = Lan.Addresses(),
    fingerprint = lanCert is null ? null : Lan.Fingerprint(lanCert),
}));

app.MapGet("/api/update", (UpdateService upd, ConfigStore cfg, HttpRequest req) =>
    Results.Json(new { status = upd.Status(!RequestGate.IsIosApp(req.Headers)), auto = cfg.Get().Updates.Auto, installed = UpdateService.CanUpdateAgent }));
// Settings › General: install the phone app on a phone that does not have it yet (local only).
app.MapPost("/api/phone/install", async (UpdateService upd) =>
    await upd.InstallAppAsync() is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
app.MapPost("/api/update/check", async (UpdateService upd) => { await upd.CheckAsync(); return Results.Json(upd.Status()); });
app.MapPost("/api/update/apply", (UpdateService upd) => { _ = Task.Run(() => upd.ApplyAsync()); return Results.Accepted(); });

app.MapPost("/api/restart", (IHostApplicationLifetime life) =>
{
    AppRestart.Requested = true;
    life.StopApplication();
    return Results.Ok();
});

// ---------------------------------------------------------------- settings UI (browser)
app.MapGet("/", () =>
{
    using var s = AppPaths.Resource("settings.html")!;
    using var r = new StreamReader(s);
    return Results.Content(r.ReadToEnd(), "text/html; charset=utf-8");
});
// The phone's panel (embedded at build time) for the live preview in the layout editor; local port only.
app.MapGet("/panel/{*file}", (string? file, HttpRequest req) =>
{
    if (string.IsNullOrEmpty(file) && !req.Path.Value!.EndsWith('/')) return Results.Redirect("/panel/" + req.QueryString);
    file = string.IsNullOrEmpty(file) ? "index.html" : file;
    // index.html, main.js, style.css… the widget modules in widgets/ and the bundled fonts in fonts/
    if (!System.Text.RegularExpressions.Regex.IsMatch(file, @"^(widgets/|fonts/)?[A-Za-z0-9_.-]+$") || file.Contains("..")) return Results.NotFound();
    var type = Path.GetExtension(file) switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".woff2" => "font/woff2",
        ".ttf" => "font/ttf",
        ".otf" => "font/otf",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        _ => "application/octet-stream",
    };
    return AppPaths.Resource("www/" + file) is { } s ? Results.Stream(s, type) : Results.NotFound();
});
app.MapGet("/favicon.ico", () => AppPaths.Resource("kochidesk.ico") is { } s ? Results.Stream(s, "image/x-icon") : Results.NotFound());

// The version lets the settings page save only over what it loaded (X-Config-Version, see ConfigStore.Save).
app.MapGet("/api/settings", (HttpRequest req, ConfigStore cfg, HttpResponse res) =>
{
    var config = cfg.Get();
    var json = JsonSerializer.Serialize(config, ConfigStore.WriteOpts);
    // Only a same-origin browser fetch from the desktop settings page gets credentials. The phone's native USB proxy
    // does not send Fetch Metadata headers; redact for every other request on the local port, including callers that
    // omit the phone headers or try to supply them themselves.
    var desktopSettingsFetch = req.HttpContext.Connection.LocalPort == Port
        && req.Headers["Sec-Fetch-Site"] == "same-origin"
        && req.Headers["Sec-Fetch-Mode"] == "cors"
        && req.Headers["Sec-Fetch-Dest"] == "empty";
    if (req.HttpContext.Connection.LocalPort == Port && !desktopSettingsFetch)
    {
        var publicConfig = JsonSerializer.SerializeToNode(config, ConfigStore.WriteOpts)?.AsObject();
        if (publicConfig?["steam"] is JsonObject steam) steam.Remove("apiKey");
        json = publicConfig?.ToJsonString(ConfigStore.WriteOpts) ?? json;
    }
    res.Headers["X-Config-Version"] = cfg.Version.ToString();
    return Results.Text(json, "application/json; charset=utf-8");
});
app.MapPut("/api/settings", async (HttpRequest req, ConfigStore cfg, ControlDeck deck, ShortcutIconUploads icons, ILogger<Program> log) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    using var r = new StreamReader(req.Body);
    long? expected = long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null; // scripts may leave it out
    var body = await r.ReadToEndAsync();
    if (LanPortCollidesWithLocal(body, Port))
        return Results.BadRequest(new { error = $"Wi-Fi port cannot be the same as the local port ({Port})" });
    if (LanKeysShared(body))
        return Results.BadRequest(new { error = "The Wi-Fi key and the webhook key must be different: make a new key for one of them" });
    AgentConfig? proposed = null;
    try { proposed = JsonSerializer.Deserialize<AgentConfig>(body, ConfigStore.ReadOpts); }
    catch (JsonException) { }
    string? err;
    long savedVersion;
    lock (IconCommit) err = cfg.Save(body, expected, out savedVersion);
    if (err == ConfigStore.Conflict) return Results.Json(new { error = err }, statusCode: StatusCodes.Status409Conflict);
    if (err is not null) return Results.BadRequest(new { error = err });
    deck.StopDisabledControls();
    deck.ReconcileRadios(waitForGate: true);
    icons.Cleanup(() => cfg.Get().Shortcuts.Select(s => s.Id)); // drop uploads for shortcuts that got deleted
    ShortcutIcons.ClearHasIconCache();
    log.LogInformation("settings saved");
    return Results.Ok(new { version = savedVersion.ToString(CultureInfo.InvariantCulture) });
});


// Narrow write path for the phone: only the text of a Note widget may be changed.
// The text travels in the query string: the Android proxy forwards no request body.
app.MapPost("/api/widget/{pageId}/{widgetId}/note", (string pageId, string widgetId, string? text, string? version, ConfigStore cfg) =>
{
    long? expected = long.TryParse(version, out var v) ? v : null;
    // the same lock as the settings save and the icon commits, so an icon upload can't report a version that
    // already holds a Note edit it never checked
    NoteEdit.Result r;
    lock (IconCommit) r = NoteEdit.Apply(cfg, pageId, widgetId, text, expected);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version }),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});


app.MapPost("/api/shortcuts/test", async (HttpRequest req, ConfigStore cfg, PushStore push, AudioControl audio, ILogger<Program> log) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    var sc = await req.ReadFromJsonAsync<KochiDesk.Agent.Shortcut>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    if (sc is null || string.IsNullOrWhiteSpace(sc.Cmd)) return Results.BadRequest(new { error = "command is empty" });
    // the same pushed values and audio state as a phone run, so a macro's nested toggles pick the same command
    var err = Shortcuts.Execute(sc, log, cfg.Get(), push: push, audio: audio);
    return err is null ? Results.Ok() : Results.BadRequest(new { error = err });
});

app.MapGet("/api/info", (AdbReverse adb, ConfigStore cfg, SystemMonitor monitor) => Results.Json(new
{
    version = AppPaths.Version,
    os = AppPaths.Os,
    sensors = new { lhm = monitor.LhmStatus },
    configPath = cfg.Path,
    logPath = AppPaths.LogPath,
    adb = AdbReverse.FindAdb(cfg.Get().AdbPath),
    // USB (adb) or a live stream from the phone in the last few seconds, which covers Wi-Fi / Tailscale too
    connected = adb.Connected || ApprovalStore.PhoneConnected,
    via = adb.Connected ? "USB" : ApprovalStore.PhoneConnected ? "Wi-Fi" : null,
    devices = adb.AllDevices,
    appMissing = adb.MissingApp,
    usbProblem = adb.UsbProblem,
    webviewProblem = WebViewDoctor.DiagnoseRecent(PhoneRegistry.All(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
    // the clipboard bridge is on but macOS gives the agent no text (its paste privacy setting): the card says so
    bridgeRefused = app.Services.GetService<ClipboardBridge>()?.Refused ?? false,
}));



// Phone mic status for the settings page and scripts (local port only: not a phone path, see Lan.AllowedOverLan).
app.MapGet("/api/phone-mic", (string? widget, HttpRequest req, PhoneMic mic, VoiceTyping voice) =>
    Results.Json(new { mic = mic.Snapshot(), voice = voice.Snapshot(req.Headers["X-KochiDesk-Device"].ToString(), widget) }));
// Voice typing (Phone mic widget): start, stop (turns the recording into text and types it) or cancel. Answers at once;
// the widget reads how it went from GET /api/phone-mic?widget=, as speech to text may take longer than a request may.
app.MapPost("/api/phone-mic/dictate", (string? widget, string? action, HttpRequest req, VoiceTyping voice) =>
{
    var device = req.Headers["X-KochiDesk-Device"].ToString();
    var (status, error) = action switch
    {
        "start" => voice.Start(device, widget),
        "stop" => voice.End(device, widget, keep: true),
        "cancel" => voice.End(device, widget, keep: false),
        _ => (400, "action must be start, stop or cancel"),
    };
    return error is null ? Results.Json(new { voice = voice.Snapshot(device, widget) }) : Results.Json(new { error }, statusCode: status);
});
app.MapPost("/api/phone-mic/mute", (bool? muted, PhoneMic mic) =>
{
    if (muted is null) mic.Toggle(); else mic.SetMuted(muted.Value);
    return Results.Json(new { muted = mic.Muted });
});
// On/off from the phone itself (the Shortcuts page's "Phone mic" key): the phone's own microphone, so the phone may switch
// it. On Linux the agent provides the virtual microphone; on Windows an output device must have been set up first.
app.MapPost("/api/phone-mic/enable", async (bool? on, ConfigStore cfg, PhoneMic mic, CancellationToken ct) =>
{
    var c = cfg.Get();
    var want = on ?? !c.PhoneMic.Enabled;
    // Linux: the first switch-on fetches the official scrcpy-server (SHA-256 checked) and turns the mic on itself
    if (want && OperatingSystem.IsLinux())
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
        var r = await PhoneDeviceSetup.SetupMicAsync(cfg, PhoneDeviceSetup.MicOutputs(cfg), (url, t) => PhoneDeviceSetup.DownloadAsync(http, url, t), ct);
        return r.Ok ? Results.Json(new { mic = mic.Snapshot(), enabled = true, message = r.Message })
            : Results.Json(new { error = r.Message }, statusCode: 409);
    }
    if (want && !OperatingSystem.IsLinux() && string.IsNullOrWhiteSpace(c.PhoneMic.Endpoint))
        return Results.Json(new { error = "Set up the phone mic in the computer's settings first." }, statusCode: 409);
    c.PhoneMic.Enabled = want;
    var err = cfg.Save(System.Text.Json.JsonSerializer.Serialize(c, ConfigStore.WriteOpts));
    return err is null ? Results.Json(new { mic = mic.Snapshot(), enabled = want }) : Results.Json(new { error = err }, statusCode: 409);
});
// Set up: the only way the mic starts (the user presses it in the settings page; local port only).
app.MapPost("/api/phone-mic/setup", async (ConfigStore cfg, CancellationToken ct) =>
{
    if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return Results.Json(new PhoneDeviceSetup.Result(false, "The phone mic needs Windows or Linux."));
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
    var r = await PhoneDeviceSetup.SetupMicAsync(cfg, PhoneDeviceSetup.MicOutputs(cfg), (url, t) => PhoneDeviceSetup.DownloadAsync(http, url, t), ct);
    return Results.Json(r);
});
app.MapPost("/api/phone/open", async (AdbReverse adb) => { await adb.OpenPanelAsync(); return Results.Ok(); });

// Widget types and page templates for the settings page's layout editor.
app.MapGet("/api/catalog", () => Results.Text($"{{\"cols\":{Catalog.Cols},\"rows\":{Catalog.Rows},\"maxRows\":{Catalog.MaxRows},\"widgets\":{Catalog.WidgetsJson},\"templates\":{Catalog.TemplatesJson}}}",
    "application/json; charset=utf-8"));

// ---------------------------------------------------------------- webhook API: push data and events into the panel
// POST /api/push/{key}       body: JSON or plain text (or ?value=); optional ?ttl=seconds. Shown by "push" widgets.
// DELETE /api/push/{key}     removes a value; GET /api/push lists them.
// POST /api/notify           {"title","text","level":"info|ok|warn|error","vibrate":true,"page":"<page id>","seconds":5} or plain text
// POST /api/goto/{page}      switches the phone to a page (id, or 1-based number)
// POST /api/goto/next|prev   switches the phone to the next or previous page; the phone resolves it (#616)
// POST /api/refresh          refreshes quotas/GitHub now and makes the phone reload its settings and data; ?reload=1 reloads the whole panel
app.MapGet("/api/push", (PushStore push) => Results.Json(new { version = push.Version, items = push.Snapshot() }));
app.MapGet("/api/push/{key}", (string key, PushStore push) => push.Get(key) is { } item ? Results.Json(item) : Results.NotFound());
app.MapMethods("/api/push/{key}", ["POST", "PUT"], async (string key, int? ttl, HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    error = push.Set(key, data!.Value, ttl);
    return error is null ? Results.Json(new { ok = true, key, version = push.Version }) : Results.BadRequest(new { error });
});
app.MapDelete("/api/push/{key}", (string key, PushStore push) => push.Remove(key) ? Results.Ok() : Results.NotFound());
app.MapDelete("/api/push", (PushStore push) => { push.Clear(); return Results.Ok(); });

app.MapPost("/api/notify", async (HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    var d = data!.Value;
    var payload = d.ValueKind == JsonValueKind.Object ? d : JsonSerializer.SerializeToElement(new { text = d.ToString() });
    if (!payload.TryGetProperty("text", out _) && !payload.TryGetProperty("title", out _)) return Results.BadRequest(new { error = "give a text or a title" });
    return Results.Json(push.Emit("notify", payload));
});

// ?countdown=0 switches at once; otherwise the phone counts down like for a rule.
app.MapPost("/api/goto/{page}", (string page, int? countdown, PushStore push) =>
    Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { page, countdown = countdown is { } c ? Math.Clamp(c, 0, 30) : (int?)null }))));

// "next" and "prev" are relative: only the phone knows which page it shows, and it clamps at the edges (#616).
// The payload carries a "step" field, not a "page": a page id called "next" must keep meaning that page.
app.MapPost("/api/goto/next", (PushStore push) => Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { step = "next" }))));
app.MapPost("/api/goto/prev", (PushStore push) => Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { step = "prev" }))));

app.MapPost("/api/refresh", (bool? reload, PushStore push) =>
{
    Wake.Now();
    return Results.Json(push.Emit(reload == true ? "reload" : "refresh"));
});

// ---------------------------------------------------------------- phone panel API
object State(IServiceProvider sp, long? ev, bool includeAndroid = true)
{
    var upd = sp.GetRequiredService<UpdateService>();
    var push = sp.GetRequiredService<PushStore>();
    return new
    {
        update = upd.Status(includeAndroid) is { } u && (u.AppUpdate || u.AgentUpdate) ? new { latest = u.Latest, app = u.AppUpdate, agent = u.AgentUpdate } : null,
        ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        host = Environment.MachineName,
        os = AppPaths.Os, // the Trackpad's gesture vibration is only for the computers that act on a gesture (macOS)
        cfgVersion = sp.GetRequiredService<ConfigStore>().Version.ToString(),
        pushVersion = push.Version,
        evSeq = push.Seq,
        events = ev is { } since ? push.Since(since) : [],
        pc = sp.GetRequiredService<SystemMonitor>().Snapshot(),
        // the last reading only: a widget that shows the media asks for fresh ones through GET /api/media (#523)
        media = sp.GetRequiredService<ControlDeck>().EffectiveMedia(sp.GetRequiredService<MediaMonitor>().Peek()),
        audio = sp.GetRequiredService<AudioControl>().Snapshot(),
        ping = sp.GetRequiredService<PingMonitor>().Snapshot(),
        rules = sp.GetRequiredService<RuleEngine>().Active(),
        rulesPaused = sp.GetRequiredService<RuleEngine>().PausedUntil(),
        privacy = sp.GetRequiredService<PrivacyMonitor>().Snapshot(),
        toggles = Shortcuts.States(sp.GetRequiredService<ConfigStore>().Get(), push, sp.GetRequiredService<AudioControl>()),
        cycles = Shortcuts.CycleStates(sp.GetRequiredService<ConfigStore>().Get()),
        phoneMic = sp.GetRequiredService<PhoneMic>().PhoneState(),
        // the panel's colours (Settings › Display › Theme): the desktop's palette, or a built-in scheme
        theme = sp.GetRequiredService<ThemeSource>().Current(),
    };
}




// Home Assistant (widget): states of the entities the widgets list, and switching those a widget allows.
app.MapGet("/api/ha/states", async (string? ids, HomeAssistant ha) =>
    Results.Json(await ha.StatesAsync((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))));
app.MapPost("/api/ha/toggle/{id}", async (string id, HomeAssistant ha) =>
    await ha.ToggleAsync(id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › General › Ping & network: the connected adapters to pick from (local only, not on the Wi-Fi list)
app.MapGet("/api/network/adapters", (ConfigStore cfg) => Results.Json(SystemMonitor.Adapters(cfg.Get().Ping.Adapters)));

// Settings › widget › Home Assistant entities: the picker's list (local only, not on the Wi-Fi allow-list)
app.MapGet("/api/ha/entities", async (HomeAssistant ha) => Results.Json(await ha.ListEntitiesAsync()));
// Settings › widget › Home Assistant dashboard: the dashboards and views to pick from (local only, like the entities)
app.MapGet("/api/ha/dashboards", async (HomeAssistant ha) => Results.Json(await ha.ListDashboardsAsync()));
// Settings › General › Home Assistant › Test (local only)
app.MapPost("/api/ha/test", async (HomeAssistantConfig body) =>
    Results.Json(new { result = await HomeAssistant.TestAsync(body.Url ?? "", body.Token ?? "") }));


// Dictation (widget): text the phone recognized, typed into the app in front (only if that widget allows it).
// The text is in the query: the phone's WebView sees no request bodies, so its transport (USB and Wi-Fi) sends POSTs
// without one, like every other panel request. Kestrel's request line (16 KB) bounds it; request URLs aren't logged.
app.MapPost("/api/dictate", async (string? widget, string? text, HttpRequest req, Dictation dictation, CancellationToken ct) =>
{
    var (status, error) = await dictation.TypeAsync(req.Headers["X-KochiDesk-Device"].ToString(), widget, text, ct);
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});

// App console (widget): the focused app's profile (labels only) and its keys, by profile id and slot.
app.MapGet("/api/console", (string? widget, HttpRequest req, AppConsole console) =>
{
    var (status, body) = console.State(req.Headers["X-KochiDesk-Device"].ToString(), widget);
    return Results.Json(body, statusCode: status);
});
app.MapPost("/api/console/{profile}/{slot}", async (string profile, string slot, string? widget, int? times, HttpRequest req, AppConsole console, CancellationToken ct) =>
{
    var (status, error) = await console.Act(req.Headers["X-KochiDesk-Device"].ToString(), widget, profile, slot, times ?? 1, ct);
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});





// Synced lyrics of the track playing now, from LRCLIB, for the Synced lyrics widget and StandBy: only with Settings ›
// Internet › Lyrics on (off by default). The track is the one Now playing shows (the agent's own media snapshot, with
// KochiDesk's Internet Radio in its place while that plays or is paused, which is never looked up): the phone sends no
// text that could reach LRCLIB.
app.MapGet("/api/lyrics", async (MediaMonitor media, ControlDeck deck, LyricsService lyrics, CancellationToken ct) =>
{
    var shown = deck.EffectiveMedia(media.Snapshot());
    if (shown?.App == "Internet Radio") shown = null;
    return Results.Json(await lyrics.ForAsync(shown, ct));
});

// Battery levels of wireless devices (headphones, mice, keyboards…), for the Device batteries widget.
app.MapGet("/api/batteries", (BatteryMonitor b) => Results.Json(new { devices = b.Snapshot() }));

// Settings › Rules › Test: runs a rule's action once (the rule may be unsaved).
app.MapPost("/api/rules/test", (RuleConfig rule, RuleEngine rules) =>
{
    if (!RuleConfig.Actions.Contains(rule.Then)) return Results.BadRequest(new { error = "unknown action" });
    if (rule.Then == "night") return Results.BadRequest(new { error = "the night screen requires an active rule" });
    if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "test";
    rules.Test(rule);
    return Results.Ok(new { ok = true });
});

// Phone bridge: clipboard text, phone notifications, and the stream of text copied on this computer. Phone endpoints
// are reachable only through the USB tunnel or the Wi-Fi port with the phone's key (RequestGate refuses them on the
// local port); /api/bridge/notification/test is local only (Settings page). 403 while the switch is off, 501 off macOS.
BridgeApi.Map(app, gate);

// The phone reports its battery (charge guard); the settings show the guard's state and can switch the power to test it.
app.MapPost("/api/phone/battery", (HttpRequest request, int level, bool plugged, double? temp, string? source, string? usb, int? viewWidth, int? viewHeight) =>
{
    ChargeGuard.Report(level, plugged, temp, source, usb);
    PhoneRegistry.SetViewport(request.Headers["X-KochiDesk-Device"].ToString(), viewWidth, viewHeight);
    return Results.Ok();
});
app.MapGet("/api/charge", (ChargeGuard guard) => Results.Json(guard.Status()));
app.MapPost("/api/charge/test", async (string action, ChargeGuard guard, ConfigStore cfg) =>
{
    if (action is not ("on" or "off")) return Results.BadRequest(new { error = "unknown action" });
    return await guard.Switch(cfg.Get().Charge, action) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true });
});

// Pause all rules for a while (the phone's overview, the settings); minutes=0 resumes.
app.MapPost("/api/rules/pause", (int? minutes, RuleEngine rules) =>
{
    rules.Pause(minutes ?? 60);
    return Results.Ok(new { pausedUntil = rules.PausedUntil() });
});

app.MapGet("/api/state", (long? ev, HttpContext ctx) =>
    Results.Json(State(ctx.RequestServices, ev, !RequestGate.IsIosApp(ctx.Request.Headers))));

// Live stream (server-sent events) for the phone: "state" every second, "event" as soon as one happens, "work" when it
// changes. The Android shell keeps one connection open instead of polling; the panel falls back to polling without it.
// Open streams wake on the same second, so build one state frame per platform group on each tick.
// Everything State() reads is a singleton, so the root provider will do.
var stateFrames = new StateFrameCache(() => State(app.Services, null), new JsonSerializerOptions(JsonSerializerDefaults.Web));
var iosStateFrames = new StateFrameCache(() => State(app.Services, null, includeAndroid: false), new JsonSerializerOptions(JsonSerializerDefaults.Web));
app.MapGet("/api/stream", async (HttpContext ctx, PushStore push, SessionMonitor sessions, GitHubMonitor gh, SpectrumAnalyzer spectrum,
    IHostApplicationLifetime life, ILogger<Program> log) =>
{
    // Ends when the agent begins to stop, too: the server otherwise waits up to 30 s for this never-ending response
    // before it lets a restart, an update or Quit finish.
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, life.ApplicationStopping);
    var ct = linked.Token;
    var isPhone = ctx.Request.Headers.ContainsKey("X-KochiDesk-App");
    var frames = RequestGate.IsIosApp(ctx.Request.Headers) ? iosStateFrames : stateFrames;
    var via = ctx.Connection.LocalPort == usb.Port ? "USB" : ctx.Connection.LocalPort == Port ? "local" : "Wi-Fi";
    log.LogInformation("live stream opened ({Who}, {Via})", isPhone ? "phone" : "other client", via);
    ctx.Response.ContentType = "text/event-stream";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";
    var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    async Task Send(string name, object data)
    {
        await ctx.Response.WriteAsync($"event: {name}\ndata: {JsonSerializer.Serialize(data, opts)}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
    }
    using var wake = new SemaphoreSlim(0);
    var poked = 0;
    void OnEmit() { try { wake.Release(); } catch (ObjectDisposedException) { } }
    // something the phone shows just changed (see StateSignal): send a state now, not at the next whole second
    void OnPoke() { Volatile.Write(ref poked, 1); OnEmit(); }
    push.Emitted += OnEmit;
    StateSignal.Changed += OnPoke;
    try
    {
        var seq = push.Seq;
        var lastWork = "";
        var next = 0L;
        var lastSpec = 0L;
        var lastState = 0L;
        var tick = 0;
        while (!ct.IsCancellationRequested)
        {
            foreach (var e in push.Since(seq)) { await Send("event", e); seq = e.Seq; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var tickDue = now >= next;
            var pokeDue = Volatile.Read(ref poked) == 1 && now - lastState >= 100;
            if (tickDue || pokeDue)
            {
                Volatile.Write(ref poked, 0); // before the frame is built: a change during the build is answered by the next pass
                if (isPhone) Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, now);
                await ctx.Response.WriteAsync(frames.Get(push.Seq, StateSignal.Version), ct);
                await ctx.Response.Body.FlushAsync(ct);
                lastState = now;
            }
            if (tickDue)
            {
                if (tick++ % 2 == 0)
                {
                    var work = WorkFeed.Build(sessions, gh);
                    var json = JsonSerializer.Serialize(work, opts);
                    if (json != lastWork) { lastWork = json; await Send("work", work); }
                }
                next = (now / 1000 + 1) * 1000; // the next whole second, the same for every stream (see stateFrames)
            }
            // spectrum frames for a visualizer on screen (SpectrumAnalyzer runs only while a panel asks for it). While
            // capture runs, every open stream gets them, also a second phone without a visualizer: the stream is opened
            // by the app shell and /api/spectrum by the panel, and nothing ties the two together (over USB both phones
            // are 127.0.0.1). The frames are small (48 numbers) and capture stops ~5 s after the last visible widget.
            var specActive = spectrum.Active;
            if (specActive && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastSpec >= 1000 / SpectrumAnalyzer.Fps - 3)
            {
                lastSpec = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (spectrum.Frame() is { } bands) await Send("spectrum", new { b = bands });
            }
            var waitMs = next - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // a change that arrived within 100 ms of the last state waits out the rest of that gap
            if (Volatile.Read(ref poked) == 1) waitMs = Math.Min(waitMs, lastState + 100 - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (specActive) waitMs = Math.Min(waitMs, lastSpec + 1000 / SpectrumAnalyzer.Fps - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(5, waitMs)), ct);
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
    finally
    {
        push.Emitted -= OnEmit;
        StateSignal.Changed -= OnPoke;
        log.LogInformation("live stream closed ({Via})", via);
    }
});

// Claude Code PermissionRequest hook (local only): waits for Allow / Deny from the phone, prints nothing otherwise.
app.MapPost(ClaudeHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// Claude Code went on without the phone (answered in its own window): withdraw that card (local only)
app.MapPost(ClaudeHook.ContinuedEndpoint, async (HttpRequest req, ApprovalStore approvals) =>
{
    try
    {
        using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted);
        ClaudeHook.Continued(doc.RootElement, approvals);
    }
    catch (JsonException) { }
    return Results.Text("");
});
app.MapGet("/api/claude/hook", (ConfigStore cfg) =>
{
    // full paths are fine here: this endpoint answers the settings page on this computer only
    var targets = ClaudeHook.Targets(cfg.Get().Claude.ExtraCredentialDirs);
    // installed while any file has it, so Remove stays reachable when another file couldn't be written
    return Results.Json(new { installed = targets.Any(t => t.Installed), path = ClaudeHook.SettingsPath, paths = targets });
});
app.MapPost("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.Configure(true, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Claude.ExtraCredentialDirs) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.Configure(false, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Claude.ExtraCredentialDirs) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// The recent messages and steps of one running Claude Code session, for the phone's session details. Off until the user
// turns on Settings › Claude Code › "Show the conversation on the phone"; only a session the monitor currently sees.
app.MapGet("/api/work/conversation", (string id, ConfigStore cfg, SessionMonitor sessions) =>
{
    // a session inside WSL keeps its chat file in the distro's home; a distro that stopped is not read (that would start it)
    var home = sessions.ConversationHome(id, out var usable);
    var (rows, claudeDir) = sessions.ConversationSource(id);
    // a native extra-folder session is read from its own folder (ForPhone prefers claudeDir), so the WSL check doesn't apply
    usable |= claudeDir is not null;
    return Results.Json(ClaudeTranscript.ForPhone(cfg.Get().Claude.ShareConversation, usable ? rows : [], id, home, claudeDir));
});

// Codex uses the same PermissionRequest decision contract, through ~/.codex/hooks.json.
app.MapPost(CodexHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await CodexHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
app.MapGet("/api/codex/hook", () => Results.Json(new { installed = CodexHook.Installed(), path = CodexHook.HooksPath }));
app.MapPost("/api/codex/hook", (ConfigStore cfg) => CodexHook.Configure(true, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/codex/hook", (ConfigStore cfg) => CodexHook.Configure(false, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// Cursor beforeShellExecution / beforeMCPExecution hooks (local only): the same phone decision in Cursor's own shape.
app.MapPost(CursorHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await CursorHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// installing in the distros (projects opened over Remote - WSL run their hooks there) follows "Also watch Cursor in
// WSL"; the distros installed to are recorded, so status and removal still find a hook there after turning it off
app.MapGet("/api/cursor/hook", (ConfigStore cfg) => Results.Json(CursorHook.Status(cfg.Get().Cursor.WatchWsl)));
app.MapPost("/api/cursor/hook", (ConfigStore cfg) => CursorHook.ConfigureAll(true, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Cursor.WatchWsl) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/cursor/hook", (ConfigStore cfg) => CursorHook.ConfigureAll(false, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Cursor.WatchWsl) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// WorkBuddy answers the same Claude-protocol PermissionRequest hook; its settings file is ~/.workbuddy/settings.json
// and the endpoint is its own one, so WorkBuddy's prompts follow WorkBuddy's switches, not Claude's.
app.MapPost(WorkBuddyHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleWorkBuddyAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
app.MapGet("/api/workbuddy/hook", () => Results.Json(new { installed = WorkBuddyHook.Installed(), path = WorkBuddyHook.SettingsPath }));
app.MapPost("/api/workbuddy/hook", (ConfigStore cfg) => WorkBuddyHook.Configure(true, Port, cfg.Get().WorkBuddy.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/workbuddy/hook", (ConfigStore cfg) => WorkBuddyHook.Configure(false, Port, cfg.Get().WorkBuddy.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// Permission prompts waiting for the phone (posted by an AI coding agent hook).
app.MapGet("/api/approvals", (ApprovalStore a) => Results.Json(new { items = a.Snapshot() }));
app.MapPost("/api/approvals/{id}", (string id, string decision, string? value, ApprovalStore a) =>
    a.Decide(id, decision, value) ? Results.Ok() : Results.NotFound());

// Spectrum bars widget: each call keeps audio capture running for a few seconds and returns the latest bands
// (the live stream also sends them as "spectrum" events; panels without the stream poll this instead).
// Only band levels leave the agent, never audio; nothing is captured unless an enabled page has the widget.
app.MapGet("/api/spectrum", (SpectrumAnalyzer spectrum) =>
{
    var shown = spectrum.Want();
    return Results.Json(new { shown, active = spectrum.Active, fps = SpectrumAnalyzer.Fps, b = shown ? spectrum.Frame() : null });
});

// Output of a command widget (the command itself stays here).
app.MapGet("/api/widget/{page}/{widget}", (string page, string widget, bool? force, CommandRunner runner) =>
    runner.Get(page, widget, force == true) is { } r ? Results.Json(r) : Results.NotFound());

app.MapGet("/api/config", (ConfigStore cfg, HttpRequest req, ShortcutIconUploads icons, WallpaperStore wallpaper) =>
{
    var settings = cfg.Get();
    var standby = req.HttpContext.Connection.LocalPort == usb.Port && usb.MatchesPhone(settings.DeviceSerial, req.Headers.Authorization);
    return Results.Json(new
    {
        version = cfg.Version.ToString(),
        config = settings.ToPublic(req.Headers["X-KochiDesk-Device"].ToString(),
            s => icons.Revision(s.Id) is { } up ? (up, true) : (ShortcutIcons.Revision(s), false), wallpaper.Revision(), standby)
    });
});

// The panel's wallpaper (Settings › Display). The panel asks with ?v=<revision>, so the picture may be kept for good.
app.MapGet("/api/wallpaper", (WallpaperStore wallpaper, HttpResponse res, string? v) =>
{
    if (wallpaper.Read() is not { } found) return Results.NoContent(); // none set: the settings page asks on every load, and a 404 showed as a console error
    // kept for good only when these very bytes are the revision asked for (the revision is their hash): an upload
    // between the config and this request must not leave the new picture cached under the old revision's address
    res.Headers.CacheControl = v == WallpaperStore.ContentRevision(found.Bytes).ToString(System.Globalization.CultureInfo.InvariantCulture)
        ? "private, max-age=31536000, immutable" : "no-store";
    res.Headers.XContentTypeOptions = "nosniff";
    return Results.File(found.Bytes, found.ContentType);
});
// Uploading and removing it: under /api/settings, so local only like the rest of the settings API. The version bump
// tells connected phones to load the config, and with it the new revision.
app.MapPost("/api/settings/wallpaper", async (HttpRequest req, ConfigStore cfg, WallpaperStore wallpaper) =>
{
    var configVersion = req.Headers["X-Config-Version"].ToString();
    if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
    var bytes = await WallpaperStore.ReadBounded(req.Body);
    lock (IconCommit)
    {
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var before = wallpaper.Revision();
        if (wallpaper.Save(bytes) is { } err)
        {
            // a save that failed halfway can still have changed the picture served: the panels must hear of it
            if (wallpaper.Revision() == before) return Results.BadRequest(new { error = err });
            cfg.Touch();
            return Results.Json(new { error = err, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
        }
        cfg.Touch();
        return Results.Ok(new { version = cfg.VersionText });
    }
});
app.MapDelete("/api/settings/wallpaper", (HttpRequest req, ConfigStore cfg, WallpaperStore wallpaper) =>
{
    lock (IconCommit)
    {
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var error = wallpaper.Remove();
        cfg.Touch(); // also when a file stayed: the panel must load whatever is there now
        return error is null ? Results.Ok(new { version = cfg.VersionText })
            : Results.Json(new { error, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
    }
});

// Phones that have talked to this agent, with their settings (Settings › Phones).
app.MapGet("/api/phones", (ConfigStore cfg) =>
{
    var c = cfg.Get();
    var seen = PhoneRegistry.All().ToDictionary(p => p.Id);
    var ids = seen.Keys.Union(c.Phones.Select(p => p.Id));
    return Results.Json(ids.Select(id => new
    {
        id,
        model = seen.TryGetValue(id, out var s) ? s.Model : null,
        lastSeen = s?.LastSeen,
        via = s?.Via,
        webView = s?.WebView,
        viewport = s?.Viewport,
        webviewProblem = s is null ? null : WebViewDoctor.Diagnose(s.WebView, s.Model),
        name = c.Phones.FirstOrDefault(p => p.Id == id)?.Name,
        pages = c.Phones.FirstOrDefault(p => p.Id == id)?.Pages,
    }).OrderByDescending(p => p.lastSeen ?? 0));
});

app.MapGet("/api/art", (MediaMonitor media) =>
    media.Art is { } art ? Results.File(art.Bytes, art.Mime) : Results.NotFound());

// A Now playing or Synced lyrics widget on screen asks every few seconds: the agent reads the players every second
// only while one does (on macOS each reading starts nowplaying-cli, #523)
app.MapGet("/api/media", (MediaMonitor media, ControlDeck deck) => Results.Json(new { media = deck.EffectiveMedia(media.Snapshot()) }));
app.MapPost("/api/media/{action}", async (string action, long? ms, MediaMonitor media, ControlDeck deck, CancellationToken ct) =>
{
    var outcome = await deck.RunWithMediaFocusAsync(async token =>
    {
        var sysSnapshot = media.Snapshot();
        if (await deck.TryControlRadioMediaCoreAsync(action, sysSnapshot, token) is { } radioHandled)
            return (Ok: radioHandled, Media: deck.EffectiveMedia(media.Snapshot()));
        var starting = action is "next" or "prev" || (action == "playpause" && sysSnapshot?.Playing != true);
        var ok = await media.Control(action, ms);
        if (ok && starting) deck.StopAllRadios();
        return (Ok: ok, Media: deck.EffectiveMedia(media.Snapshot()));
    }, ct);
    StateSignal.Poke();
    return outcome.Ok ? Results.Json(new { ok = true, media = outcome.Media }) : Results.BadRequest();
});

app.MapPost("/api/volume", (int? level, string? op, AudioControl audio) =>
{
    var ok = op switch
    {
        "mute" => audio.ToggleMute(),
        "up" => audio.Step(+5),
        "down" => audio.Step(-5),
        _ when level is { } l => audio.SetVolume(l),
        _ => false,
    };
    if (ok) StateSignal.Poke(); // the phone's other screens and widgets see it now, not at the next second
    return ok ? Results.Json(audio.Current()) : Results.BadRequest();
});

app.MapGet("/api/quotas", (QuotaMonitor q) => Results.Json(new { providers = q.Snapshot(), overview = q.Overview() }));

app.MapGet("/api/work", (SessionMonitor s, GitHubMonitor gh) => Results.Json(WorkFeed.Build(s, gh)));

app.MapGet("/api/proxy", (string? url, CancellationToken ct) => WidgetFeedProxy.FetchAsync(url, ct));

app.MapGet("/api/procs", (ProcessMonitor procs, int? top) =>
{
    var all = procs.Snapshot();
    return Results.Json(new { total = all.Sum(g => g.Count), groupCount = all.Count, groups = all.Take(Math.Clamp(top ?? 40, 1, 200)) });
});

app.MapGet("/api/procs/icon", (string name, ProcessMonitor procs) =>
    procs.Icon(name) is { } png ? Results.File(png, "image/png") : Results.NotFound());

app.MapGet("/api/procs/detail", (string name, ProcessMonitor procs) => Results.Json(procs.Detail(name)));

// All apps widget: the installed applications, their icons, and opening one by id (never by path).
app.MapGet("/api/apps", (AppCatalog apps) => Results.Json(new
{
    supported = AppCatalog.Supported,
    canOpen = AppCatalog.Supported && apps.OpenAllowed(),
    apps = apps.List().Select(a => new { id = a.Id, name = a.Name }),
}));
app.MapGet("/api/apps/icon", async (string id, AppCatalog apps, HttpResponse res, CancellationToken ct) =>
{
    if (await apps.IconAsync(id, ct) is not { } png) return Results.NotFound();
    res.Headers.CacheControl = "private, max-age=86400"; // icons do not change; the phone may keep them
    return Results.File(png, apps.IconContentType(id)); // Linux may hand over the theme's SVG
});
app.MapPost("/api/apps/open", (string id, AppCatalog apps) =>
    apps.Open(id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// ?name=X ends every instance of X; ?pid=N ends one process together with its children.
app.MapPost("/api/procs/kill", (string? name, int? pid, ProcessMonitor procs, ConfigStore cfg) =>
{
    if (!cfg.Get().AllowKill())
        return Results.Json(new KillResult(0, 0, "Terminating processes is disabled in the settings"), statusCode: 403);
    var r = pid is { } id ? procs.KillPid(id) : procs.Kill(name ?? "");
    return r.Killed > 0 ? Results.Json(r) : Results.Json(r, statusCode: 409);
});

// ?value=37: a number for a key that takes one (its settings give a range); see ShortcutValues
app.MapPost("/api/run/{id}", (string id, bool? hold, string? value, ConfigStore cfg, PushStore push, AudioControl audio, ILogger<Program> log) =>
    RunShortcutForPhone(cfg.Get(), id, log, push, audio, hold == true, value));

// Real icon for a shortcut: an image the user uploaded (settings page) takes priority; otherwise its program's own
// icon, when its command is an actual file on disk. 404 when neither exists (shell addresses, protocol handlers,
// URLs, builtin: commands, and App Execution Alias stubs with no icon of their own), so the phone shows the emoji.
// upload=true: the upload only (see ShortcutIcons.Picture).
app.MapGet("/api/shortcuts/icon", (string id, bool? upload, ConfigStore cfg, ShortcutIconUploads icons, HttpResponse res) =>
{
    if (cfg.Get().Shortcuts.FirstOrDefault(s => s.Id == id) is not { } sc) return Results.NotFound();
    if (ShortcutIcons.Picture(sc, icons, upload == true) is not { } found) return Results.NotFound();
    res.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    return Results.File(found.Bytes, found.ContentType);
});

// Uploads a custom icon for a shortcut (PNG, WEBP or SVG, 512 KB max); replaces any previous upload for it.
// Under /api/settings, not /api/shortcuts: local-only like the rest of the settings API, since over Wi-Fi the
// phone only ever needs to read an icon (GET /api/shortcuts/icon, above), never write one.
app.MapPost("/api/settings/shortcut-icon", (string id, HttpRequest req, ConfigStore cfg, ShortcutIconUploads icons) =>
    UploadShortcutIconAsync(id, req.Headers["X-Config-Version"], req.Body, req.ContentType, cfg, icons));

// Removes a shortcut's uploaded icon; it falls back to its auto-detected program icon, or the emoji.
app.MapDelete("/api/settings/shortcut-icon", (string id, HttpRequest req, ConfigStore cfg, ShortcutIconUploads icons) =>
{
    lock (IconCommit)
    {
        if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound();
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        icons.Remove(id);
        cfg.Touch();
        return Results.Ok(new { version = cfg.VersionText });
    }
});

app.Lifetime.ApplicationStarted.Register(() =>
    app.Logger.LogInformation("KochiDesk agent {Version} ready on http://127.0.0.1:{Port}, phone USB port {UsbPort} (config: {Path})",
        AppPaths.Version, Port, usb.Port, configPath));
if (lanPortProblem is not null)
    app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogWarning(
        "Wi-Fi is off: port {LanPort} could not be opened ({Problem}). Choose another port in Settings › Wi-Fi{Hint}",
        lanCfg.Port, lanPortProblem,
        OperatingSystem.IsWindows() && lanPortProblem == "reserved"
            ? "; `netsh interface ipv4 show excludedportrange protocol=tcp` lists the ports Windows reserves" : ""));

// macOS, running as KochiDesk.app: the main thread belongs to the menu bar icon and the host runs beside it (MenuBarHost)
if (!MenuBarHost.TryRun(app, args, endpoint, configDir)) app.Run();

// Restart requested from the settings page (e.g. Wi-Fi turned on): hand over to a fresh instance.
single.ReleaseMutex();
single.Dispose();
if (AppRestart.Requested && (AppRestart.Executable ?? Environment.ProcessPath) is { } exe)
{
    if (AppRestart.ServiceManaged(Environment.GetEnvironmentVariable, Environment.ProcessId, AppRestart.ParentName)) Environment.ExitCode = AppRestart.ServiceRestartCode;
    else System.Diagnostics.Process.Start(AppRestart.StartInfo(exe, args));
}

static void AddMonitor<T>(IServiceCollection s) where T : class, IHostedService
{
    s.AddSingleton<T>();
    s.AddHostedService(sp => sp.GetRequiredService<T>());
}

/// <summary>Body of POST /api/pair/claim.</summary>
internal sealed record PairClaim(string? Code);

public partial class Program
{
    internal static bool LanPortCollidesWithLocal(string json, int localPort)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            // ConfigStore.Save deserializes a repeated member (in any letter case) last-wins, so the last "lan" is the
            // one that gets saved; a last one that is not an object leaves Wi-Fi off
            var collides = false;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals("lan", StringComparison.OrdinalIgnoreCase)) continue;
                collides = false;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var enabled = false;
                var port = 8776;
                foreach (var lp in prop.Value.EnumerateObject())
                {
                    if (lp.Name.Equals("enabled", StringComparison.OrdinalIgnoreCase) && lp.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        enabled = lp.Value.GetBoolean();
                    else if (lp.Name.Equals("port", StringComparison.OrdinalIgnoreCase) && lp.Value.ValueKind == JsonValueKind.Number && lp.Value.TryGetInt32(out var p))
                        port = Math.Clamp(p, 1024, 65535);
                }
                collides = enabled && port == localPort;
            }
            return collides;
        }
        catch (JsonException) { }
        return false;
    }

    /// <summary>
    /// True when settings JSON gives the phone key and the webhook key the same value: every webhook sender would then
    /// hold the phone's key (Lan.AuthorizeRequest no longer trusts it as one). Checked on the settings page's save
    /// only, so other writes (a Note from the phone) still go through on a config that was edited by hand.
    /// </summary>
    internal static bool LanKeysShared(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            string? token = null, webhook = null;
            // last-wins for repeated members, like ConfigStore.Save; blank keys are replaced by new ones there
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals("lan", StringComparison.OrdinalIgnoreCase)) continue;
                token = webhook = null;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var lp in prop.Value.EnumerateObject())
                {
                    var text = lp.Value.ValueKind == JsonValueKind.String ? lp.Value.GetString() : null;
                    if (lp.Name.Equals("token", StringComparison.OrdinalIgnoreCase)) token = text;
                    else if (lp.Name.Equals("webhookToken", StringComparison.OrdinalIgnoreCase)) webhook = text;
                }
            }
            return !string.IsNullOrWhiteSpace(token) && string.Equals(token, webhook, StringComparison.Ordinal);
        }
        catch (JsonException) { }
        return false;
    }

    internal static async Task<IResult> UploadShortcutIconAsync(
        string id, string? configVersion, Stream body, string? contentType, ConfigStore cfg, ShortcutIconUploads icons)
    {
        if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var bytes = await ShortcutIconUploads.ReadBounded(body);
        // The body is read outside the lock; the checks, the write and the version bump are one step, so of two
        // uploads that started from the same version the second gets 409 instead of replacing the first one's icon.
        lock (IconCommit)
        {
            if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
            if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
            var err = icons.Save(id, contentType, bytes);
            if (err is not null) return Results.BadRequest(new { error = err });
            if (!cfg.Get().Shortcuts.Any(s => s.Id == id))
            {
                icons.Cleanup(() => cfg.Get().Shortcuts.Select(s => s.Id));
                return cfg.VersionConflict(configVersion)
                    ? Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict)
                    : Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
            }
            cfg.Touch();
            return Results.Ok(new { version = cfg.VersionText });
        }
    }

    /// <summary>
    /// Serializes the writes that move <see cref="ConfigStore.Version"/> for shortcut icons (upload, removal) with the
    /// settings save. Taken before the icon store's own lock, never inside it (its cleanup reads the settings).
    /// </summary>
    internal static readonly Lock IconCommit = new();

    /// <summary>
    /// POST /api/pair/claim. Wi-Fi is checked again once the body has arrived, with the settings that answer the claim:
    /// a claim still waiting for its body when Wi-Fi is turned off is refused and does not use up the code.
    /// </summary>
    internal static async Task<IResult> ClaimPairingAsync(HttpRequest req, ConfigStore cfg, PairingCodes codes,
        System.Security.Cryptography.X509Certificates.X509Certificate2? lanCert, int lanPort, ILogger log)
    {
        if (!cfg.Get().Lan.Enabled || lanCert is null || req.ContentLength is > 1024) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var code = await PairingCodes.ReadClaimCodeAsync(req);
        var lan = cfg.Get().Lan;
        if (!lan.Enabled || code is null || !codes.Claim(code, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        log.LogInformation("phone paired over Wi-Fi ({Model})", req.Headers["X-KochiDesk-Model"].ToString());
        return Results.Json(new
        {
            enabled = true,
            pc = Environment.MachineName,
            port = lanPort,
            token = lan.Token,
            fingerprint = Lan.Fingerprint(lanCert),
            hosts = Lan.Addresses(),
            macs = WakeOnLan.LocalMacs(),
        });
    }

    /// <summary>
    /// POST /api/run/{id}. Why a shortcut failed stays in the agent log: an exception text can carry the configured
    /// command, its arguments, a key sequence or a working folder (Process.Start names the program and the folder).
    /// A refused value answers 400 with the agent's own reason (it names no configured text), and too many values for
    /// one key in a second answer 429.
    /// </summary>
    internal static IResult RunShortcutForPhone(AgentConfig cfg, string id, ILogger log, PushStore push, AudioControl audio, bool hold = false,
        string? value = null, ValueRateGate? gate = null)
    {
        CheckedValue? number = null;
        if (value is not null && cfg.Shortcuts.FirstOrDefault(s => s.Id == id) is { } sc)
        {
            if (hold) return Results.BadRequest(new { error = "A long press takes no value." });
            if (ShortcutValues.Check(sc, value, out number) is { } refusal) return Results.BadRequest(new { error = refusal });
            if (!(gate ?? ValueRateGate.Shared).TryTake(id))
                return Results.Json(new { error = $"At most {ValueRateGate.PerSecond} values a second for one shortcut." }, statusCode: StatusCodes.Status429TooManyRequests);
        }
        return Shortcuts.Run(cfg, id, log, push, audio, hold, number) is { } error ? Results.Problem(HintOrGeneric(error)) : Results.Ok();
    }

    /// <summary>
    /// What the phone may see of a failed shortcut: an error can carry configured command text, so only the agent's own
    /// fixed hint (it tells the user what to do) goes through as it is; anything else becomes a generic message.
    /// </summary>
    internal static string HintOrGeneric(string error) =>
        error.Contains(KeySender.AccessibilityHint, StringComparison.Ordinal)
            ? KeySender.AccessibilityHint
            : "The shortcut failed. The agent log on the computer has the details.";
}

