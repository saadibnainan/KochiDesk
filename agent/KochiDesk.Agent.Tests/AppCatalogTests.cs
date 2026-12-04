using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KochiDesk.Agent.Tests;

public sealed class AppCatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kochidesk-apps-" + Guid.NewGuid().ToString("N"));

    public AppCatalogTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private ConfigStore Config(string widgetType, bool pageEnabled = true)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, $$"""{"pages":[{"id":"p","title":"P","enabled":{{(pageEnabled ? "true" : "false")}},"widgets":[{"id":"w","type":"{{widgetType}}","x":0,"y":0,"w":6,"h":4}]},{"id":"q","title":"Q","widgets":[{"id":"c","type":"clock","x":0,"y":0,"w":6,"h":4}]}]}""");
        return new ConfigStore(path);
    }

    [Fact]
    public void HidingThePageWithTheWidgetTurnsOpeningOff()
    {
        Assert.True(new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [] }.OpenAllowed());
        Assert.False(new AppCatalog(Config("apps", pageEnabled: false), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [] }.OpenAllowed());
    }

    [Fact]
    public async Task ConcurrentRequestsConvertAnIconOnce()
    {
        if (!AppCatalog.Supported) return; // icons are macOS only
        var calls = 0;
        var catalog = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance)
        {
            WarmIcons = false, DesktopDirs = [], Roots = [Root("Notes.app")],
            Converter = _ => { Interlocked.Increment(ref calls); Thread.Sleep(200); return [1, 2, 3]; },
        };
        var id = catalog.List()[0].Id;
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => catalog.IconAsync(id, CancellationToken.None))));
        Assert.Equal(1, calls);
        Assert.All(results, r => Assert.Equal([1, 2, 3], r));
    }

    [Fact]
    public async Task AFailedConversionIsRetriedAfterItExpires()
    {
        if (!AppCatalog.Supported) return;
        var calls = 0;
        byte[]? Convert(AppEntry _) => Interlocked.Increment(ref calls) == 1 ? null : [9];

        var kept = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [Root("Notes.app")], Converter = Convert };
        var id = kept.List()[0].Id;
        Assert.Null(await kept.IconAsync(id, CancellationToken.None));
        Assert.Null(await kept.IconAsync(id, CancellationToken.None)); // within the retry window: not converted again
        Assert.Equal(1, calls);

        calls = 0;
        var expiring = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [Root("Notes.app")], Converter = Convert, FailureRetryMs = 0 };
        Assert.Null(await expiring.IconAsync(id, CancellationToken.None));
        Assert.Equal([9], await expiring.IconAsync(id, CancellationToken.None)); // the failure expired: converted again
        Assert.Equal([9], await expiring.IconAsync(id, CancellationToken.None)); // a success is kept
        Assert.Equal(2, calls);
    }

    private string Root(params string[] bundles)
    {
        var root = Path.Combine(_dir, "Applications");
        foreach (var b in bundles) Directory.CreateDirectory(Path.Combine(root, b, "Contents"));
        return root;
    }

    [Fact]
    public void ScansTopLevelAndOneFolderDeepSortedByName()
    {
        var root = Root("Zed.app", "alpha.app", "Utilities/Terminal.app", "Utilities/Inner/TooDeep.app", "Zed.app/Contents/Helper.app", ".hidden/Ghost.app", ".Helper.app", "Utilities/.Agent.app", "NotAnApp");
        var apps = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [root] }.List();
        Assert.Equal(["alpha", "Terminal", "Zed"], apps.Select(a => a.Name));
    }

    [Fact]
    public void IdsAreStableAndOnlyKnownIdsResolve()
    {
        var root = Root("Notes.app");
        var catalog = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [root] };
        var notes = Assert.Single(catalog.List());
        Assert.Equal(AppCatalog.IdOf(Path.Combine(root, "Notes.app")), notes.Id);
        Assert.Equal(16, notes.Id.Length);
        Assert.Same(notes, catalog.Find(notes.Id));
        Assert.Null(catalog.Find("not-an-id"));
        Assert.Null(catalog.Find(Path.Combine(root, "Notes.app"))); // a path is never accepted in place of an id
        Assert.Null(catalog.Find(""));
    }

    [Fact]
    public void OpeningNeedsAnAppsWidgetOnAPage()
    {
        Assert.True(new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [] }.OpenAllowed());
        var off = new AppCatalog(Config("clock"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [Root("Notes.app")] };
        Assert.False(off.OpenAllowed());
        var id = off.List()[0].Id;
        Assert.NotNull(off.Open(id)); // refused (and on other systems: not supported), never launched
    }

    [Fact]
    public void UnknownIdsAreRefused()
    {
        var catalog = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [Root("Notes.app")] };
        Assert.NotNull(catalog.Open("0123456789abcdef"));
        Assert.NotNull(catalog.Open("/System/Applications/Calculator.app"));
    }

    [Fact]
    public void MissingRootsGiveAnEmptyList()
    {
        var catalog = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, DesktopDirs = [], Roots = [Path.Combine(_dir, "nope")] };
        Assert.Empty(catalog.List());
    }

    // ---- Linux: the .desktop parser ---------------------------------------------------------------

    [Fact]
    public void ReadsADesktopEntryAndStripsFieldCodes()
    {
        var entry = AppCatalog.ParseDesktopEntry("""
            [Desktop Entry]
            Type=Application
            Name=Files
            Comment=Home folder
            Icon=org.gnome.Nautilus
            Exec=nautilus --new-window %U
            Terminal=false
            """, "org.gnome.Nautilus", "/tmp/org.gnome.Nautilus.desktop");
        Assert.NotNull(entry);
        Assert.Equal("Files", entry.Name);
        Assert.Equal("org.gnome.Nautilus", entry.DesktopId);
        Assert.Equal("/tmp/org.gnome.Nautilus.desktop", entry.Path);
        Assert.Equal(["nautilus", "--new-window"], entry.Exec);
        Assert.Equal("org.gnome.Nautilus", entry.Icon);
    }

    [Fact]
    public void SkipsHiddenAndNoDisplayEntries()
    {
        const string common = "Type=Application\nName=Ghost\nExec=ghost\n";
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Entry]\n" + common + "Hidden=true\n", "ghost", "/x/ghost.desktop"));
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Entry]\n" + common + "NoDisplay=true\n", "ghost", "/x/ghost.desktop"));
        Assert.NotNull(AppCatalog.ParseDesktopEntry("[Desktop Entry]\n" + common + "Hidden=false\n", "ghost", "/x/ghost.desktop"));
    }

    [Fact]
    public void SkipsLaunchersThatAreNotApplications()
    {
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Entry]\nType=Link\nName=A link\nURL=https://example.com\n", "link", "/x/link.desktop"));
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Entry]\nType=Directory\nName=Folder\n", "folder", "/x/folder.desktop"));
    }

    [Fact]
    public void ADesktopEntryNeedsANameAndAMainGroup()
    {
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Entry]\nType=Application\nExec=foo\n", "foo", "/x/foo.desktop"));
        Assert.Null(AppCatalog.ParseDesktopEntry("[Desktop Action new]\nName=New\nExec=foo --new\n", "foo", "/x/foo.desktop"));
    }

    [Fact]
    public void IgnoresLaterGroupsAndKeepsTheFirstKey()
    {
        var entry = AppCatalog.ParseDesktopEntry("""
            [Desktop Entry]
            Type=Application
            Name=Editor
            Name=Should not win
            Exec=editor %F
            [Desktop Action new]
            Name=New window
            Exec=editor --new %F
            """, "editor", "/x/editor.desktop");
        Assert.NotNull(entry);
        Assert.Equal("Editor", entry.Name);
        Assert.Equal(["editor"], entry.Exec);
    }

    [Fact]
    public void UnescapesDesktopValues()
    {
        Assert.Equal("A B", AppCatalog.UnescapeDesktop("A\\sB"));
        Assert.Equal("line\nnext\ttab", AppCatalog.UnescapeDesktop("line\\nnext\\ttab"));
        Assert.Equal("back\\slash", AppCatalog.UnescapeDesktop("back\\\\slash"));
        var entry = AppCatalog.ParseDesktopEntry("[Desktop Entry]\nType=Application\nName=A\\sB\nExec=run\n", "ab", "/x/ab.desktop");
        Assert.Equal("A B", entry?.Name);
    }

    [Fact]
    public void ParsesExecQuotingAndEscapes()
    {
        Assert.Equal(["sh", "-c", "echo \"hi there\""], AppCatalog.ParseExec("""sh -c "echo \"hi there\"" %f"""));
        Assert.Equal(["env", "FOO=1", "/opt/My App/run"], AppCatalog.ParseExec("""env FOO=1 /opt/My\ App/run %U"""));
        Assert.Equal(["app", "--file=", "-x"], AppCatalog.ParseExec("""app --file=%u -x"""));
        Assert.Empty(AppCatalog.ParseExec("%f"));
        Assert.Equal(["100%"], AppCatalog.ParseExec("100%%"));
    }

    [Fact]
    public void ScansDesktopFilesFromTheDataFolders()
    {
        var applications = Path.Combine(_dir, "share", "applications");
        Directory.CreateDirectory(applications);
        File.WriteAllText(Path.Combine(applications, "editor.desktop"), "[Desktop Entry]\nType=Application\nName=Editor\nExec=editor %U\n");
        File.WriteAllText(Path.Combine(applications, "hidden.desktop"), "[Desktop Entry]\nType=Application\nName=Hidden\nExec=hidden\nNoDisplay=true\n");
        File.WriteAllText(Path.Combine(applications, "notes.txt"), "not a desktop file");
        var catalog = new AppCatalog(Config("apps"), NullLogger<AppCatalog>.Instance) { WarmIcons = false, Roots = [], DesktopDirs = [applications] };
        var app = Assert.Single(catalog.List());
        Assert.Equal("Editor", app.Name);
        Assert.Equal("editor", app.DesktopId);
        Assert.Equal(["editor"], app.Exec);
    }
}
