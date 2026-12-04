using KochiDesk.Agent;
using Xunit;

/// <summary>
/// The panel's palette: read from the desktop's Material (Ryoku, matugen) or pywal colours, kept readable whatever the
/// wallpaper made of them, and the built-in schemes when no desktop theme is there.
/// </summary>
public sealed class ThemeSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kochidesk-theme-" + Guid.NewGuid().ToString("N"));

    public ThemeSourceTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static double Ratio(string a, string b)
    {
        Assert.True(ThemeSource.TryHex(a, out var x));
        Assert.True(ThemeSource.TryHex(b, out var y));
        return ThemeSource.Contrast(x, y);
    }

    [Fact]
    public void ReadsRyokusMaterialRoles()
    {
        var p = ThemeSource.Parse("""
            { "surface": "#131313", "surfaceContainerLow": "#1b1b1b", "surfaceContainerHigh": "#2a2a2a",
              "onSurface": "#e3e3e3", "onSurfaceVariant": "#c6c6c6", "primary": "#a8c7fa" }
            """, "ryoku");
        Assert.NotNull(p);
        Assert.True(p.Dark);
        Assert.Equal("#131313", p.Paper);
        Assert.Equal("#1b1b1b", p.PaperLift);
        Assert.Equal("#2a2a2a", p.PaperHigh);
        Assert.Equal("#e3e3e3", p.Ink);
        Assert.Equal("#a8c7fa", p.Accent);
        Assert.Equal("#000000", p.OnAccent); // a light accent carries dark text
    }

    [Fact]
    public void ReadsMatugensNestedExport()
    {
        var p = ThemeSource.Parse("""
            { "colors": { "light": { "surface": "#ffffff" },
                          "dark": { "surface": "#101418", "on_surface": "#e0e2e8", "primary": "#9ecaff", "surface_container": "#1c2024" } } }
            """, "matugen");
        Assert.NotNull(p);
        Assert.Equal("#101418", p.Paper);
        Assert.Equal("#9ecaff", p.Accent);
    }

    [Fact]
    public void ReadsPywalAndPicksTheMostColourfulAccent()
    {
        var p = ThemeSource.Parse("""
            { "special": { "background": "#1a1b26", "foreground": "#c0caf5" },
              "colors": { "color0": "#1a1b26", "color1": "#8a8a8a", "color2": "#f7768e", "color3": "#9a9a9a",
                          "color4": "#7a7a7a", "color5": "#6a6a6a", "color6": "#5a5a5a" } }
            """, "wal");
        Assert.NotNull(p);
        Assert.Equal("#1a1b26", p.Paper);
        Assert.Equal("#f7768e", p.Accent);
    }

    [Fact]
    public void AGreyPaletteKeepsTheSealRedAccent()
    {
        var p = ThemeSource.Parse("""{ "surface": "#131313", "onSurface": "#e3e3e3", "primary": "#c6c6c6" }""", "ryoku");
        Assert.NotNull(p);
        Assert.Equal("#e2342a", p.Accent);
    }

    [Fact]
    public void UnknownShapesAreNotAPalette()
    {
        Assert.Null(ThemeSource.Parse("""{ "hello": "world" }""", "x"));
        Assert.Null(ThemeSource.Parse("[1,2,3]", "x"));
    }

    [Fact]
    public void LowContrastInkAndAccentAreLiftedUntilReadable()
    {
        // a wallpaper that made everything grey on grey
        var p = ThemeSource.Parse("""{ "surface": "#3a3a3a", "onSurface": "#4a4a4a", "primary": "#404040" }""", "ryoku");
        Assert.NotNull(p);
        Assert.True(Ratio(p.Ink, p.Paper) >= 4.5);
        Assert.True(Ratio(p.Accent, p.Paper) >= 3.0);
        Assert.True(Ratio(p.Alert, p.Paper) >= 3.0);
    }

    [Theory]
    [InlineData("sumi")]
    [InlineData("bone")]
    [InlineData("neon")]
    [InlineData("paper")]
    [InlineData("aizome")]
    [InlineData("matcha")]
    [InlineData("kinari")]
    public void EveryBuiltInSchemeIsReadable(string name)
    {
        var p = ThemeSource.Builtin(name, "builtin");
        Assert.Equal(name, p.Scheme);
        Assert.True(Ratio(p.Ink, p.Paper) >= 4.5);
        Assert.True(Ratio(p.InkDim, p.Paper) >= 3.0);
        Assert.True(Ratio(p.OnAccent, p.Accent) >= 3.0);
        Assert.Equal(name is not ("paper" or "kinari"), p.Dark);
    }

    [Theory]
    [InlineData(null, "desktop")]
    [InlineData("default", "desktop")]
    [InlineData("amoled", "desktop")]
    [InlineData("graphite", "desktop")]
    [InlineData("Bone", "bone")]
    [InlineData("nonsense", "desktop")]
    public void OldThemeNamesMeanDesktop(string? theme, string expected) =>
        Assert.Equal(expected, ThemeSource.NormalizeScheme(theme));

    [Fact]
    public void ConfigLoadMigratesTheOldTheme()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{ "display": { "theme": "midnight" } }""");
        Assert.Equal("desktop", new ConfigStore(path).Get().Display.Theme);
    }

    [Fact]
    public void ABuiltInSchemeIsUsedAsChosen()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{ "display": { "theme": "paper" } }""");
        var p = new ThemeSource(new ConfigStore(path)).Current();
        Assert.Equal("paper", p.Scheme);
        Assert.False(p.Dark);
        Assert.NotEmpty(p.Rev);
    }

    [Fact]
    public void LooksForRyokuThenMatugenThenPywal()
    {
        var c = ThemeSource.Candidates("/home/u", null).ToList();
        Assert.Equal(["/home/u/.cache/ryoku/colors.json", "/home/u/.cache/matugen/colors.json", "/home/u/.cache/wal/colors.json"],
            c.Select(x => x.Replace('\\', '/')).ToList());
        Assert.StartsWith("/x/ryoku", ThemeSource.Candidates("/home/u", "/x").First().Replace('\\', '/'));
    }
}
