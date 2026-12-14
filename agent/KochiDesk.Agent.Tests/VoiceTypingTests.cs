using Microsoft.Extensions.Logging.Abstractions;
using KochiDesk.Agent;
using Xunit;

/// <summary>Voice typing on the Phone mic widget: records between two taps, types the text, and only where it is allowed.</summary>
public sealed class VoiceTypingTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kochidesk-voice-{Guid.NewGuid():N}.json");
    private readonly List<string> _typed = [];
    private PhoneMic _mic = null!;
    private string? _wav;
    private byte[] _wavBytes = [];

    public void Dispose() { try { File.Delete(_path); } catch { } }

    private VoiceTyping Make(string said = "hello world", string command = "\"stt\"", bool control = true)
    {
        File.WriteAllText(_path, $$"""
            { "phoneMic": { "enabled": true, "dictateCommand": [ {{command}} ] }, "pages": [ { "id": "p", "title": "P", "widgets": [
                { "id": "m", "type": "phone-mic", "x": 0, "y": 0, "w": 3, "h": 6, "options": { "control": {{(control ? "true" : "false")}} } } ] } ] }
            """);
        var store = new ConfigStore(_path);
        _mic = new PhoneMic(store, null, NullLogger<PhoneMic>.Instance, null);
        var dictation = new Dictation(store, NullLogger<Dictation>.Instance)
        {
            TypeText = (text, _) => { _typed.Add(text); return true; },
            SendCombo = _ => throw new InvalidOperationException("no keys"),
            CheckElevation = false,
        };
        return new VoiceTyping(store, _mic, dictation, NullLogger<VoiceTyping>.Instance)
        {
            Live = () => true, TailMs = 0,
            Transcribe = (wav, _) => { _wav = wav; _wavBytes = File.ReadAllBytes(wav); return Task.FromResult(said); },
        };
    }

    private void Speak(int ms = 1000) => _mic.Recorder.Write(new byte[ms * ScrcpyAudio.BytesPerMs]);

    [Fact]
    public async Task WhatIsSaidBetweenTheTapsIsTypedOnce()
    {
        var v = Make(" hello\nworld \n");
        Speak(); // before the tap: not kept
        Assert.Equal(200, v.Start(null, "p/m").Status);
        Assert.Equal("recording", v.State);
        Speak(500);
        Assert.Equal(200, v.End(null, "p/m", keep: true).Status);
        await v.Running;
        Assert.Equal(["hello world "], _typed); // a line break never becomes Enter
        Assert.Equal("typed", v.State);
        Assert.Equal(44 + 500 * ScrcpyAudio.BytesPerMs, _wavBytes.Length);
        Assert.Equal("RIFF"u8.ToArray(), _wavBytes[..4]);
        Assert.False(File.Exists(_wav));
    }

    [Fact]
    public async Task CancelledOrAbandonedRecordingsAreNeverTyped()
    {
        var v = Make();
        v.Start(null, "p/m"); Speak();
        v.End(null, "p/m", keep: false);
        await v.Running;
        v.LeaseMs = 50; // the widget stopped asking: the page was left or the phone is gone
        v.Start(null, "p/m"); Speak();
        await v.Running;
        Assert.Empty(_typed);
        Assert.Null(_wav);
        Assert.Equal("idle", v.State);
    }

    [Fact]
    public async Task ItIsOffWithoutTheCommandOrTheWidgetsOwnSwitch()
    {
        foreach (var v in new[] { Make(command: ""), Make(control: false) })
        {
            Assert.Equal(403, v.Start(null, "p/m").Status);
            Assert.Null(v.Snapshot(null, "p/m"));
        }
        var on = Make();
        Assert.Equal(403, on.Start(null, "p/other").Status);
        Assert.NotNull(on.Snapshot(null, "p/m"));
        on.Live = () => false;
        Assert.Equal(409, on.Start(null, "p/m").Status);
        await on.Running;
        Assert.Empty(_typed);
    }

    [Fact]
    public async Task OneRecordingAtATimeAndOnlyItsOwnWidgetEndsIt()
    {
        var v = Make();
        v.Start(null, "p/m");
        Assert.Equal(429, v.Start(null, "p/m").Status);
        Assert.Equal(409, v.End(null, "p/x", keep: true).Status);
        v.End(null, "p/m", keep: false);
        await v.Running;
        Assert.Equal(409, v.End(null, "p/m", keep: true).Status);
    }

    [Fact]
    public async Task SilenceTypesNothingAndAFailureIsReported()
    {
        var v = Make(said: " \n");
        v.Start(null, "p/m"); Speak(); v.End(null, "p/m", keep: true);
        await v.Running;
        Assert.Equal("nothing", v.State);
        v.Transcribe = (wav, _) => { _wav = wav; throw new IOException("x"); };
        v.Start(null, "p/m"); Speak(); v.End(null, "p/m", keep: true);
        await v.Running;
        Assert.Equal("error", v.State);
        Assert.False(File.Exists(_wav));
        Assert.Empty(_typed);
    }

    [Fact]
    public void LongTextIsSplitBetweenWordsAndTheRecordingIsBounded()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 500));
        var parts = VoiceTyping.Parts(text).ToList();
        Assert.True(parts.Count > 1 && parts.All(p => p.Length <= Dictation.MaxChars));
        Assert.Equal(text, string.Join(' ', parts));
        var r = new PcmRecorder();
        r.Start();
        for (var i = 0; i < PcmRecorder.MaxSeconds + 5; i++) r.Write(new byte[1000 * ScrcpyAudio.BytesPerMs]);
        Assert.Equal(PcmRecorder.MaxSeconds * 1000 * ScrcpyAudio.BytesPerMs, r.Stop().Length);
        Assert.Empty(r.Stop());
    }

    [Fact]
    public void TheFileGoesWhereTheCommandNamesItOrLast()
    {
        Assert.Equal(["stt", "-f", "/x.wav", "-q"], VoiceTyping.CommandLine(["stt", "-f", "{wav}", "-q"], "/x.wav"));
        Assert.Equal(["stt", "/x.wav"], VoiceTyping.CommandLine(["stt"], "/x.wav"));
    }
}
