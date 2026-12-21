namespace MiniVm.Tests;

/// <summary>Tail-call spike: <c>return f(args)</c> reuses the frame on every interpreter, as PUC-Rio 5.1 does (design D2).</summary>
public class TailCallTests
{
    public static TheoryData<Variant, string> Cases()
    {
        var d = new TheoryData<Variant, string>();
        foreach (var v in Enum.GetValues<Variant>())
        foreach (var s in new[] { "deep", "method", "coroutines", "protected" })
        {
            // pcall and coroutine.* exist only on the resumable variant (calls spike); the handler-table and stack
            // variants were dispatch experiments without method calls (SELF).
            if (s is "coroutines" or "protected" && v != Variant.Resumable) continue;
            if (s == "method" && v is Variant.HandlerTable or Variant.Stack) continue;
            d.Add(v, s);
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Tail_calls_match_PUC_Rio(Variant variant, string script) =>
        Assert.Equal(Corpus.Puc("tailcalls", script), Corpus.Run(variant, Corpus.Read("tailcalls", script)));

    /// <summary>Design D1: only <c>return f(args)</c> (a single, unparenthesized call) becomes TAILCALL.</summary>
    [Theory]
    [InlineData("return f(1)", true)]
    [InlineData("return o:m(1)", true)]
    [InlineData("return f(g(1))", true)]
    [InlineData("return (f(1))", false)]
    [InlineData("return f(1), 2", false)]
    [InlineData("return 1 + f(1)", false)]
    [InlineData("return f", false)]
    [InlineData("local x = f(1) return x", false)]
    [InlineData("f(1)", false)]
    public void Only_a_lone_call_in_return_position_is_a_tail_call(string source, bool tail)
    {
        var p = LuaEngine.CompileProto(source);
        Assert.Equal(tail, p.Code.Any(i => i.Op == MiniVm.Frontend.OpCode.TailCall));
    }

    /// <summary>The traceback.lua chain without xpcall (mini-vm has no debug library): the error reaches the host.</summary>
    public const string TracebackChain = """
        local function c() error("boom") end
        local function b() return c() end
        local function a() return b() end
        local function top() a() end
        top()
        """;

    /// <summary>A traceback as its sequence of Lua frames ("lua") and tail-call markers ("tail"); C frames are left out.</summary>
    public static string[] Shape(string traceback) =>
        traceback.ReplaceLineEndings("\n").Split('\n').SkipWhile(l => !l.StartsWith("stack traceback:", StringComparison.Ordinal)).Skip(1)
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("[C]", StringComparison.Ordinal))
            .Select(l => l.StartsWith("(tail call)", StringComparison.Ordinal) ? "tail" : "lua").ToArray();

    /// <summary>Design D5: one "(tail call)" line per tail call, where PUC-Rio prints them (tracebacks come from the resumable variant).</summary>
    [Fact]
    public void A_traceback_through_tail_calls_has_PUC_Rio_s_shape()
    {
        var ex = Assert.Throws<LuaException>(() => new LuaEngine(Variant.Resumable).Run(TracebackChain));
        Assert.Equal(Shape(Corpus.Puc("tailcalls", "traceback")), Shape(ex.LuaTraceback!));
    }
}
