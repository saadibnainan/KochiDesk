using System.Security.Cryptography;

namespace KochiDesk.Agent;

/// <summary>
/// The key for this computer's own port (127.0.0.1). Loopback is open to every program and every user account on the
/// computer, and the local API can run shortcuts, type and change settings, so a request there must carry this key.
/// It lives in a file only this user can read (<c>local-key</c> next to the agent's data, mode 0600):
/// <list type="bullet">
/// <item>scripts send it as <c>X-KochiDesk-Key: &lt;key&gt;</c> (the <c>kochidesk</c> command does this for you);</item>
/// <item>a browser gets it once from <c>/?key=&lt;key&gt;</c> (what <c>kochidesk settings</c> and the tray open) and keeps it
/// as an HttpOnly, SameSite=Strict cookie, so no page script and no other site ever sees it.</item>
/// </list>
/// The AI coding agents' permission hooks (<c>/api/hooks/...</c>) stay open: they only ask the phone a question and wait
/// for its answer, and the hook commands written into other programs' settings must not carry a secret.
/// </summary>
public sealed class LocalKey
{
    public const string Header = "X-KochiDesk-Key";
    /// <summary>The running agent's key, for the tray and the second-launch opener.</summary>
    public static LocalKey? Current { get; set; }
    /// <summary>The key file beside the config.</summary>
    public static string PathFor(string configPath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(configPath))!, "local-key");
    public const string Cookie = "kd_key";
    public string Value { get; }
    public string Path { get; }

    private LocalKey(string value, string path) { Value = value; Path = path; }

    /// <summary>Reads the key from <paramref name="path"/>, or makes a new one there (mode 0600 on Linux and macOS).</summary>
    public static LocalKey LoadOrCreate(string path)
    {
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            if (existing.Length >= 32 && existing.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                Restrict(path);
                return new LocalKey(existing, path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var key = Base64Url(RandomNumberGenerator.GetBytes(32));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        // create it private from the start: no moment where another account could read it
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var f = new FileStream(path, options)) f.Write(System.Text.Encoding.ASCII.GetBytes(key + "\n"));
        Restrict(path);
        return new LocalKey(key, path);
    }

    private static void Restrict(string path)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>True when <paramref name="candidate"/> is the key (compared in constant time).</summary>
    public bool Matches(string? candidate) =>
        candidate is { Length: > 0 } c && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(c.Trim()), System.Text.Encoding.ASCII.GetBytes(Value));

    /// <summary>Paths that need no key: the AI agents' permission hooks (they only put a question to the phone).</summary>
    public static bool IsOpenPath(PathString path) => path.StartsWithSegments("/api/hooks");

    /// <summary>The settings link that hands the key to the browser once (never logged).</summary>
    public string SettingsLink(int port) => $"http://127.0.0.1:{port}/?key={Value}";
}
