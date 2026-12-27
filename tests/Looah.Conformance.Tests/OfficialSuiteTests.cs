using System.Text;
using System.Text.RegularExpressions;

namespace Looah.Conformance.Tests;

/// <summary>
/// The official Lua 5.1 test suite, on every tier (testing R2, R3), and its runner. The build-time tier has none of its
/// files here, as some aren't UTF-8: Looah.Generators.Tests runs them compiled.
/// </summary>
public sealed class OfficialSuiteTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var tier in Tier.All.Where(tier => tier.Compiled.Count == 0))
        {
            foreach (var file in OfficialSuite.Files)
            {
                data.Add(tier.Name, file.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Runs_to_its_end(string tier, string file)
    {
        var known = OfficialSuite.KnownFailures.GetValueOrDefault(file);
        switch (OfficialSuite.Run(Tier.All.Single(t => t.Name == tier), OfficialSuite.Files.Single(f => f.Name == file)))
        {
            case OfficialResult.Skipped skipped:
                Assert.Skip($"{skipped.Skip.Category}: {skipped.Skip.Reason}");
                break;
            case OfficialResult.Passed passed:
                Attach(passed.Output);
                Assert.True(known is null, $"{file} passes now: remove it from official-known-failures.txt ({known?.Reason}).");
                break;
            case OfficialResult.Failed failed:
                Attach(failed.Output);
                if (known is not null && failed.Line == known.Line)
                {
                    Assert.Skip($"known failure at line {known.Line}: {known.Reason}");
                }

                Assert.Fail(known is null
                    ? failed.Error
                    : $"{file} is known to fail at line {known.Line} ({known.Reason}), but failed elsewhere:\n{failed.Error}");
                break;
        }

        // Kept with the test's result, not compared: the files print progress, timings and addresses.
        static void Attach(string output) => TestContext.Current.AddAttachment("output", output);
    }

    [Fact]
    public void The_files_are_the_ones_all_lua_runs()
    {
        var all = File.ReadAllText(Path.Combine(OfficialSuite.Root, "all.lua"), Encoding.Latin1);
        var run = Regex.Matches(all, @"(?:dofile|loadfile)\('(\w+\.lua)'\)").Select(match => match.Groups[1].Value);
        Assert.Equal(run, OfficialSuite.Files.Select(file => file.Name));
    }

    [Fact]
    public void Every_skip_and_known_failure_names_a_file_that_runs()
    {
        var files = OfficialSuite.Files.Select(file => file.Name).ToHashSet();
        Assert.All(OfficialSuite.Skips, skip => Assert.Contains(skip.File, files));
        Assert.All(OfficialSuite.KnownFailures.Keys, file => Assert.Contains(file, files));
    }

    [Fact]
    public void Whole_files_that_need_testC_or_the_lua_executable_are_skipped_with_their_reasons()
    {
        var whole = OfficialSuite.Skips.Where(skip => skip.IsWholeFile).ToDictionary(skip => skip.File);
        Assert.Equal(["api.lua", "code.lua", "main.lua"], whole.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(("internal", "internal", "standalone"),
            (whole["api.lua"].Category, whole["code.lua"].Category, whole["main.lua"].Category));
        Assert.All(whole.Values, skip =>
        {
            var result = OfficialSuite.Run(Tier.All[0], OfficialSuite.Files.Single(file => file.Name == skip.File));
            Assert.Equal(skip, Assert.IsType<OfficialResult.Skipped>(result).Skip);
        });
    }

    [Fact]
    public void A_file_that_raises_fails_with_its_error_and_the_line_of_its_main_chunk()
    {
        var failed = Assert.IsType<OfficialResult.Failed>(RunOne("sort.lua", """
            print "before"
            local function f()
              error "broken"
            end
            f()
            """));
        Assert.StartsWith("sort.lua:3: broken\nstack traceback:", failed.Error);
        Assert.Equal(5, failed.Line);
        Assert.Equal("before\n", failed.Output);
    }

    [Theory]
    [InlineData("events.lua", "return 11", "returned 11, not 12")]
    [InlineData("events.lua", "", "returned nil, not 12")]
    [InlineData("calls.lua", "deep = nil; return deep", "not the global 'deep'")]
    [InlineData("big.lua", "return 'a'", "Completed with a, not Yielded with 'b'")]
    [InlineData("big.lua", "coroutine.yield 'b'; error 'late'", "big.lua:1: late")]
    [InlineData("sort.lua", "x = = 1", "unexpected symbol near '='")]
    [InlineData("sort.lua", "os.exit(0)", nameof(LuaExitException))]
    public void A_file_that_ends_otherwise_than_all_lua_expects_fails(string file, string source, string error) =>
        Assert.Contains(error, Assert.IsType<OfficialResult.Failed>(RunOne(file, source)).Error);

    [Theory]
    [InlineData("events.lua", "return 12")]
    [InlineData("calls.lua", "function deep() end return deep")]
    [InlineData("big.lua", "coroutine.yield 'b'; return 'a'")]
    public void A_file_that_ends_as_all_lua_expects_passes(string file, string source) =>
        Assert.IsType<OfficialResult.Passed>(RunOne(file, source));

    [Fact]
    public void Files_see_what_all_lua_sets_up() =>
        Assert.IsType<OfficialResult.Passed>(RunOne("sort.lua", """
            assert(_U == true and T == nil and arg == nil and package.path == "?;./?.lua")
            Message "heard"
            assert(os.execute() == 0 and os.execute "true" == -1 and os.getenv "PATH" == nil)
            for _, name in ipairs {"string", "math", "table", "io", "os", "debug", "coroutine", "package"} do
              assert(require(name) == _G[name])
            end
            assert(io.open("libs/P1/x", "w")):close()
            """));

    [Fact]
    public void A_file_leaves_nothing_outside_its_temporary_directory_which_is_deleted()
    {
        using var scratch = new ScratchSuite("sort.lua", """
            assert(io.open("sort.lua", "w")):write "overwritten"
            assert(io.open("left.txt", "w")):write "left open"
            assert(os.tmpname())
            assert(not io.open("../outside.txt", "w"))
            """);
        Assert.IsType<OfficialResult.Passed>(scratch.Run());
        Assert.Empty(Directory.EnumerateFileSystemEntries(scratch.Temporary));
        Assert.Equal(["sort.lua"], Directory.EnumerateFileSystemEntries(scratch.Root).Select(Path.GetFileName));
        Assert.StartsWith("assert(io.open(", File.ReadAllText(Path.Combine(scratch.Root, "sort.lua")));
    }

    private static OfficialResult RunOne(string file, string source)
    {
        using var scratch = new ScratchSuite(file, source);
        return scratch.Run();
    }
}

/// <summary>A suite of one file, and an empty directory for the runner to work in, both deleted afterwards.</summary>
internal sealed class ScratchSuite : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("looah-scratch-suite-").FullName;
    private readonly string _file;

    public ScratchSuite(string file, string source)
    {
        _file = file;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Temporary);
        File.WriteAllText(Path.Combine(Root, file), source.ReplaceLineEndings("\n"));
    }

    public string Root => Path.Combine(_directory, "suite");

    public string Temporary => Path.Combine(_directory, "temporary");

    public OfficialResult Run(params string[] skips) =>
        OfficialSuite.Run(
            Tier.All[0], OfficialSuite.Files.Single(file => file.Name == _file), OfficialSkipList.Parse(skips), Root, Temporary);

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
