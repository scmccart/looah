using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using MiniVm.Frontend;

namespace MiniVm.BuildTime;

/// <summary>
/// Compiles <c>.lua</c> AdditionalFiles to C# (build-time compiler spike, design D1/D2). Each Lua function becomes a
/// static method with the tiers' <c>CompiledFunction</c> signature, calling the same <c>TierOps</c> helpers as the IL
/// tier; the IR is embedded so the interpreter can resume a frame after a yield; a <c>[ModuleInitializer]</c> registers
/// the chunk under its module name. Item metadata: <c>LuaModule</c> (default: the file name) and <c>LuaFacade</c>
/// (a class name: generate a typed facade from LuaLS annotations, design D4).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LuaChunkGenerator : IIncrementalGenerator
{
    public const string TrackingName = "LuaChunk";

    private static readonly DiagnosticDescriptor SyntaxError = new(
        "LUA201", "Lua syntax error", "{0}", "Lua", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotInFacade = new(
        "LUA210", "Function left out of the typed facade", "'{0}' has no ---@param/---@return annotations and is left out of {1}",
        "Lua", DiagnosticSeverity.Info, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var chunks = context.AdditionalTextsProvider
            .Where(static t => t.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, ct) =>
            {
                var (text, options) = pair;
                var o = options.GetOptions(text);
                o.TryGetValue("build_metadata.AdditionalFiles.LuaModule", out var module);
                o.TryGetValue("build_metadata.AdditionalFiles.LuaFacade", out var facade);
                if (string.IsNullOrEmpty(module)) module = System.IO.Path.GetFileNameWithoutExtension(text.Path);
                return Lower(text.Path, module!, string.IsNullOrEmpty(facade) ? null : facade, text.GetText(ct)?.ToString() ?? "");
            })
            .WithTrackingName(TrackingName);

        context.RegisterSourceOutput(chunks, static (spc, m) =>
        {
            foreach (var d in m.Diagnostics) spc.ReportDiagnostic(d.ToDiagnostic());
            if (m.Code.Length > 0) spc.AddSource(m.HintName + ".g.cs", m.Code);
            if (m.Facade.Length > 0) spc.AddSource(m.HintName + ".Facade.g.cs", m.Facade);
        });
    }

    /// <summary>The whole transform: Lua source to generated C#. Its result is equatable (strings only), so unchanged files are cached.</summary>
    public static ChunkModel Lower(string path, string module, string? facade, string source)
    {
        var hint = "Lua_" + Identifier(module);
        Proto proto;
        try
        {
            proto = Compiler.Compile(source, module);
        }
        catch (LuaSyntaxException ex)
        {
            return new ChunkModel(hint, "", "", new EquatableArray<DiagInfo>(
                [new DiagInfo(SyntaxError.Id, path, ex.Line - 1, Math.Max(0, ex.Column - 1), $"{module}.lua:{ex.Message}", "")]));
        }

        var code = new ChunkWriter(module, hint, proto).Write();
        var diags = ImmutableArray<DiagInfo>.Empty;
        var facadeCode = "";
        if (facade is not null) (facadeCode, diags) = FacadeWriter.Write(path, module, facade, source);
        return new ChunkModel(hint, code, facadeCode, new EquatableArray<DiagInfo>(diags));
    }

    internal static string Identifier(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        return sb.ToString();
    }

    internal static string Literal(string s) => SymbolDisplay.FormatLiteral(s, quote: true);

    internal static string Number(double d) =>
        double.IsNaN(d) || double.IsInfinity(d)
            ? $"global::System.BitConverter.Int64BitsToDouble(0x{BitConverter.DoubleToInt64Bits(d):X16}L)"
            : d.ToString("R", CultureInfo.InvariantCulture) + "d";

    internal static Diagnostic Make(DiagInfo d)
    {
        var desc = d.Id == SyntaxError.Id ? SyntaxError : NotInFacade;
        var pos = new LinePosition(d.Line, d.Column);
        var loc = Location.Create(d.Path, default, new LinePositionSpan(pos, pos));
        return d.Id == SyntaxError.Id ? Diagnostic.Create(desc, loc, d.Arg0) : Diagnostic.Create(desc, loc, d.Arg0, d.Arg1);
    }
}

/// <summary>The equatable output of one file's transform.</summary>
public sealed record ChunkModel(string HintName, string Code, string Facade, EquatableArray<DiagInfo> Diagnostics);

/// <summary>A diagnostic as plain data (Roslyn's <see cref="Diagnostic"/> must not be cached in the pipeline).</summary>
public sealed record DiagInfo(string Id, string Path, int Line, int Column, string Arg0, string Arg1)
{
    public Diagnostic ToDiagnostic() => LuaChunkGenerator.Make(this);
}

public readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
    where T : IEquatable<T>
{
    private readonly ImmutableArray<T> _items = items.IsDefault ? ImmutableArray<T>.Empty : items;

    public int Length => _items.IsDefault ? 0 : _items.Length;

    public bool Equals(EquatableArray<T> other) => (_items.IsDefault ? ImmutableArray<T>.Empty : _items).SequenceEqual(other._items.IsDefault ? ImmutableArray<T>.Empty : other._items);

    public override bool Equals(object? obj) => obj is EquatableArray<T> o && Equals(o);

    public override int GetHashCode() => _items.IsDefault ? 0 : _items.Aggregate(17, (h, x) => h * 31 + x.GetHashCode());

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(_items.IsDefault ? ImmutableArray<T>.Empty : _items)).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Lowers one chunk's IR to C# (design D2): labels and gotos, registers in the shared Lua stack.</summary>
internal sealed class ChunkWriter(string module, string className, Proto root)
{
    private readonly StringBuilder _sb = new();
    private readonly List<Proto> _protos = [];

    public string Write()
    {
        Collect(root);
        var sb = _sb;
        sb.AppendLine("// <auto-generated/> by MiniVm.BuildTime.LuaChunkGenerator from module '" + module.Replace("\n", " ") + "'");
        sb.AppendLine("#pragma warning disable");
        sb.AppendLine("#nullable disable");
        sb.AppendLine("using global::System.Runtime.CompilerServices;");
        sb.AppendLine("using global::MiniVm;");
        sb.AppendLine("using global::MiniVm.Frontend;");
        sb.AppendLine();
        sb.AppendLine("namespace MiniVm.Generated");
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.CodeDom.Compiler.GeneratedCode(\"MiniVm.BuildTime\", \"0.0\")]");
        sb.AppendLine("    internal static class " + className);
        sb.AppendLine("    {");
        sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.Append("        internal static void Register() => global::MiniVm.CompiledChunks.Register(").Append(LuaChunkGenerator.Literal(module))
          .Append(", P0, new global::MiniVm.CompiledFunction[] { ");
        sb.Append(string.Join(", ", Enumerable.Range(0, _protos.Count).Select(i => "F" + i)));
        sb.AppendLine(" });");
        for (var i = 0; i < _protos.Count; i++)
        {
            sb.AppendLine();
            Function(i, _protos[i]);
        }

        for (var i = 0; i < _protos.Count; i++)
        {
            sb.AppendLine();
            Embedded(i, _protos[i]);
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private void Collect(Proto p)
    {
        _protos.Add(p);
        foreach (var c in p.Protos) Collect(c);
    }

    /// <summary>The embedded IR, rebuilt at first use: the interpreter resumes generated frames from it after a yield.</summary>
    private void Embedded(int index, Proto p)
    {
        var sb = _sb;
        sb.Append("        private static Proto P").Append(index).AppendLine("() => new Proto");
        sb.AppendLine("        {");
        sb.Append("            Name = ").Append(LuaChunkGenerator.Literal(p.Name)).AppendLine(",");
        sb.Append("            NumParams = ").Append(p.NumParams).Append(", MaxStack = ").Append(p.MaxStack).AppendLine(",");
        sb.Append("            Code = new Instr[] { ");
        sb.Append(string.Join(", ", p.Code.Select(i => $"new Instr((OpCode){(int)i.Op}, {i.A}, {i.B}, {i.C})")));
        sb.AppendLine(" },");
        sb.Append("            Constants = new object[] { ");
        sb.Append(string.Join(", ", p.Constants.Select(k => k is string s ? LuaChunkGenerator.Literal(s) : "(object)" + LuaChunkGenerator.Number((double)k))));
        sb.AppendLine(" },");
        sb.Append("            Protos = new Proto[] { ");
        sb.Append(string.Join(", ", p.Protos.Select(c => "P" + _protos.IndexOf(c) + "()")));
        sb.AppendLine(" },");
        sb.Append("            Upvals = new UpvalDesc[] { ");
        sb.Append(string.Join(", ", p.Upvals.Select(u => $"new UpvalDesc({(u.InStack ? "true" : "false")}, {u.Index})")));
        sb.AppendLine(" },");
        sb.AppendLine("        };");
    }

    private void Function(int index, Proto p)
    {
        var sb = _sb;
        sb.Append("        // function ").Append(p.Name.Replace("\n", " ")).Append(": ").Append(p.Code.Length).AppendLine(" instructions");
        sb.Append("        private static CompiledResult F").Append(index).AppendLine("(LuaEngine e, LuaThread th)");
        sb.AppendLine("        {");
        sb.AppendLine("            int @base = TierOps.Base(th);");
        sb.AppendLine("            LuaClosure cl = TierOps.Closure(th);");
        sb.AppendLine("            Value[] k = cl.Proto.K;");
        sb.AppendLine("            ref Value r = ref TierOps.Regs(th, @base);");
        for (var pc = 0; pc < p.Code.Length; pc++)
        {
            sb.Append("        L").Append(pc).Append(": ");
            Instruction(pc, p.Code[pc]);
            sb.AppendLine();
        }

        sb.AppendLine("        }");
    }

    private static string R(int r) => r == 0 ? "r" : $"Unsafe.Add(ref r, {r})";

    private static string Rk(int x) => x < Instr.RkConstant ? R(x) : $"k[{x - Instr.RkConstant}]";

    private const string Reload = "r = ref TierOps.Regs(th, @base);";

    private void Instruction(int pc, Instr i)
    {
        var s = i.Op switch
        {
            OpCode.Move => $"{R(i.A)} = {R(i.B)};",
            OpCode.LoadK => $"{R(i.A)} = k[{i.B}];",
            OpCode.LoadBool => $"TierOps.LoadBool(ref {R(i.A)}, {(i.B != 0 ? "true" : "false")});" + (i.C != 0 ? $" goto L{pc + 2};" : ""),
            OpCode.LoadNil => string.Concat(Enumerable.Range(i.A, i.B + 1).Select(x => $"{R(x)} = default; ")),
            OpCode.GetUpval => $"TierOps.GetUpval(cl, {i.B}, ref {R(i.A)});",
            OpCode.SetUpval => $"TierOps.SetUpval(cl, {i.B}, in {R(i.A)});",
            OpCode.GetGlobal => $"TierOps.GetGlobal(e, in k[{i.B}], ref {R(i.A)});",
            OpCode.SetGlobal => $"TierOps.SetGlobal(e, in k[{i.B}], in {R(i.A)});",
            OpCode.GetTable => $"TierOps.GetTable(ref {R(i.A)}, in {R(i.B)}, in {Rk(i.C)});",
            OpCode.SetTable => $"TierOps.SetTable(in {R(i.A)}, in {Rk(i.B)}, in {Rk(i.C)});",
            OpCode.NewTable => $"TierOps.NewTable(e, ref {R(i.A)}, {i.B}, {i.C});",
            OpCode.Self => $"TierOps.Self(ref {R(i.A)}, ref {R(i.A + 1)}, in {R(i.B)}, in {Rk(i.C)});",
            OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow =>
                $"TierOps.{i.Op}(ref {R(i.A)}, in {Rk(i.B)}, in {Rk(i.C)});",
            OpCode.Unm or OpCode.Not or OpCode.Len => $"TierOps.{i.Op}(ref {R(i.A)}, in {R(i.B)});",
            OpCode.Concat => $"TierOps.Concat(ref {R(i.A)}, in {R(i.B)}, in {R(i.C)});",
            OpCode.Jmp => $"goto L{pc + 1 + i.B};",
            // if ((B op C) != A) skip the following jump.
            OpCode.Eq or OpCode.Lt or OpCode.Le => $"if ({(i.A != 0 ? "!" : "")}TierOps.{i.Op}(in {Rk(i.B)}, in {Rk(i.C)})) goto L{pc + 2};",
            OpCode.Test => $"if ({(i.C != 0 ? "!" : "")}TierOps.Truthy(in {R(i.A)})) goto L{pc + 2};",
            OpCode.Call => $"if (TierOps.Call(e, th, @base, {i.A}, {i.B}, {i.C}, {pc + 1})) return CompiledResult.Yielded; {Reload}",
            OpCode.Return => $"TierOps.Return(th, @base, {i.A}, {i.B - 1}); return CompiledResult.Returned;",
            // Tail-call spike (design D3): a replaced frame (2) or a yield (1) is this function's result; 0 carries on to RETURN A 0.
            OpCode.TailCall => $"{{ int tail = TierOps.TailCall(e, th, @base, {i.A}, {i.B}, {pc + 1}); if (tail != 0) return (CompiledResult)tail; {Reload} }}",
            OpCode.ForPrep => $"TierOps.ForPrep(ref {R(i.A)}, in {R(i.A + 1)}, in {R(i.A + 2)}); goto L{pc + 1 + i.B};",
            OpCode.ForLoop => $"if (TierOps.ForLoop(ref {R(i.A)}, in {R(i.A + 1)}, in {R(i.A + 2)}, ref {R(i.A + 3)})) goto L{pc + 1 + i.B};",
            // The iterator runs Lua, which can move the stack: reload before testing the result.
            OpCode.TForLoop => $"{{ bool more = TierOps.TForLoop(th, @base, {i.A}, {i.C}); {Reload} if (!more) goto L{pc + 2}; }}",
            OpCode.Closure => $"TierOps.MakeClosure(th, cl, {i.B}, @base, ref {R(i.A)});",
            OpCode.Close => $"TierOps.Close(th, @base + {i.A});",
            _ => throw new NotSupportedException("opcode " + i.Op),
        };
        _sb.Append(s);
    }
}

/// <summary>
/// The typed module facade (design D4, exploratory): a static class with one typed method per top-level function that
/// carries LuaLS <c>---@param</c>/<c>---@return</c> annotations. Unannotated functions get LUA210 and are left out.
/// </summary>
internal static class FacadeWriter
{
    private static readonly Regex Function = new(@"^function\s+([A-Za-z_]\w*)\s*\(([^)]*)\)", RegexOptions.Compiled);
    private static readonly Regex Param = new(@"^---@param\s+([A-Za-z_]\w*)\s+(\w+)", RegexOptions.Compiled);
    private static readonly Regex Return = new(@"^---@return\s+(\w+)", RegexOptions.Compiled);

    public static (string Code, ImmutableArray<DiagInfo> Diagnostics) Write(string path, string module, string className, string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var diags = ImmutableArray.CreateBuilder<DiagInfo>();
        var methods = new StringBuilder();
        var pending = new Dictionary<string, string>(StringComparer.Ordinal);
        string? ret = null;
        var annotated = false;
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].Trim();
            Match m;
            if ((m = Param.Match(line)).Success)
            {
                pending[m.Groups[1].Value] = m.Groups[2].Value;
                annotated = true;
                continue;
            }

            if ((m = Return.Match(line)).Success)
            {
                ret = m.Groups[1].Value;
                annotated = true;
                continue;
            }

            if ((m = Function.Match(line)).Success)
            {
                var name = m.Groups[1].Value;
                var ps = m.Groups[2].Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
                if (!annotated || ps.Any(x => !pending.ContainsKey(x)))
                    diags.Add(new DiagInfo("LUA210", path, n, 0, name, className));
                else
                    Method(methods, name, ps.Select(x => (x, pending[x])).ToArray(), ret);
            }

            if (!line.StartsWith("---", StringComparison.Ordinal))
            {
                pending.Clear();
                ret = null;
                annotated = false;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/> typed facade for Lua module '" + module.Replace("\n", " ") + "'");
        sb.AppendLine("#pragma warning disable");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using global::MiniVm;");
        sb.AppendLine();
        sb.AppendLine("namespace MiniVm.Generated");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>Typed calls into Lua module " + System.Security.SecurityElement.Escape(module) + "'s global functions. Load the module first.</summary>");
        sb.AppendLine("    public static partial class " + className);
        sb.AppendLine("    {");
        sb.Append(methods);
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return (sb.ToString(), diags.ToImmutable());
    }

    private static string ClrType(string lua) => lua switch
    {
        "number" or "integer" => "double",
        "string" => "string",
        "boolean" => "bool",
        _ => "global::MiniVm.Value",
    };

    private static string ToValue(string lua, string expr) => lua switch
    {
        "number" or "integer" => $"Value.FromNumber({expr})",
        "string" => $"Value.FromObject({expr})",
        "boolean" => $"Value.FromBool({expr})",
        _ => expr,
    };

    private static string FromValue(string lua, string expr) => lua switch
    {
        "number" or "integer" => $"{expr}.Number",
        "string" => $"(string){expr}.Ref!",
        "boolean" => $"{expr}.IsTruthy",
        _ => expr,
    };

    private static void Method(StringBuilder sb, string name, (string Name, string Type)[] ps, string? ret)
    {
        var id = "@" + name;
        var rt = ret is null ? "void" : ClrType(ret);
        sb.Append("        public static ").Append(rt).Append(' ').Append(id).Append("(LuaEngine engine");
        foreach (var (n, t) in ps) sb.Append(", ").Append(ClrType(t)).Append(" @").Append(n);
        sb.AppendLine(")");
        sb.AppendLine("        {");
        // Span collection expressions live on the stack (Value holds a reference, so stackalloc is not allowed).
        sb.Append("            global::System.Span<Value> args = [").Append(string.Join(", ", ps.Select(x => ToValue(x.Type, "@" + x.Name)))).AppendLine("];");
        sb.AppendLine("            global::System.Span<Value> results = [default];");
        sb.Append("            engine.Call((LuaFunction)engine.Globals[").Append(LuaChunkGenerator.Literal(name)).AppendLine("].Ref!, args, results);");
        if (ret is not null) sb.Append("            return ").Append(FromValue(ret, "results[0]")).AppendLine(";");
        sb.AppendLine("        }");
    }
}
