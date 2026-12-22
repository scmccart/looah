namespace Looah.StdLib.Tests;

/// <summary>
/// <c>io.write</c> to the standard output, as a script uses it in place of <c>print</c>, allocates nothing beyond the
/// output's own work once warm (add-host-libraries D9). The output here counts bytes and keeps none.
/// </summary>
public sealed class IoAllocationTests
{
    [Theory]
    [InlineData("io.write", "return function() for i = 1, 100 do io.write('short text\\n') end end")]
    [InlineData("io.write numbers", "local x = 1.5 return function() for i = 1, 100 do io.write(i, ' ', x, '\\n') end end")]
    [InlineData("io.stdout:write", "local out = io.stdout return function() for i = 1, 100 do out:write('a', 'b') end end")]
    [InlineData("io.stderr:write", "local err = io.stderr return function() for i = 1, 100 do err:write('discarded') end end")]
    public void Writing_to_the_standard_output_allocates_nothing_when_warm(string name, string source)
    {
        _ = name;
        var output = new CountingOutput();
        var engine = new LuaEngine(new LuaEngineOptions { Output = output });
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Io(new LuaMemoryFileSystem()));
        var chunk = engine.Load(source, "=test") is LuaLoadResult.Loaded loaded ? loaded.Function : throw new InvalidOperationException();
        var loop = engine.Call(chunk);
        engine.Call(loop);
        engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(output.Bytes > 0 || name == "io.stderr:write");
    }

    private sealed class CountingOutput : ILuaOutput
    {
        public long Bytes { get; private set; }

        public void Write(ReadOnlySpan<byte> text) => Bytes += text.Length;
    }
}
