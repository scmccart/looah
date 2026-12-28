using Looah.Interop;
using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>Lua tables as .NET interfaces, with a contract as the generator writes them (generated-contracts; D-095).</summary>
[Collection(nameof(ProcessMemory))]
public sealed class ContractTests
{
    private const string Goblin = """
        Goblin = {} Goblin.__index = Goblin
        function Goblin.new(name) return setmetatable({ name = name, hits = 0 }, Goblin) end
        function Goblin:score(hp) return hp * 2 + self.hits end
        function Goblin:hit(n) self.hits = self.hits + n end
        g = Goblin.new('grub')
        """;

    private readonly LuaEngine _engine = TestLua.Engine();

    private interface IEnemy
    {
        double Mood { get; set; }

        double Score(double hp);

        void Hit(double amount);
    }

    private sealed class EnemyLua(LuaEngine engine, LuaTable table) : LuaContract(engine, table), ILuaContract<EnemyLua>, IEnemy
    {
        static ReadOnlySpan<string> ILuaTableKeys.Keys => new[] { "mood", "score", "hit" };

        static EnemyLua ILuaContract<EnemyLua>.Create(LuaEngine engine, LuaTable table) => new(engine, table);

        double IEnemy.Mood
        {
            get => Read<EnemyLua, double, LuaValueMarshaler<double>>(0, "IEnemy", Find<EnemyLua>(0));
            set => Write<EnemyLua, double, LuaValueMarshaler<double>>(0, value);
        }

        double IEnemy.Score(double hp) =>
            Call<EnemyLua, double, LuaValueMarshaler<double>>(1, "IEnemy", Find<EnemyLua>(1), new LuaValue(Table), hp);

        void IEnemy.Hit(double amount) => Call<EnemyLua>(2, "IEnemy", Find<EnemyLua>(2), new LuaValue(Table), amount);
    }

    private sealed class Other : IEnemy
    {
        public double Mood { get; set; }

        public double Score(double hp) => 0;

        public void Hit(double amount)
        {
        }
    }

    private IEnemy Enemy(string code)
    {
        _engine.RegisterContract<IEnemy, EnemyLua>();
        return _engine.Invoke<IEnemy>(_engine.Compile(code));
    }

    [Fact]
    public void Methods_are_found_as_scripts_find_them()
    {
        var enemy = Enemy(Goblin + " return g");
        Assert.Equal(10, enemy.Score(5));
        enemy.Hit(3);
        Assert.Equal(13, enemy.Score(5));
        _engine.RunAll("function Goblin:score() return -1 end");
        Assert.Equal(-1, enemy.Score(5));
    }

    [Fact]
    public void Index_functions_run()
    {
        var enemy = Enemy("log = '' return setmetatable({}, { __index = function(t, k) log = log .. k return function() return 7 end end })");
        Assert.Equal(7, enemy.Score(1));
        Assert.Equal("score", _engine.Eval("return log"));
    }

    [Fact]
    public void Properties_are_assigned_as_scripts_do()
    {
        var enemy = Enemy("raw = { mood = 1 } return raw");
        enemy.Mood += 2;
        Assert.Equal("3", _engine.Eval("return raw.mood"));
        var proxy = Enemy("return setmetatable({}, { __index = raw, __newindex = function(t, k, v) raw[k] = v * 10 end })");
        proxy.Mood = 4;
        Assert.Equal(40, proxy.Mood);
    }

    [Theory]
    [InlineData("return {}", "'score' of IEnemy is nil where a function was expected")]
    [InlineData("return { score = 1 }", "'score' of IEnemy is the number 1 where a function was expected")]
    [InlineData("return { score = function() return 'x' end }", "is a string where a number was expected")]
    [InlineData("return { score = function() error('oops', 0) end }", "oops")]
    [InlineData("return setmetatable({}, { __index = function() error('lost', 0) end })", "lost")]
    public void What_the_script_does_wrong_is_the_callers_error(string code, string message) =>
        Assert.Contains(message, Assert.Throws<LuaException>(() => Enemy(code).Score(1)).Message, StringComparison.Ordinal);

    [Fact]
    public void Properties_name_what_is_wrong() =>
        Assert.Contains("mood", Assert.Throws<LuaException>(() => Enemy("return { mood = 'x' }").Mood).Message, StringComparison.Ordinal);

    [Fact]
    public void Callable_tables_are_functions() =>
        Assert.Equal(6, Enemy("return { score = setmetatable({}, { __call = function(f, self, hp) return hp + 1 end }) }").Score(5));

    [Fact]
    public void Contracts_of_one_table_are_equal()
    {
        var enemy = Enemy(Goblin + " return g");
        var again = Enemy("return g");
        Assert.NotSame(enemy, again);
        Assert.Equal(enemy, again);
        Assert.Equal(enemy.GetHashCode(), again.GetHashCode());
        Assert.NotEqual(enemy, Enemy("return Goblin.new('grub')"));
    }

    [Fact]
    public void A_contract_is_its_table_to_scripts()
    {
        var enemy = Enemy(Goblin + " return g");
        var same = _engine.Compile("return (...) == g");
        Assert.True(_engine.Invoke<IEnemy, bool>(same, enemy));
        Assert.Contains("isn't made of a Lua table", Assert.Throws<InvalidOperationException>(() => _engine.Invoke<IEnemy, bool>(same, new Other())).Message, StringComparison.Ordinal);
        var other = TestLua.Engine();
        other.RegisterContract<IEnemy, EnemyLua>();
        Assert.Throws<InvalidOperationException>(() => other.Invoke<IEnemy, bool>(other.Compile("return true"), enemy));
    }

    [Fact]
    public void Calls_work_inside_a_script()
    {
        var enemy = Enemy(Goblin + " return g");
        _engine.Define("ask", (ref c) => c.Return(enemy.Score(c.CheckNumber(0))));
        Assert.Equal("4", _engine.Eval("return ask(2)"));
        Assert.Equal("false", _engine.Eval("Goblin.score = nil return (pcall(ask, 1))"));
        Assert.Equal("1", _engine.Eval("return 1"));
    }

    [Fact]
    public void Checked_mode_rejects_a_property_on_a_second_thread()
    {
        var engine = TestLua.Engine(new LuaEngineOptions { CheckedMode = true });
        engine.RegisterContract<IEnemy, EnemyLua>();
        var enemy = engine.Invoke<IEnemy>(engine.Compile("return { mood = 1 }"));
        Exception? read = null, write = null;
        engine.Define("other", (ref _) =>
        {
            var thread = new Thread(() => (read, write) = (Record.Exception(() => enemy.Mood), Record.Exception(() => enemy.Mood = 2)));
            thread.Start();
            thread.Join();
            return 0;
        });
        engine.RunAll("other()");
        Assert.IsType<InvalidOperationException>(read);
        Assert.IsType<InvalidOperationException>(write);
        Assert.Equal(1, enemy.Mood);
    }

    // Host functions run no instruction, so only what a contract counts itself can stop them.
    [Theory]
    [InlineData("return { hit = tostring }", "call")]
    [InlineData("return setmetatable({}, { __index = one })", "read")]
    [InlineData("return setmetatable({}, { __newindex = one })", "write")]
    public void Uses_count_toward_the_count_hook(string code, string use)
    {
        _engine.Define("one", (ref c) => c.Return(1));
        var enemy = Enemy(code);
        var hooks = 0;
        _engine.Define("many", (ref c) =>
        {
            for (var i = 0; i < 1000; i++)
            {
                if (use == "call")
                {
                    enemy.Hit(1);
                }
                else if (use == "read")
                {
                    _ = enemy.Mood;
                }
                else
                {
                    enemy.Mood = 1;
                }
            }

            return 0;
        });
        _engine.MainThread.SetHook(_engine.CreateFunction("hook", (ref _) => ++hooks * 0), LuaHookMask.Count, 100);
        _engine.RunAll("many() for i = 1, 1000 do end"); // the loop pays off what is owed
        Assert.InRange(hooks, 20, 22);
    }

    [Fact]
    public void Warm_uses_allocate_nothing()
    {
        var enemy = Enemy(Goblin + " g.mood = 1 return g");
        Use(enemy);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Use(enemy);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Use(IEnemy enemy)
        {
            for (var i = 0; i < 1000; i++)
            {
                enemy.Hit(1);
                enemy.Mood = enemy.Score(i) + enemy.Mood;
            }
        }
    }
}
