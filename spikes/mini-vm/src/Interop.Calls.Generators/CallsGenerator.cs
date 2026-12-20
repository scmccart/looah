using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MiniVm.Interop.Generators;

/// <summary>
/// Calls-and-coroutines spike generator (design D1, D3):
/// <list type="bullet">
/// <item><c>[LuaContract]</c> interface or delegate → <c>{Name}Lua.Wrap</c>, a typed adapter over a Lua object or function.</item>
/// <item><c>[LuaExport]</c> static methods → <c>RegisterLua(LuaTable)</c> on their class; an <c>async</c> method becomes a
/// yield plus a continuation, so Lua calls it like a blocking function from a scheduler coroutine.</item>
/// </list>
/// Every type is decided here, at compile time: nothing reflective runs, so the output is NativeAOT- and trim-safe.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class CallsGenerator : IIncrementalGenerator
{
    private const string Ns = "MiniVm.Interop.";

    public static readonly DiagnosticDescriptor Unsupported = new(
        "LUAC001", "Unsupported contract member", "{0}", "Interop", DiagnosticSeverity.Error, true);

    public static readonly DiagnosticDescriptor BadExport = new(
        "LUAC002", "Invalid Lua export", "{0}", "Interop", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var contracts = context.SyntaxProvider.ForAttributeWithMetadataName(
                Ns + "LuaContractAttribute",
                static (n, _) => n is InterfaceDeclarationSyntax or DelegateDeclarationSyntax,
                static (ctx, ct) => Contract(ctx, ct))
            .WithTrackingName("Contracts");

        var exports = context.SyntaxProvider.ForAttributeWithMetadataName(
                Ns + "LuaExportAttribute",
                static (n, _) => n is MethodDeclarationSyntax,
                static (ctx, ct) => ExportOwner(ctx, ct))
            .WithTrackingName("Exports")
            .Collect()
            .Select(static (all, _) => Merge(all))
            .WithTrackingName("ExportOwners");

        context.RegisterSourceOutput(contracts, static (spc, t) => Emit(spc, t));
        context.RegisterSourceOutput(exports, static (spc, owners) =>
        {
            foreach (var t in owners) Emit(spc, t);
        });
    }

    private static void Emit(SourceProductionContext spc, Target t)
    {
        foreach (var d in t.Diags) spc.ReportDiagnostic(d.ToDiagnostic(d.Id == Unsupported.Id ? Unsupported : BadExport));
        if (t.Diags.Count > 0) return;
        var source = t.Kind switch
        {
            "interface" => Emitter.Interface(t),
            "delegate" => Emitter.Delegate(t),
            _ => Emitter.Exports(t),
        };
        spc.AddSource(t.Fqn.Replace("global::", string.Empty).Replace('<', '_').Replace('>', '_') + ".Lua.g.cs", source);
    }

    private static Target Contract(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var diags = new List<Diag>();
        var passSelf = true;
        foreach (var arg in ctx.Attributes[0].NamedArguments)
            if (arg.Key == "PassSelf" && arg.Value.Value is bool b) passSelf = b;

        var methods = new List<Method>();
        string kind;
        if (ctx.TargetSymbol is INamedTypeSymbol { TypeKind: TypeKind.Delegate } del)
        {
            kind = "delegate";
            methods.Add(MethodOf(del.DelegateInvokeMethod!, diags));
        }
        else
        {
            kind = "interface";
            var type = (INamedTypeSymbol)ctx.TargetSymbol;
            foreach (var member in type.GetMembers())
            {
                ct.ThrowIfCancellationRequested();
                if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary, IsStatic: false } m) methods.Add(MethodOf(m, diags));
                else if (member is not IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet })
                    diags.Add(At(member, Unsupported.Id, $"'{member.Name}' is not supported in a Lua contract: only methods are"));
                else
                    continue;
            }
        }

        var sym = (INamedTypeSymbol)ctx.TargetSymbol;
        return new Target(kind, Namespace(sym), sym.Name, Fqn(sym), Access(sym), passSelf, methods.ToEquatable(), diags.ToEquatable());
    }

    private static Target ExportOwner(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var diags = new List<Diag>();
        var m = (IMethodSymbol)ctx.TargetSymbol;
        var owner = m.ContainingType;
        var partial = owner.DeclaringSyntaxReferences.Any(r =>
            r.GetSyntax(ct) is ClassDeclarationSyntax c && c.Modifiers.Any(x => x.Text == "partial"));
        if (!owner.IsStatic || !partial) diags.Add(At(owner, BadExport.Id, $"'{owner.Name}' must be a static partial class to export methods to Lua"));
        if (!m.IsStatic) diags.Add(At(m, BadExport.Id, $"'{m.Name}' must be static to be exported to Lua"));
        var method = MethodOf(m, diags);
        return new Target("exports", Namespace(owner), owner.Name, Fqn(owner), Access(owner), false, new[] { method }.ToEquatable(), diags.ToEquatable());
    }

    private static EquatableArray<Target> Merge(ImmutableArray<Target> all) =>
        all.GroupBy(t => t.Fqn)
            .Select(g => g.First() with
            {
                Methods = g.SelectMany(t => t.Methods).OrderBy(x => x.LuaName, StringComparer.Ordinal).ToEquatable(),
                Diags = g.SelectMany(t => t.Diags).Distinct().ToEquatable(),
            })
            .ToEquatable();

    private static Method MethodOf(IMethodSymbol m, List<Diag> diags)
    {
        if (m.IsGenericMethod) diags.Add(At(m, Unsupported.Id, $"'{m.Name}' is generic; Lua calls need concrete types"));
        foreach (var p in m.Parameters)
            if (p.RefKind != RefKind.None) diags.Add(At(m, Unsupported.Id, $"'{m.Name}' has a ref/out parameter '{p.Name}'"));

        var luaName = m.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Ns + "LuaNameAttribute")
            ?.ConstructorArguments.FirstOrDefault().Value as string ?? m.Name;
        var ps = m.Parameters.Select(p => new Param(p.Name, Fqn(p.Type))).ToEquatable();
        var async = "";
        string? returns = m.ReturnsVoid ? null : Fqn(m.ReturnType);
        if (m.ReturnType is INamedTypeSymbol rt && rt.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks" && rt.Name == "Task")
        {
            async = rt.IsGenericType ? "TaskOfT" : "Task";
            returns = rt.IsGenericType ? Fqn(rt.TypeArguments[0]) : null;
        }

        return new Method(m.Name, luaName, returns, ps, async);
    }

    private static Diag At(ISymbol s, string id, string message)
    {
        var loc = s.Locations.FirstOrDefault(l => l.IsInSource);
        return loc is null
            ? new Diag(id, message, string.Empty, 0, 0)
            : new Diag(id, message, loc.SourceTree!.FilePath, loc.SourceSpan.Start, loc.SourceSpan.Length);
    }

    private static string Fqn(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string Namespace(ISymbol s) => s.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : string.Empty;

    private static string Access(ISymbol s) => s.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
}

internal static class Emitter
{
    private const string Header = "// <auto-generated/> by MiniVm.Interop.Generators (calls-and-coroutines spike)\n#nullable enable\n";

    public static string Interface(Target t)
    {
        var sb = Open(t);
        sb.AppendLine($"/// <summary>Typed adapter over a Lua object implementing <see cref=\"{Cref(t.Fqn)}\"/>.</summary>");
        sb.AppendLine($"{t.Accessibility} static class {AdapterName(t)}");
        sb.AppendLine("{");
        sb.AppendLine($"    public static {t.Fqn} Wrap(global::MiniVm.LuaEngine engine, global::MiniVm.Value obj) => new Adapter(engine, obj);");
        sb.AppendLine();
        sb.AppendLine($"    private sealed class Adapter : {t.Fqn}");
        sb.AppendLine("    {");
        for (var i = 0; i < t.Methods.Count; i++)
            sb.AppendLine($"        private static readonly global::MiniVm.Value K{i} = global::MiniVm.Value.FromObject(string.Intern(\"{t.Methods.Items[i].LuaName}\"));");
        sb.AppendLine("        private readonly global::MiniVm.LuaEngine _e;");
        sb.AppendLine("        private readonly global::MiniVm.Value _self;");
        sb.AppendLine();
        sb.AppendLine("        public Adapter(global::MiniVm.LuaEngine e, global::MiniVm.Value self)");
        sb.AppendLine("        {");
        sb.AppendLine("            _e = e;");
        sb.AppendLine("            _self = self;");
        sb.AppendLine("        }");
        for (var i = 0; i < t.Methods.Count; i++)
        {
            var m = t.Methods.Items[i];
            sb.AppendLine();
            sb.AppendLine($"        public {m.Returns ?? "void"} {m.Name}({Params(m)})");
            sb.AppendLine("        {");
            sb.AppendLine($"            if (global::MiniVm.Ops.Index(_self, K{i}).Ref is not global::MiniVm.LuaFunction fn)");
            sb.AppendLine($"                throw new global::MiniVm.LuaException(\"contract method '{m.LuaName}' is not a function\");");
            CallBody(sb, m, t.PassSelf ? "_self" : null, "            ");
            sb.AppendLine("        }");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    public static string Delegate(Target t)
    {
        var m = t.Methods.Items[0];
        var sb = Open(t);
        sb.AppendLine($"/// <summary>Typed adapter over a Lua function as <see cref=\"{Cref(t.Fqn)}\"/>.</summary>");
        sb.AppendLine($"{t.Accessibility} static class {AdapterName(t)}");
        sb.AppendLine("{");
        sb.AppendLine($"    public static {t.Fqn} Wrap(global::MiniVm.LuaEngine engine, global::MiniVm.LuaFunction fn) => new Adapter(engine, fn).Invoke;");
        sb.AppendLine();
        sb.AppendLine("    private sealed class Adapter(global::MiniVm.LuaEngine e, global::MiniVm.LuaFunction fn)");
        sb.AppendLine("    {");
        sb.AppendLine("        private readonly global::MiniVm.LuaEngine _e = e;");
        sb.AppendLine();
        sb.AppendLine($"        public {m.Returns ?? "void"} Invoke({Params(m)})");
        sb.AppendLine("        {");
        CallBody(sb, m, null, "            ");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    public static string Exports(Target t)
    {
        var sb = Open(t);
        sb.AppendLine($"static partial class {t.Name}");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>Adds this class's <c>[LuaExport]</c> methods to <paramref name=\"target\"/>.</summary>");
        sb.AppendLine("    public static void RegisterLua(global::MiniVm.LuaTable target)");
        sb.AppendLine("    {");
        foreach (var m in t.Methods)
        {
            sb.AppendLine($"        target[\"{m.LuaName}\"] = new global::MiniVm.ContextFunction(\"{m.LuaName}\", static (ref global::MiniVm.LuaCallContext ctx) =>");
            sb.AppendLine("        {");
            var args = string.Join(", ", m.Params.Select((p, i) =>
                $"global::MiniVm.Interop.LuaMarshal<{p.Type}>.FromLua(ctx.Args.Length > {i} ? ctx.Args[{i}] : default)"));
            var call = $"{t.Fqn}.{m.Name}({args})";
            switch (m.Async)
            {
                case "TaskOfT":
                case "Task":
                    // The generated continuation: yield until the task completes, then resume with its result.
                    sb.AppendLine($"            return global::MiniVm.Interop.LuaScheduler.Await(ref ctx, {call});");
                    break;
                default:
                    if (m.Returns is null)
                    {
                        sb.AppendLine($"            {call};");
                        sb.AppendLine("            return 0;");
                    }
                    else
                    {
                        sb.AppendLine($"            ctx.Results[0] = global::MiniVm.Interop.LuaMarshal<{m.Returns}>.ToLua(ctx.Engine, {call});");
                        sb.AppendLine("            return 1;");
                    }

                    break;
            }

            sb.AppendLine("        });");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void CallBody(StringBuilder sb, Method m, string? self, string indent)
    {
        var n = m.Params.Count + (self is null ? 0 : 1);
        sb.AppendLine($"{indent}var call = _e.BeginCall(fn, {n});");
        if (n > 0) sb.AppendLine($"{indent}var args = call.Args;");
        var i = 0;
        if (self is not null) sb.AppendLine($"{indent}args[{i++}] = {self};");
        foreach (var p in m.Params) sb.AppendLine($"{indent}args[{i++}] = global::MiniVm.Interop.LuaMarshal<{p.Type}>.ToLua(_e, {p.Name});");
        if (m.Returns is null)
        {
            sb.AppendLine($"{indent}call.Invoke();");
        }
        else
        {
            sb.AppendLine($"{indent}var r = call.Invoke();");
            sb.AppendLine($"{indent}return global::MiniVm.Interop.LuaMarshal<{m.Returns}>.FromLua(r.Length > 0 ? r[0] : default);");
        }
    }

    private static StringBuilder Open(Target t)
    {
        var sb = new StringBuilder(Header);
        if (t.Namespace.Length > 0) sb.AppendLine($"namespace {t.Namespace};");
        sb.AppendLine();
        return sb;
    }

    private static string AdapterName(Target t) => t.Name + "Lua";

    private static string Params(Method m) => string.Join(", ", m.Params.Select(p => $"{p.Type} {p.Name}"));

    private static string Cref(string fqn) => fqn.Replace("global::", string.Empty).Replace('<', '{').Replace('>', '}');
}
