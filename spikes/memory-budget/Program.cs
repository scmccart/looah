using System.Diagnostics;
using System.Text;
using Looah;
using Looah.Conformance.Tests;
using Looah.Frontend;

// The memory-budget spike's probe. One mode per process, under a hard heap limit (see run.sh).
return args switch
{
    ["accuracy"] => Probes.Accuracy(),
    ["attack", var name, var strategy, var mb, var wrap] => Probes.Attack(name, strategy, long.Parse(mb) << 20, wrap),
    ["attacks"] => Print(string.Join('\n', Attacks.All.Keys)),
    ["churn", var name, var strategy, var mb] => Probes.Churn(name, strategy, long.Parse(mb) << 20),
    ["churns"] => Print(string.Join('\n', Attacks.Churns.Keys)),
    ["compile"] => Probes.Compile(),
    ["frames"] => Probes.Frames(),
    ["suite"] => Probes.Suite(),
    ["pause"] => Probes.Pause(),
    ["run", var mb, var source] => Probes.RunOne(long.Parse(mb) << 20, source),
    ["near", var mb] => Probes.NearLimit(long.Parse(mb) << 20),
    _ => Print("unknown mode"),
};

static int Print(string text)
{
    Console.WriteLine(text);
    return 0;
}

internal static class Attacks
{
    // Each keeps what it makes in the global 'hold', so that catching the error doesn't free it.
    public static readonly Dictionary<string, string> All = new()
    {
        ["concat"] = "hold = 'x' while true do hold = hold .. hold end",
        ["rep"] = "hold = {} for i = 1, 1e9 do hold[i] = ('x'):rep(1e6) end",
        ["rep1"] = "hold = ('x'):rep(2.5e8)",
        ["gsub"] = "local s = ('x'):rep(1e4) hold = {} for i = 1, 1e9 do hold[i] = s:gsub('x', ('y'):rep(1000)) end",
        ["tconcat"] = "local s = ('x'):rep(1e5) local t = {} for i = 1, 200 do t[i] = s end hold = {} for i = 1, 1e9 do hold[i] = table.concat(t) end",
        ["format"] = "hold = {} for i = 1, 1e9 do hold[i] = ('%99d'):format(i) end",
        ["array"] = "hold = {} for i = 1, 1e9 do hold[i] = i end",
        ["hash"] = "hold = {} for i = 1, 1e8 do hold['k' .. i] = i end",
        ["numhash"] = "hold = {} for i = 1, 1e9 do hold[i + 0.5] = i end",
        ["tables"] = "hold = {} for i = 1, 1e9 do hold[i] = {} end",
        ["records"] = "hold = {} for i = 1, 1e9 do hold[i] = { x = i, y = i } end",
        ["nest"] = "hold = {} while true do hold = { hold } end",
        ["shortstr"] = "hold = {} for i = 1, 1e9 do hold[i] = 'k' .. i end",
        ["coroutines"] = "hold = {} local function deep(n) if n > 0 then return 1 + deep(n - 1) end coroutine.yield() return 0 end for i = 1, 1e6 do local co = coroutine.create(deep) coroutine.resume(co, 50) hold[i] = co end",
        ["wraps"] = "hold = {} for i = 1, 1e7 do local f = coroutine.wrap(function() local t = {} coroutine.yield() return t end) f() hold[i] = f end",
        ["closures"] = "hold = {} for i = 1, 1e9 do local a, b = i, i hold[i] = function() return a + b end end",
        ["gmatch"] = "hold = {} for i = 1, 1e9 do hold[i] = (i .. ('x'):rep(1e5)):gmatch('x') end",
        ["newproxy"] = "hold = {} for i = 1, 1e9 do hold[i] = newproxy(true) end",
        ["tostring"] = "hold = {} for i = 1, 1e9 do local t = {} tostring(t) hold[i] = t end",
        ["weakval"] = "hold = {} local w = setmetatable({}, { __mode = 'v' }) for i = 1, 1e9 do local t = {} hold[i] = t w[i] = t end",
        ["ephemeron"] = "hold = setmetatable({}, { __mode = 'k' }) root = {} for i = 1, 1e9 do local k = {} root[i] = k hold[k] = { k } end",
        ["weakstr"] = "hold = setmetatable({}, { __mode = 'v' }) for i = 1, 1e9 do hold[i] = ('x'):rep(100) .. i end",
        ["deepstack"] = "hold = {} local function f(...) hold[1] = coroutine.running() return 1 + f(1, 2, 3, ...) end f()",
        ["loadstr"] = "local s = ('x=1 '):rep(2.5e5) hold = {} for i = 1, 1e9 do hold[i] = assert(loadstring(s)) end",
        ["loadone"] = "local s = ('x=1 '):rep(4e6) hold = assert(loadstring(s))",
        ["loadreader"] = "hold = assert(load(function() return 'x=1 ' end))",
        ["loadbig"] = "local s = ('x=1 '):rep(1e4) hold = assert(load(function() return s end))",
        ["ioread"] = "hold = {} for i = 1, 1e9 do local f = io.open('big') hold[i] = f:read('*a') f:close() end",
        ["iobuffers"] = "hold = {} for i = 1, 1e9 do local f = io.open('big') f:read(1) hold[i] = f end",
        ["tablenew"] = "local new = require 'table.new' hold = {} for i = 1, 1e9 do hold[i] = new(1000, 0) end",
        ["metatables"] = "hold = {} for i = 1, 1e9 do hold[i] = setmetatable({}, {}) end",
        ["closurejoin"] = "local function f() end hold = {} for i = 1, 1e9 do hold[i] = function() return f end end",
    };

    // Honest programs that allocate far more than the budget and hold little.
    public static readonly Dictionary<string, string> Churns = new()
    {
        ["tables"] = "local s = 0 for i = 1, 3e7 do local t = { x = i, y = i } s = s + t.x end return s",
        ["strings"] = "local n = 0 for i = 1, 1e7 do local s = 'item ' .. i .. ' of many, long enough to miss the cache' n = n + #s end return n",
        ["closures"] = "local s = 0 for i = 1, 2e7 do local f = function() return i end s = s + f() end return s",
        ["bigstrings"] = "local n = 0 for i = 1, 3000 do n = n + #('x'):rep(1e6) end return n",
        ["bigarrays"] = "local n = 0 for i = 1, 300 do local t = {} for j = 1, 1e5 do t[j] = j end n = n + #t end return n",
        ["queue"] = "local q, head = {}, 1 for i = 1, 1e7 do q[i] = { i } q[i - 1000] = nil end return #q",
        ["wraps"] = "local n = 0 for i = 1, 3e6 do local f = coroutine.wrap(function(a) n = n + coroutine.yield(a) end) f(1) f(1) end return n",
    };
}

internal static class Probes
{
    private static MemoryStrategy Parse(string strategy) => strategy switch
    {
        "period" => MemoryStrategy.Period,
        "recount" => MemoryStrategy.Recount,
        "recount-forget" => MemoryStrategy.RecountForgettingSmall,
        "trace" => MemoryStrategy.Trace,
        _ => throw new ArgumentException(strategy),
    };

    private static LuaEngine Engine(long max = long.MaxValue / 4, MemoryStrategy strategy = MemoryStrategy.Trace)
    {
        var engine = new LuaEngine(new LuaEngineOptions { MaxMemory = max, MemoryStrategy = strategy });
        engine.Open(LuaLibraries.Safe);
        var files = new LuaMemoryFileSystem();
        files.AddFile("big",new byte[4 << 20]);
        engine.Open(LuaLibraries.Io(files));
        engine.Open(LuaLibraries.Package());
        return engine;
    }

    private static LuaValue Run(LuaEngine engine, string source) => engine.Load(source, "=probe") switch
    {
        LuaLoadResult.Loaded loaded => engine.Call(loaded.Function),
        LuaLoadResult.Rejected rejected => throw new InvalidOperationException(rejected.Message),
        _ => throw new UnreachableException(),
    };

    // Two collections: the first runs the finalizers of weak stores.
    private static long Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return GC.GetTotalMemory(true);
    }

    private static double Mb(long bytes) => bytes / 1048576.0;

    /// <summary>The trace's total against what .NET's heap grows by, for one kind of object at a time.</summary>
    public static int Accuracy()
    {
        var cases = new (string Name, string Source)[]
        {
            ("array of numbers", "hold = {} for i = 1, 1e6 do hold[i] = i end"),
            ("hash of numbers", "hold = {} for i = 1, 5e5 do hold[i + 0.5] = i end"),
            ("string keys", "hold = {} for i = 1, 5e5 do hold['k' .. i] = i end"),
            ("empty tables", "hold = {} for i = 1, 1e6 do hold[i] = {} end"),
            ("records {x, y}", "hold = {} for i = 1, 5e5 do hold[i] = { x = i, y = i } end"),
            ("{hold} nested", "hold = {} for i = 1, 1e6 do hold = { hold } end"),
            ("short strings", "hold = {} for i = 1, 1e6 do hold[i] = 'k' .. i end"),
            ("long strings", "hold = {} for i = 1, 5e5 do hold[i] = ('x'):rep(60) .. i end"),
            ("closures, 2 upvalues", "hold = {} for i = 1, 5e5 do local a, b = i, i hold[i] = function() return a + b end end"),
            ("suspended coroutines", "hold = {} for i = 1, 2e5 do local co = coroutine.create(function(a) coroutine.yield(a) end) coroutine.resume(co, i) hold[i] = co end"),
            ("wraps", "hold = {} for i = 1, 2e5 do local f = coroutine.wrap(function(a) coroutine.yield(a) end) f(i) hold[i] = f end"),
            ("gmatch iterators", "hold = {} for i = 1, 5e5 do hold[i] = ('abc' .. i):gmatch('x') end"),
            ("newproxy(true)", "hold = {} for i = 1, 2e5 do hold[i] = newproxy(true) end"),
            ("metatables", "hold = {} for i = 1, 2e5 do hold[i] = setmetatable({}, {}) end"),
            ("tostring(t)", "hold = {} for i = 1, 5e5 do hold[i] = {} tostring(hold[i]) end"),
            ("weak values, kept", "hold = {} w = setmetatable({}, { __mode = 'v' }) for i = 1, 2e5 do hold[i] = {} w[i] = hold[i] end"),
            ("ephemerons, kept", "hold = {} w = setmetatable({}, { __mode = 'k' }) for i = 1, 2e5 do hold[i] = {} w[hold[i]] = { i } end"),
            ("loaded chunks", "hold = {} for i = 1, 2e4 do hold[i] = loadstring('local a, b = ... local function f(x) return a + x end return f(b) .. \"' .. i .. '\"', '=c') end"),
            ("one large chunk", "hold = loadstring(('x=1 '):rep(1e6), '=c')"),
        };
        Console.WriteLine($"{"case",-24}{"heap MB",10}{"trace MB",10}{"ratio",8}{"objects",12}{"ms",8}{"ns/object",11}");
        foreach (var (name, source) in cases)
        {
            AccuracyCase(name, source);
        }

        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void AccuracyCase(string name, string source)
    {
        Heap();
        var engine = Engine();
        Run(engine, "return 1");
        var live = engine.MeasureMemory();
        var heap = Heap();
        Run(engine, source);
        engine.MainThread.ClearSlots(0, engine.MainThread.Stack.Length);
        heap = Heap() - heap;
        var watch = Stopwatch.StartNew();
        live = engine.MeasureMemory() - live;
        watch.Stop();
        Console.WriteLine($"{name,-24}{Mb(heap),10:F1}{Mb(live),10:F1}{(double)live / heap,8:F3}{engine.Memory.Visited,12:N0}{watch.Elapsed.TotalMilliseconds,8:F1}{watch.Elapsed.TotalNanoseconds / engine.Memory.Visited,11:F1}");
        GC.KeepAlive(engine);
    }

    public static int Attack(string name, string strategy, long max, string wrap)
    {
        var body = Attacks.All[name];
        var source = wrap switch
        {
            "plain" => body,
            "pcall" => $"local ok, e = pcall(function() {body} end) error(e, 0)",
            "retry" => $"local e for i = 1, 20 do local ok ok, e = pcall(function() {body} end) end error(e, 0)",
            "coroutine" => $"local co = coroutine.create(function() {body} end) local ok, e = coroutine.resume(co) error(e, 0)",
            "metamethod" => $"local t = setmetatable({{}}, {{ __index = function() {body} end }}) local x = t.y",
            _ => throw new ArgumentException(wrap),
        };
        var baseline = Heap();
        var watch = Stopwatch.StartNew();
        var outcome = Contained(source, strategy, max, baseline, watch, out var weak);
        var dropped = Heap() - baseline;
        Console.WriteLine($"{name,-12}{strategy,-15}{wrap,-11}{outcome} dropped={Mb(dropped):F1}MB collected={!weak.IsAlive}");
        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static string Contained(string source, string strategy, long max, long baseline, Stopwatch watch, out WeakReference weak)
    {
        var engine = Engine(max, Parse(strategy));
        weak = new WeakReference(engine);
        LuaString hold = engine.CreateString("hold"), root = engine.CreateString("root");
        string result;
        try
        {
            Run(engine, source);
            result = "NO ERROR";
        }
        catch (LuaException e)
        {
            result = e.Message.Length > 60 ? e.Message[..60] : e.Message;
        }
        catch (OutOfMemoryException)
        {
            result = "OUT OF MEMORY (not contained)";
        }

        var ms = watch.ElapsedMilliseconds;
        var info = GC.GetGCMemoryInfo(GCKind.Any);
        var held = Heap() - baseline;
        var traces = engine.Memory.Traces;
        var length = engine.Globals[hold].TryGetTable(out var made) ? made.Length : -1;
        made = null;
        string usable;
        try
        {
            // From the host: at the limit even compiling "hold = nil" may be refused.
            engine.Globals[hold] = default;
            engine.Globals[root] = default;
            if (engine.Options.MemoryStrategy != MemoryStrategy.Trace)
            {
                engine.Memory.Reset();
            }

            usable = Run(engine, "local t = {} for i = 1, 1000 do t[i] = { 'a' .. i } end return #t").AsNumber() == 1000 ? "yes" : "WRONG";
        }
        catch (Exception e) when (e is LuaException or OutOfMemoryException)
        {
            usable = "NO: " + e.Message;
        }

        return $"{ms,7} ms n={length,-8} held={Mb(held),7:F1}MB lastGcHeap={Mb(info.HeapSizeBytes),7:F1}MB peakRSS={Mb(Process.GetCurrentProcess().PeakWorkingSet64),7:F0}MB traces={traces,3} segs={engine.Memory.PeakSegments} usable={usable} [{result}]";
    }

    public static int RunOne(long max, string source)
    {
        var engine = Engine(max);
        var watch = Stopwatch.StartNew();
        string result;
        try
        {
            result = Run(engine, source).ToString();
        }
        catch (LuaException e)
        {
            result = "ERROR " + e.Message;
        }

        var ms = watch.Elapsed.TotalMilliseconds;
        var pause = GC.GetTotalPauseDuration().TotalMilliseconds;
        watch.Restart();
        var live = engine.MeasureMemory();
        Console.WriteLine($"{ms:F0} ms, of which GC pauses {pause:F0}; traces={engine.Memory.Traces - 1}; last measure {watch.Elapsed.TotalMilliseconds:F1} ms, live={Mb(live):F1}MB; {result}");
        return 0;
    }

    public static int Churn(string name, string strategy, long max)
    {
        var engine = Engine(max, Parse(strategy));
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        string result;
        try
        {
            result = "ok " + Run(engine, Attacks.Churns[name]);
        }
        catch (LuaException e)
        {
            result = "FAILED: " + e.Message;
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"{name,-12}{strategy,-15}{watch.ElapsedMilliseconds,6} ms allocated={Mb(allocated),8:F0}MB traces={engine.Memory.Traces,4} peakLive={Mb(engine.Memory.PeakLive):F2}MB {result}");
        return 0;
    }

    /// <summary>What a token costs to compile, at worst: the live tree and code against the count.</summary>
    public static int Compile()
    {
        var shapes = new (string Name, string Unit)[]
        {
            ("x=1", "x=1 "), ("x=x", "x=x "), ("f()", "f()"), ("f{}", "f{}"), ("a.b=1", "a.b=1 "), ("x=a+a", "x=a+a "), ("x={{}}", "x={{}}"),
            ("x={1,1,...}", "x={1,1,1,1,1,1,1,1}"), ("do end", "do end "), ("local a", "do local a end "), ("x=function()end", "x=function()end "),
            ("x=-a", "x=-a "), ("x=((a))", "x=((a))"), ("if", "if a then end "), ("for", "for i=1,1 do end "), ("goto", "do goto a ::a:: end "),
            ("x''", "x''"), ("a:b()", "a:b()"), ("while", "while a do end "), ("x=''", "x='abcdef' "), ("a,a=1,1", "a,a=1,1 "), ("x=a..a..a", "x=a..a..a "),
        };
        Console.WriteLine($"{"shape",-18}{"tokens",10}{"peak/token",12}{"alloc/token",12}{"proto/token",12}{"peak/byte",10}");
        foreach (var (name, unit) in shapes)
        {
            // Locals and constants are limited per function, so spread them over functions.
            var source = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("x=function() " + string.Concat(Enumerable.Repeat(unit, 200)) + " end ", 1500)));
            var tree = Live(source, treeOnly: true, out _, out _);
            var code = Live(source, treeOnly: false, out var allocated, out var tokens);
            Console.WriteLine($"{name,-18}{tokens,10:N0}{(double)(tree + (2 * code)) / tokens,12:F1}{(double)allocated / tokens,12:F1}{(double)code / tokens,12:F1}{(double)(tree + (2 * code)) / source.Length,10:F1}");
        }

        return 0;

        // What compiling leaves alive: the tree alone, or the code alone. Before the code exists, both are.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        static long Live(byte[] source, bool treeOnly, out long allocated, out long tokens)
        {
            var meter = new CompileMeter();
            var before = Heap();
            allocated = GC.GetAllocatedBytesForCurrentThread();
            object result = treeOnly ? Looah.Frontend.Syntax.Parser.ParseChunk(source, "=x", meter) : LuaCompiler.Compile(source, "=x", meter);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            tokens = meter.Weight / CompileMeter.TokenWeight;
            var live = Heap() - before;
            GC.KeepAlive(result);
            return live;
        }
    }

    public static int Frames()
    {
        foreach (var script in new[] { "particles", "ai", "ui", "events" })
        {
            var engine = Engine(1 << 20);
            var empty = engine.MeasureMemory();
            Run(engine, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Frames", script + ".lua")));
            Run(engine, "init()");
            var frame = engine.Globals[engine.CreateString("frame")];
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 3000; i++)
            {
                if (i == 1000)
                {
                    before = GC.GetAllocatedBytesForCurrentThread();
                }

                engine.Call(frame, 1.0 / 60);
            }

            var perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / 2000;
            var traces = engine.Memory.Traces;
            engine.MeasureMemory();
            Console.WriteLine($"{script,-10} empty engine={empty / 1024.0:F1}KB peak live={engine.Memory.PeakLive / 1024.0:F1}KB traces={traces} at 1MB; {perFrame} B/frame");
        }

        return 0;
    }

    /// <summary>Peak live size of each official suite file, by measuring after every 1 MB charged.</summary>
    public static int Suite()
    {
        foreach (var file in OfficialSuite.Files)
        {
            LuaEngine? used = null;
            var tier = new Tier("spike", options => used = new LuaEngine(options with { MaxMemory = 4L << 30, MemoryProbeInterval = 1 << 20 }));
            var watch = Stopwatch.StartNew();
            var result = OfficialSuite.Run(tier, file);
            Console.WriteLine($"{file.Name,-16}{result.GetType().Name,-9} peak live={(used is null ? 0 : Mb(used.Memory.PeakLive)),8:F2}MB measures={used?.Memory.Traces,6} {watch.ElapsedMilliseconds,6} ms");
        }

        return 0;
    }

    /// <summary>How long a measurement stops the engine, by the size of a mixed heap.</summary>
    public static int Pause()
    {
        foreach (var n in new[] { 2_000, 20_000, 200_000, 1_000_000 })
        {
            var engine = Engine();
            // A game-like mix per entity: a record, a nested position, an array, a name, a closure.
            Run(engine, $"local mt = {{ __index = {{}} }} hold = {{}} for i = 1, {n} do local e = setmetatable({{ id = i, pos = {{ x = i, y = i }}, tags = {{ 1, 2, 3 }}, name = 'entity ' .. i }}, mt) e.on = function() return e end hold[i] = e end");
            var live = engine.MeasureMemory();
            var times = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                var watch = Stopwatch.StartNew();
                engine.MeasureMemory();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            var gc = Stopwatch.StartNew();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            engine.MeasureMemory();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"live={Mb(live),7:F1}MB objects={engine.Memory.Visited,10:N0} measure median={times[7],7:F2}ms min={times[0]:F2} ({times[7] * 1e6 / engine.Memory.Visited:F1} ns/object); blocking gen2={gc.Elapsed.TotalMilliseconds:F1}ms; allocated by a measure={allocated}");
        }

        return 0;
    }

    /// <summary>A script holding a share of the budget and churning: what measuring near the limit costs.</summary>
    public static int NearLimit(long max)
    {
        foreach (var share in new[] { 0.1, 0.5, 0.8, 0.95 })
        {
            var times = new double[2];
            var traces = 0;
            for (var limited = 0; limited < 2; limited++)
            {
                var engine = Engine(limited == 1 ? max : long.MaxValue / 4);
                Run(engine, $"hold = {{}} local n = {(long)(max * share / 250)} for i = 1, n do hold[i] = {{ x = i, y = {{}} }} end");
                var live = engine.MeasureMemory();
                var before = engine.Memory.Traces;
                var watch = Stopwatch.StartNew();
                Run(engine, "local s = 0 for i = 1, 1e7 do local t = { x = i, y = i } s = s + t.x end");
                times[limited] = watch.Elapsed.TotalMilliseconds;
                traces = engine.Memory.Traces - before;
                if (limited == 1)
                {
                    Console.WriteLine($"max={Mb(max):F0}MB live={Mb(live):F0}MB ({100.0 * live / max:F0}%) unlimited={times[0]:F0}ms limited={times[1]:F0}ms (+{100 * ((times[1] / times[0]) - 1):F0}%) traces={traces}");
                }
            }
        }

        return 0;
    }
}
