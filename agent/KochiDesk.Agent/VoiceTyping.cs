using System.Buffers.Binary;
using System.Diagnostics;

namespace KochiDesk.Agent;

/// <summary>
/// Keeps what the phone mic hears between <see cref="Start"/> and <see cref="Stop"/>, at most <see cref="MaxSeconds"/>.
/// It is fed before the jitter buffer, so voice typing also works while the mic is muted for the computer's apps.
/// </summary>
public sealed class PcmRecorder
{
    public const int MaxSeconds = 60;
    private const int MaxBytes = MaxSeconds * 1000 * ScrcpyAudio.BytesPerMs;
    private readonly Lock _gate = new();
    private MemoryStream? _pcm;

    public void Start() { lock (_gate) _pcm = new MemoryStream(); }

    public void Write(ReadOnlySpan<byte> pcm)
    {
        lock (_gate)
            if (_pcm is { } m) m.Write(pcm[..(int)Math.Min(pcm.Length, MaxBytes - m.Length)]);
    }

    /// <summary>Ends the recording and returns it (empty when none was running).</summary>
    public byte[] Stop()
    {
        lock (_gate) { var pcm = _pcm?.ToArray() ?? []; _pcm = null; return pcm; }
    }
}

/// <summary>
/// Voice typing on the Phone mic widget: the phone mic's own stream is recorded between two taps, a program on this
/// computer (<see cref="PhoneMicConfig.DictateCommand"/>, for example a local Whisper) turns it into text, and the text
/// is typed into the app in front through <see cref="Dictation"/>. Off unless that command is set and the widget's own
/// "Type what I say" option is on. The sound is a private temporary file, deleted right after; the text is never logged.
/// A recording whose widget stops asking for its state (page left, phone gone) is thrown away, never typed.
/// </summary>
public sealed class VoiceTyping(ConfigStore config, PhoneMic mic, Dictation dictation, ILogger<VoiceTyping> log)
{
    public const string WidgetType = "phone-mic";
    private const int MinMs = 300;

    internal Func<bool> Live { get; set; } = () => mic.State == "live";
    internal Func<string, CancellationToken, Task<string>>? Transcribe { get; set; }
    /// <summary>Audio still on its way from the phone when the user taps to stop.</summary>
    internal int TailMs { get; set; } = 300;
    internal int LeaseMs { get; set; } = 6000;
    internal int MaxMs { get; set; } = PcmRecorder.MaxSeconds * 1000;

    private sealed class Session(string? device, string widget)
    {
        public readonly string? Device = device;
        public readonly string Widget = widget;
        public readonly long Started = Environment.TickCount64;
        public long Seen = Environment.TickCount64;
        public readonly CancellationTokenSource Stop = new(), Cancel = new();
    }

    private readonly Lock _gate = new();
    private Session? _session;
    private string _state = "idle";
    private string? _error;
    internal Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>idle, recording, transcribing, typed, nothing (no speech heard) or error.</summary>
    public string State { get { lock (_gate) return _state; } }

    private bool Allowed(string? device, string? widget) =>
        config.Get().PhoneMic.DictateCommand.Count > 0 && PanelWidgets.Find(config.Get(), device, widget, WidgetType)?.Bool("control") == true;

    /// <summary>For the widget that asks: null when it may not type, so it shows no button. Asking keeps its recording alive.</summary>
    public object? Snapshot(string? device, string? widget)
    {
        if (!Allowed(device, widget)) return null;
        lock (_gate)
        {
            if (_session is { } s && s.Widget == widget && s.Device == device) s.Seen = Environment.TickCount64;
            return new { state = _state, error = _error };
        }
    }

    public (int Status, string? Error) Start(string? device, string? widget)
    {
        if (!Allowed(device, widget))
            return (403, "voice typing is off: set phoneMic.dictateCommand and turn on \"Type what I say\" in this widget's settings");
        if (!Live()) return (409, "the phone mic is not live");
        lock (_gate)
        {
            if (_session is not null) return (429, "still busy with the previous recording");
            var s = _session = new Session(device, widget!);
            _state = "recording"; _error = null;
            mic.Recorder.Start();
            Running = Task.Run(() => RunAsync(s));
        }
        return (200, null);
    }

    /// <summary>Ends the recording: <paramref name="keep"/> types it, otherwise it is thrown away.</summary>
    public (int Status, string? Error) End(string? device, string? widget, bool keep)
    {
        lock (_gate)
        {
            if (_session is not { } s || s.Widget != widget || s.Device != device) return (409, "nothing is being recorded");
            (keep ? s.Stop : s.Cancel).Cancel();
        }
        return (200, null);
    }

    private async Task RunAsync(Session s)
    {
        string state = "idle"; string? error = null;
        try
        {
            while (!s.Stop.IsCancellationRequested && Environment.TickCount64 - s.Started < MaxMs)
            {
                s.Cancel.Token.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - Interlocked.Read(ref s.Seen) > LeaseMs) throw new OperationCanceledException();
                try { await Task.Delay(100, s.Stop.Token); } catch (OperationCanceledException) { }
            }
            await Task.Delay(TailMs, s.Cancel.Token);
            var pcm = mic.Recorder.Stop();
            if (pcm.Length < MinMs * ScrcpyAudio.BytesPerMs) { state = "nothing"; return; }
            lock (_gate) _state = "transcribing";
            var text = Dictation.Clean(await TextOf(pcm, s.Cancel.Token), int.MaxValue);
            s.Cancel.Token.ThrowIfCancellationRequested();
            state = text.Length == 0 ? "nothing" : "typed";
            foreach (var part in Parts(text))
                if (await dictation.TypeAsync(s.Device, s.Widget, part, s.Cancel.Token, WidgetType) is { Error: { } problem })
                { state = "error"; error = problem; break; }
        }
        catch (OperationCanceledException) { state = "idle"; }
        catch (Exception ex)
        {
            log.LogWarning("voice typing failed: {Type}", ex.GetType().Name); // never the text
            state = "error"; error = ex is TimeoutException ? "speech to text took too long" : "speech to text failed (see phoneMic.dictateCommand)";
        }
        finally
        {
            mic.Recorder.Stop();
            lock (_gate) { _session = null; _state = state; _error = error; }
        }
    }

    private async Task<string> TextOf(byte[] pcm, CancellationToken ct)
    {
        var dir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } run && Directory.Exists(run) ? run : Path.GetTempPath();
        var wav = Path.Combine(dir, $"kochidesk-voice-{Guid.NewGuid():N}.wav");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var f = new FileStream(wav, options))
            {
                await f.WriteAsync(WavHeader(pcm.Length), ct);
                await f.WriteAsync(pcm, ct);
            }
            return await (Transcribe ?? RunCommand)(wav, ct);
        }
        finally { try { File.Delete(wav); } catch (IOException) { } }
    }

    private async Task<string> RunCommand(string wav, CancellationToken ct)
    {
        var argv = CommandLine(config.Get().PhoneMic.DictateCommand, wav);
        var start = new ProcessStartInfo(argv[0]) { StandardOutputEncoding = System.Text.Encoding.UTF8 };
        foreach (var a in argv.Skip(1)) start.ArgumentList.Add(a);
        var r = await ToolProcess.RunAsync(start, TimeSpan.FromSeconds(60), ct);
        return r.ExitCode == 0 ? r.Output : throw new IOException("the speech to text command failed");
    }

    /// <summary>The program and its arguments, no shell: "{wav}" becomes the file, which comes last when nothing names it.</summary>
    internal static List<string> CommandLine(List<string> command, string wav)
    {
        var argv = command.Select(a => a.Replace("{wav}", wav, StringComparison.Ordinal)).ToList();
        if (!command.Any(a => a.Contains("{wav}", StringComparison.Ordinal))) argv.Add(wav);
        return argv;
    }

    /// <summary>A minute of speech can be longer than one dictation: cut between words, each part within its limit.</summary>
    internal static IEnumerable<string> Parts(string text)
    {
        while (text.Length > Dictation.MaxChars)
        {
            var cut = text.LastIndexOf(' ', Dictation.MaxChars);
            if (cut <= 0) cut = Dictation.MaxChars;
            yield return text[..cut];
            text = text[cut..].TrimStart();
        }
        if (text.Length > 0) yield return text;
    }

    internal static byte[] WavHeader(int length)
    {
        var h = new byte[44];
        "RIFF"u8.CopyTo(h); "WAVEfmt "u8.CopyTo(h.AsSpan(8)); "data"u8.CopyTo(h.AsSpan(36));
        void U32(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(at), v);
        void U16(int at, short v) => BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(at), v);
        U32(4, 36 + length); U32(16, 16); U16(20, 1); U16(22, ScrcpyAudio.Channels); U32(24, ScrcpyAudio.SampleRate);
        U32(28, ScrcpyAudio.SampleRate * ScrcpyAudio.BytesPerFrame); U16(32, ScrcpyAudio.BytesPerFrame); U16(34, 16); U32(40, length);
        return h;
    }
}
