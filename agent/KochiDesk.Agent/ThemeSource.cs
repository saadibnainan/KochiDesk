using System.Globalization;
using System.Text.Json;

namespace KochiDesk.Agent;

/// <summary>
/// The panel's colour palette ("Sumi" roles, after the Ryoku desktop's tokens): paper (background), lifted paper,
/// ink (text), an accent and an alert colour. With Settings › Display › Theme on "desktop" it follows the computer's
/// own theme: a Material palette from Ryoku or matugen, or a pywal palette; otherwise, or when none is found, one of
/// the built-in schemes. Everything is read from local files: nothing leaves the computer.
/// </summary>
public sealed class ThemeSource(ConfigStore config)
{
    public sealed record Palette(
        string Rev, string Scheme, string Source, bool Dark,
        string Paper, string PaperLift, string PaperHigh,
        string Ink, string InkDim, string Accent, string OnAccent, string Alert, string Ok);

    /// <summary>The built-in schemes, by name. "desktop" falls back to "sumi".</summary>
    public static readonly IReadOnlyDictionary<string, (string Paper, string Ink, string Accent)> Schemes =
        new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["sumi"] = ("#0b0a09", "#cdc4ba", "#e2342a"),   // Ryoku's default: sumi-ink black, warm bone, seal red
            ["bone"] = ("#181616", "#c5c9c5", "#c4746e"),   // the QS Bar's paper and seal
            ["neon"] = ("#0d0a14", "#e4def0", "#7ee05a"),   // purple-black with a terminal green
            ["paper"] = ("#efeae2", "#1d1b19", "#b8321f"),  // light: rice paper, sumi ink
            ["aizome"] = ("#0b1020", "#d4dbe8", "#e0a43a"), // indigo-dyed cloth, ochre stitching
            ["matcha"] = ("#0e120d", "#dce3d1", "#9cc35a"), // moss black, a whisked-tea green
            ["kinari"] = ("#f4efe6", "#2a2521", "#c8553d"), // light: unbleached cloth, persimmon
        };

    private static readonly string[] OldThemes = ["default", "amoled", "midnight", "warm", "graphite", ""];

    private readonly object gate = new();
    private Palette? cached;
    private string cacheKey = "";
    private long nextCheck;

    /// <summary>The palette for the current settings; re-reads the desktop's file at most once a second.</summary>
    public Palette Current()
    {
        var d = config.Get().Display;
        var scheme = NormalizeScheme(d.Theme);
        var now = Environment.TickCount64;
        lock (gate)
        {
            if (cached is not null && now < nextCheck && cacheKey.StartsWith(scheme + "|", StringComparison.Ordinal)) return cached;
            nextCheck = now + 1000;
            string key;
            Palette p;
            if (scheme == "desktop" && FindDesktop() is { } found)
            {
                key = $"{scheme}|{found.Path}|{found.Stamp}";
                if (cached is not null && key == cacheKey) return cached;
                p = TryRead(found.Path) ?? Builtin("sumi", "builtin");
                p = p with { Scheme = scheme };
            }
            else
            {
                var name = scheme == "desktop" ? "sumi" : scheme;
                key = $"{scheme}|builtin|{name}";
                if (cached is not null && key == cacheKey) return cached;
                p = Builtin(name, "builtin") with { Scheme = scheme };
            }
            cacheKey = key;
            cached = p with { Rev = Hash(p) };
            return cached;
        }
    }

    /// <summary>"desktop" (follow the computer), or a built-in scheme. The old PhoneBox theme names mean "desktop".</summary>
    public static string NormalizeScheme(string? theme)
    {
        var t = (theme ?? "").Trim().ToLowerInvariant();
        if (OldThemes.Contains(t) || t == "desktop") return "desktop";
        return Schemes.ContainsKey(t) ? t : "desktop";
    }

    /// <summary>The desktop palette files, most specific first.</summary>
    public static IEnumerable<string> Candidates(string home, string? xdgCache)
    {
        var cache = string.IsNullOrEmpty(xdgCache) ? Path.Combine(home, ".cache") : xdgCache;
        yield return Path.Combine(cache, "ryoku", "colors.json");       // Ryoku (matugen, Material 3 roles)
        yield return Path.Combine(cache, "matugen", "colors.json");     // a matugen template written there
        yield return Path.Combine(cache, "wal", "colors.json");         // pywal / wallust (pywal layout)
    }

    private static (string Path, long Stamp)? FindDesktop()
    {
        if (OperatingSystem.IsWindows()) return null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in Candidates(home, Environment.GetEnvironmentVariable("XDG_CACHE_HOME")))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length is > 2 and < 256 * 1024) return (path, info.LastWriteTimeUtc.Ticks ^ info.Length);
            }
            catch (Exception) { }
        }
        return null;
    }

    private static Palette? TryRead(string path)
    {
        try { return Parse(File.ReadAllText(path), Path.GetFileName(Path.GetDirectoryName(path)) ?? "desktop"); }
        catch (Exception) { return null; }
    }

    /// <summary>Reads a Material 3 role map (Ryoku, matugen) or a pywal palette; null when neither fits.</summary>
    public static Palette? Parse(string json, string source)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        // matugen's own JSON export nests the roles: { "colors": { "dark": { "primary": ... } } }
        if (root.TryGetProperty("colors", out var colors) && colors.ValueKind == JsonValueKind.Object
            && colors.TryGetProperty("dark", out var dark) && dark.ValueKind == JsonValueKind.Object)
            root = dark;
        string? S(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && TryHex(v.GetString(), out _) ? v.GetString() : null;

        var surface = S(root, "surface") ?? S(root, "background");
        var onSurface = S(root, "onSurface") ?? S(root, "on_surface") ?? S(root, "foreground");
        if (surface is not null && onSurface is not null && (S(root, "primary") is not null || S(root, "surfaceContainer") is not null || S(root, "surface_container") is not null))
        {
            var primary = S(root, "primary") ?? onSurface;
            // a monochrome palette (grey wallpaper) has no colour to lead with: keep Sumi's seal red as the accent
            if (Saturation(primary) < 0.12) primary = Schemes["sumi"].Accent;
            return Build(source, surface,
                S(root, "surfaceContainerLow") ?? S(root, "surface_container_low"),
                S(root, "surfaceContainerHigh") ?? S(root, "surface_container_high"),
                onSurface, S(root, "onSurfaceVariant") ?? S(root, "on_surface_variant"),
                primary, null);
        }
        // pywal: { "special": { "background", "foreground" }, "colors": { "color0" ... "color15" } }
        if (root.TryGetProperty("special", out var special) && root.TryGetProperty("colors", out var wal) && wal.ValueKind == JsonValueKind.Object)
        {
            var bg = S(special, "background");
            var fg = S(special, "foreground");
            if (bg is null || fg is null) return null;
            // the most colourful of colour1..6 is the accent
            string? best = null;
            var bestSat = -1.0;
            for (var i = 1; i <= 6; i++)
                if (S(wal, "color" + i) is { } c && Saturation(c) is var s && s > bestSat) { best = c; bestSat = s; }
            return Build(source, bg, null, null, fg, null, best ?? fg, null);
        }
        return null;
    }

    public static Palette Builtin(string name, string source)
    {
        var s = Schemes.TryGetValue(name, out var v) ? v : Schemes["sumi"];
        return Build(source, s.Paper, null, null, s.Ink, null, s.Accent, null) with { Scheme = name };
    }

    private static Palette Build(string source, string paper, string? lift, string? high, string ink, string? inkDim, string accent, string? alert)
    {
        TryHex(paper, out var p);
        TryHex(ink, out var i);
        TryHex(accent, out var a);
        var dark = Luminance(p) < 0.4;
        // text must stay readable (WCAG AA, 4.5:1) whatever the wallpaper made of the palette
        i = EnsureContrast(i, p, 4.5);
        var lifted = lift is not null && TryHex(lift, out var l) ? l : Mix(p, i, dark ? 0.06 : 0.05);
        var higher = high is not null && TryHex(high, out var h) ? h : Mix(p, i, dark ? 0.12 : 0.1);
        var dim = inkDim is not null && TryHex(inkDim, out var d) ? EnsureContrast(d, p, 3.0) : Mix(i, p, 0.3);
        // an accent too close to the paper (a monochrome palette's grey on grey) still has to show up
        a = EnsureContrast(a, p, 3.0);
        var onAccent = Contrast((0, 0, 0), a) >= Contrast((255, 255, 255), a) ? "#000000" : "#ffffff";
        var alertRgb = alert is not null && TryHex(alert, out var al) ? al : (dark ? (226, 52, 42) : (184, 40, 30));
        var ok = dark ? (110, 190, 120) : (40, 120, 60);
        return new Palette("", "desktop", source, dark, Hex(p), Hex(lifted), Hex(higher), Hex(i), Hex(dim), Hex(a), onAccent,
            Hex(EnsureContrast(alertRgb, p, 3.0)), Hex(EnsureContrast(ok, p, 3.0)));
    }

    // --- colour helpers ---

    public static bool TryHex(string? s, out (int R, int G, int B) rgb)
    {
        rgb = default;
        if (string.IsNullOrEmpty(s)) return false;
        var t = s.Trim().TrimStart('#');
        if (t.Length == 8) t = t[..6]; // #rrggbbaa
        if (t.Length == 3) t = string.Concat(t.Select(c => new string(c, 2)));
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)) return false;
        rgb = ((n >> 16) & 255, (n >> 8) & 255, n & 255);
        return true;
    }

    public static string Hex((int R, int G, int B) c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    private static double Channel(int v)
    {
        var c = v / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    public static double Luminance((int R, int G, int B) c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

    public static double Contrast((int R, int G, int B) a, (int R, int G, int B) b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static (int R, int G, int B) Mix((int R, int G, int B) a, (int R, int G, int B) b, double t) =>
        ((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>Moves <paramref name="fg"/> towards white (on dark) or black (on light) until it reaches the ratio.</summary>
    public static (int R, int G, int B) EnsureContrast((int R, int G, int B) fg, (int R, int G, int B) bg, double ratio)
    {
        if (Contrast(fg, bg) >= ratio) return fg;
        var target = Luminance(bg) < 0.4 ? (255, 255, 255) : (0, 0, 0);
        for (var t = 0.05; t <= 1.0001; t += 0.05)
        {
            var c = Mix(fg, target, t);
            if (Contrast(c, bg) >= ratio) return c;
        }
        return target;
    }

    private static double Saturation(string hex)
    {
        TryHex(hex, out var c);
        double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
        return max <= 0 ? 0 : (max - min) / max;
    }

    private static string Hash(Palette p) =>
        ((uint)string.Join('|', p.Scheme, p.Paper, p.PaperLift, p.PaperHigh, p.Ink, p.InkDim, p.Accent, p.Alert).GetHashCode(StringComparison.Ordinal)).ToString("x8", CultureInfo.InvariantCulture);
}
