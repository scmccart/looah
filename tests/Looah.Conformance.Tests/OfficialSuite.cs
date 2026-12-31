using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Looah.Tests;

namespace Looah.Conformance.Tests;

/// <summary>How running an official suite file ended.</summary>
public abstract record OfficialResult
{
    private OfficialResult()
    {
    }

    /// <summary>The file ran to its end, and gave <c>all.lua</c> what it expects.</summary>
    /// <param name="Output">What it printed.</param>
    public sealed record Passed(string Output) : OfficialResult;

    /// <summary>The file raised an error nothing caught, didn't compile, or gave <c>all.lua</c> something else.</summary>
    /// <param name="Error">The error, with its Lua traceback.</param>
    /// <param name="Line">The line of the file's main chunk it stopped at, or null if the error doesn't say.</param>
    /// <param name="Output">What it printed before that.</param>
    public sealed record Failed(string Error, int? Line, string Output) : OfficialResult;

    /// <summary>The skip list skips the whole file.</summary>
    public sealed record Skipped(OfficialSkip Skip) : OfficialResult;
}

/// <summary>A file <c>all.lua</c> runs, and what <c>all.lua</c> expects of it.</summary>
/// <param name="Name">The file's name.</param>
/// <param name="Drive">Runs its main function; returns what was wrong with its results, or null.</param>
public sealed record OfficialFile(string Name, Func<LuaEngine, LuaFunction, string?> Drive);

/// <summary>
/// Runs the files of the official Lua 5.1 test suite as <c>all.lua</c> does, each in an engine and a temporary directory
/// of its own (add-official-test-suite D2).
/// </summary>
/// <remarks>
/// <para>
/// What <c>all.lua</c> sets up is in <see cref="Setup"/>, but for two things looah can't have: its <c>dofile</c>, which
/// sends each file through <c>string.dump</c> (D-062), and its userdata with a <c>__gc</c> that remakes itself (D-031).
/// </para>
/// <para>The NativeAOT harness compiles this file too, so it must not use xunit.</para>
/// </remarks>
public static class OfficialSuite
{
    // As all.lua's first lines, after what its README and its distribution page say to set from outside.
    // Then what gc.lua:204-212 needs: a script can't stop .NET's collector (D-065), so userdata made meanwhile are kept.
    private const string Setup = """
        _U = true
        package.path = "?;./?.lua"
        math.randomseed(0)
        collectgarbage("setstepmul", 180)
        collectgarbage("setpause", 190)
        assert(os.setlocale "C")
        function Message(text) print(text) end
        do
          local collect, make, kept = collectgarbage, newproxy, nil
          function collectgarbage(option, ...)
            if option == "stop" then
              kept = kept or {}
            elseif option == nil or option == "collect" or option == "step" or option == "restart" then
              kept = nil
            end
            return collect(option, ...)
          end
          function newproxy(...)
            local made = make(...)
            if kept then kept[#kept + 1] = made end
            return made
          end
        end
        """;

    private const int StackSize = 16 * 1024 * 1024;

    /// <summary>The files <c>all.lua</c> runs, in its order.</summary>
    public static IReadOnlyList<OfficialFile> Files { get; } =
    [
        new("main.lua", RunToEnd),
        new("gc.lua", RunToEnd),
        new("db.lua", RunToEnd),
        new("calls.lua", ReturnDeep),
        new("strings.lua", RunToEnd),
        new("literals.lua", RunToEnd),
        new("attrib.lua", Return(27)),
        new("locals.lua", Return(5)),
        new("constructs.lua", RunToEnd),
        new("code.lua", RunToEnd),
        new("big.lua", YieldBThenReturnA),
        new("nextvar.lua", RunToEnd),
        new("pm.lua", RunToEnd),
        new("api.lua", RunToEnd),
        new("events.lua", Return(12)),
        new("vararg.lua", RunToEnd),
        new("closure.lua", RunToEnd),
        new("errors.lua", RunToEnd),
        new("math.lua", RunToEnd),
        new("sort.lua", RunToEnd),
        new("verybig.lua", Return(10)),
        new("files.lua", RunToEnd),
    ];

    /// <summary>The vendored suite, beside the test assembly.</summary>
    public static string Root => Path.Combine(AppContext.BaseDirectory, "lua5.1-tests");

    /// <summary>The lines of the suite that are skipped, and why.</summary>
    public static IReadOnlyList<OfficialSkip> Skips { get; } =
        OfficialSkipList.Parse(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "official-skips.txt")));

    /// <summary>The files that known bugs stop, by name.</summary>
    public static IReadOnlyDictionary<string, OfficialKnownFailure> KnownFailures { get; } =
        OfficialSkipList.ParseKnownFailures(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "official-known-failures.txt")));

    /// <summary>Runs <paramref name="file"/> on <paramref name="tier"/>, without the lines the skip list names.</summary>
    public static OfficialResult Run(Tier tier, OfficialFile file) => Run(tier, file, Skips, Root, Path.GetTempPath());

    /// <summary>
    /// Runs <paramref name="file"/> of the suite in <paramref name="root"/>, over a copy of it made inside
    /// <paramref name="temporary"/> and deleted afterwards.
    /// </summary>
    /// <exception cref="OfficialListException">An entry of <paramref name="skips"/> doesn't match the file.</exception>
    public static OfficialResult Run(
        Tier tier, OfficialFile file, IReadOnlyList<OfficialSkip> skips, string root, string temporary)
    {
        if (OfficialSkipList.Apply(skips, file.Name, File.ReadAllBytes(Path.Combine(root, file.Name)), out var source) is { } whole)
        {
            return new OfficialResult.Skipped(whole);
        }

        var directory = Path.Combine(temporary, $"looah-official-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(root, directory);
            Directory.CreateDirectory(Path.Combine(directory, "libs", "P1")); // empty in the archive, so git can't hold it
            return TestThread.Run(() => RunHere(tier, file, source, directory), StackSize);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static OfficialResult RunHere(Tier tier, OfficialFile file, byte[] source, string directory)
    {
        var printed = new MemoryStream();
        try
        {
            var output = new LuaStreamOutput(printed);
            using var engine = tier.Create(new LuaEngineOptions { Output = output });
            Open(engine, directory, output);
            engine.Call(Compile(tier, engine, Encoding.UTF8.GetBytes(Setup), "=setup"));
            return file.Drive(engine, Compile(tier, engine, source, "@" + file.Name)) is { } problem
                ? Fail(problem, null)
                : new OfficialResult.Passed(Text());
        }
        catch (LuaException e)
        {
            return Fail(e.InnerException is null ? e.Message : e.ToString(), e.LuaTraceback);
        }
        catch (Exception e)
        {
            // Anything else is a bug in looah, or os.exit, which would end the suite early. It fails this file only.
            return Fail(e.ToString(), null);
        }

        OfficialResult.Failed Fail(string error, string? traceback) =>
            new(traceback is null ? error : error + "\n" + traceback, MainChunkLine(file.Name, error, traceback), Text());

        // Latin-1, so every byte the suite prints stays one character.
        string Text() => Encoding.Latin1.GetString(printed.ToArray());
    }

    private static void Open(LuaEngine engine, string directory, ILuaOutput output)
    {
        var files = new LuaFolder(directory);
        var io = new LuaIoOptions { ErrorOutput = output };
        engine.Open(Conformance.Libraries);
        engine.Open(LuaLibraries.Debug);
        engine.Open(Conformance.HostLibraries(files, io, TimeZoneInfo.Utc, new NoEnvironment(), new NoProcess()));
    }

    private static LuaFunction Compile(Tier tier, LuaEngine engine, byte[] source, string chunkName) =>
        tier.Load(engine, source, chunkName) switch
        {
            LuaLoadResult.Loaded loaded => loaded.Function,
            LuaLoadResult.Rejected rejected => throw new LuaException(
                $"{rejected.Message}\n(the file doesn't compile; if it has skipped lines, each entry must cover whole statements)"),
            _ => throw new System.Diagnostics.UnreachableException(),
        };

    // The outermost level of the file in the traceback, which is its main chunk; without one, where the message says.
    private static int? MainChunkLine(string file, string error, string? traceback)
    {
        var name = Regex.Escape(file);
        var match = traceback is null ? Match.Empty : Regex.Matches(traceback, $@"^\s*{name}:(\d+):", RegexOptions.Multiline).LastOrDefault() ?? Match.Empty;
        if (!match.Success)
        {
            match = Regex.Match(error, $@"^{name}:(\d+):");
        }

        return match.Success ? int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture) : null;
    }

    private static string? RunToEnd(LuaEngine engine, LuaFunction main)
    {
        engine.Call(main);
        return null;
    }

    private static Func<LuaEngine, LuaFunction, string?> Return(double expected) => (engine, main) =>
    {
        var result = engine.Call(main);
        return result.IsNumber && result.AsNumber() == expected ? null : $"it returned {result}, not {expected}";
    };

    private static string? ReturnDeep(LuaEngine engine, LuaFunction main)
    {
        var result = engine.Call(main);
        var deep = engine.Globals[engine.CreateString("deep")];
        return !deep.IsNil && result.Equals(deep) ? null : $"it returned {result}, not the global 'deep' ({deep})";
    }

    private static string? YieldBThenReturnA(LuaEngine engine, LuaFunction main)
    {
        var thread = engine.CreateThread(main);
        return Step(LuaResumeKind.Yielded, "b") ?? Step(LuaResumeKind.Completed, "a");

        string? Step(LuaResumeKind kind, string expected)
        {
            var values = new LuaValue[1];
            var result = thread.Resume([], values);
            if (result.Kind == LuaResumeKind.Failed)
            {
                throw result.Exception ?? new LuaException(result.Error);
            }

            return result.Kind == kind && values[0].IsString && values[0].ToString() == expected
                ? null
                : $"it {result.Kind} with {values[0]}, not {kind} with '{expected}'";
        }
    }

    /// <summary>Copies what is in <paramref name="from"/> into <paramref name="to"/>, which is made if it isn't there.</summary>
    internal static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var directory in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }

    private sealed class NoEnvironment : ILuaEnvironment
    {
        public string? Get(string name) => null;
    }

    // Refuses every command, and has no shell. Exit returns, so os.exit unwinds to the runner, which counts it a failure.
    private sealed class NoProcess : ILuaProcess
    {
        public int Execute(string? command) => command is null ? 0 : -1;

        public void Exit(int code)
        {
        }
    }
}
