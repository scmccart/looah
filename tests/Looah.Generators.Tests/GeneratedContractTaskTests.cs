using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts' tables as the interfaces of ContractTaskSamples.cs, whose methods return tasks (generated-contracts, D-108).</summary>
#pragma warning disable xUnit1031 // A task is done when its result is read.
public sealed class GeneratedContractTaskTests
{
    private const string Class = """
        Quest = {} Quest.__index = Quest
        function Quest:travel(to, seconds) print('to', to) wait(seconds) print('at', to) return #self.name + #to end
        function Quest:rest(seconds) wait(seconds) self.rested = true return 'dropped' end
        function Quest:find(among) wait(1) return self.lost and among or nil end
        function Quest:save() wait() print('saved') end
        function Quest:dispose_async() wait(1) print('gone') end
        q = setmetatable({ name = 'ring' }, Quest)

        """;

    private readonly Lua _lua = new();
    private readonly LuaScheduler _scheduler;

    public GeneratedContractTaskTests()
    {
        _scheduler = new LuaScheduler(_lua.Engine);
        _lua.Engine.Open(_scheduler);
    }

    private IQuest Quest(string code = "")
    {
        _lua.Engine.RegisterContract<IQuest, IQuestLua>(_scheduler);
        return _lua.Engine.Invoke<IQuest>(_lua.Compile($"{Class} {code} return q"));
    }

    [Fact]
    public void A_method_runs_until_the_script_waits_and_the_task_until_it_returns()
    {
        var travel = Quest().Travel("cave", 2);
        Assert.Equal("to\tcave\n", _lua.Output);
        _scheduler.Tick(1);
        Assert.False(travel.IsCompleted);
        _scheduler.Tick(1);
        Assert.Equal("to\tcave\nat\tcave\n", _lua.Output);
        Assert.Equal(8, travel.Result);
        Assert.Equal(0, _scheduler.Count);
    }

    [Fact]
    public void Each_kind_of_task_can_be_returned()
    {
        var quest = Quest();
        var beacon = new Beacon();
        var rest = quest.Rest(1);
        var nothing = quest.Find(beacon).AsTask();
        _lua.Run("q.lost = true");
        var found = quest.Find(beacon).AsTask();
        var save = quest.Save().AsTask();
        var gone = quest.DisposeAsync().AsTask();
        Assert.All<Task>([rest, nothing, found, save, gone], t => Assert.False(t.IsCompleted));
        _scheduler.Tick(1);
        Assert.All<Task>([rest, nothing, found, save, gone], t => Assert.True(t.IsCompletedSuccessfully));
        _lua.AssertGives("true", "q.rested");
        Assert.Same(beacon, found.Result);
        Assert.Same(beacon, nothing.Result); // the entry was changed before the function read it
        Assert.StartsWith("gone\nsaved\n", _lua.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_function_that_doesnt_wait_is_done_at_once() =>
        Assert.Equal(7, Quest("function q:travel() return 7 end").Travel("", 0).Result);

    [Fact]
    public void Each_interface_has_its_own_scheduler()
    {
        var menus = new LuaScheduler(_lua.Engine);
        _lua.Engine.RegisterContract<IMenu, IMenuLua>(menus);
        var menu = _lua.Engine.Invoke<IMenu>(_lua.Compile("return { choose = function(among) wait(1) return among[2] end }"));
        var travel = Quest().Travel("cave", 1);
        var choice = menu.Choose(["yes", "no"]);
        menus.Tick(1);
        Assert.Equal("no", choice.Result);
        Assert.False(travel.IsCompleted);
        _scheduler.Tick(1);
        Assert.True(travel.IsCompletedSuccessfully);
    }

    [Fact]
    public void The_scheduler_can_be_exchanged()
    {
        var quest = Quest();
        var later = new LuaScheduler(_lua.Engine);
        _lua.Engine.RegisterContract<IQuest, IQuestLua>(later);
        var travel = quest.Travel("cave", 1);
        later.Tick(1);
        Assert.True(travel.IsCompletedSuccessfully);
    }

    [Fact]
    public void Registering_needs_a_scheduler_of_the_engine()
    {
        Assert.Contains("methods that return a task", Assert.Throws<ArgumentException>(() => _lua.Engine.RegisterContract<IQuest, IQuestLua>()).Message, StringComparison.Ordinal);
        var other = new LuaScheduler(new Lua().Engine);
        Assert.Contains("another engine", Assert.Throws<ArgumentException>(() => _lua.Engine.RegisterContract<IQuest, IQuestLua>(other)).Message, StringComparison.Ordinal);
        _lua.Engine.RegisterContract<IFormatter, IFormatterLua>(_scheduler); // one that needs none

        IQuest quest = new IQuestLua(_lua.Engine, _lua.Engine.Invoke<LuaTable>(_lua.Compile(Class + " return q")));
        Assert.Contains("IQuest that returns a task needs a scheduler", Assert.Throws<InvalidOperationException>(() => { _ = quest.Travel("", 0); }).Message, StringComparison.Ordinal);
    }

    // As C#'s own async methods do, also for what goes wrong before there is a job.
    [Theory]
    [InlineData("Quest.travel = nil", "'travel' of IQuest is nil where a function was expected")]
    [InlineData("Quest.travel = setmetatable({}, { __call = 1 })", "'travel' of IQuest is a table where a function was expected")]
    [InlineData("Quest.travel = nil setmetatable(Quest, { __index = function() error('unknown', 0) end })", "unknown")]
    [InlineData("function q:travel() error('oops', 0) end", "oops")]
    [InlineData("function q:travel() wait(1) error('late', 0) end", "late")]
    [InlineData("function q:travel() wait(1) return 'x' end", "is a string where a whole number that fits int was expected")]
    [InlineData("function q:travel() end", "is nil where a whole number that fits int was expected")]
    public void Errors_fail_the_task(string code, string expected)
    {
        var travel = Quest(code).Travel("", 0);
        _scheduler.Tick(1);
        Assert.Contains(expected, Assert.IsType<LuaException>(travel.Exception?.InnerException).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Errors_fail_a_value_task()
    {
        var quest = Quest("Quest.save = nil Quest.find = 1");
        Assert.True(quest.Save().IsFaulted);
        Assert.True(quest.Find(new Beacon()).IsFaulted);
    }

    [Fact]
    public void Bodies_run_for_what_the_table_lacks()
    {
        var quest = Quest();
        Assert.Equal(6, quest.Reward(3).Result);
        Assert.True(quest.Fail().IsFaulted);
        var text = quest.Describe();
        Assert.Equal("to\thome\n", _lua.Output);
        Assert.False(text.IsCompleted);
        _lua.Run("function q:reward(gold) wait(1) return -gold end function q:describe() return 'x' end");
        var reward = quest.Reward(3);
        Assert.Equal("x", quest.Describe().Result);
        _scheduler.Tick(1);
        Assert.Equal(-3, reward.Result);
    }

    [Fact]
    public void A_table_that_can_be_called_is_called_as_in_Lua()
    {
        var travel = Quest("q.travel = setmetatable({ n = 5 }, { __call = function(t, self, to) wait(1) return t.n + #self.name + #to end })").Travel("cave", 0);
        _scheduler.Tick(1);
        Assert.Equal(13, travel.Result);
    }

    [Fact]
    public void Disposing_the_scheduler_cancels()
    {
        var quest = Quest();
        var travel = quest.Travel("cave", 1);
        _scheduler.Dispose();
        Assert.True(travel.IsCanceled);
        Assert.Throws<ObjectDisposedException>(() => { _ = quest.Travel("cave", 1); });
    }

    [Fact]
    public void Another_job_can_await_the_task()
    {
        _ = Quest();
        _lua.Set("host", _lua.Engine.Binding<QuestHost.LuaBinding>().ToLua(new QuestHost()));
        _scheduler.Start(_lua.Compile("print(host:send(q))"));
        _scheduler.Tick(1);
        _scheduler.RunPending();
        Assert.Equal("to\tcave\nat\tcave\n8\n", _lua.Output);
    }

    // An error of a call that fails a task doesn't unwind, so calls could go on without end, and without an instruction.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Calls_that_make_calls_are_stopped_by_the_count_hook(bool isAsync)
    {
        var quest = Quest();
        var calls = 0;
        async Task TwiceAsync() => await Task.WhenAll(quest.Rest(0), quest.Rest(0));
        var twice = _lua.Engine.CreateFunction("twice", (ref LuaCallContext c) =>
        {
            Interlocked.Increment(ref calls);
            if (isAsync)
            {
                return c.Await(TwiceAsync());
            }

            _ = quest.Rest(0);
            _ = quest.Rest(0);
            return 0;
        });
        _lua.Set("twice", twice);
        _lua.Run("q.rest = twice");
        StopAfter(10_000);
        Assert.Throws<LuaExitException>(() => { _ = quest.Rest(0); });
        Assert.InRange(calls, 4_500, 5_500); // half of what is started is refused, at the nesting limit
        Assert.Equal(0, _scheduler.Count);
    }

    [Fact]
    public void Bodies_that_make_calls_are_stopped_by_the_count_hook()
    {
        _lua.Engine.RegisterContract<IFork, IForkLua>(_scheduler);
        var fork = _lua.Engine.Invoke<IFork>(_lua.Compile("local t = {} t.next = t return t"));
        StopAfter(10_000);
        Assert.Throws<LuaExitException>(() => { _ = fork.Walk(); });
        Assert.Throws<LuaExitException>(() => { _ = fork.Run(); });
        Assert.Throws<LuaExitException>(() => { _ = fork.Count(); });
        _scheduler.Tick(1); // not refused: nothing runs any more
    }

    // The lookup makes the calls, so no job ever starts.
    [Fact]
    public void Lookups_that_make_calls_are_stopped_by_the_count_hook()
    {
        var quest = Quest();
        _lua.Set("twice", _lua.Engine.CreateFunction("twice", (ref LuaCallContext c) =>
        {
            _ = quest.Rest(0);
            _ = quest.Rest(0);
            return 0;
        }));
        _lua.Run("setmetatable(q, { __index = twice })");
        StopAfter(10_000);
        Assert.Throws<LuaExitException>(() => { _ = quest.Rest(0); });
        _scheduler.Tick(1);
    }

    private void StopAfter(int count) =>
        _lua.Engine.MainThread.SetHook(_lua.Engine.CreateFunction("stop", (ref LuaCallContext _) => throw new LuaExitException(1)), LuaHookMask.Count, count);

    [Fact]
    public void Calls_count_toward_the_count_hook()
    {
        var quest = Quest("q.rest = tostring");
        var hooks = 0;
        _lua.Set("many", _lua.Engine.CreateFunction("many", (ref LuaCallContext c) =>
        {
            for (var i = 0; i < 1000; i++)
            {
                Assert.True(quest.Rest(0).IsCompletedSuccessfully);
            }

            return 0;
        }));
        _lua.Engine.MainThread.SetHook(_lua.Engine.CreateFunction("hook", (ref _) => ++hooks * 0), LuaHookMask.Count, 100);
        _lua.Run("many() for i = 1, 1000 do end"); // the loop pays off what is owed
        Assert.InRange(hooks, 20, 22);
    }
}
