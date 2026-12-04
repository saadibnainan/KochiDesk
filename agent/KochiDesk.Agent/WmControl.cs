using System.Text.Json;
using System.Text.RegularExpressions;

namespace KochiDesk.Agent;

/// <summary>
/// Desktop mirror: the running Wayland compositor's workspaces, and switching to one from the phone. Hyprland
/// (<c>hyprctl -j</c>), niri (<c>niri msg -j</c>) and sway (<c>swaymsg -t</c>) are read through their own JSON; a
/// compositor that is not running (or a missing tool) leaves the widget hidden instead of failing. The agent runs
/// outside the session, so hyprctl is safe here: it is never called from inside Hyprland's Lua config, where a
/// synchronous request to the compositor would wait on itself.
/// </summary>
public sealed partial class WmControl : IDisposable
{
    public sealed record Workspace(string Id, string Name, int Windows, bool Focused, string? Output);
    public sealed record WindowInfo(string? App, string? Title);
    public sealed record Status(bool Supported, string? Wm, IReadOnlyList<Workspace> Workspaces, WindowInfo? Active, long At);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CacheFor = TimeSpan.FromMilliseconds(1500);
    private readonly SemaphoreSlim gate = new(1, 1);
    private Status? cached;
    private long cachedAt;

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public void Dispose() => gate.Dispose();

    /// <summary>
    /// The compositor, from the session the agent runs in. The variables are authoritative: hyprctl exists on machines
    /// that run niri too, and answering from a tool with no session would invent workspaces.
    /// </summary>
    internal static string? Detect(Func<string, string?> env) =>
        env("HYPRLAND_INSTANCE_SIGNATURE") is not null ? "hyprland"
        : env("NIRI_SOCKET") is not null ? "niri"
        : env("SWAYSOCK") is not null ? "sway"
        : null;

    private static string? Detect() => Detect(Environment.GetEnvironmentVariable);

    /// <summary>The current state, at most a couple of seconds old (the phone polls on every tick).</summary>
    public async Task<Status> GetAsync(bool fresh, CancellationToken ct)
    {
        if (!fresh && cached is not null && Environment.TickCount64 - cachedAt < CacheFor.TotalMilliseconds) return cached;
        await gate.WaitAsync(ct);
        try
        {
            if (!fresh && cached is not null && Environment.TickCount64 - cachedAt < CacheFor.TotalMilliseconds) return cached;
            cached = await ReadAsync(ct);
            cachedAt = Environment.TickCount64;
            return cached;
        }
        finally { gate.Release(); }
    }

    private static async Task<string?> Run(string tool, CancellationToken ct, params string[] args)
    {
        var path = ToolProcess.Find(tool);
        if (path is null) return null;
        var start = new System.Diagnostics.ProcessStartInfo(path);
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            var r = await ToolProcess.RunAsync(start, Timeout, ct);
            return r.ExitCode == 0 ? r.Output : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or System.ComponentModel.Win32Exception) { return null; }
    }

    private async Task<Status> ReadAsync(CancellationToken ct)
    {
        var unsupported = new Status(false, null, [], null, Now());
        if (!OperatingSystem.IsLinux()) return unsupported;
        switch (Detect())
        {
            case "hyprland":
            {
                var list = await Run("hyprctl", ct, "-j", "workspaces");
                if (list is null) return unsupported;
                var active = await Run("hyprctl", ct, "-j", "activeworkspace");
                var window = await Run("hyprctl", ct, "-j", "activewindow");
                var (workspaces, info) = ParseHyprland(list, active, window);
                return new Status(true, "hyprland", workspaces, info, Now());
            }
            case "niri":
            {
                var list = await Run("niri", ct, "msg", "-j", "workspaces");
                if (list is null) return unsupported;
                var windows = await Run("niri", ct, "msg", "-j", "windows");
                var window = await Run("niri", ct, "msg", "-j", "focused-window");
                var (workspaces, info) = ParseNiri(list, windows, window);
                return new Status(true, "niri", workspaces, info, Now());
            }
            case "sway":
            {
                var list = await Run("swaymsg", ct, "-t", "get_workspaces");
                if (list is null) return unsupported;
                var tree = await Run("swaymsg", ct, "-t", "get_tree");
                var (workspaces, info) = ParseSway(list, tree);
                return new Status(true, "sway", workspaces, info, Now());
            }
            default:
                return unsupported;
        }
    }

    /// <summary>Switches to a workspace; returns an error for the phone, or null when it went through.</summary>
    public async Task<string?> FocusAsync(string? id, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux()) return "Workspaces work on Linux for now.";
        // only a number reaches a compositor: never a workspace name, which sway would read as a command
        if (id is null || !WorkspaceId().IsMatch(id)) return "Unknown workspace.";
        var wm = Detect();
        if (wm is null) return "No supported window manager is running.";
        var ok = wm switch
        {
            "hyprland" => await Run("hyprctl", ct, "dispatch", "workspace", id) is not null,
            "niri" => await Run("niri", ct, "msg", "action", "focus-workspace", id) is not null,
            "sway" => await Run("swaymsg", ct, "workspace", "number", id) is not null,
            _ => false,
        };
        cached = null;
        return ok ? null : "The workspace did not change.";
    }

    // ---- Hyprland: hyprctl -j workspaces / activeworkspace / activewindow

    /// <summary>
    /// Workspaces from <c>hyprctl -j workspaces</c>; the focused one is the active window's workspace, or the monitor's
    /// active workspace when nothing is focused. Special (scratchpad) workspaces have negative ids and are left out.
    /// </summary>
    public static (IReadOnlyList<Workspace> List, WindowInfo? Active) ParseHyprland(string workspaces, string? activeWorkspace, string? activeWindow)
    {
        var list = new List<Workspace>();
        int? activeId = null;
        using (var window = Doc(activeWindow))
            if (window is not null && window.RootElement.ValueKind == JsonValueKind.Object
                && window.RootElement.TryGetProperty("workspace", out var ws)) activeId = Int(ws, "id");
        if (activeId is null)
            using (var active = Doc(activeWorkspace))
                if (active is not null && active.RootElement.ValueKind == JsonValueKind.Object) activeId = Int(active.RootElement, "id");
        using (var doc = Doc(workspaces))
        {
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return ([], null);
            foreach (var w in doc.RootElement.EnumerateArray())
            {
                if (w.ValueKind != JsonValueKind.Object) continue;
                if (Str(w, "type") == "special") continue;
                if (Int(w, "id") is not { } id || id <= 0) continue;
                var name = Str(w, "name") is { Length: > 0 } n ? n : id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                list.Add(new Workspace(id.ToString(System.Globalization.CultureInfo.InvariantCulture), name,
                    Int(w, "windows") ?? 0, id == activeId, Str(w, "monitor")));
            }
        }
        list.Sort((a, b) => int.Parse(a.Id, System.Globalization.CultureInfo.InvariantCulture).CompareTo(int.Parse(b.Id, System.Globalization.CultureInfo.InvariantCulture)));
        return (list, HyprlandWindow(activeWindow));
    }

    private static WindowInfo? HyprlandWindow(string? json)
    {
        using var doc = Doc(json);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var app = Str(doc.RootElement, "class");
        var title = Str(doc.RootElement, "title");
        return app is null && title is null ? null : new WindowInfo(app, title);
    }

    // ---- niri: niri msg -j workspaces / windows / focused-window

    /// <summary>
    /// Workspaces from <c>niri msg -j workspaces</c>; window counts come from <c>niri msg -j windows</c> (a workspace
    /// without an index cannot be focused by niri's action, so it is left out). Focused follows niri's own flag.
    /// </summary>
    public static (IReadOnlyList<Workspace> List, WindowInfo? Active) ParseNiri(string workspaces, string? windows, string? focusedWindow)
    {
        var counts = new Dictionary<long, int>();
        using (var doc = Doc(windows))
        {
            if (doc is not null && doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var w in doc.RootElement.EnumerateArray())
                    if (w.ValueKind == JsonValueKind.Object && Long(w, "workspace_id") is { } ws)
                        counts[ws] = counts.GetValueOrDefault(ws) + 1;
        }
        var list = new List<Workspace>();
        using (var doc = Doc(workspaces))
        {
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return ([], NiriWindow(focusedWindow));
            foreach (var w in doc.RootElement.EnumerateArray())
            {
                if (w.ValueKind != JsonValueKind.Object) continue;
                if (Int(w, "idx") is not { } idx) continue; // dynamic workspaces are not addressable by index
                var name = Str(w, "name") is { Length: > 0 } n ? n : idx.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var count = Long(w, "id") is { } id ? counts.GetValueOrDefault(id) : 0;
                list.Add(new Workspace(idx.ToString(System.Globalization.CultureInfo.InvariantCulture), name, count, Bool(w, "is_focused"), Str(w, "output")));
            }
        }
        list.Sort((a, b) => int.Parse(a.Id, System.Globalization.CultureInfo.InvariantCulture).CompareTo(int.Parse(b.Id, System.Globalization.CultureInfo.InvariantCulture)));
        return (list, NiriWindow(focusedWindow));
    }

    private static WindowInfo? NiriWindow(string? json)
    {
        using var doc = Doc(json);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var app = Str(doc.RootElement, "app_id");
        var title = Str(doc.RootElement, "title");
        return app is null && title is null ? null : new WindowInfo(app, title);
    }

    // ---- sway: swaymsg -t get_workspaces / get_tree

    /// <summary>
    /// Workspaces from <c>swaymsg -t get_workspaces</c>. Window counts and the focused window come from the tree:
    /// a window is a con (tiled or floating) that carries a pid.
    /// </summary>
    public static (IReadOnlyList<Workspace> List, WindowInfo? Active) ParseSway(string workspaces, string? tree)
    {
        var counts = new Dictionary<int, int>();
        WindowInfo? active = null;
        if (Doc(tree) is { } treeDoc)
        {
            try
            {
                Walk(treeDoc.RootElement, node =>
                {
                    if (Str(node, "type") == "workspace" && Int(node, "num") is { } num)
                    {
                        var n = 0;
                        Walk(node, inner => { if (IsSwayWindow(inner)) n++; });
                        counts[num] = Math.Max(counts.GetValueOrDefault(num), n); // the workspace node is not a window
                    }
                    if (active is null && IsSwayWindow(node) && Bool(node, "focused"))
                        active = new WindowInfo(SwayApp(node), Str(node, "name"));
                });
            }
            finally { treeDoc.Dispose(); }
        }
        var list = new List<Workspace>();
        using (var doc = Doc(workspaces))
        {
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return ([], active);
            foreach (var w in doc.RootElement.EnumerateArray())
            {
                if (w.ValueKind != JsonValueKind.Object) continue;
                if (Int(w, "num") is not { } num) continue;
                var name = Str(w, "name") is { Length: > 0 } n ? n : num.ToString(System.Globalization.CultureInfo.InvariantCulture);
                list.Add(new Workspace(num.ToString(System.Globalization.CultureInfo.InvariantCulture), name,
                    counts.GetValueOrDefault(num), Bool(w, "focused"), Str(w, "output")));
            }
        }
        list.Sort((a, b) => int.Parse(a.Id, System.Globalization.CultureInfo.InvariantCulture).CompareTo(int.Parse(b.Id, System.Globalization.CultureInfo.InvariantCulture)));
        return (list, active);
    }

    private static string? SwayApp(JsonElement node) =>
        Str(node, "app_id") ?? (node.TryGetProperty("window_properties", out var p) && p.ValueKind == JsonValueKind.Object ? Str(p, "class") : null);

    private static bool IsSwayWindow(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && Str(node, "type") is "con" or "floating_con"
        && node.TryGetProperty("pid", out var pid) && pid.ValueKind == JsonValueKind.Number;

    private static void Walk(JsonElement node, Action<JsonElement> visit)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        visit(node);
        foreach (var key in new[] { "nodes", "floating_nodes" })
            if (node.TryGetProperty(key, out var kids) && kids.ValueKind == JsonValueKind.Array)
                foreach (var kid in kids.EnumerateArray()) Walk(kid, visit);
    }

    // ---- JSON helpers: a changed or missing member yields null, never an exception

    private static JsonDocument? Doc(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json); } catch (JsonException) { return null; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"^[0-9]{1,4}$")] private static partial Regex WorkspaceId();
}
