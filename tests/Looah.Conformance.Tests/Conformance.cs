using System.Text;

namespace Looah.Conformance.Tests;

/// <summary>
/// A way of running Lua. Every conformance script runs on each one (testing R2); M4 adds the IL and build-time tiers.
/// </summary>
public sealed record Tier(string Name, Func<LuaEngineOptions, LuaEngine> Create)
{
    public static IReadOnlyList<Tier> All { get; } = [new("interpreter", options => new LuaEngine(options))];

    public override string ToString() => Name;
}

/// <summary>Runs a conformance script and checks its output against the recorded PUC-Rio output.</summary>
/// <remarks>The NativeAOT harness compiles this file too, so it must not use xunit.</remarks>
public static class Conformance
{
    /// <summary>The libraries every script runs with: those written so far.</summary>
    public static LuaLibrary[] Libraries { get; } = [.. LuaLibraries.Safe, LuaLibraries.Environments];

    /// <summary>
    /// Libraries opened only for the scripts whose "-- needs:" line names them, so every other script runs without
    /// them, as a host that didn't opt in would.
    /// </summary>
    public static IReadOnlyDictionary<string, LuaLibrary> OptIn { get; } = new Dictionary<string, LuaLibrary>
    {
        ["debug"] = LuaLibraries.Debug,
    };

    /// <summary>
    /// The names of <see cref="Libraries"/>, <see cref="HostLibraries"/> and <see cref="OptIn"/>. A script that needs
    /// another, by its "-- needs:" line, is skipped. (Declared after OptIn: static initialisers run in order.)
    /// </summary>
    public static IReadOnlySet<string> Available { get; } =
        Libraries.Select(library => library.Name).Append("io").Append("os").Append("package").Append("loadfile")
            .Concat(OptIn.Keys).ToHashSet();

    // The libraries a script's "-- needs:" line names.
    private static string[] Needs(string script)
    {
        var first = File.ReadLines(Path.Combine(Root, script)).FirstOrDefault() ?? "";
        const string prefix = "-- needs:";
        return first.StartsWith(prefix, StringComparison.Ordinal)
            ? first[prefix.Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];
    }

    /// <summary>
    /// The libraries that reach outside the engine (<c>io</c> and <c>os</c>), made for each script over in-memory ports
    /// (add-host-libraries): an empty file system shared by <c>io</c> and <c>os</c>, a clock stopped at
    /// <see cref="ConformanceClock.Start"/> in <paramref name="zone"/>, the time zone of the script's "-- tz:" line (UTC
    /// without one), fixed environment variables, and a process whose <c>exit</c> returns, so <c>os.exit</c> ends the
    /// script as lua.c would. The recorder runs each script in an empty temporary directory with the same <c>TZ</c> and
    /// variables.
    /// </summary>
    /// <remarks>
    /// With <paramref name="script"/>, the file system starts with the script's fixtures, the files under the directory
    /// beside it named after it with ".files", and <c>io.stdin</c> and <c>loadfile()</c> read its ".stdin" file, as the
    /// recorder gives them to PUC-Rio. <c>require</c> (through <c>package.path</c>) and <c>loadfile</c> and
    /// <c>dofile</c> read the same file system (add-debug-and-package-libraries 3.1).
    /// </remarks>
    public static LuaLibrary[] HostLibraries(TimeZoneInfo zone, string? script = null)
    {
        var files = new LuaMemoryFileSystem();
        var io = new LuaIoOptions();
        if (script is not null)
        {
            var stem = Path.ChangeExtension(Path.Combine(Root, script), null);
            if (Directory.Exists(stem + ".files"))
            {
                foreach (var path in Directory.EnumerateFiles(stem + ".files", "*", SearchOption.AllDirectories))
                {
                    files.AddFile(Path.GetRelativePath(stem + ".files", path).Replace('\\', '/'), File.ReadAllBytes(path));
                }
            }

            if (File.Exists(stem + ".stdin"))
            {
                io = new LuaIoOptions { Input = new MemoryStream(File.ReadAllBytes(stem + ".stdin")) };
            }
        }

        return
        [
            LuaLibraries.Io(files, io),
            LuaLibraries.OsTime(new ConformanceClock(zone)),
            LuaLibraries.OsFiles(files),
            LuaLibraries.OsEnvironment(new ConformanceEnvironment()),
            LuaLibraries.OsProcess(new ConformanceProcess()),
            LuaLibraries.FileLoading(files, io),
            LuaLibraries.Package(LuaModuleSources.FromFileSystem(files)), // last, so package.loaded holds the others
        ];
    }

    // The zone named by the script's "-- tz:" line, among its first lines, or UTC.
    private static TimeZoneInfo TimeZoneOf(string script)
    {
        const string prefix = "-- tz:";
        var line = File.ReadLines(Path.Combine(Root, script)).Take(3).FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        return line is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(line[prefix.Length..].Trim());
    }

    public static string Root => Path.Combine(AppContext.BaseDirectory, "conformance");

    /// <summary>Every script, as a path relative to <see cref="Root"/> with '/' separators; not the fixtures under a ".files" directory.</summary>
    public static IEnumerable<string> Scripts() =>
        Directory.EnumerateFiles(Root, "*.lua", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(segment => segment.EndsWith(".files", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// Why a script can't run yet, or null if it can: a library its "-- needs:" line names isn't written, or one of its
    /// first three lines is "-- pending: reason", naming the task that will make it pass (add-luajit-extensions D1).
    /// </summary>
    public static string? SkipReason(string script)
    {
        const string prefix = "-- pending:";
        var pending = File.ReadLines(Path.Combine(Root, script)).Take(3).FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        return pending is not null ? "pending: " + pending[prefix.Length..].Trim() : SkipReasonOf(Needs(script));
    }

    /// <summary>Why a script that needs <paramref name="needs"/> can't run yet, or null if it can.</summary>
    public static string? SkipReasonOf(IEnumerable<string> needs)
    {
        var missing = needs.Where(library => !Available.Contains(library)).ToArray();
        return missing.Length == 0 ? null : $"needs the {string.Join(", ", missing)} library, not written yet";
    }

    /// <summary>The version string <c>tools/record-luajit.sh</c> pins and writes as the first line of every .luajit file.</summary>
    public const string LuaJitVersion = "LuaJIT 2.1.1795877850";

    /// <summary>
    /// The recorded output a script is checked against: its .luajit file when it has one, without the header line, else
    /// its .puc file (add-luajit-extensions D1), and the name the stand-alone interpreter that recorded it gives itself.
    /// <paramref name="script"/> is relative to <see cref="Root"/>, or absolute.
    /// </summary>
    /// <exception cref="InvalidDataException">The .luajit file doesn't start with the pinned version's header line.</exception>
    public static (byte[] Output, string Interpreter) Expected(string script)
    {
        var stem = Path.ChangeExtension(Path.Combine(Root, script), null);
        if (!File.Exists(stem + ".luajit"))
        {
            return (File.ReadAllBytes(stem + ".puc"), "lua5.1");
        }

        var bytes = File.ReadAllBytes(stem + ".luajit");
        var header = Encoding.ASCII.GetBytes("-- " + LuaJitVersion + "\n");
        if (!bytes.AsSpan().StartsWith(header))
        {
            var end = bytes.AsSpan().IndexOf((byte)'\n');
            throw new InvalidDataException(
                $"{script}: .luajit starts with \"{Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end])}\", not \"-- {LuaJitVersion}\"; re-record it with tools/record-luajit.sh");
        }

        return (bytes[header.Length..], "luajit");
    }

    /// <summary>
    /// Runs <paramref name="script"/> on <paramref name="tier"/> as the stand-alone interpreter would, from the script's
    /// directory: what it prints, then the first line of an uncaught error.
    /// </summary>
    public static byte[] Run(Tier tier, string script) => Run(tier, script, Expected(script).Interpreter);

    /// <summary>
    /// <see cref="Run(Tier, string)"/> as <paramref name="interpreter"/> reports an uncaught error: <c>lua5.1</c>, or
    /// <c>luajit</c>, which names itself so and first converts an error object with <c>__tostring</c> to its text.
    /// </summary>
    public static byte[] Run(Tier tier, string script, string interpreter)
    {
        var output = new MemoryStream();
        var engine = tier.Create(new LuaEngineOptions { Output = new StreamOutput(output) });
        engine.Open(Libraries);
        // Opt-in libraries before the host ones, whose package library comes last so package.loaded holds them all.
        foreach (var name in Needs(script))
        {
            if (OptIn.TryGetValue(name, out var library))
            {
                engine.Open(library);
            }
        }

        engine.Open(HostLibraries(TimeZoneOf(script), script));

        var path = Path.Combine(Root, script);
        try
        {
            switch (engine.Load(File.ReadAllBytes(path), "@" + Path.GetFileName(path)))
            {
                case LuaLoadResult.Loaded loaded:
                    engine.Call(loaded.Function);
                    break;
                case LuaLoadResult.Rejected rejected:
                    Append(output, interpreter + ": " + rejected.Message + "\n");
                    break;
            }
        }
        catch (LuaExitException)
        {
            // os.exit: lua.c ends without a word.
        }
        catch (LuaException e) when (e.InnerException is null)
        {
            // lua.c 5.1's report: nothing for nil, the message for a string or number, else a placeholder. luajit.c's
            // traceback handler first replaces a non-string with what its __tostring returns, if that is a string.
            var value = e.Value;
            if (interpreter == "luajit" && !value.IsNil && !value.IsString && !value.IsNumber
                && engine.GetMetatable(value) is { } metatable
                && metatable[engine.CreateString("__tostring")] is { IsNil: false } tostring
                && engine.Call(tostring, value) is { } text && (text.IsString || text.IsNumber))
            {
                value = text;
            }

            if (!value.IsNil)
            {
                var message = value.IsString || value.IsNumber
                    ? engine.ToText(value).AsSpan()
                    : "(error object is not a string)"u8;
                var newline = message.IndexOf((byte)'\n');
                Append(output, interpreter + ": ");
                output.Write(newline < 0 ? message : message[..newline]);
                Append(output, "\n");
            }
        }

        return output.ToArray();
    }

    /// <summary>Runs a script and compares its output with the recorded output: null if the bytes match, else the differing lines.</summary>
    /// <remarks>The recorded output is <see cref="Expected"/>'s; a .luajit file without the pinned header is a difference.</remarks>
    public static string? Check(Tier tier, string script)
    {
        byte[] output;
        string interpreter;
        try
        {
            (output, interpreter) = Expected(script);
        }
        catch (InvalidDataException e)
        {
            return e.Message;
        }

        return Difference(output, Run(tier, script, interpreter));
    }

    /// <summary>Compares the output byte for byte: null if the same, else the differing lines.</summary>
    public static string? Difference(byte[] expected, byte[] actual)
    {
        if (expected.AsSpan().SequenceEqual(actual))
        {
            return null;
        }

        var e = Lines(expected);
        var a = Lines(actual);
        var report = new StringBuilder();
        var shown = 0;
        for (var i = 0; i < Math.Max(e.Length, a.Length) && shown < 30; i++)
        {
            var el = i < e.Length ? e[i] : "<missing>";
            var al = i < a.Length ? a[i] : "<missing>";
            if (el != al)
            {
                report.Append($"line {i + 1}:\n  expected: {el}\n  actual:   {al}\n");
                shown++;
            }
        }

        if (shown == 0)
        {
            report.Append($"the lines match but the bytes differ ({expected.Length} expected, {actual.Length} actual)");
        }

        return report.ToString();
    }

    private static string[] Lines(byte[] bytes) => Encoding.Latin1.GetString(bytes).Split('\n');


    private static void Append(MemoryStream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));
}

/// <summary>A clock stopped at <see cref="Start"/>, in a given zone: what the recorder's scripts may rely on.</summary>
public sealed class ConformanceClock(TimeZoneInfo zone) : TimeProvider
{
    /// <summary>2026-01-01 00:00:00 UTC. Scripts mustn't print the current time, which PUC-Rio takes from the system.</summary>
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => Start;

    public override long GetTimestamp() => 0;
}

/// <summary>The variables the recorder sets: <c>LOOAH_CONFORMANCE=1</c>, and nothing else is visible.</summary>
public sealed class ConformanceEnvironment : ILuaEnvironment
{
    public string? Get(string name) => name == "LOOAH_CONFORMANCE" ? "1" : null;
}

/// <summary>
/// A process that reports a shell, as the recorder's has (<c>os.execute()</c> prints 1), runs nothing and succeeds,
/// and whose <c>exit</c> returns so the script unwinds to the runner.
/// </summary>
public sealed class ConformanceProcess : ILuaProcess
{
    public int Execute(string? command) => command is null ? 1 : 0;

    public void Exit(int code)
    {
    }
}
