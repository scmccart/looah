namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// <c>..</c> on strings and numbers around the lengths where it changes method: the longest shared string (40 bytes), and
/// the stack buffer it joins in (256 bytes), which it first sizes by how long each number could be (24 bytes).
/// </summary>
public sealed class ConcatTests
{
    [Fact]
    public void Joins_strings_and_numbers_at_every_length_around_the_limits()
    {
        var engine = TestLua.Engine();
        var join = engine.RunAll("return function(s, n) return n .. s .. -0.5 .. s .. n end")[0].AsFunction();
        foreach (var number in new[] { 7, 1e15, -1.2345678901234e-308 })
        {
            var text = NumberFormatter.ToString(number);
            for (var length = 0; length <= 150; length++)
            {
                var s = new string('x', length);
                var joined = engine.Call(join, engine.CreateString(s), number).AsString();
                Assert.Equal($"{text}{s}-0.5{s}{text}", joined.ToString());
            }
        }
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void Results_of_up_to_40_bytes_are_shared(int length, bool shared)
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("s")] = engine.CreateString(new string('x', length - 1));
        var results = engine.RunAll("return s .. 1, s .. 1");
        Assert.Equal(length, results[0].AsString().Length);
        Assert.Equal(shared, ReferenceEquals(results[0].AsString(), results[1].AsString()));
    }

    [Fact]
    public void Many_short_numbers_make_a_shared_string()
    {
        // 11 numbers could be 264 bytes long, more than the buffer, but are 11.
        var results = TestLua.Engine().RunAll("local n = 1 return n..n..n..n..n..n..n..n..n..n..n, '11111111111'");
        Assert.Same(results[1].AsString(), results[0].AsString());
    }

    [Theory]
    [InlineData(64)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(300)]
    public void The_string_length_limit_is_exact(int limit)
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxStringLength = limit });
        engine.Globals[engine.CreateString("s")] = engine.CreateString(new string('x', limit - 1));
        Assert.Equal(limit.ToString(), engine.Eval("return #(s .. 1)"));
        Assert.Equal(
            "false\ttest:1: string length overflow",
            engine.Eval("return pcall(function() return s .. 12 end)"));
    }
}
