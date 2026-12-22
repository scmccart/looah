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

    // A file in memory: rewritten or reread from its start each time, so the file's own storage stops growing once warm.
    [Theory]
    [InlineData("f:write", "local f = io.open('a.txt', 'w') return function() local ok for i = 1, 100 do f:seek('set') ok = f:write('short text', 1.5) end return ok and 1 end")]
    [InlineData("f:read *n", "local f = io.open('n.txt') return function() local a, b for i = 1, 100 do f:seek('set') a, b = f:read('*n', '*n') end return a + b end")]
    public void Writing_and_reading_numbers_in_a_file_allocate_nothing_when_warm(string name, string source)
    {
        _ = name;
        var files = new LuaMemoryFileSystem();
        files.AddFile("n.txt", "  12345.5 -0x1f\n"u8);
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Io(files));
        var chunk = engine.Load(source, "=test") is LuaLoadResult.Loaded loaded ? loaded.Function : throw new InvalidOperationException();
        var loop = engine.Call(chunk);
        engine.Call(loop);
        engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(name == "f:write" ? 1 : 12345.5 - 31, result.AsNumber());
    }

    private sealed class CountingOutput : ILuaOutput
    {
        public long Bytes { get; private set; }

        public void Write(ReadOnlySpan<byte> text) => Bytes += text.Length;
    }
}
