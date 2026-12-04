using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KochiDesk.Agent.Tests;

/// <summary>The notifications mirror reads dbus-monitor's text; these pin the shapes it understands.</summary>
public sealed class NotificationMirrorTests
{
    private const string Header =
        "method call time=1733.5 sender=:1.42 -> destination=:1.7 serial=12 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify";

    [Fact]
    public void ReadsAppSummaryAndBodyFromANotifyCall()
    {
        var reader = new NotificationMirror.NotificationReader(() => 1234L);
        NotificationMirror.Notice? notice = null;
        foreach (var line in new[]
        {
            Header,
            "   string \"Spotify\"",
            "   uint32 0",
            "   string \"spotify\"",
            "   string \"Now playing\"",
            "   string \"Artist — Song\"",
            "   array [",
            "      string \"default\"",
            "      string \"Open\"",
            "   ]",
            "   array [",
            "      dict entry(",
            "         string \"urgency\"",
            "         variant             byte 1",
            "      )",
            "   ]",
            "   int32 -1",
        }) notice = reader.Feed(line) ?? notice;

        Assert.NotNull(notice);
        Assert.Equal("Spotify", notice!.App);
        Assert.Equal("Now playing", notice.Summary);
        Assert.Equal("Artist — Song", notice.Body);
        Assert.Equal(1234L, notice.At);
    }

    [Fact]
    public void ActionsAndHintsDoNotShiftTheArguments()
    {
        var reader = new NotificationMirror.NotificationReader(() => 1L);
        NotificationMirror.Notice? notice = null;
        foreach (var line in new[]
        {
            Header,
            "   string \"Mail\"",
            "   uint32 0",
            "   string \"\"",
            "   string \"2 new messages\"",
            "   string \"From Ana\"",
            "   array [",
            "      string \"Open\"",
            "      string \"Open inbox\"",
            "   ]",
        }) notice = reader.Feed(line) ?? notice;
        Assert.Equal("Mail", notice?.App);
        Assert.Equal("2 new messages", notice?.Summary);
        Assert.Equal("From Ana", notice?.Body);
    }

    [Fact]
    public void IgnoresOtherMembersAndTheRestOfTheMethod()
    {
        var reader = new NotificationMirror.NotificationReader(() => 1L);
        Assert.Null(reader.Feed("method call time=1 sender=:1.1 -> destination=:1.2 path=/x; interface=org.freedesktop.DBus; member=GetNameOwner"));
        Assert.Null(reader.Feed("   string \"not a notification\""));
        Assert.Null(reader.Feed("   string \"still ignored\""));
        Assert.Null(reader.Feed("method return time=1 sender=:1.2 -> destination=:1.1 serial=2"));
        Assert.Null(reader.Feed("   string \"ignored after the return\""));
    }

    [Fact]
    public void StartsOverOnTheNextCall()
    {
        var reader = new NotificationMirror.NotificationReader(() => 1L);
        NotificationMirror.Notice? first = null, second = null;
        var lines = new[]
        {
            Header,
            "   string \"Mail\"",
            "   uint32 0",
            "   string \"\"",
            "   string \"One\"",
            "   string \"First body\"",
            "method call time=2 sender=:1.42 -> destination=:1.7 serial=13 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "   string \"Terminal\"",
            "   uint32 0",
            "   string \"\"",
            "   string \"Two\"",
            "   string \"Second body\"",
        };
        foreach (var line in lines)
        {
            if (reader.Feed(line) is { } notice)
            {
                if (first is null) first = notice;
                else second = notice;
            }
        }
        Assert.Equal("One", first?.Summary);
        Assert.Equal("Two", second?.Summary);
        Assert.Equal("Terminal", second?.App);
    }

    [Fact]
    public void UnescapesDbusStrings()
    {
        Assert.Equal("a \"quoted\" name", NotificationMirror.NotificationReader.Unescape("\"a \\\"quoted\\\" name\""));
        Assert.Equal("line\nnext\ttab", NotificationMirror.NotificationReader.Unescape("\"line\\nnext\\ttab\""));
        Assert.Equal("back\\slash", NotificationMirror.NotificationReader.Unescape("\"back\\\\slash\""));
        Assert.Equal("Ünïcode", NotificationMirror.NotificationReader.Unescape("\"Ünïcode\""));
        Assert.Equal("A", NotificationMirror.NotificationReader.Unescape("\"\\x41\""));
    }

    [Fact]
    public void KeepsTheLastTwentyNotificationsNewestFirst()
    {
        var mirror = new NotificationMirror(NullLogger<NotificationMirror>.Instance);
        for (var i = 0; i < 25; i++) mirror.Add(new NotificationMirror.Notice("app", $"summary {i}", "", i));
        var status = mirror.Get();
        Assert.Equal(NotificationMirror.MaxItems, status.Items.Count);
        Assert.Equal("summary 24", status.Items[0].Summary);
        Assert.Equal("summary 5", status.Items[^1].Summary);
    }
}
