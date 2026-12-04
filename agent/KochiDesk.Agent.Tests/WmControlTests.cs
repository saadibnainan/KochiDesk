using KochiDesk.Agent;
using Xunit;

/// <summary>The desktop mirror reads each compositor's own JSON; these pin the shapes it understands.</summary>
public sealed class WmControlTests
{
    [Fact]
    public void ReadsHyprlandWorkspacesAndTheFocusedOne()
    {
        var (list, active) = WmControl.ParseHyprland("""
            [{"id":1,"name":"1","monitor":"DP-1","windows":1,"type":"normal"},
             {"id":2,"name":"2","monitor":"DP-1","windows":2,"type":"normal"},
             {"id":-99,"name":"special:scratch","monitor":"DP-1","windows":3,"type":"special"}]
            """, """{"id":2,"name":"2","monitor":"DP-1"}""", """
            {"class":"firefox","title":"KochiDesk — Firefox","workspace":{"id":2,"name":"2"}}
            """);
        Assert.Equal(2, list.Count);
        Assert.Equal(["1", "2"], list.Select(w => w.Id));
        Assert.False(list[0].Focused);
        Assert.True(list[1].Focused); // the active window is on workspace 2
        Assert.Equal(1, list[0].Windows);
        Assert.Equal("DP-1", list[0].Output);
        Assert.Equal("firefox", active?.App);
        Assert.Equal("KochiDesk — Firefox", active?.Title);
    }

    [Fact]
    public void HyprlandFallsBackToTheMonitorsActiveWorkspace()
    {
        var (list, active) = WmControl.ParseHyprland("""
            [{"id":1,"name":"1","monitor":"DP-1","windows":0,"type":"normal"},
             {"id":3,"name":"3","monitor":"HDMI-A-1","windows":0,"type":"normal"}]
            """, """{"id":3,"name":"3","monitor":"HDMI-A-1"}""", "{}");
        Assert.Null(active);
        Assert.Equal("3", list.Single(w => w.Focused).Id);
    }

    [Fact]
    public void ReadsNiriWorkspacesWithWindowCounts()
    {
        var (list, active) = WmControl.ParseNiri("""
            [{"id":11,"idx":1,"name":null,"output":"eDP-1","is_active":false,"is_focused":false},
             {"id":12,"idx":2,"name":"chat","output":"eDP-1","is_active":true,"is_focused":true}]
            """, """
            [{"id":1,"title":"A","app_id":"foot","workspace_id":12},
             {"id":2,"title":"B","app_id":"firefox","workspace_id":12},
             {"id":3,"title":"C","app_id":"mpv","workspace_id":11}]
            """, """{"id":2,"title":"B","app_id":"firefox","workspace_id":12}""");
        Assert.Equal(["1", "2"], list.Select(w => w.Id));
        Assert.Equal("1", list[0].Name); // no name: the index stands in
        Assert.Equal("chat", list[1].Name);
        Assert.Equal(1, list[0].Windows);
        Assert.Equal(2, list[1].Windows);
        Assert.True(list[1].Focused);
        Assert.Equal("eDP-1", list[1].Output);
        Assert.Equal("firefox", active?.App);
    }

    [Fact]
    public void ReadsSwayWorkspacesAndCountsTheTree()
    {
        var (list, active) = WmControl.ParseSway("""
            [{"num":1,"name":"1","visible":false,"focused":false,"output":"DP-1"},
             {"num":2,"name":"web","visible":true,"focused":true,"output":"DP-1"}]
            """, """
            {"type":"root","nodes":[{"type":"output","name":"DP-1","nodes":[
              {"type":"workspace","num":1,"name":"1","focused":false,"nodes":[
                {"type":"con","name":"one","pid":11,"app_id":"foot","focused":false,"nodes":[]}]},
              {"type":"workspace","num":2,"name":"web","focused":true,"nodes":[
                {"type":"con","name":"two","pid":12,"app_id":"firefox","focused":true,"nodes":[]},
                {"type":"floating_con","name":"three","pid":13,"app_id":"mpv","focused":false,"nodes":[]}]}
            ]}]}
            """);
        Assert.Equal(2, list.Count);
        Assert.Equal(1, list[0].Windows);
        Assert.Equal(2, list[1].Windows);
        Assert.True(list[1].Focused);
        Assert.Equal("2", list[1].Id);
        Assert.Equal("firefox", active?.App);
        Assert.Equal("two", active?.Title);
    }

    [Fact]
    public void SwayReadsX11WindowClasses()
    {
        var (_, active) = WmControl.ParseSway("""[{"num":1,"name":"1","focused":true}]""", """
            {"type":"root","nodes":[{"type":"workspace","num":1,"name":"1","focused":true,"nodes":[
              {"type":"con","name":"Old app","pid":7,"focused":true,"nodes":[],
               "window_properties":{"class":"OldApp","title":"Old app"}}]}]}
            """);
        Assert.Equal("OldApp", active?.App);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    public void BrokenJsonLeavesTheListEmpty(string json)
    {
        Assert.Empty(WmControl.ParseHyprland(json, null, null).List);
        Assert.Empty(WmControl.ParseNiri(json, null, null).List);
        Assert.Empty(WmControl.ParseSway(json, null).List);
    }

    [Theory]
    [InlineData("HYPRLAND_INSTANCE_SIGNATURE", "hyprland")]
    [InlineData("NIRI_SOCKET", "niri")]
    [InlineData("SWAYSOCK", "sway")]
    public void TheSessionVariablesNameTheCompositor(string variable, string expected)
    {
        Assert.Equal(expected, WmControl.Detect(name => name == variable ? "1" : null));
    }

    [Fact]
    public void NoSessionMeansUnsupported()
    {
        Assert.Null(WmControl.Detect(_ => null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1; rm -rf ~")]
    [InlineData("workspace 3")]
    [InlineData("-1")]
    [InlineData("12345")]
    [InlineData(null)]
    public async Task OnlyANumberReachesTheCompositor(string? id)
    {
        using var wm = new WmControl();
        Assert.Equal("Unknown workspace.", await wm.FocusAsync(id, CancellationToken.None));
    }
}
