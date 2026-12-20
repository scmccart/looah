namespace MiniVm.Tests;

/// <summary>Task 4.1: calls and numeric loops allocate nothing in steady state, on every variant.</summary>
public class AllocationTests
{
    public static TheoryData<Variant, string> Cases()
    {
        var d = new TheoryData<Variant, string>();
        foreach (var v in Enum.GetValues<Variant>())
        {
            d.Add(v, "fib");
            d.Add(v, "loops");
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Steady_state_allocates_nothing(Variant variant, string script)
    {
        var e = new LuaEngine(variant);
        e.Run(Corpus.Read("bench", script));
        var bench = (LuaFunction)e.Globals["bench"].Ref!;
        for (var i = 0; i < 3; i++) e.Call(bench); // warm up: JIT, stack and frame growth

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 3; i++) e.Call(bench);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
