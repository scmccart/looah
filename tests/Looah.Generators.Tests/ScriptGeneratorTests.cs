extern alias generators;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using generators::Looah.Generators;
using Looah.CompilerServices;
using Microsoft.CodeAnalysis;

namespace Looah.Generators.Tests;

/// <summary>What the generator makes of a project's scripts, refuses and reuses (add-build-time-lua; testing R6).</summary>
public sealed class ScriptGeneratorTests
{
    private const string Set = """
        using Looah;
        namespace Game;

        public partial class Outer
        {
            [LuaScripts("scripts")]
            internal static partial class Scripts;
        }

        """;

    // Has each kind of instruction.
    private const string Everything = """
        #!/usr/bin/lua
        local up, t = 1, { 1, 2, x = "y", [3] = 0.1 }
        function t:method(...)
          local a, b = ..., select("#", ...)
          up = up + 1
          for i = 10, 1, -1 do
            if i % 2 == 0 and not (a == nil) then t[i] = -i else a = i ^ 2 / 3 end
          end
          for k, v in pairs(self) do
            if k == "x" or v ~= 0 then break end
          end
          while a and a < 5 do
            a = a * 2 - #t
            local captured = a
            t.f = function() captured = captured .. "," return captured, 1/0, -0 end
          end
          local n = a & 1 | b ~ 3 << 2 >> 1
          local yes = a <= b
          g = ~n ~>> 1
          if g then return self:method(n, yes) end
          return a, b, ...
        end
        print(g, "é\n\0\"")
        return t

        """;

    private static Generation Generate(string source, params Script[] scripts) => new([source], scripts: scripts);

    [Fact]
    public void Output_is_as_recorded()
    {
        var generation = Generate(Set, new Script("scripts/everything.lua", Everything), new Script("scripts/ui/init.lua", ""));
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
        Generation.AssertRecorded("Scripts", generation.Text);   // if the helpers mean something else now, raise ProtoFingerprint.Contract too
    }

    [Fact]
    public void A_debug_build_has_only_the_sources()
    {
        var generation = new Generation([Set], scripts: [new Script("scripts/a.lua", "return 'text'")], optimize: false);
        Assert.Empty(generation.CompilerDiagnostics);
        Assert.Contains("return 'text'", generation.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("CompiledFunctions", generation.Text, StringComparison.Ordinal);
        var refused = new Generation([Set], scripts: [new Script("scripts/a.lua", "return return")], optimize: false);
        Assert.StartsWith("LUA015 ", Assert.Single(refused.Refused), StringComparison.Ordinal);
    }

    [Fact]
    public void A_syntax_error_is_at_its_line_with_the_message_of_the_runtime()
    {
        var generation = Generate(Set, new Script("scripts/ui/a.lua", "#!lua\nlocal x = 1\nx = = 2\n"), new Script("scripts/b.lua", "return 1"));
        Assert.Equal(["LUA015 at scripts/ui/a.lua:3: a.lua:3: unexpected symbol near '='"], generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);   // the others are still there

        // At the line in the file, whatever its directives say.
        generation = Generate(Set, new Script("scripts/a.lua", "\n# 100 \"other.lua\"\nx = = 2\n"));
        Assert.Equal(["LUA015 at scripts/a.lua:3: other.lua:100: unexpected symbol near '='"], generation.Refused);
    }

    [Theory]
    [InlineData("ui.lua", "ui/init.lua", "'ui.lua' and 'ui/init.lua' are both the module 'ui'.")]
    [InlineData("a/b.lua", "a.b.lua", "'a.b.lua' and 'a/b.lua' are both the module 'a.b'.")]
    public void Two_files_for_one_module_are_refused(string one, string other, string message)
    {
        var generation = Generate(Set, new Script("scripts/" + other, ""), new Script("scripts/" + one, ""));
        Assert.Equal([$"LUA014 at LuaScripts(\"scripts\"): {message}"], generation.Refused);
    }

    [Theory]
    [InlineData("[Looah.LuaScripts(\"lua\")] static partial class A;",
        "There is no .lua file in the folder 'lua' among the project's AdditionalFiles. Add <AdditionalFiles Include=\"lua/**/*.lua\" /> to the project.")]
    [InlineData("[Looah.LuaScripts(\"scripts\")] static class A;", "'A' must be partial, so that the scripts of 'A' can be added to it.")]
    [InlineData("[Looah.LuaScripts(\"scripts\")] static partial class A<T>;", "'A' can't be a set of scripts: 'A' is generic.")]
    [InlineData("[Looah.LuaScripts(\"scripts\")] static partial class A { static int All; }", "'A' can't use the name 'All', which a generated member has.")]
    public void A_class_that_cannot_be_a_set_is_refused(string source, string message)
    {
        var generation = Generate(source, new Script("scripts/a.lua", ""));
        Assert.Equal($"{Assert.Single(generation.Refused)}", $"LUA014 at {source[1..source.IndexOf(']', StringComparison.Ordinal)]}: {message}");
    }

    [Fact]
    public void Text_that_is_not_UTF8_is_refused()
    {
        var generation = Generate(Set, new Script("scripts/a.lua", "return 'é'", Encoding.Latin1), new Script("scripts/b.lua", "return '\uFFFD'"));
        Assert.Equal(["LUA016 at scripts/a.lua:1", "LUA016 at scripts/b.lua:1"], generation.Refused.Select(r => r[..r.LastIndexOf(": ", StringComparison.Ordinal)]).Order());
    }

    [Theory]
    [InlineData("scripts/")]
    [InlineData("./scripts")]
    [InlineData("other/../Scripts")]
    [InlineData("..\\\\Game\\\\scripts")]
    [InlineData("/src/Game/scripts")]
    public void A_folder_can_be_written_in_several_ways(string folder)
    {
        var generation = Generate(
            $"[Looah.LuaScripts(\"{folder}\")] static partial class A;",
            new Script("scripts/x.lua", ""), new Script("scripts2/y.lua", ""), new Script("z.lua", ""), new Script("scripts/readme.txt", "?"));
        Assert.Empty(generation.Refused);
        Assert.Contains("(\"x\", \"@x.lua\", ", generation.Text, StringComparison.Ordinal);
        Assert.Equal(2, generation.Result.GeneratedSources.Length);
    }

    // Roslyn reads a property up to a # or ; in it.
    [Fact]
    public void The_project_can_be_in_a_folder_with_any_name()
    {
        var folder = Path.GetFullPath("/src/C#;/Game");
        var generation = new Generation(
            [Set], scripts: [new Script(Path.Combine(folder, "scripts", "x.lua"), "")], compilerFolder: folder, projectProperty: "/src/C");
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
        Assert.Contains("(\"x\", \"@x.lua\", ", generation.Text, StringComparison.Ordinal);

        generation = new Generation([Set], scripts: [new Script("/scripts/x.lua", "")], projectProperty: "/");
        Assert.Empty(generation.Refused);
        generation = new Generation([Set], scripts: [new Script("scripts/x.lua", "")], projectProperty: "");
        Assert.Contains("ProjectDir", Assert.Single(generation.Refused), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null", "The folder is null. The project's own folder is \".\".")]
    [InlineData("\"\"", "There is no .lua file in the folder '' among the project's AdditionalFiles. Add <AdditionalFiles Include=\"**/*.lua\" /> to the project.")]
    public void A_set_of_no_folder_is_refused(string folder, string message)
    {
        var generation = new Generation([$"#nullable disable\n[Looah.LuaScripts({folder})] static partial class A;"], scripts: []);
        Assert.Equal([$"LUA014 at Looah.LuaScripts({folder}): {message}"], generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
    }

    [Fact]
    public void Sets_whose_names_differ_only_in_case_records_and_odd_folders_compile()
    {
        var generation = Generate(
            "[Looah.LuaScripts(\".\")] static partial class Mods; [Looah.LuaScripts(\".\")] static partial class mods { class Script_a; class Code; } "
            + "[Looah.LuaScripts(\"a&<b>\\n\\u2028c\")] partial record R;",
            new Script("a.lua", "return 1"), new Script("a&<b>\n\u2028c/x.lua", "return 2"));
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics.Where(d => d.Id is not "CS8981"));
        Assert.Equal(3 + 2 + 2 + 1, generation.Result.GeneratedSources.Length);
    }

    [Fact]
    public void Scripts_with_similar_names_and_two_sets_of_a_folder_compile()
    {
        var generation = Generate(
            "[Looah.LuaScripts(\".\")] public static partial class A; [Looah.LuaScripts(\"x\")] static partial class B; "
            + "class LuaValue; class Unsafe; class global; class Code;",
            new Script("x/a-b.lua", "return 1"), new Script("x/a_b.lua", "return 2"), new Script("x/A_B.lua", "return 3"), new Script("x/é.lua", "return 4"));
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics.Where(d => d.Id is not "CS8981"));
    }

    [Fact]
    public void An_edit_of_the_code_compiles_no_script_again()
    {
        var generation = new Generation([Set, "class Other;"], scripts: [new Script("scripts/a.lua", "return 1"), new Script("scripts/b.lua", "return 2")]);
        var before = generation.Text;
        generation.Edit(1, "class Other { int x; }");
        AssertReused(generation.Reasons(LuaScriptsGenerator.ScriptStep));
        generation.Edit(0, "// a comment\n" + Set);
        AssertReused(generation.Reasons(LuaScriptsGenerator.ScriptStep));
        AssertReused(generation.Reasons(LuaScriptsGenerator.EntryStep));
        Assert.Equal(before, generation.Text);

        static void AssertReused(IncrementalStepRunReason[] reasons)
        {
            Assert.Equal(2, reasons.Length);
            Assert.All(reasons, r => Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, r.ToString()));
        }
    }

    [Fact]
    public void An_edit_of_a_script_compiles_only_that_one_again()
    {
        var generation = Generate(Set, new Script("scripts/a.lua", "return 1"), new Script("scripts/b.lua", "return 2"));
        generation.EditScript(0, new Script("scripts/a.lua", "return 3"));
        foreach (var step in new[] { LuaScriptsGenerator.ScriptStep, LuaScriptsGenerator.EntryStep })
        {
            Assert.Equal(1, generation.Reasons(step).Count(r => r == IncrementalStepRunReason.Modified));
            Assert.Equal(1, generation.Reasons(step).Count(r => r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));
        }
    }

    // ---- Long functions ----

    public static TheoryData<string> Statements =>
    [
        "t.x = t.y + t[i] ",
        "i = i + 1 ",
        "i = i + x * i - x / i ",
        "i = i .. i ",
        "if i < x then x = i end ",
        "while i ~= x do i = x end ",
        "g = g ",
        "t:m(i, x) ",
        "t[i], t[x], x = x, i, #t ",
        "t = { i, x, y = function() return i end } ",
        "if i < x then x = i end do return end do return end do return end do return end ",
        "i = 0.1 i = 0.2 ",
        "for k in pairs(t) do i = -k end ",
    ];

    private static string Repeat(string statement, int count) => string.Concat(Enumerable.Repeat(statement, count));

    // The longest function made of a statement that gets C#, with what to do first in it.
    private static string Longest(string first, string statement)
    {
        string Source(int count) => $"local i, x, t = 1, 2, {{{{}}}} function f() {first} if t then return end {Repeat(statement, count)} end";
        bool Fits(int count) => FunctionWriter.Write(BuiltScripts.Compile(Encoding.UTF8.GetBytes(Source(count))).Protos[0], 0) is not null;
        var (fits, tooMany) = (1, 1_000);
        Assert.False(Fits(tooMany));
        while (tooMany - fits > 1)
        {
            var middle = (fits + tooMany) / 2;
            (fits, tooMany) = Fits(middle) ? (middle, tooMany) : (fits, middle);
        }

        return Source(fits);
    }

    // Over one of these limits (DEFAULT_MIN_OPTS_* in the JIT's compiler.h), .NET doesn't optimize a method.
    [Theory]
    [MemberData(nameof(Statements))]
    public void The_longest_functions_are_optimized(string statement)
    {
        var source = Encoding.UTF8.GetBytes(Longest("", statement));
        var script = BuiltScripts.Build([("a", source)])["a"];
        var method = script.Code.GetType().GetNestedType("Code", BindingFlags.NonPublic)!.GetMethod("F1")!;
        var (size, instructions, blocks, locals) = Measure(method.GetMethodBody()!.GetILAsByteArray()!);
        TestContext.Current.TestOutputHelper?.WriteLine($"{BuiltScripts.Compile(source).Protos[0].Code.Length} of Lua's instructions: {size} bytes, {instructions} instructions, {blocks} blocks, {locals} uses of locals");
        Assert.InRange(size, 0, 60_000);
        Assert.InRange(instructions, 0, 20_000);
        Assert.InRange(blocks, 0, 2_000);
        Assert.InRange(locals, 0, 8_000);
        Assert.True(size > 20_000 || blocks > 700 || locals > 3_000, "The limit is far too low.");
    }

    // What the JIT counts.
    private static (int Size, int Instructions, int Blocks, int Locals) Measure(byte[] il)
    {
        var codes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => (ushort)o.Value);
        var blocks = new HashSet<int> { 0 };
        var (instructions, locals) = (0, 0);
        for (var i = 0; i < il.Length; instructions++)
        {
            var code = codes[il[i] == 0xFE ? (ushort)(0xFE00 | il[i + 1]) : il[i]];
            i += code.Size;
            locals += code.Name!.StartsWith("ldloc", StringComparison.Ordinal) || code.Name.StartsWith("stloc", StringComparison.Ordinal)
                || code.Name.StartsWith("ldarg", StringComparison.Ordinal) ? 1 : 0;
            switch (code.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                    blocks.Add(i + 1 + (sbyte)il[i]);
                    i++;
                    blocks.Add(i);
                    break;
                case OperandType.InlineBrTarget:
                    blocks.Add(i + 4 + BitConverter.ToInt32(il, i));
                    i += 4;
                    blocks.Add(i);
                    break;
                case OperandType.InlineSwitch:
                    var count = BitConverter.ToInt32(il, i);
                    var next = i + 4 + (count * 4);
                    for (i += 4; i < next; i += 4)
                    {
                        blocks.Add(next + BitConverter.ToInt32(il, i));
                    }

                    blocks.Add(next);
                    break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    i++;
                    break;
                case OperandType.InlineVar:
                    i += 2;
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    i += 8;
                    break;
                default:
                    i += 4;
                    break;
            }

            if (code.FlowControl is FlowControl.Return or FlowControl.Throw)
            {
                blocks.Add(i);
            }
        }

        return (il.Length, instructions, blocks.Count, locals);
    }

    // Before .NET optimizes them, their frames are at their largest. They nest until the stack that compiled code may use is
    // used up, and then again inside a call by a .NET function.
    [Theory]
    [MemberData(nameof(Statements))]
    public void The_longest_functions_fit_the_smallest_stack(string statement)
    {
        var source = Longest("n = n + 1 if n % 50 == 0 then nest(f) else f() end", statement);
        var script = BuiltScripts.Build([("a", Encoding.UTF8.GetBytes(source))])["a"];
        TestThread.Run(
            () =>
            {
                var engine = new LuaEngine();
                engine.Open(LuaLibraries.Safe);
                engine.Globals[engine.CreateString("n")] = 0;
                engine.Globals[engine.CreateString("nest")] = engine.CreateFunction("nest", static (ref LuaCallContext c) =>
                {
                    c.Engine.Load("return " + Repeat("(", 14) + "1" + Repeat(")", 14), "=nested");
                    c.Call(c[0], [], []);
                    return 0;
                });
                engine.Call(((LuaLoadResult.Loaded)engine.Load(script)).Function);
                var e = Assert.Throws<LuaException>(() => engine.Call(engine.Globals[engine.CreateString("f")]));
                Assert.Contains("stack overflow", e.Message, StringComparison.Ordinal);
                return 0;
            },
            maxStackSize: 256 * 1024);
    }

    [Fact]
    public void A_function_that_is_too_long_is_interpreted_and_the_build_says_so()
    {
        var source = "local function long(i)\n" + Repeat("i = i + 1 ", 2_000) + "return i end\nlocal function short(i) return i + 1 end\nreturn long(1) + short(1)";
        var generation = new Generation(["[Looah.LuaScripts(\".\")] public static partial class A;"], scripts: [new Script("a.lua", source)]);
        Assert.Equal(["LUA017 at a.lua:1: The function is too long for .NET to optimize, so it stays interpreted."], generation.Refused);
        var all = (LuaScriptSet)generation.Load().GetType("A")!.GetProperty("All")!.GetValue(null)!;
        var engine = new LuaEngine();
        Assert.Equal(2003, engine.Call(((LuaLoadResult.Loaded)engine.Load(all["a"])).Function).AsNumber());

        // Its line is known only if no directive says another.
        generation = new Generation(["[Looah.LuaScripts(\".\")] public static partial class A;"], scripts: [new Script("a.lua", "\n" + source)]);
        Assert.StartsWith("LUA017 at a.lua:2: ", Assert.Single(generation.Refused), StringComparison.Ordinal);
        generation = new Generation(["[Looah.LuaScripts(\".\")] public static partial class A;"], scripts: [new Script("a.lua", "\n# 9000 \"b\"\n" + source)]);
        Assert.StartsWith("LUA017 at a.lua:1: ", Assert.Single(generation.Refused), StringComparison.Ordinal);
    }

    // With more than the fast paths there may be.
    [Fact]
    public void A_function_with_many_fields_computes_the_same()
    {
        var source = "g, n = 2, 0 local t = { x = 3 } local function f(i) " + Repeat("n = n + g t.x = i n = n + t.x ", 60) + "return n + t.x end return f(1) + f(2) + f(3)";
        var script = BuiltScripts.Build([("a", Encoding.UTF8.GetBytes(source))])["a"];
        var (engine, expected) = (new LuaEngine(), new LuaEngine());
        Assert.Equal(
            expected.Call(((LuaLoadResult.Loaded)expected.Load(source, "=a")).Function).AsNumber(),
            engine.Call(((LuaLoadResult.Loaded)engine.Load(script)).Function).AsNumber());
    }

    // The C# compiler would fold these, and its NaN may have another sign.
    [Theory]
    [InlineData("0/0")]
    [InlineData("-(0/0)")]
    [InlineData("1/0")]
    [InlineData("-1/0")]
    [InlineData("1/-0")]
    [InlineData("0/0 ~= 0/0")]
    [InlineData("1e308 * 10")]
    [InlineData("5 % -3")]
    [InlineData("0.1 + 0.2")]
    [InlineData("123456789012345678 + 0")]
    [InlineData("-0.1 - 1e-320")]
    [InlineData("(function() do local x, y, z = 1, 2, 3 end local p, q, r return tostring(p) .. tostring(q) .. tostring(r) end)()")]
    public void Constant_expressions_give_the_same_bits(string expression)
    {
        var source = string.Format(CultureInfo.InvariantCulture, "return tostring({0}), {0}", expression);
        var script = BuiltScripts.Build([("a", Encoding.UTF8.GetBytes(source))])["a"];
        Assert.Equal(Run(e => e.Load(source, "=a")), Run(e => e.Load(script)));

        static (string, long) Run(Func<LuaEngine, LuaLoadResult> load)
        {
            var engine = new LuaEngine();
            engine.Open(LuaLibraries.Safe);
            var results = new LuaValue[2];
            engine.Call(((LuaLoadResult.Loaded)load(engine)).Function, [], results);
            return (results[0].ToString(), results[1].IsNumber ? BitConverter.DoubleToInt64Bits(results[1].AsNumber()) : 0);
        }
    }
}
