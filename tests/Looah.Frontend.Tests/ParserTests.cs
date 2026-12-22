using System.Text;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Syntax;

namespace Looah.Frontend.Tests;

/// <summary>
/// The parser accepts every production of manual §8, applies §2.5.6's precedence and associativity, keeps chains as
/// lists (design D2) and rejects what Lua 5.1 rejects. The IR it leads to is checked against luac by
/// <see cref="ListingTests"/> (spec.lua and spec2.lua hold the <c>lua-syntax</c> scenarios' chunks).
/// </summary>
public class ParserTests
{
    [Theory]
    [InlineData("1 + 2 * 3", "(+ 1 (* 2 3))")]
    [InlineData("1 * 2 + 3", "(+ (* 1 2) 3)")]
    [InlineData("1 - 2 - 3", "(- (- 1 2) 3)")]
    [InlineData("1 / 2 % 3 * 4", "(* (% (/ 1 2) 3) 4)")]
    [InlineData("2 ^ 3 ^ 2", "(^ 2 (^ 3 2))")]
    [InlineData("-2 ^ 2", "(- (^ 2 2))")]
    [InlineData("2 ^ -2", "(^ 2 (- 2))")]
    [InlineData("-x ^ -y ^ z", "(- (^ x (- (^ y z))))")]
    [InlineData("1 .. 2 .. 3", "(.. 1 (.. 2 3))")]
    [InlineData("a .. b + c", "(.. a (+ b c))")]
    [InlineData("a + b .. c", "(.. (+ a b) c)")]
    [InlineData("a < b .. c", "(< a (.. b c))")]
    [InlineData("a == b < c", "(< (== a b) c)")]   // all comparisons share one priority in 5.1
    [InlineData("a < b == c", "(== (< a b) c)")]
    [InlineData("a > b >= c <= d ~= e", "(~= (<= (>= (> a b) c) d) e)")]
    [InlineData("not a == b", "(== (not a) b)")]
    [InlineData("not not a", "(not (not a))")]
    [InlineData("#t + 1", "(+ (# t) 1)")]
    [InlineData("- - a", "(- (- a))")]
    [InlineData("a or b and c", "(or a (and b c))")]
    [InlineData("a and b or c and d", "(or (and a b) (and c d))")]
    [InlineData("a or b or c", "(or (or a b) c)")]
    [InlineData("a == b and c ~= d", "(and (== a b) (~= c d))")]
    [InlineData("(1 + 2) * 3", "(* (paren (+ 1 2)) 3)")]
    [InlineData("1 + 2 ^ 3 * 4", "(+ 1 (* (^ 2 3) 4))")]
    [InlineData("a.b.c[d]:e(f)(g){h}'i'", "a .b .c [d] :e(f) (g) ({h}) ('i')")]
    [InlineData("function(a, ...) end", "(function 1 vararg)")]
    [InlineData("{1, x = 2, [3] = 4; 5,}", "{1 x=2 [3]=4 5}")]
    [InlineData("nil, true, false, ...", "nil true false ...")]
    public void Precedence_and_associativity(string expression, string expected) =>
        Assert.Equal(expected, ParseReturn(expression));

    [Fact]
    public void A_long_chain_is_one_list()
    {
        var source = "return " + string.Join(" + ", Enumerable.Repeat("a", 1000));
        var binary = Assert.IsType<BinaryExpr>(Return(source));
        Assert.Equal(999, binary.Rest.Length);
        var suffixed = Assert.IsType<SuffixedExpr>(Return("return a" + string.Concat(Enumerable.Repeat(".b", 1000))));
        Assert.Equal(1000, suffixed.Suffixes.Length);
    }

    [Fact]
    public void Every_production_is_accepted()
    {
        const string chunk = """
            local a, b = 1, 2; local c
            local function f(x, y, ...) return x, y, ... end
            function g() end
            function t.a.b.c:m(z) return self, z end
            function t.a.b.c.f() end
            a, b = b, a
            t[1], t.x = 1
            f(1); f"s"; f{}; f[[long]]; t:m(1); t.a.b.c:m"s"; (f)(1)
            do local d = 1 end
            while a do break end
            repeat local r = 1 until r
            if a then elseif b then elseif c then else end
            if a then end
            for i = 1, 10 do end
            for i = 10, 1, -1 do end
            for k in pairs(t) do end
            for k, v in next, t, nil do end
            local x = function() end
            local y = {1, 2, 3; x = 1, ['y'] = 2, [3] = 3; f(), ...}
            local z = #y + -a * (not b and 1 or 2) .. "s" .. 1.5e3 .. 0x10
            ;;;
            return
            """;
        foreach (var build in FrontendBuilds.Names)
        {
            Assert.DoesNotContain("error:", FrontendBuilds.Get(build.Data).Describe(chunk.Replace(";;;", ""), "=spec"));
        }
    }

    // Messages recorded from PUC-Rio 5.1.5's loadstring(source, "=spec").
    [Theory]
    [InlineData("local a, b = ... return select('#', ...), {...}", null)]
    [InlineData("return 1 x=2", "spec:1: '<eof>' expected near 'x'")]
    [InlineData("function f() return ... end", "spec:1: cannot use '...' outside a vararg function near '...'")]
    [InlineData("f\n(g)", "spec:2: ambiguous syntax (function call x new statement) near '('")]
    [InlineData("f\n'g'", null)]
    [InlineData("local t = f\n{}", null)]
    [InlineData("x = (f\n)(1)", null)]
    [InlineData("return;", null)]
    [InlineData("return 1;", null)]
    [InlineData("return 1; return", "spec:1: '<eof>' expected near 'return'")]
    [InlineData("do return end x = 1", null)]
    [InlineData("while 1 do break x = 1 end", "spec:1: 'end' expected near 'x'")]
    [InlineData("break", "spec:1: no loop to break near '<eof>'")]
    [InlineData("x", "spec:1: '=' expected near '<eof>'")]
    [InlineData("f() = 1", "spec:1: unexpected symbol near '='")]
    [InlineData("(a) = 1", "spec:1: syntax error near '='")]
    [InlineData("a.b:c = 1", "spec:1: function arguments expected near '='")]
    [InlineData("local function a.b() end", "spec:1: '(' expected near '.'")]
    [InlineData("for a.b = 1, 2 do end", "spec:1: '=' or 'in' expected near '.'")]
    [InlineData("x = {[1] 2}", "spec:1: '=' expected near '2'")]
    [InlineData("x = 1 2", "spec:1: unexpected symbol near '2'")]
    public void Statements_end_where_Lua_51_says(string source, string? error)
    {
        foreach (var build in FrontendBuilds.Names)
        {
            var result = FrontendBuilds.Get(build.Data).Describe(source, "=spec");
            if (error is null)
            {
                Assert.DoesNotContain("error:", result);
            }
            else
            {
                Assert.Equal("error: " + error, result);
            }
        }
    }

    [Fact]
    public void Locals_are_scoped_to_their_block()
    {
        var main = Parse("local a; do local a; x = a end; y = a; local function f() return a end");
        var stmts = main.Body;
        var inner = Assert.IsType<DoStmt>(stmts[1]).Body.Statements;
        Assert.Equal("(local 1)", Print(Assert.IsType<AssignStmt>(inner[1]).Values.Values[0]));
        Assert.Equal("(local 0)", Print(Assert.IsType<AssignStmt>(stmts[2]).Values.Values[0]));
        var f = Assert.IsType<LocalFunctionStmt>(stmts[3]).Function;
        Assert.Equal("(upvalue 0)", Print(Assert.IsType<ReturnStmt>(f.Body[^1]).Values.Values[0]));
        Assert.Equal("a", f.Upvalues[0].Name);
        Assert.True(f.Upvalues[0].InStack);
    }

    [Fact]
    public void A_local_is_not_in_scope_in_its_own_initializer() =>
        Assert.Equal("a", Print(Assert.IsType<LocalStmt>(Parse("local a = a").Body[0]).Values.Values[0]));

    [Fact]
    public void A_local_function_is_in_scope_in_its_body()
    {
        var f = Assert.IsType<LocalFunctionStmt>(Parse("local function f() return f end").Body[0]).Function;
        Assert.Equal("(upvalue 0)", Print(Assert.IsType<ReturnStmt>(f.Body[^1]).Values.Values[0]));
    }

    [Fact]
    public void Methods_get_self()
    {
        var f = Assert.IsType<FunctionStmt>(Parse("function t:m(a) end").Body[0]).Function;
        Assert.Equal(["self", "a"], f.LocalNames);
        Assert.Equal(2, f.NumParams);
    }

    private static FunctionNode Parse(string source) => Parser.ParseChunk(Encoding.UTF8.GetBytes(source), "=spec");

    private static Expr Return(string source) => Assert.IsType<ReturnStmt>(Parse(source).Body[^1]).Values.Values[0];

    private static string ParseReturn(string expression) =>
        string.Join(" ", Assert.IsType<ReturnStmt>(Parse("return " + expression).Body[^1]).Values.Values.Select(Print));

    /// <summary>Fully parenthesized, so that the tree's shape is visible.</summary>
    private static string Print(Expr e) => e switch
    {
        NilExpr => "nil",
        TrueExpr => "true",
        FalseExpr => "false",
        VarargExpr => "...",
        NumberExpr n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        StringExpr s => "'" + Encoding.Latin1.GetString(s.Value) + "'",
        NameExpr { Var: GlobalVar g } => g.Name,
        NameExpr { Var: LocalVar l } => $"(local {l.Register})",
        NameExpr { Var: UpvalueVar u } => $"(upvalue {u.Index})",
        ParenExpr p => $"(paren {Print(p.Inner)})",
        UnaryExpr u => $"({Op(u.Op)} {Print(u.Operand)})",
        BinaryExpr b => b.Rest.Aggregate(Print(b.First), (left, term) => $"({Op(term.Op)} {left} {Print(term.Right)})"),
        SuffixedExpr s => string.Join(" ", s.Suffixes.Select(Print).Prepend(Print(s.Primary))),
        FunctionExpr f => $"(function {f.Function.NumParams}{(f.Function.Varargs == Ir.VarargKind.None ? "" : " vararg")})",
        TableExpr t => "{" + string.Join(" ", t.Items.Select(Print)) + "}",
        _ => throw new InvalidOperationException(e.GetType().Name),
    };

    private static string Print(Suffix s) => s switch
    {
        FieldSuffix f => "." + f.Name,
        IndexSuffix i => $"[{Print(i.Key)}]",
        MethodSuffix m => ":" + m.Name + Print(m.Args),
        CallSuffix c => Print(c.Args),
        _ => throw new InvalidOperationException(s.GetType().Name),
    };

    private static string Print(CallArgs a) => a switch
    {
        ParenArgs p => "(" + string.Join(" ", p.Values.Values.Select(Print)) + ")",
        TableArgs t => "(" + Print(t.Table) + ")",
        StringArgs s => "('" + Encoding.Latin1.GetString(s.Value) + "')",
        _ => throw new InvalidOperationException(a.GetType().Name),
    };

    private static string Print(TableItem item) => item switch
    {
        ListItem l => Print(l.Value),
        NamedItem n => $"{n.Name}={Print(n.Value)}",
        KeyedItem k => $"[{Print(k.Key)}]={Print(k.Value)}",
        _ => throw new InvalidOperationException(item.GetType().Name),
    };

    private static string Op(UnaryOp op) => op switch
    {
        UnaryOp.Minus => "-",
        UnaryOp.Not => "not",
        UnaryOp.Len => "#",
        _ => throw new InvalidOperationException(op.ToString()),
    };

    private static string Op(BinaryOp op) => op switch
    {
        BinaryOp.Add => "+", BinaryOp.Sub => "-", BinaryOp.Mul => "*", BinaryOp.Div => "/", BinaryOp.Mod => "%",
        BinaryOp.Pow => "^", BinaryOp.Concat => "..", BinaryOp.Ne => "~=", BinaryOp.Eq => "==", BinaryOp.Lt => "<",
        BinaryOp.Le => "<=", BinaryOp.Gt => ">", BinaryOp.Ge => ">=", BinaryOp.And => "and", BinaryOp.Or => "or",
        _ => throw new InvalidOperationException(op.ToString()),
    };
}
