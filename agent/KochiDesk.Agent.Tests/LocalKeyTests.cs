using KochiDesk.Agent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>Loopback is open to every program and account on the computer: the local API needs the key from a 0600 file.</summary>
public sealed class LocalKeyTests : IDisposable
{
    private const int Port = 18775;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kochidesk-localkey-" + Guid.NewGuid().ToString("N"));
    private readonly LocalKey _key;
    private readonly RequestGate _gate;

    public LocalKeyTests()
    {
        Directory.CreateDirectory(_dir);
        var cfg = Path.Combine(_dir, "config.json");
        File.WriteAllText(cfg, "{}");
        _key = LocalKey.LoadOrCreate(LocalKey.PathFor(cfg));
        _gate = new RequestGate(Port, [$"http://127.0.0.1:{Port}"], new UsbLink(Port + 1, "pin"), null, new ConfigStore(cfg), _key,
            NullLogger.Instance);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private async Task<(int Status, bool Reached, HttpContext Ctx)> Send(string method, string path, string? query = null,
        string? header = null, string? cookie = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        if (query is not null) ctx.Request.QueryString = new QueryString(query);
        ctx.Request.Host = new HostString("127.0.0.1", Port);
        ctx.Connection.LocalPort = Port;
        if (header is not null) ctx.Request.Headers[LocalKey.Header] = header;
        if (cookie is not null) ctx.Request.Headers.Cookie = $"{LocalKey.Cookie}={cookie}";
        ctx.Response.Body = new MemoryStream();
        var reached = false;
        await _gate.InvokeAsync(ctx, () => { reached = true; return Task.CompletedTask; });
        return (ctx.Response.StatusCode, reached, ctx);
    }

    [Fact]
    public void TheKeyFileIsPrivateAndStable()
    {
        Assert.True(_key.Value.Length >= 40);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_key.Path));
        Assert.Equal(_key.Value, LocalKey.LoadOrCreate(_key.Path).Value);
    }

    [Fact]
    public async Task WithoutTheKeyNothingRuns()
    {
        Assert.Equal((401, false), (await Send("POST", "/api/run/terminal")) is var r ? (r.Status, r.Reached) : default);
        Assert.False((await Send("PUT", "/api/settings", header: "wrong")).Reached);
        Assert.False((await Send("GET", "/api/settings", cookie: "wrong")).Reached);
        Assert.False((await Send("GET", "/")).Reached);
    }

    [Fact]
    public async Task TheKeyOpensTheApiAsAHeaderOrACookie()
    {
        Assert.True((await Send("POST", "/api/run/terminal", header: _key.Value)).Reached);
        Assert.True((await Send("GET", "/api/settings", cookie: _key.Value)).Reached);
    }

    [Fact]
    public async Task TheSettingsLinkSetsAPrivateCookieAndDropsTheKeyFromTheAddress()
    {
        var (status, reached, ctx) = await Send("GET", "/", query: "?key=" + _key.Value);
        Assert.False(reached);
        Assert.Equal(302, status);
        Assert.Equal("/", ctx.Response.Headers.Location.ToString());
        var setCookie = ctx.Response.Headers.SetCookie.ToString();
        Assert.Contains(LocalKey.Cookie + "=" + _key.Value, setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheAiPermissionHooksStayOpen() =>
        Assert.True((await Send("POST", "/api/hooks/claude/permission")).Reached);
}
