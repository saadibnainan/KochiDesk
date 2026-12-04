using System.Diagnostics;

namespace KochiDesk.Agent;

/// <summary>
/// The phone's microphone on Linux (PipeWire or PulseAudio): a virtual microphone named "KochiDesk Phone Mic" — a null
/// sink the phone's PCM is played into (pacat) and a remapped source over its monitor, so calls, voice typing and any
/// app see an ordinary input device. While it plays it is the default input; the previous default comes back on stop.
/// </summary>
internal sealed class PulsePcmOutput : IPcmOutput
{
    public const string SinkName = "kochidesk_phone_mic_sink", SourceName = "kochidesk_phone_mic", Description = "KochiDesk Phone Mic";
    private readonly PcmJitterBuffer _buffer;
    private readonly Process _pacat;
    private readonly Thread _pump;
    private readonly string? _previousDefault;
    private volatile bool _stop;

    public string DeviceName => Description;
    public bool Faulted => _pacat.HasExited && !_stop;

    public PulsePcmOutput(int latencyMs, PcmJitterBuffer buffer)
    {
        _buffer = buffer;
        var pactl = ToolProcess.Find("pactl") ?? throw new IOException("pactl is not installed (PipeWire's pipewire-pulse or PulseAudio).");
        var pacat = ToolProcess.Find("pacat") ?? throw new IOException("pacat is not installed (libpulse).");
        EnsureDevices(pactl);
        _previousDefault = Pactl(pactl, "get-default-source")?.Trim();
        if (_previousDefault == SourceName) _previousDefault = null;
        Pactl(pactl, "set-default-source", SourceName);

        var start = new ProcessStartInfo(pacat) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, WorkingDirectory = AppPaths.NeutralCwd };
        foreach (var a in new[] { "--playback", "--device=" + SinkName, "--format=s16le", "--rate=" + PcmJitterBuffer_Rate, "--channels=2",
                     "--latency-msec=" + Math.Clamp(latencyMs, 10, 200), "--client-name=KochiDesk", "--stream-name=Phone microphone", "--raw" })
            start.ArgumentList.Add(a);
        _pacat = Process.Start(start) ?? throw new IOException("Could not start pacat.");
        _pump = new Thread(Pump) { IsBackground = true, Name = "phone-mic-pulse" };
        _pump.Start();
    }

    private const int PcmJitterBuffer_Rate = ScrcpyAudio.SampleRate;

    private void Pump()
    {
        var chunk = new byte[ScrcpyAudio.BytesPerMs * 10]; // 10 ms
        var clock = Stopwatch.StartNew();
        long sentMs = 0;
        try
        {
            var stdin = _pacat.StandardInput.BaseStream;
            while (!_stop && !_pacat.HasExited)
            {
                // pace by wall clock: pacat's own buffer absorbs jitter, the jitter buffer fills silence on underrun
                var ahead = sentMs - clock.ElapsedMilliseconds;
                if (ahead > 40) { Thread.Sleep((int)Math.Min(ahead - 20, 30)); continue; }
                _buffer.Read(chunk);
                stdin.Write(chunk);
                stdin.Flush();
                sentMs += 10;
            }
        }
        catch (IOException) { } // pacat ended: Faulted reports it
        catch (ObjectDisposedException) { }
    }

    /// <summary>Loads the null sink and the remapped source once (idempotent: a later agent reuses them).</summary>
    internal static void EnsureDevices(string pactl)
    {
        var sinks = Pactl(pactl, "list", "short", "sinks") ?? "";
        if (!sinks.Contains(SinkName, StringComparison.Ordinal))
            Pactl(pactl, "load-module", "module-null-sink", "sink_name=" + SinkName, "sink_properties=device.description=KochiDesk-Phone-Mic-Output");
        var sources = Pactl(pactl, "list", "short", "sources") ?? "";
        if (!sources.Split('\n').Any(l => l.Split('\t').ElementAtOrDefault(1) == SourceName))
            Pactl(pactl, "load-module", "module-remap-source", "master=" + SinkName + ".monitor", "source_name=" + SourceName,
                "source_properties=device.description=" + Description.Replace(' ', '-'));
    }

    private static string? Pactl(string pactl, params string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(pactl);
            foreach (var a in args) start.ArgumentList.Add(a);
            var r = ToolProcess.RunAsync(start, TimeSpan.FromSeconds(4), CancellationToken.None).GetAwaiter().GetResult();
            return r.ExitCode == 0 ? r.Output : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or System.ComponentModel.Win32Exception) { return null; }
    }

    public void Dispose()
    {
        _stop = true;
        try { if (!_pacat.HasExited) _pacat.Kill(); } catch (InvalidOperationException) { }
        _pump.Join(1000);
        _pacat.Dispose();
        if (ToolProcess.Find("pactl") is { } pactl && Pactl(pactl, "get-default-source")?.Trim() == SourceName && !string.IsNullOrEmpty(_previousDefault))
            Pactl(pactl, "set-default-source", _previousDefault);
        // leave nothing behind in the audio graph while the mic is off
        if (ToolProcess.Find("pactl") is { } p2)
            foreach (var line in (Pactl(p2, "list", "short", "modules") ?? "").Split('\n').Reverse())
                if (line.Contains(SinkName, StringComparison.Ordinal) && line.Split('\t')[0] is { Length: > 0 } id) Pactl(p2, "unload-module", id);
    }
}
