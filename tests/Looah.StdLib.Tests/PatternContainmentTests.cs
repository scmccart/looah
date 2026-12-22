namespace Looah.StdLib.Tests;

/// <summary>
/// One pattern call is bounded (add-string-library D1, D2, D3, D6; script-containment): exponential backtracking
/// and huge patterns fail with "pattern too complex" instead of hanging or overflowing the .NET stack, and the engine
/// stays usable.
/// </summary>
public sealed class PatternContainmentTests
{
    private const int SmallStack = 256 * 1024;

    private static Lua Create(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.String);
        return lua;
    }

    [Fact]
    public void Exponential_backtracking_is_too_complex()
    {
        // PUC-Rio 5.1.5 runs this for minutes (design D2).
        var lua = Create();
        Assert.Equal(
            "false\tpattern too complex\n",
            lua.Run("""print(pcall(string.find, ("a"):rep(5000), ("a?"):rep(5000) .. ("a"):rep(5000)))"""));
        Assert.Equal("2\t3\n", lua.Run("print(string.find('abc', 'bc'))"));
    }

    [Fact]
    public void A_long_set_costs_its_length()
    {
        // Each test of a set scans it, so a 60,000-byte set over a 60,000-byte subject is quadratic work: it must run
        // out of steps rather than run for seconds on few of them (review finding 1).
        var lua = Create();
        Assert.Equal(
            "false\tpattern too complex\n",
            lua.Run("""local set = "[" .. ("b"):rep(60000) .. "]" print(pcall(string.find, ("a"):rep(60000), set))"""));
        Assert.Equal("false\tpattern too complex\n", lua.Run("""print(pcall(string.find, ("a"):rep(60000), "[" .. ("b"):rep(60000) .. "]*$"))"""));
    }

    [Fact]
    public void The_error_has_the_callers_position()
    {
        var lua = Create();
        Assert.Equal(
            "false\ttest:1: pattern too complex\n",
            lua.Run("""print(pcall(function() return ("a"):rep(30):find(("a?"):rep(30) .. ("a"):rep(30)) end))"""));
    }

    [Fact]
    public void A_long_pattern_on_a_small_stack_matches() => TestThread.Run(
        () =>
        {
            // Each a? keeps a backtrack entry, in the engine's buffer rather than on the .NET stack (D1).
            var lua = Create();
            Assert.Equal(
                "1\t100000\n",
                lua.Run("""print(string.find(("a"):rep(100000), ("a?"):rep(100000)))"""));
            Assert.Equal(
                "99999\n",
                lua.Run("""print(#string.match(("a"):rep(100000), ("a?"):rep(100000) .. "$", 2))"""));
            return 0;
        },
        SmallStack);

    [Fact]
    public void A_pattern_past_the_backtrack_cap_is_too_complex() => TestThread.Run(
        () =>
        {
            var lua = Create();
            // One more a? than the backtrack stack holds (StringState.MaxChoices, 2^18 entries).
            const int items = (1 << 18) + 1;
            Assert.Equal(
                "false\tpattern too complex\n",
                lua.Run($"""print(pcall(string.find, ("a"):rep({items}), ("a?"):rep({items})))"""));
            Assert.Equal("1\t3\n", lua.Run("""print(string.find(("a"):rep(3), ("a?"):rep(3)))"""));
            return 0;
        },
        SmallStack);

    [Fact]
    public void A_raised_budget_lets_a_large_honest_pattern_finish()
    {
        // About 2^20 backtracking steps, then a match.
        const string Source = """print(pcall(string.find, ("a"):rep(20), ("a?"):rep(20) .. ("a"):rep(20)))""";
        Assert.Equal("false\tpattern too complex\n", Create(new LuaEngineOptions { MaxPatternSteps = 1_000_000 }).Run(Source));
        Assert.Equal("true\t1\t20\n", Create(new LuaEngineOptions { MaxPatternSteps = 1_000_000_000 }).Run(Source));
    }

    [Fact]
    public void The_budget_counts_each_call_on_its_own()
    {
        // Each gmatch step and each find call has the whole budget; a gsub has one budget for all its matches.
        var lua = Create(new LuaEngineOptions { MaxPatternSteps = 1000 });
        Assert.Equal("400\n", lua.Run("local n = 0 for i = 1, 400 do if string.find(('x'):rep(200), 'x$') then n = n + 1 end end print(n)"));
        Assert.Equal("false\tpattern too complex\n", lua.Run("print(pcall(string.find, ('x'):rep(2000), 'x$'))"));
        Assert.Equal("600\n", lua.Run("local n = 0 for w in string.gmatch(('ab '):rep(600), '%a+') do n = n + 1 end print(n)"));
        Assert.Equal("false\tpattern too complex\n", lua.Run("print(pcall(string.gsub, ('ab '):rep(600), '%a+', 'x'))"));
    }

    [Fact]
    public void A_replacement_function_may_call_gsub()
    {
        var lua = Create();
        Assert.Equal(
            "[a][b] [c][d]\t2\n",
            lua.Run("print(string.gsub('ab cd', '%w+', function(w) return (string.gsub(w, '.', function(c) return '[' .. c .. ']' end)) end))"));
        Assert.Equal(
            "<1 3> <4 6>\t2\n",
            lua.Run("print(string.gsub('ab cd', '%w+', function(w) local a, b = string.find('xab cdx', w) return '<' .. a - 1 .. ' ' .. b .. '>' end))"));
    }

    [Fact]
    public void A_yield_inside_a_replacement_fails()
    {
        // PUC-Rio refuses it too, as "attempt to yield across metamethod/C-call boundary"; the wording is looah's (D6).
        var lua = Create();
        Assert.Equal(
            "false\tattempt to yield across a .NET call boundary\n",
            lua.Run("""
                local co = coroutine.create(function()
                  return string.gsub("ab", "%w", function(c) coroutine.yield(c) end)
                end)
                print(coroutine.resume(co))
                """));
        Assert.Equal("xx\t2\n", lua.Run("print(string.gsub('ab', '%w', 'x'))"));
    }

    [Fact]
    public void A_growing_substitution_stops_at_the_string_limit()
    {
        var lua = Create(new LuaEngineOptions { MaxStringLength = 100_000 });
        Assert.Equal(
            "false\tstring length overflow\t20000\n",
            lua.Run("""
                local s = "ab"
                local ok, e = pcall(function()
                  while true do s = string.gsub(s, ".", "%0%0%0%0%0%0%0%0%0%0") end
                end)
                print(ok, e, #s)
                """));
        Assert.Equal("ok\n", lua.Run("print((string.gsub('o', 'o', 'ok')))"));
    }
}
