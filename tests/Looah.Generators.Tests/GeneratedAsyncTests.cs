using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts that wait for the tasks of AsyncSamples.cs (scheduler, D-096).</summary>
public sealed class GeneratedAsyncTests
{
    private readonly Levels _levels = new();
    private readonly Lua _lua;
    private readonly LuaScheduler _scheduler;
    private readonly List<string> _errors = [];

    public GeneratedAsyncTests()
    {
        _lua = new Lua(new LuaEngineOptions { HandlerError = e => _errors.Add(e.Message) });
        _scheduler = new LuaScheduler(_lua.Engine);
        _lua.Engine.Open(_levels, _scheduler);
    }

    private void Start(string code) => _scheduler.Start(_lua.Compile(code));

    [Fact]
    public void A_job_gets_the_result_when_the_task_is_done()
    {
        Start("print('loading') local l = levels.load('cave') print(l.name) l:save() print('saved') print(l:next_async(2).name)");
        _scheduler.Tick(1);
        Assert.Equal("loading\n", _lua.Output);
        var level = new Level { Name = "cave" };
        _levels.Loading.SetResult(level);
        _scheduler.Tick(1);
        Assert.Equal("loading\ncave\n", _lua.Output);
        level.Saved.SetResult();
        _scheduler.Tick(1);
        Assert.Equal("loading\ncave\nsaved\ncave2\n", _lua.Output);
        Assert.Empty(_errors);
    }

    [Fact]
    public void Results_convert_as_any_others()
    {
        Start("local s = levels.get_scores(7, 8) print(#s, s[1], s[3])");
        Start("print(levels.load('x'))");
        _levels.Scores.SetResult([5]);
        _levels.Loading.SetResult(null);
        _scheduler.RunPending();
        Assert.Equal("3\t5\t8\nnil\n", _lua.Output);
    }

    [Fact]
    public void Overloads_can_wait_or_not()
    {
        _lua.AssertGives("level 3\tnil", "levels.find(3), levels.find('')");
        Start("print(levels.find('!'))");
        _levels.Loading.SetResult(new Level { Name = "cave" });
        _scheduler.RunPending();
        Assert.EndsWith("\ncave!\n", _lua.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_done_already_needs_no_job()
    {
        _lua.AssertGives("0", "select('#', levels.nothing('x'))");
        _lua.AssertGives("false", "(pcall(levels.fail))");
        _lua.AssertFails("can only wait in a scheduled coroutine", "levels.load('cave')");
        _lua.AssertFails("bad argument #1 to 'load' (string expected, got no value)", "levels.load()");
    }

    [Fact]
    public void A_failure_is_the_scripts_error()
    {
        Start("local ok, e = pcall(levels.load, 'cave') print(ok) levels.load('cave')");
        _levels.Loading.SetException(new InvalidOperationException("no such level"));
        _scheduler.RunPending();
        Assert.Equal("false\n", _lua.Output);
        Assert.Contains("no such level", Assert.Single(_errors), StringComparison.Ordinal);
    }
}
