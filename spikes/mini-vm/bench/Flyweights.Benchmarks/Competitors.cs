using System.Globalization;
using MiniVm;

namespace Flyweights;

/// <summary>
/// The frame scripts on the other .NET Lua engines, through the same harness (task 3.2). Their call APIs allocate
/// per call (D-027), and NLua's Lua heap is native, so its allocations are invisible to the .NET GC.
/// </summary>
public static class Competitors
{
    private sealed class Moon : IFrameWorkload
    {
        private readonly MoonSharp.Interpreter.Script _s = new(MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        private readonly MoonSharp.Interpreter.DynValue _frame;

        public Moon(string source)
        {
            _s.DoString(source);
            _s.Call(_s.Globals.Get("init"));
            _frame = _s.Globals.Get("frame");
        }

        public void Frame(double dt) => _s.Call(_frame, dt);

        public double Checksum() => _s.Call(_s.Globals.Get("checksum")).Number;
    }

    private sealed class NLuaWorkload : IFrameWorkload
    {
        private readonly NLua.Lua _l = new();
        private readonly NLua.LuaFunction _frame;

        public NLuaWorkload(string source)
        {
            _l.DoString(source);
            _l.GetFunction("init").Call();
            _frame = _l.GetFunction("frame");
        }

        public void Frame(double dt) => _frame.Call(dt);

        public double Checksum() => Convert.ToDouble(_l.GetFunction("checksum").Call()[0], CultureInfo.InvariantCulture);
    }

    private sealed class LuaCs : IFrameWorkload
    {
        private readonly Lua.LuaState _s = Lua.LuaState.Create();
        private readonly Lua.LuaValue _frame;

        public LuaCs(string source)
        {
            Lua.Standard.OpenLibsExtensions.OpenStandardLibraries(_s);
            Lua.LuaStateExtensions.DoStringAsync(_s, source, "frames", default).AsTask().GetAwaiter().GetResult();
            Call(_s.Environment["init"]);
            _frame = _s.Environment["frame"];
        }

        private Lua.LuaValue[] Call(Lua.LuaValue fn, params Lua.LuaValue[] args) =>
            Lua.LuaStateExtensions.CallAsync(_s, fn, args, default).AsTask().GetAwaiter().GetResult();

        public void Frame(double dt) => Call(_frame, dt);

        public double Checksum() => Call(_s.Environment["checksum"])[0].Read<double>();
    }

    public static void Run(TextWriter o, int repeat, int frames)
    {
        foreach (var script in FrameHarness.Scripts)
        {
            var src = File.ReadAllText(FrameHarness.CorpusPath("frames", script));
            o.WriteLine($"### {script}");
            o.WriteLine();
            o.WriteLine("| Engine | B/frame | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | checksum |");
            o.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
            var engines = new (string, Func<IFrameWorkload>)[]
            {
                ("mini-vm (off)", () => new ScriptWorkload(new FrameRunner(src, EngineOptions.Default))),
                ("mini-vm (all)", () => new ScriptWorkload(new FrameRunner(src, FrameHarness.Configs[^1].Options))),
                ("MoonSharp", () => new Moon(src)),
                ("Lua-CSharp", () => new LuaCs(src)),
                ("NLua (native 5.4)", () => new NLuaWorkload(src)),
            };
            foreach (var (name, make) in engines)
            {
                try
                {
                    var (s, _, _) = FrameHarness.MeasureRepeated(make, repeat, frames);
                    o.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"| {name} | {s.BytesPerFrame:N0} | {s.P50Us:F1} | {s.P99Us:F1} | {s.MaxUs:F1} | {s.Gen0Per1000:F1} | {s.Gen1Per1000:F2} | {s.Gen2Per1000:F2} | {s.TotalPauseMs:F2} | {s.MaxPauseMs:F2} | {s.Checksum:R} |"));
                }
                catch (Exception ex)
                {
                    o.WriteLine($"| {name} | failed: {ex.GetType().Name}: {ex.Message.Split('\n')[0]} | | | | | | | | | |");
                }

                o.Flush();
            }

            o.WriteLine();
        }
    }
}
