using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace KochiDesk.Agent;

/// <summary>
/// One installed application. <see cref="Path"/> is the .app bundle on macOS and the .desktop file on Linux;
/// <see cref="DesktopId"/> is the XDG desktop file id (the name gtk-launch takes) and <see cref="Exec"/> its
/// parsed command (field codes already stripped).
/// </summary>
public sealed record AppEntry(string Id, string Name, string Path, string? DesktopId = null, IReadOnlyList<string>? Exec = null, string? Icon = null);

/// <summary>
/// The applications installed on the computer, for the All apps widget and the command palette: the list, their
/// icons and opening one. The phone only ever sends an app's id; the agent looks it up in its own scan, so a request
/// cannot name a path or a command. Opening apps is allowed only while an All apps widget is on one of the pages.
/// macOS scans .app bundles; Linux reads the XDG .desktop entries.
/// </summary>
public sealed class AppCatalog(ConfigStore config, ILogger<AppCatalog> log)
{
    public const string WidgetType = "apps";
    private const long RescanMs = 5 * 60_000;

    private readonly Lock _lock = new();
    private IReadOnlyList<AppEntry> _apps = [];
    private Dictionary<string, AppEntry> _byId = [];
    private long _scannedAt = long.MinValue / 2;
    private int _scanning;
    private sealed record IconEntry(byte[]? Png, long At, string Mime = "image/png");
    private readonly ConcurrentDictionary<string, IconEntry> _icons = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _iconGates = new(); // one conversion per app at a time
    private readonly SemaphoreSlim _iconSlots = new(2); // icon conversion spawns sips / qlmanage: at most two at a time

    /// <summary>
    /// How long a failed conversion is remembered before it is tried again (a timeout on a busy computer). Shorter than
    /// the panel's one retry after 15 s (widgets/pc.js), so that retry gets a fresh attempt instead of the cached failure.
    /// </summary>
    internal long FailureRetryMs { get; init; } = 10_000;

    /// <summary>For tests: the conversion instead of sips / Quick Look (macOS) or the icon theme lookup (Linux).</summary>
    internal Func<AppEntry, byte[]?> Converter { get; init; } = app => OperatingSystem.IsMacOS() ? MakeIcon(app) : MakeIconLinux(app);

    /// <summary>Folders scanned for .app bundles (top level and one folder deep, e.g. /Applications/Utilities).</summary>
    internal IReadOnlyList<string> Roots { get; init; } = OperatingSystem.IsMacOS()
        ? ["/Applications", "/System/Applications", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications")]
        : [];

    /// <summary>Linux: the XDG applications folders, highest priority first ($XDG_DATA_HOME, then $XDG_DATA_DIRS).</summary>
    internal IReadOnlyList<string> DesktopDirs { get; init; } = OperatingSystem.IsLinux() ? LinuxDirs("applications") : [];

    /// <summary>Linux: icon folders searched for an entry's Icon name (themed icons, then pixmaps).</summary>
    internal IReadOnlyList<string> IconDirs { get; init; } = OperatingSystem.IsLinux() ? LinuxIconDirs() : [];

    public static bool Supported => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    /// <summary>Convert all icons in the background after a scan (off in tests, which scan fake bundles).</summary>
    internal bool WarmIcons { get; init; } = true;

    /// <summary>Only while an All apps widget is on a page that is shown (like AllowKill): hiding the page turns opening off.</summary>
    public bool OpenAllowed() => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == WidgetType);

    /// <summary>The installed apps by name. The first call scans; later calls return the last scan and rescan in the background.</summary>
    public IReadOnlyList<AppEntry> List()
    {
        bool first;
        lock (_lock) first = _byId.Count == 0 && _scannedAt < 0;
        if (first) { Rescan(); return _apps; }
        if (Environment.TickCount64 - Volatile.Read(ref _scannedAt) > RescanMs && Interlocked.CompareExchange(ref _scanning, 1, 0) == 0)
            _ = Task.Run(() => { try { Rescan(); } finally { Volatile.Write(ref _scanning, 0); } });
        return _apps;
    }

    public AppEntry? Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        List();
        lock (_lock) return _byId.GetValueOrDefault(id);
    }

    internal void Rescan()
    {
        var found = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var root in Roots)
            foreach (var app in Bundles(root))
            {
                var entry = new AppEntry(IdOf(app), System.IO.Path.GetFileNameWithoutExtension(app), app);
                found.TryAdd(entry.Id, entry);
            }
        // XDG precedence: an entry in $XDG_DATA_HOME hides the system one with the same desktop id.
        var seenDesktopIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in DesktopDirs)
            foreach (var file in DesktopFiles(dir))
                if (ParseDesktop(file) is { } entry && seenDesktopIds.Add(entry.DesktopId!))
                    found.TryAdd(entry.Id, entry);
        var list = found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        lock (_lock)
        {
            _apps = list;
            _byId = found;
            _scannedAt = Environment.TickCount64;
        }
        if (Supported && WarmIcons && Interlocked.CompareExchange(ref _warming, 1, 0) == 0)
            _ = Task.Run(async () => { try { await WarmIconsAsync(list); } finally { Volatile.Write(ref _warming, 0); } });
    }

    private int _warming;

    /// <summary>
    /// Converts the icons one after another in the background, so the phone gets them from the cache: a first
    /// conversion (sips / Quick Look) can take longer than the phone waits for an image on a busy computer.
    /// </summary>
    private async Task WarmIconsAsync(IReadOnlyList<AppEntry> apps)
    {
        foreach (var a in apps)
        {
            if (TryCached(a.Id, out _)) continue;
            try { await IconAsync(a.Id, CancellationToken.None); } catch { }
        }
    }

    private static IEnumerable<string> Bundles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root).ToList(); } catch { yield break; }
        foreach (var d in dirs)
        {
            if (System.IO.Path.GetFileName(d).StartsWith('.')) continue; // hidden apps and folders are helpers, not apps to open
            if (d.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) { yield return d; continue; }
            IEnumerable<string> inner;
            try { inner = Directory.EnumerateDirectories(d, "*.app").Where(a => !System.IO.Path.GetFileName(a).StartsWith('.')).ToList(); } catch { continue; }
            foreach (var a in inner) yield return a;
        }
    }

    /// <summary>A short id that stays the same for the same bundle path.</summary>
    internal static string IdOf(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];

    // ---- Linux: XDG .desktop entries -------------------------------------------------------------

    /// <summary>The XDG data folders for one leaf ("applications", "icons", …), $XDG_DATA_HOME first.</summary>
    private static IReadOnlyList<string> LinuxDirs(string leaf)
    {
        var dirs = new List<string>();
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        dirs.Add(System.IO.Path.Combine(home, leaf));
        var data = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        if (string.IsNullOrWhiteSpace(data)) data = "/usr/local/share:/usr/share";
        foreach (var dir in data.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            dirs.Add(System.IO.Path.Combine(dir, leaf));
        return dirs.Distinct(StringComparer.Ordinal).ToList();
    }

    private static IReadOnlyList<string> LinuxIconDirs() =>
        LinuxDirs("icons").Concat(LinuxDirs("pixmaps")).Distinct(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> DesktopFiles(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir, "*.desktop").ToList(); } catch { yield break; }
        foreach (var file in files)
            if (!System.IO.Path.GetFileName(file).StartsWith('.')) yield return file;
    }

    /// <summary>Reads one .desktop file; the desktop id is its file name without .desktop (what gtk-launch takes).</summary>
    internal static AppEntry? ParseDesktop(string path)
    {
        try { return ParseDesktopEntry(File.ReadAllText(path), System.IO.Path.GetFileNameWithoutExtension(path), path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Parses the [Desktop Entry] group: applications only, without Hidden/NoDisplay entries, with Name, Icon and a
    /// parsed Exec whose field codes (%f, %U, %i, …) are removed.
    /// </summary>
    internal static AppEntry? ParseDesktopEntry(string text, string desktopId, string path)
    {
        var values = DesktopEntryGroup(text);
        if (values is null) return null;
        if (values.TryGetValue("Type", out var type) && !type.Equals("Application", StringComparison.OrdinalIgnoreCase)) return null;
        if (IsTrue(values.GetValueOrDefault("Hidden")) || IsTrue(values.GetValueOrDefault("NoDisplay"))) return null;
        var name = UnescapeDesktop(values.GetValueOrDefault("Name") ?? "").Trim();
        if (name.Length == 0) return null;
        var icon = UnescapeDesktop(values.GetValueOrDefault("Icon") ?? "").Trim();
        return new AppEntry(IdOf(path), name, path, desktopId, ParseExec(values.GetValueOrDefault("Exec") ?? ""), icon.Length == 0 ? null : icon);
    }

    private static Dictionary<string, string>? DesktopEntryGroup(string text)
    {
        Dictionary<string, string>? values = null;
        var section = "";
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                section = line.Trim();
                if (values is not null) break; // [Desktop Action …] and later groups belong to a launcher, not the app
                if (section == "[Desktop Entry]") values = new Dictionary<string, string>(StringComparer.Ordinal);
                continue;
            }
            if (values is null) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            values.TryAdd(line[..eq].Trim(), line[(eq + 1)..].Trim()); // the first of a repeated key wins, as the spec says
        }
        return values;
    }

    /// <summary>The escapes a desktop entry's string values use ("\s" is a space, "\n" a newline).</summary>
    internal static string UnescapeDesktop(string value)
    {
        if (!value.Contains('\\')) return value;
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 == value.Length) { text.Append(value[i]); continue; }
            text.Append(value[++i] switch { 's' => ' ', 'n' => '\n', 't' => '\t', 'r' => '\r', _ => value[i] });
        }
        return text.ToString();
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Exec line as one argument per list item: double quotes group, a backslash escapes the next character, and
    /// whitespace separates (the desktop entry spec's quoting, not a shell's). Field codes are stripped afterwards.
    /// </summary>
    internal static IReadOnlyList<string> ParseExec(string command)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var any = false;
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (c == '\\' && i + 1 < command.Length) { current.Append(command[++i]); any = true; continue; }
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (any) { AddExecArg(args, current.ToString()); current.Clear(); any = false; }
                continue;
            }
            current.Append(c);
            any = true;
        }
        if (any) AddExecArg(args, current.ToString());
        return args;
    }

    private static void AddExecArg(List<string> args, string arg)
    {
        var stripped = StripFieldCodes(arg);
        if (stripped.Length > 0) args.Add(stripped);
    }

    /// <summary>Removes %f %F %u %U %d %D %n %N %i %c %k %v %m; %% becomes one %.</summary>
    internal static string StripFieldCodes(string arg)
    {
        if (!arg.Contains('%')) return arg;
        var text = new StringBuilder(arg.Length);
        for (var i = 0; i < arg.Length; i++)
        {
            if (arg[i] != '%' || i + 1 == arg.Length) { text.Append(arg[i]); continue; }
            var code = arg[++i];
            if (code == '%') text.Append('%');
            else if ("fFuUdDnNickvm".IndexOf(code) < 0) { text.Append('%'); text.Append(code); }
        }
        return text.ToString();
    }

    // ---- Linux: icons ----------------------------------------------------------------------------

    private static readonly string[] IconThemes = ["hicolor", "Adwaita", "breeze", "Papirus", "Papirus-Dark", "Yaru", "Humanity"];
    private static readonly string[] IconSizes = ["scalable", "512x512", "256x256", "128x128", "96x96", "64x64", "48x48", "32x32", "24x24"];

    private static byte[]? MakeIconLinux(AppEntry app)
    {
        if (FindIconFile(app) is not { } file) return null;
        try { return File.ReadAllBytes(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>An entry's Icon: an absolute path, a name with .png/.svg, or a theme icon name.</summary>
    internal static string? FindIconFile(AppEntry app, IReadOnlyList<string>? roots = null)
    {
        var icon = app.Icon;
        if (string.IsNullOrWhiteSpace(icon)) return null;
        if (System.IO.Path.IsPathRooted(icon)) return File.Exists(icon) ? icon : null;
        var name = System.IO.Path.GetFileNameWithoutExtension(icon.Trim());
        if (name.Length == 0) return null;
        foreach (var root in roots ?? LinuxIconDirs())
        {
            foreach (var ext in new[] { ".svg", ".png" })
            {
                var direct = System.IO.Path.Combine(root, name + ext);
                if (File.Exists(direct)) return direct;
                foreach (var theme in IconThemes)
                    foreach (var size in IconSizes)
                    {
                        var themed = System.IO.Path.Combine(root, theme, size, "apps", name + ext);
                        if (File.Exists(themed)) return themed;
                    }
            }
        }
        return null;
    }

    /// <summary>Opens (or brings forward) an app from the last scan; returns an error message, or null when it worked.</summary>
    public string? Open(string id)
    {
        if (!Supported) return "Opening apps works on macOS and Linux";
        if (!OpenAllowed()) return "Add an All apps widget to a page to open apps from the phone";
        if (Find(id) is not { } app) return "Unknown app";
        var error = OperatingSystem.IsMacOS() ? OpenMac(app) : OpenLinux(app);
        log.LogInformation("app {Name} opened from the phone: {Result}", app.Name, error ?? "ok");
        return error;
    }

    private static string? OpenMac(AppEntry app)
    {
        if (!Directory.Exists(app.Path)) return $"{app.Name} is no longer installed";
        // open(1) with the bundle path as a single argument: no shell, nothing from the request but the id.
        return Run(10_000, "/usr/bin/open", app.Path) is not null ? null : $"Could not open {app.Name}";
    }

    /// <summary>
    /// Linux: gtk-launch hands the desktop id to the desktop's own launcher (field codes included); when it is missing
    /// or fails, the parsed Exec runs directly, one argument per list item and never through a shell.
    /// </summary>
    private static string? OpenLinux(AppEntry app)
    {
        if (!File.Exists(app.Path)) return $"{app.Name} is no longer installed";
        if (app.DesktopId is { Length: > 0 } desktopId && ToolProcess.Find("gtk-launch") is { } gtk && Run(10_000, gtk, desktopId) is not null)
            return null;
        if (app.Exec is not { Count: > 0 } argv) return $"Could not open {app.Name}";
        try
        {
            var start = new ProcessStartInfo(argv[0]) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in argv.Skip(1)) start.ArgumentList.Add(arg);
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return $"Could not open {app.Name}";
        }
    }

    /// <summary>
    /// A 96 px PNG of the app's icon (Linux: the icon file itself, PNG or SVG). Successes are kept; a failure is kept
    /// for <see cref="FailureRetryMs"/>, then the next request converts again.
    /// </summary>
    public async Task<byte[]?> IconAsync(string id, CancellationToken ct)
    {
        if (!Supported || Find(id) is not { } app) return null;
        if (TryCached(id, out var cached)) return cached;
        // background warming and a phone request can ask for the same app at once: the second waits for the first
        var gate = _iconGates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (TryCached(id, out cached)) return cached;
            await _iconSlots.WaitAsync(ct);
            try
            {
                var png = Converter(app);
                _icons[id] = new IconEntry(png, Environment.TickCount64, MimeOf(app));
                return png;
            }
            finally { _iconSlots.Release(); }
        }
        finally { gate.Release(); }
    }

    /// <summary>The content type of the cached icon (Linux may serve SVG; macOS always has a PNG).</summary>
    public string IconContentType(string id) =>
        _icons.TryGetValue(id, out var icon) ? icon.Mime : "image/png";

    private static string MimeOf(AppEntry app) =>
        OperatingSystem.IsLinux() && FindIconFile(app) is { } file
            ? System.IO.Path.GetExtension(file).ToLowerInvariant() switch { ".svg" => "image/svg+xml", _ => "image/png" }
            : "image/png";

    private bool TryCached(string id, out byte[]? png)
    {
        png = null;
        if (!_icons.TryGetValue(id, out var e)) return false;
        if (e.Png is null && Environment.TickCount64 - e.At >= FailureRetryMs) return false; // failed a while ago: try again
        png = e.Png;
        return true;
    }

    private static byte[]? MakeIcon(AppEntry app)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kochidesk-app-icons");
        var id = IdOf(app.Path);
        // converters write to names of their own; only a finished PNG is moved (renamed) to the cached name, so a reader
        // never sees a half-written file, now or after a restart
        var tmp = System.IO.Path.Combine(dir, $"{id}.{Guid.NewGuid():N}.tmp.png");
        var ql = System.IO.Path.Combine(dir, $"ql-{id}-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(dir);
            var out1 = System.IO.Path.Combine(dir, id + ".png");
            if (File.Exists(out1)) return File.ReadAllBytes(out1);

            // 1) the icon file the bundle names in Info.plist (.icns)
            var plist = System.IO.Path.Combine(app.Path, "Contents", "Info.plist");
            var iconName = File.Exists(plist) ? Run(3000, "/usr/bin/plutil", "-extract", "CFBundleIconFile", "raw", "-o", "-", plist)?.Trim() : null;
            if (!string.IsNullOrEmpty(iconName))
            {
                if (!iconName.EndsWith(".icns", StringComparison.OrdinalIgnoreCase)) iconName += ".icns";
                var icns = System.IO.Path.Combine(app.Path, "Contents", "Resources", System.IO.Path.GetFileName(iconName));
                if (File.Exists(icns) && Run(8000, "/usr/bin/sips", "-s", "format", "png", "--resampleWidth", "96", icns, "--out", tmp) is not null && File.Exists(tmp))
                    return Publish(tmp, out1);
            }

            // 2) apps whose icon lives only in an asset catalog: Quick Look renders the bundle's icon
            Directory.CreateDirectory(ql);
            Run(10_000, "/usr/bin/qlmanage", "-t", "-s", "96", "-o", ql, app.Path);
            if (Directory.EnumerateFiles(ql, "*.png").FirstOrDefault() is { } thumb) return Publish(thumb, out1);
        }
        catch { }
        finally
        {
            try { File.Delete(tmp); } catch { }
            try { if (Directory.Exists(ql)) Directory.Delete(ql, true); } catch { }
        }
        return null;
    }

    private static byte[] Publish(string finished, string target)
    {
        File.Move(finished, target, overwrite: true); // a rename within the folder: atomic
        return File.ReadAllBytes(target);
    }

    private static string? Run(int timeoutMs, string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return null; }
            return p.ExitCode == 0 ? output.Result : null;
        }
        catch { return null; }
    }
}
