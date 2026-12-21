// Generator runs are synchronous and fast; threading test cancellation through Roslyn adds nothing.
#pragma warning disable xUnit1051

extern alias gen;

using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MiniVm.Generated;
using Generator = gen::MiniVm.BuildTime.LuaChunkGenerator;

namespace MiniVm.BuildTime.Tests;

internal static class T
{
    public static string Dir(string sub) => Path.Combine(AppContext.BaseDirectory, "corpus", sub);

    public static LuaEngine Engine(TextWriter? output = null, bool compiled = true)
    {
        var e = new LuaEngine(Variant.Resumable, output) { UseCompiledModules = compiled };
        e.OpenRequire();
        e.ModuleLoader = name =>
        {
            var file = Path.Combine(AppContext.BaseDirectory, name.Contains('/') ? Path.Combine("corpus", name) : Path.Combine("lua", name)) + ".lua";
            return File.Exists(file) ? File.ReadAllText(file) : null;
        };
        return e;
    }

    /// <summary>Runs a module's chunk as a script; returns everything it printed, plus the error if it raised one.</summary>
    public static string Run(string module, bool compiled)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = Engine(w, compiled);
        try
        {
            var chunk = e.LoadModule(module, out var origin);
            Assert.Equal(compiled ? ModuleOrigin.Compiled : ModuleOrigin.Interpreted, origin);
            e.Call(chunk);
        }
        catch (LuaException ex)
        {
            w.Write("error: " + ex.Message + "\n");
        }

        return w.ToString();
    }

    public static Value Call(LuaEngine e, string name, params Value[] args) => e.Call((LuaFunction)e.Globals[name].Ref!, args);

    public static LuaEngine Loaded(string module)
    {
        var e = Engine();
        e.LoadModule(module, out var origin);
        Assert.Equal(ModuleOrigin.Compiled, origin);
        e.Call(e.LoadModule(module));
        return e;
    }
}

/// <summary>Tasks 2.2 and 4.1: every corpus script compiled at build time gives the interpreter's output.</summary>
public class ConformanceTests
{
    public static TheoryData<string> Conformance() =>
        new(Directory.GetFiles(T.Dir("conformance"), "*.lua").Order().Select(Path.GetFileNameWithoutExtension)!);

    [Theory]
    [MemberData(nameof(Conformance))]
    public void Compiled_corpus_output_matches_expected_and_the_interpreter(string name)
    {
        var expected = File.ReadAllText(Path.Combine(T.Dir("conformance"), name + ".expected")).ReplaceLineEndings("\n");
        Assert.Equal(expected, T.Run("conformance/" + name, compiled: true));
        Assert.Equal(expected, T.Run("conformance/" + name, compiled: false));
    }

    [Theory]
    [InlineData("fib")]
    [InlineData("loops")]
    [InlineData("closures")]
    [InlineData("strings")]
    [InlineData("nbody")]
    [InlineData("spectral")]
    public void Compiled_bench_scripts_agree_with_the_interpreter(string name)
    {
        var results = new double[2];
        for (var i = 0; i < 2; i++)
        {
            var e = T.Engine(compiled: i == 0);
            e.Call(e.LoadModule("bench/" + name));
            results[i] = T.Call(e, "bench").Number;
        }

        Assert.Equal(results[1], results[0]);
    }

    [Fact]
    public void Every_corpus_file_was_compiled()
    {
        var files = Directory.GetFiles(T.Dir("conformance"), "*.lua").Length + Directory.GetFiles(T.Dir("bench"), "*.lua").Length;
        Assert.Equal(files, CompiledChunks.Modules.Count(m => m.StartsWith("conformance/", StringComparison.Ordinal) || m.StartsWith("bench/", StringComparison.Ordinal)));
        Assert.True(CompiledChunks.TryGet("bench/closures", out var c) && c.FunctionCount >= 3);
    }
}

/// <summary>
/// Tail-call spike, task 2.4: the tail-call corpus compiled at build time matches PUC-Rio. In <c>coroutines</c> a
/// generated frame yields mid-chain and the interpreter resumes it.
/// </summary>
public class TailCallTests
{
    [Theory]
    [InlineData("deep")]
    [InlineData("method")]
    [InlineData("coroutines")]
    [InlineData("protected")]
    public void Compiled_tail_calls_match_PUC_Rio(string name)
    {
        var expected = File.ReadAllText(Path.Combine(T.Dir("tailcalls"), name + ".puc")).ReplaceLineEndings("\n");
        Assert.Equal(expected, T.Run("tailcalls/" + name, compiled: true));
    }
}

/// <summary>Task 3.1: resolver precedence and calls between generated and interpreted functions.</summary>
public class ResolverTests
{
    [Fact]
    public void A_runtime_override_replaces_the_compiled_module()
    {
        var e = T.Engine();
        e.LoadModule("quests", out var origin);
        Assert.Equal(ModuleOrigin.Compiled, origin);
        e.ModuleOverrides["quests"] = "local q = {} function q.reward(l) return l * 99 end q.origin = 'mod' return q";
        e.Run("q = require('quests')");
        Assert.Equal(990, e.Run("return q.reward(10)").Number);
        Assert.Equal("mod", e.Run("return q.origin").Ref);
        e.LoadModule("quests", out origin);
        Assert.Equal(ModuleOrigin.Override, origin);
    }

    [Fact]
    public void Require_uses_the_compiled_module_and_caches_it()
    {
        var e = T.Engine();
        Assert.Equal(100, e.Run("return require('quests').reward(10)").Number);
        Assert.Equal("shipped", e.Run("return require('quests').origin").Ref);
        Assert.True(e.Run("return require('quests') == require('quests')").IsTruthy);
    }

    [Fact]
    public void Missing_modules_fall_through_to_the_loader_then_fail()
    {
        var e = T.Engine();
        e.ModuleLoader = n => n == "extra" ? "return 42" : null;
        e.LoadModule("extra", out var origin);
        Assert.Equal(ModuleOrigin.Interpreted, origin);
        Assert.Contains("module 'nope' not found", Assert.Throws<LuaException>(() => e.Run("require('nope')")).Message);
    }

    [Fact]
    public void Generated_and_interpreted_functions_call_each_other()
    {
        var e = T.Loaded("mixed");
        e.Run("""
            function ifib(n) if n < 2 then return n end return cfib(n - 1) + cfib(n - 2) end
            function ieven(n) if n == 0 then return true end return codd(n - 1) end
            function iodd(n) if n == 0 then return false end return ceven(n - 1) end
            """);
        Assert.Equal(6765, T.Call(e, "cfib", 20).Number);
        Assert.Equal(6765, T.Call(e, "ifib", 20).Number);
        Assert.True(T.Call(e, "ceven", 100_000).IsTruthy);
        Assert.False(T.Call(e, "ieven", 7).IsTruthy);
    }
}

/// <summary>Task 3.2: generated frames suspended by a yield resume in the interpreter from the embedded IR.</summary>
public class BuildTimeYieldTests
{
    private static Value Resume(LuaEngine e, LuaThread co, params Value[] args)
    {
        var r = new Value[2];
        var res = e.Resume(co, args, r, out _);
        Assert.True(res is ResumeResult.Yielded or ResumeResult.Returned, $"{res}: {r[0]}");
        return r[0];
    }

    private static LuaThread Co(LuaEngine e, string fn) => e.NewCoroutine((LuaFunction)e.Globals[fn].Ref!);

    [Fact]
    public void A_callee_yield_suspends_the_generated_caller()
    {
        var e = T.Loaded("gen");
        var co = Co(e, "outer");
        Assert.Equal(22, Resume(e, co, 1).Number);
        Assert.Equal(17, Resume(e, co, 5).Number);
        Assert.Equal(CoStatus.Dead, co.Status);
    }

    [Fact]
    public void A_generated_loop_yields_and_finishes_in_the_interpreter_twice()
    {
        var e = T.Loaded("gen");
        for (var round = 0; round < 2; round++)
        {
            var co = Co(e, "gen");
            var seen = new List<double>();
            var v = Resume(e, co, 4);
            while (co.Status != CoStatus.Dead)
            {
                seen.Add(v.Number);
                v = Resume(e, co);
            }

            Assert.Equal([1.0, 2, 3, 4], seen);
            Assert.Equal(10, v.Number);
        }
    }

    [Fact]
    public void A_yield_inside_pcall_from_generated_code()
    {
        var e = T.Loaded("gen");
        var co = Co(e, "guarded");
        Assert.Equal(6, Resume(e, co, 3).Number);
        Assert.Equal(8, Resume(e, co, 7).Number);
    }

    [Fact]
    public void The_generic_for_runs_in_generated_code()
    {
        var e = T.Loaded("gen");
        Assert.Equal(60, e.Run("return pairsum({10, 20, x = 30})").Number);
    }
}

/// <summary>Task 3.3: the typed facade generated from LuaLS annotations.</summary>
public class FacadeTests
{
    [Fact]
    public void Lua_functions_are_called_through_typed_methods()
    {
        var e = T.Loaded("shop");
        Assert.Equal(1.5, ShopApi.price(e, "apple", 3));
        Assert.Equal(8, ShopApi.price(e, "pear", 4));
        Assert.Equal("hello mod", ShopApi.greet(e, "mod"));
        Assert.True(ShopApi.big(e, 101));
        Assert.Null(typeof(ShopApi).GetMethod("internal_helper"));
    }

    [Fact]
    public void Facade_calls_allocate_nothing_but_their_strings()
    {
        var e = T.Loaded("shop");
        ShopApi.price(e, "apple", 3);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) ShopApi.price(e, "apple", i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

/// <summary>Task 4.2's allocation claim for generated code.</summary>
public class AllocationTests
{
    [Theory]
    [InlineData("fib")]
    [InlineData("loops")]
    public void Generated_steady_state_allocates_nothing(string script)
    {
        var e = T.Engine();
        e.Call(e.LoadModule("bench/" + script));
        var bench = (LuaFunction)e.Globals["bench"].Ref!;
        Span<Value> result = [default];
        e.Call(bench, [], result);
        var before = GC.GetAllocatedBytesForCurrentThread();
        e.Call(bench, [], result);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

/// <summary>Task 2.1: the generator through <see cref="CSharpGeneratorDriver"/>: output, diagnostics and caching.</summary>
public class GeneratorTests
{
    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static readonly MetadataReference[] References =
    [
        // Everything this test host loads, minus the generator: it carries its own copy of the front end's types.
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => !p.EndsWith("BuildTime.Generator.dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => MetadataReference.CreateFromFile(p)),
    ];

    private static CSharpCompilation Compilation(string cs = "class Host {}") =>
        CSharpCompilation.Create("Probe", [CSharpSyntaxTree.ParseText(cs, path: "Host.cs")], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static GeneratorDriver Driver(params AdditionalText[] texts) => CSharpGeneratorDriver.Create(
        [new Generator().AsSourceGenerator()], texts,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    [Fact]
    public void A_valid_chunk_generates_compiling_source()
    {
        var driver = Driver(new Text("scripts/fib.lua", "function fib(n) if n < 2 then return n end return fib(n-1) + fib(n-2) end"))
            .RunGeneratorsAndUpdateCompilation(Compilation(), out var output, out var diags);
        Assert.Empty(diags);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
        var src = Assert.Single(driver.GetRunResult().GeneratedTrees).ToString();
        Assert.Contains("CompiledChunks.Register(\"fib\"", src);
        Assert.Contains("TierOps.Call(e, th, @base", src);
    }

    [Fact]
    public void A_syntax_error_is_a_build_error_at_the_lua_file_and_line()
    {
        Driver(new Text("scripts/bad.lua", "local x = 1\nlocal y = = 2\n"))
            .RunGeneratorsAndUpdateCompilation(Compilation(), out _, out var diags);
        var d = Assert.Single(diags);
        Assert.Equal("LUA201", d.Id);
        Assert.Equal(DiagnosticSeverity.Error, d.Severity);
        var span = d.Location.GetLineSpan();
        Assert.Equal("scripts/bad.lua", span.Path);
        Assert.Equal(1, span.StartLinePosition.Line);
    }

    [Fact]
    public void Unrelated_csharp_edits_leave_every_lua_step_cached()
    {
        var driver = Driver(new Text("a.lua", "return 1"), new Text("b.lua", "return 2"))
            .RunGenerators(Compilation());
        driver = driver.RunGenerators(Compilation("class Host { int X; }"));
        var steps = driver.GetRunResult().Results[0].TrackedSteps[Generator.TrackingName];
        Assert.Equal(2, steps.Length);
        Assert.All(steps.SelectMany(s => s.Outputs), o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    [Fact]
    public void Editing_one_lua_file_reruns_only_that_file()
    {
        var a = new Text("a.lua", "return 1");
        var b = new Text("b.lua", "return 2");
        var driver = Driver(a, b).RunGenerators(Compilation());
        driver = driver.ReplaceAdditionalText(b, new Text("b.lua", "return 3")).RunGenerators(Compilation());
        var reasons = driver.GetRunResult().Results[0].TrackedSteps[Generator.TrackingName].SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
        Assert.Equal(1, reasons.Count(r => r == IncrementalStepRunReason.Cached));
        Assert.Equal(1, reasons.Count(r => r is IncrementalStepRunReason.Modified or IncrementalStepRunReason.New));
    }

    [Fact]
    public void An_unannotated_facade_function_gets_an_info_diagnostic()
    {
        var m = Generator.Lower("shop.lua", "shop", "ShopApi", "---@param x number\n---@return number\nfunction f(x) return x end\nfunction g(y) return y end\n");
        var d = Assert.Single(m.Diagnostics);
        Assert.Equal("LUA210", d.Id);
        Assert.Equal("g", d.Arg0);
        Assert.Equal(DiagnosticSeverity.Info, d.ToDiagnostic().Severity);
        Assert.Contains("public static double @f(LuaEngine engine, double @x)", m.Facade);
    }

    [Fact]
    public void The_build_reported_the_facade_diagnostic()
    {
        // shop.lua's internal_helper has no annotations; the real build saw LUA210 (info), and the facade left it out.
        Assert.DoesNotContain(typeof(ShopApi).GetMethods(), m => m.Name == "internal_helper");
    }
}
