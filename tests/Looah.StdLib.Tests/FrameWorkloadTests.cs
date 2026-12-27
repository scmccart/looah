using System.Globalization;

namespace Looah.StdLib.Tests;

/// <summary>
/// The flyweights spike's frame workloads (design D8): each script's <c>frame(dt)</c> runs as a game would call it, and
/// what a frame allocates is held to D-041's budgets. The checksums after 300 frames are PUC-Rio's.
/// </summary>
public sealed class FrameWorkloadTests
{
    /// <summary>
    /// Budgets per frame (D-041, D-069): 152 B for each of particles' 1,000 new <c>{x, y}</c> records; 2.1 KB (2,150 B) for ai's
    /// respawned wrap agents; ui's strings and events' closures are what Lua itself creates, held to the spike's
    /// measurements.
    /// </summary>
    [Theory]
    [InlineData("particles", 152_000)]
    [InlineData("ai", 2_150)]
    [InlineData("ui", 37_500)]
    [InlineData("events", 13_200)]
    public void A_frame_stays_within_its_allocation_budget(string script, long budget)
    {
        var run = new FrameRun(script);
        for (var i = 0; i < 200; i++)
        {
            run.Frame();
        }

        const int frames = 100;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < frames; i++)
        {
            run.Frame();
        }

        var perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
        Assert.True(perFrame <= budget, $"{script}: {perFrame} B per frame, budget {budget}");
    }

    [Theory]
    [InlineData("particles")]
    [InlineData("ai")]
    [InlineData("ui")]
    [InlineData("events")]
    public void The_checksum_after_300_frames_is_PUC_Rio_s(string script)
    {
        var run = new FrameRun(script);
        for (var i = 0; i < 300; i++)
        {
            run.Frame();
        }

        var expected = double.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Frames", script + ".puc")).Trim(), CultureInfo.InvariantCulture);
        Assert.Equal(expected, run.Checksum(), 1e-9 * Math.Max(1, Math.Abs(expected)));
    }

    [Fact]
    public void Calling_a_frame_function_from_the_host_allocates_nothing()
    {
        var lua = new Lua();
        var frame = lua.Engine.Call(lua.Compile("local t = 0 return function(dt) t = t + dt end")).AsFunction();
        for (var i = 0; i < 10; i++)
        {
            lua.Engine.Call(frame, 1.0 / 60);   // until a compiler has compiled it (TestTier)
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            lua.Engine.Call(frame, 1.0 / 60);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class FrameRun
    {
        private readonly LuaEngine _engine;
        private readonly LuaFunction _frame;
        private readonly LuaFunction _checksum;

        public FrameRun(string script)
        {
            var lua = new Lua();
            _engine = lua.Engine;
            _engine.Call(lua.Compile(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Frames", script + ".lua")), "@" + script + ".lua"));
            _engine.Call(Global("init"));
            _frame = Global("frame");
            _checksum = Global("checksum");
        }

        public void Frame() => _engine.Call(_frame, 1.0 / 60);

        public double Checksum() => _engine.Call(_checksum).AsNumber();

        private LuaFunction Global(string name) => _engine.Globals[_engine.CreateString(name)].AsFunction();
    }
}
