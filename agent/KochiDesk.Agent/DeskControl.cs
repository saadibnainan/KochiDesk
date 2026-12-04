using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KochiDesk.Agent;

/// <summary>
/// The Desk Control page: the computer's quick settings from the phone (Bluetooth and its devices, Wi-Fi, night light,
/// do not disturb, keep awake, power profile). Linux only, through whichever standard tool is installed: bluetoothctl,
/// nmcli, hyprsunset or gammastep, swaync / mako / dunst, systemd-inhibit and powerprofilesctl. A missing tool hides
/// its tile (Supported = false) instead of failing. Everything is local: nothing here touches the network.
/// </summary>
public sealed partial class DeskControl : IDisposable
{
    public sealed record BtDevice(string Mac, string Name, bool Connected, int? Battery, string Icon);
    public sealed record Toggle(bool Supported, bool On, string? Detail = null);
    public sealed record Status(
        Toggle Bluetooth, IReadOnlyList<BtDevice> Devices, Toggle Wifi, Toggle Night, Toggle Dnd, Toggle Awake,
        string? Power, IReadOnlyList<string> Powers, long At,
        Audio? Sound = null, Toggle? Shot = null, Toggle? Record = null);
    public sealed record Audio(string? Output, string? Input, int? Mic, bool MicMuted);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);
    private readonly SemaphoreSlim gate = new(1, 1);
    private Status? cached;
    private long cachedAt;
    private Process? inhibitor;
    private Process? gammastep;
    private Process? recorder;

    /// <summary>The current state, at most a few seconds old (bluetoothctl is slow and the phone polls).</summary>
    public async Task<Status> GetAsync(bool fresh, CancellationToken ct)
    {
        if (!fresh && cached is not null && Environment.TickCount64 - cachedAt < 3000) return cached;
        await gate.WaitAsync(ct);
        try
        {
            if (!fresh && cached is not null && Environment.TickCount64 - cachedAt < 3000) return cached;
            cached = await ReadAsync(ct);
            cachedAt = Environment.TickCount64;
            return cached;
        }
        finally { gate.Release(); }
    }

    private async Task<Status> ReadAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux())
            return new Status(new(false, false), [], new(false, false), new(false, false), new(false, false), new(false, false), null, [], Now());
        var bt = ReadBluetoothAsync(ct);
        var wifi = ReadWifiAsync(ct);
        var night = ReadNightAsync(ct);
        var dnd = ReadDndAsync(ct);
        var power = ReadPowerAsync(ct);
        var sound = ReadAudioAsync(ct);
        await Task.WhenAll(bt, wifi, night, dnd, power, sound);
        var awake = new Toggle(ToolProcess.Find("systemd-inhibit") is not null, inhibitor is { HasExited: false });
        var shot = new Toggle(ToolProcess.Find("grim") is not null, false, "screen · grim");
        var rec = new Toggle(ToolProcess.Find("wf-recorder") is not null, recorder is { HasExited: false }, "wf-recorder");
        return new Status(bt.Result.Toggle, bt.Result.Devices, wifi.Result, night.Result, dnd.Result, awake, power.Result.Current, power.Result.All, Now(),
            sound.Result, shot, rec);
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static async Task<string?> Run(string tool, CancellationToken ct, params string[] args)
    {
        var path = ToolProcess.Find(tool);
        if (path is null) return null;
        var start = new ProcessStartInfo(path);
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            var r = await ToolProcess.RunAsync(start, Timeout, ct);
            return r.ExitCode == 0 ? r.Output : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or System.ComponentModel.Win32Exception) { return null; }
    }

    // ---- Bluetooth

    private async Task<(Toggle Toggle, IReadOnlyList<BtDevice> Devices)> ReadBluetoothAsync(CancellationToken ct)
    {
        var show = await Run("bluetoothctl", ct, "show");
        if (show is null) return (new(false, false), []);
        var powered = ParseKey(show, "Powered") == "yes";
        var list = await Run("bluetoothctl", ct, "devices", "Paired") ?? "";
        var devices = new List<BtDevice>();
        foreach (var (mac, name) in ParseDevices(list).Take(8))
        {
            var info = powered ? await Run("bluetoothctl", ct, "info", mac) ?? "" : "";
            devices.Add(ParseInfo(mac, name, info));
        }
        devices.Sort((a, b) => b.Connected.CompareTo(a.Connected));
        var connected = devices.Count(d => d.Connected);
        return (new(true, powered, connected > 0 ? $"{connected} connected" : null), devices);
    }

    /// <summary>"Device AA:BB:CC:DD:EE:FF Name" lines from bluetoothctl devices.</summary>
    public static IEnumerable<(string Mac, string Name)> ParseDevices(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var m = DeviceLine().Match(line.Trim());
            if (m.Success) yield return (m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.Trim());
        }
    }

    public static BtDevice ParseInfo(string mac, string name, string info)
    {
        var connected = ParseKey(info, "Connected") == "yes";
        int? battery = null;
        // "Battery Percentage: 0x55 (85)"
        if (ParseKey(info, "Battery Percentage") is { } b && BatteryValue().Match(b) is { Success: true } bm) battery = int.Parse(bm.Groups[1].Value);
        var icon = ParseKey(info, "Icon") ?? "";
        var alias = ParseKey(info, "Alias");
        return new BtDevice(mac, string.IsNullOrWhiteSpace(alias) ? name : alias!, connected, battery, icon);
    }

    /// <summary>The value after "Key:" in tool output ("\tPowered: yes" → "yes").</summary>
    public static string? ParseKey(string output, string key)
    {
        foreach (var line in output.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith(key + ":", StringComparison.Ordinal)) return t[(key.Length + 1)..].Trim();
        }
        return null;
    }

    public static bool IsMac(string? s) => s is not null && MacAddress().IsMatch(s);

    // ---- Wi-Fi

    private static async Task<Toggle> ReadWifiAsync(CancellationToken ct)
    {
        var radio = await Run("nmcli", ct, "-t", "-f", "WIFI", "g");
        if (radio is null) return new(false, false);
        var on = radio.Trim() == "enabled";
        var active = on ? await Run("nmcli", ct, "-t", "-f", "NAME,TYPE", "connection", "show", "--active") ?? "" : "";
        return new(true, on, ParseWifiName(active));
    }

    /// <summary>The active Wi-Fi connection's name from "nmcli -t -f NAME,TYPE connection show --active".</summary>
    public static string? ParseWifiName(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var i = line.LastIndexOf(':');
            if (i > 0 && line[(i + 1)..].Trim() == "802-11-wireless") return line[..i].Replace("\\:", ":");
        }
        return null;
    }

    // ---- night light: hyprsunset (Hyprland, Ryoku), else a gammastep this agent started

    public const int NightKelvin = 4000;

    private async Task<Toggle> ReadNightAsync(CancellationToken ct)
    {
        if (await Run("hyprctl", ct, "hyprsunset", "temperature") is { } t && int.TryParse(t.Trim(), out var k))
            return new(true, k < 5900, $"{k} K");
        if (ToolProcess.Find("gammastep") is not null) return new(true, gammastep is { HasExited: false });
        return new(false, false);
    }

    // ---- do not disturb: swaync, mako or dunst

    private static async Task<Toggle> ReadDndAsync(CancellationToken ct)
    {
        if (await Run("swaync-client", ct, "-D") is { } s) return new(true, s.Trim() == "true");
        if (await Run("makoctl", ct, "mode") is { } m) return new(true, m.Split('\n').Any(x => x.Trim() == "do-not-disturb"));
        if (await Run("dunstctl", ct, "is-paused") is { } d) return new(true, d.Trim() == "true");
        return new(false, false);
    }

    // ---- audio: default output/input names and the microphone level (wpctl, PipeWire)

    private static async Task<Audio?> ReadAudioAsync(CancellationToken ct)
    {
        if (ToolProcess.Find("wpctl") is null) return null;
        var mic = await Run("wpctl", ct, "get-volume", "@DEFAULT_AUDIO_SOURCE@");
        var (level, muted) = ParseWpctlVolume(mic ?? "");
        var output = ParseWpctlProp(await Run("wpctl", ct, "inspect", "@DEFAULT_AUDIO_SINK@") ?? "", "node.description");
        var input = ParseWpctlProp(await Run("wpctl", ct, "inspect", "@DEFAULT_AUDIO_SOURCE@") ?? "", "node.description");
        return new Audio(output, input, level, muted);
    }

    /// <summary>"  * node.description = \"Echo Dot\"" → Echo Dot.</summary>
    public static string? ParseWpctlProp(string output, string key)
    {
        foreach (var line in output.Split('\n'))
        {
            var t = line.Trim().TrimStart('*').Trim();
            if (t.StartsWith(key + " =", StringComparison.Ordinal)) return t[(key.Length + 2)..].Trim().Trim('"');
        }
        return null;
    }

    /// <summary>"Volume: 0.62 [MUTED]" → (62, true).</summary>
    public static (int? Level, bool Muted) ParseWpctlVolume(string output)
    {
        var m = WpctlVolume().Match(output);
        if (!m.Success) return (null, false);
        var v = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        return ((int)Math.Round(v * 100), output.Contains("[MUTED]", StringComparison.Ordinal));
    }

    // ---- power profile

    private static async Task<(string? Current, IReadOnlyList<string> All)> ReadPowerAsync(CancellationToken ct)
    {
        var list = await Run("powerprofilesctl", ct, "list");
        return list is null ? (null, []) : ParsePowerProfiles(list);
    }

    /// <summary>"* performance:" / "  balanced:" lines; the starred one is current.</summary>
    public static (string? Current, IReadOnlyList<string> All) ParsePowerProfiles(string output)
    {
        string? current = null;
        var all = new List<string>();
        foreach (var line in output.Split('\n'))
        {
            var m = ProfileLine().Match(line);
            if (!m.Success) continue;
            all.Add(m.Groups[2].Value);
            if (m.Groups[1].Value == "*") current = m.Groups[2].Value;
        }
        all.Reverse(); // powerprofilesctl lists performance first: show power-saver → performance
        return (current, all);
    }

    // ---- actions

    /// <summary>Applies one action; returns an error for the phone, or null when it went through.</summary>
    public async Task<string?> ApplyAsync(string action, string? value, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux()) return "Desk control works on Linux for now.";
        var on = value is "on" or "true" or "1";
        string? error = action switch
        {
            "bluetooth" => await Expect(Run("bluetoothctl", ct, "power", on ? "on" : "off"), "Bluetooth did not answer."),
            "bt-connect" when IsMac(value) => await Expect(Run("bluetoothctl", ct, "connect", value!), "The device did not connect."),
            "bt-disconnect" when IsMac(value) => await Expect(Run("bluetoothctl", ct, "disconnect", value!), "The device did not disconnect."),
            "wifi" => await Expect(Run("nmcli", ct, "radio", "wifi", on ? "on" : "off"), "NetworkManager did not answer."),
            "night" => await SetNightAsync(on, ct),
            "dnd" => await SetDndAsync(on, ct),
            "awake" => SetAwake(on),
            "mic" when int.TryParse(value, out var mv) && mv is >= 0 and <= 150 => await Expect(Run("wpctl", ct, "set-volume", "@DEFAULT_AUDIO_SOURCE@", (mv / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)), "PipeWire did not answer."),
            "mic-mute" => await Expect(Run("wpctl", ct, "set-mute", "@DEFAULT_AUDIO_SOURCE@", on ? "1" : "0"), "PipeWire did not answer."),
            "shot" => await ShotAsync(ct),
            "record" => SetRecord(on),
            "power" when value is not null && ProfileName().IsMatch(value) => await Expect(Run("powerprofilesctl", ct, "set", value), "That power profile is not available."),
            _ => "Unknown action.",
        };
        cached = null; // the next read shows the result
        return error;
    }

    private static async Task<string?> Expect(Task<string?> run, string error) => await run is null ? error : null;

    private async Task<string?> SetNightAsync(bool on, CancellationToken ct)
    {
        if (await Run("hyprctl", ct, "hyprsunset", "temperature") is not null)
            return on
                ? await Expect(Run("hyprctl", ct, "hyprsunset", "temperature", NightKelvin.ToString(System.Globalization.CultureInfo.InvariantCulture)), "hyprsunset did not answer.")
                : await Expect(Run("hyprctl", ct, "hyprsunset", "temperature", "6500"), "hyprsunset did not answer.")
                    // hyprsunset 0.4 keeps answering the old temperature after "identity", so the panel showed night
                    // light on for good: 6500 K first (what the state is read from), then identity for an exact ramp
                    ?? await Expect(Run("hyprctl", ct, "hyprsunset", "identity"), "hyprsunset did not answer.");
        // Hyprland with hyprsunset installed but not running (it crashed, or the session never started it): start it
        // rather than a gammastep that would fight it for the gamma ramp once it comes back.
        if (on && Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE") is { Length: > 0 }
            && ToolProcess.Find("hyprsunset") is { } sunset)
        {
            try
            {
                using var _ = Process.Start(new ProcessStartInfo(sunset) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd });
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return "hyprsunset could not start."; }
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(150, ct);
                if (await Run("hyprctl", ct, "hyprsunset", "temperature") is not null)
                    return await Expect(Run("hyprctl", ct, "hyprsunset", "temperature", NightKelvin.ToString(System.Globalization.CultureInfo.InvariantCulture)), "hyprsunset did not answer.");
            }
            return "hyprsunset did not answer.";
        }
        var path = ToolProcess.Find("gammastep");
        if (path is null) return "No night light tool found (hyprsunset or gammastep).";
        StopProcess(ref gammastep);
        if (on)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd };
            start.ArgumentList.Add("-O"); start.ArgumentList.Add(NightKelvin.ToString(System.Globalization.CultureInfo.InvariantCulture));
            gammastep = Process.Start(start);
        }
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            // X11 keeps a ramp after its client exits, so reset it. On Wayland the ramp ends with the client that set
            // it, and "gammastep -x" never exits there (two of them were left running for hours): stopping ours is it.
            var reset = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd };
            reset.ArgumentList.Add("-x");
            using var p = Process.Start(reset);
            if (p is not null && !p.WaitForExit(3000)) try { p.Kill(); } catch (InvalidOperationException) { }
        }
        return null;
    }

    private static async Task<string?> SetDndAsync(bool on, CancellationToken ct)
    {
        if (ToolProcess.Find("swaync-client") is not null) return await Expect(Run("swaync-client", ct, on ? "-dn" : "-df"), "swaync did not answer.");
        if (ToolProcess.Find("makoctl") is not null) return await Expect(Run("makoctl", ct, "mode", on ? "-a" : "-r", "do-not-disturb"), "mako did not answer.");
        if (ToolProcess.Find("dunstctl") is not null) return await Expect(Run("dunstctl", ct, "set-paused", on ? "true" : "false"), "dunst did not answer.");
        return "No notification daemon with do not disturb found (swaync, mako or dunst).";
    }

    /// <summary>Keep awake: a systemd-inhibit lease on idle held by this agent while it is on (ends with the agent).</summary>
    private string? SetAwake(bool on)
    {
        StopProcess(ref inhibitor);
        if (!on) return null;
        var path = ToolProcess.Find("systemd-inhibit");
        if (path is null) return "systemd-inhibit is not installed.";
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd };
        foreach (var a in new[] { "--what=idle", "--who=KochiDesk", "--why=Keep awake from the desk panel", "--mode=block", "sleep", "infinity" }) start.ArgumentList.Add(a);
        inhibitor = Process.Start(start);
        return inhibitor is null ? "Could not start systemd-inhibit." : null;
    }

    private static string ShotsDir()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) is { Length: > 0 } pics ? pics : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures"), "KochiDesk");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A screenshot of the whole screen into ~/Pictures/KochiDesk (a region pick would need someone at the desk).</summary>
    private static async Task<string?> ShotAsync(CancellationToken ct)
    {
        if (ToolProcess.Find("grim") is null) return "grim is not installed.";
        var file = Path.Combine(ShotsDir(), $"shot-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        return await Expect(Run("grim", ct, file), "grim could not take the screenshot.");
    }

    private string? SetRecord(bool on)
    {
        if (recorder is { HasExited: false })
        {
            try { Process.Start("kill", ["-INT", recorder.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)])?.WaitForExit(2000); recorder.WaitForExit(5000); } catch (Exception) { }
        }
        StopProcess(ref recorder);
        if (!on) return null;
        var path = ToolProcess.Find("wf-recorder");
        if (path is null) return "wf-recorder is not installed.";
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-f"); start.ArgumentList.Add(Path.Combine(ShotsDir(), $"record-{DateTime.Now:yyyyMMdd-HHmmss}.mp4"));
        recorder = Process.Start(start);
        return recorder is null ? "Could not start wf-recorder." : null;
    }

    private static void StopProcess(ref Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        p?.Dispose();
        p = null;
    }

    public void Dispose()
    {
        StopProcess(ref inhibitor);
        StopProcess(ref gammastep);
        SetRecord(false);
        gate.Dispose();
    }

    [GeneratedRegex(@"^Device\s+([0-9A-Fa-f]{2}(?::[0-9A-Fa-f]{2}){5})\s+(.+)$")] private static partial Regex DeviceLine();
    [GeneratedRegex(@"^[0-9A-Fa-f]{2}(?::[0-9A-Fa-f]{2}){5}$")] private static partial Regex MacAddress();
    [GeneratedRegex(@"\((\d{1,3})\)")] private static partial Regex BatteryValue();
    [GeneratedRegex(@"^\s*(\*?)\s*([a-z][a-z-]{1,30}):\s*$")] private static partial Regex ProfileLine();
    [GeneratedRegex(@"Volume:\s*([0-9]+(?:\.[0-9]+)?)")] private static partial Regex WpctlVolume();
    [GeneratedRegex(@"^[a-z][a-z-]{1,30}$")] private static partial Regex ProfileName();
}
