using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// The memory budget and weak keys (D-080, D-081). A weak key's value is held until .NET has collected the key, so the
/// budget forces a collection before it refuses, when that could help, and not more often than scripts allocate. Counted
/// in collections, not seconds. These run alone, as other tests' collections would do its work.
/// </summary>
[Collection(nameof(ProcessMemory))]
public sealed class WeakBudgetTests
{
    private const string Refused = "not enough memory";
    private const long Megabyte = 1 << 20;

    // A memo table filled with entries that leads nowhere but through their keys; old, so that no quick collection
    // finds them dead. The keys are then dropped.
    private const string OldMemo = """
        memo, keys = setmetatable({}, { __mode = 'k' }), {}
        for i = 1, 30 do local k = {} keys[i] = k memo[k] = make(100000) end
        old()
        keys = nil
        """;

    // Each entry's value leads to its key, so nothing collects it.
    private const string Cycles = """
        memo = setmetatable({}, { __mode = 'k' })
        function grow() for i = 1, 1e9 do local k = {} memo[k] = { k, make(1000) } end end
        """;

    private static LuaEngine Engine(bool allowCollect = true)
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxMemory = 4 * Megabyte, AllowCollect = allowCollect });
        engine.Globals[engine.CreateString("make")] = engine.CreateFunction("make", static (ref LuaCallContext c) =>
            c.Return(c.Engine.CreateString(new byte[(int)c.CheckInt(0)])));
        engine.Globals[engine.CreateString("old")] = engine.CreateFunction("old", static (ref LuaCallContext c) =>
        {
            GC.Collect();
            GC.Collect();
            return 0;
        });
        return engine;
    }

    [Fact]
    public void Values_of_dead_weak_keys_are_collected_before_a_script_is_refused()
    {
        var engine = Engine();
        engine.Eval(OldMemo);
        var before = GC.CollectionCount(2);
        engine.Eval("hold = {} for i = 1, 20 do hold[i] = make(100000) end");
        Assert.True(engine.Memory.Collections == 1 || GC.CollectionCount(2) > before);
        Assert.InRange(engine.MeasureMemory(), 2_000_000, 2_500_000);
    }

    [Fact]
    public void A_host_that_lets_scripts_cause_no_collection_gets_none()
    {
        var engine = Engine(allowCollect: false);
        engine.Eval(OldMemo);
        var before = GC.CollectionCount(2);
        var refused = engine.Eval("hold = {} return pcall(function() for i = 1, 20 do hold[i] = make(100000) end end)");
        Assert.Equal(0, engine.Memory.Collections);
        Assert.SkipUnless(GC.CollectionCount(2) == before, "The runtime collected during the test.");
        Assert.Equal("false\t" + Refused, refused);
    }

    [Fact]
    public void A_memo_table_of_large_values_can_be_churned()
    {
        var engine = Engine();
        engine.Eval("local memo = setmetatable({}, { __mode = 'k' }) for i = 1, 20000 do memo[{}] = make(50000) end");
        var allowed = (20_000 * 50_100L / (4 * Megabyte / MemoryBudget.SlackDivisor)) + 1;
        Assert.InRange(engine.Memory.Collections, 0, allowed);
    }

    [Fact]
    public void A_value_that_leads_to_its_own_key_counts()
    {
        var engine = Engine();
        engine.Eval(Cycles);
        Assert.Equal("false\t" + Refused, engine.Eval("return pcall(grow)"));
        Assert.InRange(engine.MeasureMemory(), 3 * Megabyte, 5 * Megabyte);
        engine.Globals[engine.CreateString("memo")] = LuaValue.Nil;
        Assert.InRange(engine.MeasureMemory(), 0, Megabyte / 2);
    }

    [Theory]
    [InlineData("grow()")]
    [InlineData("make(3000000)")]   // never allocated, so not charged
    [InlineData("local t = {} for i = 1, 100 do t[i] = {} end grow()")]
    public void Retrying_at_the_limit_collects_only_as_often_as_memory_is_charged(string attempt)
    {
        const int Tries = 200;
        var engine = Engine();
        engine.Eval($"{Cycles} function try() {attempt} end function retry(n) for i = 1, n do if pcall(try) then done = true end end end pcall(grow)");
        var measured = engine.Memory.Measurements;
        var collected = engine.Memory.Collections;
        engine.Call(engine.Globals[engine.CreateString("retry")], Tries);
        Assert.True(engine.Globals[engine.CreateString("done")].IsNil);
        Assert.True(engine.Memory.Measurements - measured >= Tries);

        // Each try charges less than a tenth of what lets the budget collect again.
        Assert.InRange(engine.Memory.Collections - collected, 0, (Tries / 10) + 1);
    }

    [Fact]
    public void Nothing_is_collected_when_that_cannot_make_room()
    {
        var engine = Engine();
        engine.Eval("memo, k = setmetatable({}, { __mode = 'k' }), {} memo[k] = make(100000) hold = {}");
        engine.Eval("local function fill() for i = 1, 1e9 do hold[#hold + 1] = make(1000) end end for i = 1, 100 do pcall(fill) end");
        Assert.True(engine.Memory.Measurements >= 100);

        // Once at most: when the last 100,000 bytes were what was missing.
        Assert.InRange(engine.Memory.Collections, 0, 1);
    }

    [Fact]
    public void A_collection_counts_toward_the_hosts_count_hook()
    {
        (int Events, int Collections) Run(bool allowCollect)
        {
            var engine = Engine(allowCollect);
            engine.Eval(Cycles + " function last() pcall(grow) for i = 1, 5000000 do end end");
            var events = 0;
            var hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
            {
                events++;
                return 0;
            });
            engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
            engine.Call(engine.Globals[engine.CreateString("last")]);
            return (events, engine.Memory.Collections);
        }

        var with = Run(allowCollect: true);
        var without = Run(allowCollect: false);
        Assert.Equal(1, with.Collections);
        Assert.Equal(0, without.Collections);

        // About 3,500 entries of three objects: some 90,000 steps for a measurement, two more of those for the
        // collection, and one to measure again. An event is 100 steps.
        Assert.InRange(with.Events - without.Events, 1500, 5000);
    }

    // A sweep in the middle of a table's own growth must lose no live entry.
    [Fact]
    public void A_weak_table_that_makes_the_budget_collect_keeps_its_live_entries()
    {
        var engine = Engine();
        Assert.Equal("true", engine.Eval("""
            local kept, w = {}, setmetatable({}, { __mode = 'k' })
            local ok = pcall(function()
              for i = 1, 1e9 do local k = {} w[k] = { k } if i % 10 == 0 then kept[#kept + 1] = k end w[{}] = {} end
            end)
            for i, k in ipairs(kept) do if w[k][1] ~= k then return i end end
            local n = 0
            for k, v in pairs(w) do n = n + 1 end
            return not ok and n >= #kept
            """));
    }
}
