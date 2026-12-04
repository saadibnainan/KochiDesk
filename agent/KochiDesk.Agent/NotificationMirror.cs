using System.Diagnostics;
using System.Text;

namespace KochiDesk.Agent;

/// <summary>
/// Desktop notifications mirror: the last twenty org.freedesktop.Notifications calls on the session bus, read-only,
/// for the phone's desk-notifs widget. dbus-monitor is a passive listener: nothing is sent to the notification daemon,
/// and a computer without dbus-monitor or a session bus leaves the widget hidden instead of failing. The process is
/// reaped when the agent stops.
/// </summary>
public sealed class NotificationMirror(ILogger<NotificationMirror> log) : IHostedService, IDisposable
{
    public sealed record Notice(string App, string Summary, string Body, long At);
    public sealed record Status(bool Supported, IReadOnlyList<Notice> Items, long At);

    internal const int MaxItems = 20;

    private readonly Lock _lock = new();
    private readonly List<Notice> _items = []; // newest first
    private Process? _process;
    private CancellationTokenSource? _cts;
    private Task? _pump;
    private bool _running;

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>The mirror's state. Supported is false until the monitor runs, and again once it has exited.</summary>
    public Status Get()
    {
        lock (_lock) return new Status(Volatile.Read(ref _running), [.. _items], Now());
    }

    internal void Add(Notice notice)
    {
        lock (_lock)
        {
            _items.Insert(0, notice);
            if (_items.Count > MaxItems) _items.RemoveRange(MaxItems, _items.Count - MaxItems);
        }
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux()) return Task.CompletedTask;
        var monitor = ToolProcess.Find("dbus-monitor");
        if (monitor is null) return Task.CompletedTask;
        try
        {
            var start = new ProcessStartInfo(monitor) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--session");
            start.ArgumentList.Add("interface='org.freedesktop.Notifications',member='Notify'");
            var process = Process.Start(start);
            if (process is null) return Task.CompletedTask;
            _process = process;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Volatile.Write(ref _running, true);
            _pump = Task.Run(() => PumpAsync(process, _cts.Token));
            log.LogInformation("desktop notifications mirror listening (dbus-monitor)");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // no session bus, or the tool vanished between Find and Start: the widget stays hidden
            log.LogInformation("desktop notifications are not available: {Message}", e.Message);
        }
        return Task.CompletedTask;
    }

    private async Task PumpAsync(Process process, CancellationToken ct)
    {
        // stderr must be drained too, or a chatty monitor would fill the pipe and stall.
        _ = Task.Run(async () => { try { await process.StandardError.ReadToEndAsync(ct); } catch { } }, CancellationToken.None);
        var reader = new NotificationReader();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(ct);
                if (line is null) break;
                if (reader.Feed(line) is { } notice) Add(notice);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        finally { Volatile.Write(ref _running, false); }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        if (_process is { } process)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3), ct); } catch { }
        }
        if (_pump is not null)
            try { await _pump.WaitAsync(TimeSpan.FromSeconds(3), ct); } catch { }
        Volatile.Write(ref _running, false);
        _process?.Dispose();
        _process = null;
        _cts?.Dispose();
        _cts = null;
        _pump = null;
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch { }
        _process?.Dispose();
        _cts?.Dispose();
    }

    /// <summary>
    /// Reads dbus-monitor's text: the header line names the member, the first five top-level arguments of Notify are
    /// app name, replaces-id, app icon, summary and body. Nested lines (actions, hints) are indented deeper and skipped.
    /// </summary>
    internal sealed class NotificationReader(Func<long>? clock = null)
    {
        private readonly Func<long> _clock = clock ?? Now;
        private bool _reading;
        private int _args;
        private string? _app, _summary, _body;

        public Notice? Feed(string line)
        {
            if (line.StartsWith("method call", StringComparison.Ordinal))
            {
                _reading = line.Contains("member=Notify", StringComparison.Ordinal);
                _args = 0;
                _app = _summary = _body = null;
                return null;
            }
            if (!_reading) return null;
            if (line.Length == 0 || !char.IsWhiteSpace(line[0])) { _reading = false; return null; }
            var indent = 0;
            while (indent < line.Length && line[indent] == ' ') indent++;
            if (indent != 3) return null; // an argument nested inside actions / hints
            var arg = line.TrimStart();
            var index = _args++;
            if (arg.StartsWith("string ", StringComparison.Ordinal))
            {
                var value = Unescape(arg[7..]);
                if (index == 0) _app = value;
                else if (index == 3) _summary = value;
                else if (index == 4) _body = value;
            }
            if (_args < 5) return null;
            _reading = false;
            return new Notice(_app ?? "", _summary ?? "", _body ?? "", _clock());
        }

        /// <summary>dbus-monitor prints strings in C escapes ("\\n", "\\\"", "\\xNN"); the quotes are not text.</summary>
        internal static string Unescape(string literal)
        {
            var text = literal.Trim();
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1];
            if (!text.Contains('\\')) return text;
            var value = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 == text.Length) { value.Append(text[i]); continue; }
                var next = text[++i];
                switch (next)
                {
                    case 'n': value.Append('\n'); break;
                    case 't': value.Append('\t'); break;
                    case 'r': value.Append('\r'); break;
                    case 'a': value.Append('\a'); break;
                    case 'b': value.Append('\b'); break;
                    case 'f': value.Append('\f'); break;
                    case 'v': value.Append('\v'); break;
                    case 'x':
                        var hex = 0;
                        var digits = 0;
                        while (digits < 2 && i + 1 < text.Length && Uri.IsHexDigit(text[i + 1]))
                        {
                            hex = hex * 16 + Convert.ToInt32(text[i + 1].ToString(), 16);
                            i++;
                            digits++;
                        }
                        if (digits > 0) value.Append((char)hex);
                        else value.Append('x');
                        break;
                    default: value.Append(next); break; // \\ and \" become themselves; any other escape is its character
                }
            }
            return value.ToString();
        }
    }
}
