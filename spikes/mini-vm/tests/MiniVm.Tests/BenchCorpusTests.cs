namespace MiniVm.Tests;

/// <summary>The benchmark scripts give the same result on every variant (so the benchmarks compare like with like).</summary>
public class BenchCorpusTests
{
    public static TheoryData<string> Scripts() => new("fib", "loops", "closures", "strings", "nbody", "spectral");

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Every_variant_agrees_with_MoonSharp(string name)
    {
        var source = Corpus.Read("bench", name);
        var script = new MoonSharp.Interpreter.Script(MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        script.DoString(source);
        var oracle = script.Call(script.Globals.Get("bench")).Number;
        foreach (var v in Enum.GetValues<Variant>())
        {
            var e = new LuaEngine(v);
            e.Run(source);
            var r = e.Call((LuaFunction)e.Globals["bench"].Ref!);
            Assert.True(r.IsNumber, $"{v}: {r}");
            Assert.True(Math.Abs(r.Number - oracle) <= 1e-9 * Math.Max(1, Math.Abs(oracle)), $"{v}: {r.Number} vs MoonSharp {oracle}");
        }
    }

    [Fact]
    public void Fib_is_fib()
    {
        var e = new LuaEngine(Variant.SwitchPacked);
        e.Run(Corpus.Read("bench", "fib"));
        Assert.Equal(196418.0, e.Call((LuaFunction)e.Globals["bench"].Ref!).Number);
    }
}
