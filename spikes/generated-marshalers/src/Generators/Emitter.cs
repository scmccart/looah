using System.Text;

namespace Looah.Spikes.Generators;

/// <summary>Writes the generated C#. All conversions go through <c>LuaConvert</c> and the same rules as the hand-written baselines.</summary>
internal sealed class Emitter
{
    private const string I = "global::Looah.Spikes.Interop.";
    private const string Value = I + "LuaValue";
    private const string Err = I + "MarshalError";
    private const string Cv = I + "LuaConvert";

    private readonly StringBuilder _helpers = new();
    private readonly HashSet<string> _enumHelpers = [];
    private int _counter;

    // ================================================================ conversions

    /// <summary>A C# expression converting <paramref name="expr"/> (of the conv's .NET type) to a LuaValue.</summary>
    public string ToLua(Conv c, string expr)
    {
        if (c.NullableValue) return $"({expr}.HasValue ? {ToLua(c.NonNull, $"{expr}.GetValueOrDefault()")} : default({Value}))";
        if (c.NullableRef && !IsNullSafe(c.Kind)) return $"({expr} is null ? default({Value}) : {ToLua(c.NonNull, expr)})";
        return c.Kind switch
        {
            ConvKind.Double or ConvKind.Single or ConvKind.Int32 or ConvKind.Int16 or ConvKind.Byte => $"{Value}.FromNumber({expr})",
            ConvKind.Int64 => $"{Cv}.FromInt64({expr})",
            ConvKind.Boolean => $"{Value}.FromBool({expr})",
            ConvKind.String => $"{Value}.FromString({expr})",
            ConvKind.Enum when c.EnumAsName => $"{EnumHelper(c)}_ToLua({expr})",
            ConvKind.Enum => $"{Value}.FromNumber((double)({c.EnumUnderlying}){expr})",
            ConvKind.Shape or ConvKind.TableView or ConvKind.Object => $"{c.NonNull.Type}.ToLua({expr})",
            ConvKind.View or ConvKind.Marshaler => $"{c.Target}.ToLua({expr})",
            ConvKind.LuaTable => $"{Value}.FromTable({expr})",
            ConvKind.LuaValue => expr,
            ConvKind.Array or ConvKind.List or ConvKind.Dictionary => $"{CollectionToLua(c)}({expr})",
            ConvKind.Char => $"{Value}.FromString({expr}.ToString())",
            ConvKind.ListView => $"{I}LuaListView<{c.Element!.Type}, {ElemType(c.Element)}>.ToLua({expr})",
            ConvKind.DictView => $"{I}LuaDictView<{c.Element!.Type}, {ElemType(c.Element)}>.ToLua({expr})",
            ConvKind.Delegate => $"{DelegateHelper(c)}_ToLua({expr})",
            _ => $"default({Value}) /* unresolved {c.Display} */",
        };
    }

    private static bool IsNullSafe(ConvKind k) => k is ConvKind.String or ConvKind.LuaTable or ConvKind.Shape or ConvKind.Object or ConvKind.View or ConvKind.Array or ConvKind.List or ConvKind.Dictionary or ConvKind.ListView or ConvKind.DictView or ConvKind.Delegate;

    /// <summary>
    /// A boolean C# expression: try to convert <paramref name="v"/> (a LuaValue lvalue) into a new
    /// variable <paramref name="output"/>, reporting into <paramref name="err"/>. Nullability must
    /// already be handled by the caller (nil checked); this converts the non-null form.
    /// </summary>
    public string TryFrom(Conv c, string v, string output, string err)
    {
        c = c.NonNull;
        return c.Kind switch
        {
            ConvKind.Double => $"{Cv}.TryToDouble({v}, out var {output}, ref {err})",
            ConvKind.Single => $"{Cv}.TryToSingle({v}, out var {output}, ref {err})",
            ConvKind.Int32 => $"{Cv}.TryToInt32({v}, out var {output}, ref {err})",
            ConvKind.Int64 => $"{Cv}.TryToInt64({v}, out var {output}, ref {err})",
            ConvKind.Int16 => $"{Cv}.TryToInt16({v}, out var {output}, ref {err})",
            ConvKind.Byte => $"{Cv}.TryToByte({v}, out var {output}, ref {err})",
            ConvKind.Boolean => $"{Cv}.TryToBoolean({v}, out var {output}, ref {err})",
            ConvKind.String => $"{Cv}.TryToString({v}, out var {output}, ref {err})",
            ConvKind.Enum => $"{EnumHelper(c)}_TryFromLua({v}, out var {output}, ref {err})",
            ConvKind.Shape or ConvKind.TableView or ConvKind.Object => $"{c.Type}.TryFromLua({v}, out var {output}, ref {err})",
            ConvKind.View or ConvKind.Marshaler => $"{c.Target}.TryFromLua({v}, out var {output}, ref {err})",
            ConvKind.LuaTable => $"{Cv}.TryToTable({v}, out var {output}, ref {err})",
            ConvKind.LuaValue => $"{Cv}.TryToValue({v}, out var {output}, ref {err})",
            ConvKind.Array or ConvKind.List or ConvKind.Dictionary => $"{CollectionTryFrom(c)}({v}, out var {output}, ref {err})",
            ConvKind.Char => $"{I}LuaInterop.TryToChar({v}, out var {output}, ref {err})",
            ConvKind.ListView or ConvKind.DictView => $"{ViewTryFrom(c)}({v}, out var {output}, ref {err})",
            ConvKind.Delegate => $"{DelegateHelper(c)}_TryFromLua({v}, out var {output}, ref {err})",
            _ => $"{err}.Fail(\"unsupported type {c.Display}\")",
        };
    }

    /// <summary>
    /// The Lua type class an argument must have for an overload to apply (design D1). Numbers are refined by what the
    /// parameter can hold exactly, so <c>f(int)</c> and <c>f(double)</c> coexist; two parameters with the same class
    /// can't be told apart.
    /// </summary>
    public static string TagClass(Conv c) => c.NonNull.Kind switch
    {
        ConvKind.Int32 or ConvKind.Int16 or ConvKind.Byte => "number:int",
        ConvKind.Int64 => "number:long",
        // float and double both take any number (float by rounding), so they are one class: f(float) + f(double) is LUA003.
        ConvKind.Single or ConvKind.Double => "number",
        ConvKind.Enum => c.EnumAsName ? "string" : "number:int",
        ConvKind.Char => "string:char",
        ConvKind.String => "string",
        ConvKind.Boolean => "boolean",
        ConvKind.Shape or ConvKind.TableView => "table:shape",
        ConvKind.Array or ConvKind.List or ConvKind.Dictionary => "table:collection",
        ConvKind.LuaTable => "table",
        ConvKind.Delegate => "function",
        ConvKind.Object or ConvKind.View => "userdata:" + c.NonNull.Type,
        ConvKind.ListView or ConvKind.DictView => "userdata:" + c.NonNull.Type,
        _ => "any",
    };

    /// <summary>How specific a parameter is: lower is tried first (design D1: int, long, float, double; char before string; shape, collection, LuaTable).</summary>
    public static int Rank(Conv c) => TagClass(c) switch
    {
        "number:int" or "string:char" or "table:shape" => 0,
        "number:long" or "table:collection" => 1,
        "table" => 2,
        "number" => 3,
        "any" => 9,
        _ => 0,
    };

    /// <summary>A parameter's tag class; span parameters take a table whatever their element type.</summary>
    public static string ParamTag(Param p) => p.Mode switch
    {
        ParamMode.TypeToken => "type:" + p.Token,
        ParamMode.Span or ParamMode.ReadOnlySpan => "table:collection",
        _ => TagClass(p.Conv),
    };

    private static string ParamTest(Param p, string v) => p.Mode is ParamMode.Span or ParamMode.ReadOnlySpan
        ? $"{v}.Type == {I}LuaType.Table"
        : p.Default is null ? TagTest(p.Conv, v) : $"({v}.IsNil || {TagTest(p.Conv, v)})";

    /// <summary>Table classes whose tag test can pass while the conversion still fails, so the next overload must be tried.</summary>
    private static bool SoftFail(Param p) => p.Mode == ParamMode.In && TagClass(p.Conv) is "table:shape" or "table:collection";

    private static string TagTest(Conv c, string v)
    {
        var tag = TagClass(c);
        var test = tag switch
        {
            "number:int" => $"{I}LuaInterop.IsInt32({v})",
            "number:long" => $"{I}LuaInterop.IsInt53({v})",
            "number" => $"{v}.IsNumber",
            "string:char" => $"{I}LuaInterop.IsChar({v})",
            "string" => $"{v}.Type == {I}LuaType.String",
            "boolean" => $"{v}.Type == {I}LuaType.Boolean",
            "table" or "table:shape" or "table:collection" => $"{v}.Type == {I}LuaType.Table",
            "function" => $"{v}.Type == {I}LuaType.Function",
            "any" => "true",
            _ => $"({v}.RawRef is {I}LuaUserData {{ Target: {c.NonNull.Type} }})",
        };
        return c.NullableRef || c.NullableValue ? $"({v}.IsNil || {test})" : test;
    }

    // ---------------------------------------------------------------- elements, views, delegates

    private readonly HashSet<string> _seen = [];

    /// <summary>A nested <c>ILuaElement&lt;T&gt;</c> struct converting one element type, for the generic span and view helpers.</summary>
    private string ElemType(Conv c)
    {
        var name = "__Elem_" + Mangle(c.Type);
        if (!_seen.Add(name)) return name;
        var h = new StringBuilder();
        h.AppendLine($"    private readonly struct {name} : {I}ILuaElement<{c.Type}>");
        h.AppendLine("    {");
        h.AppendLine($"        public static {Value} ToLua({c.Type} value) => {ToLua(c, "value")};");
        h.AppendLine();
        h.AppendLine($"        public static bool TryFromLua(in {Value} value, out {c.Type} result, ref {Err} e)");
        h.AppendLine("        {");
        h.AppendLine($"            if ({TryFrom(c, "value", "x", "e")}) {{ result = x; return true; }}");
        h.AppendLine("            result = default!;");
        h.AppendLine("            return false;");
        h.AppendLine("        }");
        h.AppendLine("    }");
        h.AppendLine();
        _helpers.Append(h);
        return name;
    }

    private string ViewTryFrom(Conv c)
    {
        var name = "__View_" + Mangle(c.Type) + "_TryFromLua";
        if (!_seen.Add(name)) return name;
        var elem = ElemType(c.Element!);
        var (view, iface) = c.Kind == ConvKind.ListView
            ? ($"{I}LuaListView<{c.Element!.Type}, {elem}>", $"global::System.Collections.Generic.IList<{c.Element!.Type}>")
            : ($"{I}LuaDictView<{c.Element!.Type}, {elem}>", $"global::System.Collections.Generic.IDictionary<string, {c.Element!.Type}>");
        var h = new StringBuilder();
        h.AppendLine($"    private static bool {name}(in {Value} v, out {c.Type} r, ref {Err} e)");
        h.AppendLine("    {");
        h.AppendLine($"        if ({view}.TryFromLua(v, out {iface} x, ref e) && x is {c.Type} t) {{ r = t; return true; }}");
        h.AppendLine("        r = null!;");
        h.AppendLine($"        return x is null ? false : e.Fail(\"expected a view of {c.Display}\");");
        h.AppendLine("    }");
        h.AppendLine();
        _helpers.Append(h);
        return name;
    }

    /// <summary>
    /// A Lua function going in becomes a delegate that calls it, cached per function so <c>-=</c> finds the same one
    /// (task 3.3); a delegate coming out becomes a Lua function that converts its arguments and calls it.
    /// </summary>
    private string DelegateHelper(Conv c)
    {
        var name = "__Delegate_" + Mangle(c.Type);
        if (!_seen.Add(name)) return name;
        var t = c.NonNull.Type;
        var ps = c.DelegateParams;
        var h = new StringBuilder();
        var names = string.Join(", ", Enumerable.Range(0, ps.Length).Select(i => $"__a{i}"));
        h.AppendLine($"    private static bool {name}_TryFromLua(in {Value} v, out {t} r, ref {Err} e)");
        h.AppendLine("    {");
        h.AppendLine($"        if (!v.TryGetFunction(out var fn)) {{ r = null!; return e.Mismatch(\"function\", v); }}");
        h.AppendLine($"        r = {I}LuaDelegates<{t}>.Get(fn, static f => ({names}) =>");
        h.AppendLine("        {");
        h.AppendLine($"            var __ab = default({I}ArgBuffer);");
        h.AppendLine($"            global::System.Span<{Value}> __args = __ab;");
        h.AppendLine($"            var __rb = default({I}ArgBuffer);");
        h.AppendLine($"            global::System.Span<{Value}> __res = __rb;");
        for (var i = 0; i < ps.Length; i++) h.AppendLine($"            __args[{i}] = {ToLua(ps[i], $"__a{i}")};");
        h.AppendLine($"            {I}LuaOps.Call({Value}.FromFunction(f), __args[..{ps.Length}], __res[..1]);");
        if (c.DelegateReturn is { } ret)
        {
            h.AppendLine($"            var __e = default({Err});");
            h.AppendLine($"            if (!{TryFrom(ret, "__res[0]", "__x", "__e")}) throw new {I}LuaRuntimeException(\"bad result from Lua callback: \" + __e.ToString());");
            h.AppendLine("            return __x;");
        }

        h.AppendLine("        });");
        h.AppendLine("        return true;");
        h.AppendLine("    }");
        h.AppendLine();
        h.AppendLine($"    private static {Value} {name}_ToLua({t}? d) => d is null ? default : {Value}.FromFunction(new {I}LuaFunction({Literal(c.Display)}, (a, r) =>");
        h.AppendLine("    {");
        h.AppendLine($"        var e = default({Err});");
        h.AppendLine($"        if (a.Length < {ps.Length}) throw new {I}LuaRuntimeException(\"wrong number of arguments to '{c.Display}'\");");
        var body = new StringBuilder();
        EmitCall(body, "        ", c.Display, "d({0})", ps.Select(p => new Param(p)).ToEquatable(), c.DelegateReturn, firstArg: 0);
        h.Append(body);
        h.AppendLine("    }));");
        h.AppendLine();
        _helpers.Append(h);
        return name;
    }

    private string EnumHelper(Conv c)
    {
        var name = "__Enum_" + Mangle(c.Type);
        if (!_enumHelpers.Add(name)) return name;
        var h = _helpers;
        if (c.EnumAsName)
        {
            h.AppendLine($"    private static {Value} {name}_ToLua({c.Type} v) => v switch");
            h.AppendLine("    {");
            foreach (var m in c.EnumMembers) h.AppendLine($"        {c.Type}.{m.Name} => {Value}.FromString(\"{m.Name}\"),");
            h.AppendLine($"        _ => throw new {I}LuaMarshalException($\"{{v}} is not a {c.Display}\"),");
            h.AppendLine("    };");
            h.AppendLine();
            h.AppendLine($"    private static bool {name}_TryFromLua(in {Value} v, out {c.Type} r, ref {Err} e)");
            h.AppendLine("    {");
            h.AppendLine("        r = default;");
            h.AppendLine($"        if (!v.TryGetString(out var s)) return e.Mismatch(\"{c.Display} name\", v);");
            h.AppendLine("        switch (s)");
            h.AppendLine("        {");
            foreach (var m in c.EnumMembers) h.AppendLine($"            case \"{m.Name}\": r = {c.Type}.{m.Name}; return true;");
            h.AppendLine($"            default: return e.Fail($\"'{{s}}' is not a {c.Display}\");");
            h.AppendLine("        }");
            h.AppendLine("    }");
        }
        else
        {
            h.AppendLine($"    private static bool {name}_TryFromLua(in {Value} v, out {c.Type} r, ref {Err} e)");
            h.AppendLine("    {");
            h.AppendLine("        r = default;");
            h.AppendLine($"        if (!{Cv}.TryToInt64(v, out var n, ref e)) return false;");
            h.AppendLine("        switch (n)");
            h.AppendLine("        {");
            foreach (var value in c.EnumMembers.Select(m => m.Value).Distinct()) h.AppendLine($"            case {value}:");
            h.AppendLine($"                r = ({c.Type})({c.EnumUnderlying})n; return true;");
            h.AppendLine($"            default: return e.Fail($\"{{n}} is not a {c.Display}\");");
            h.AppendLine("        }");
            h.AppendLine("    }");
        }

        h.AppendLine();
        return name;
    }

    private string CollectionToLua(Conv c)
    {
        var name = $"__ToLua_{++_counter}";
        var h = new StringBuilder();
        var elem = c.Element!;
        h.AppendLine($"    private static {Value} {name}({c.NonNull.Type} v)");
        h.AppendLine("    {");
        h.AppendLine($"        if (v is null) return default;");
        switch (c.Kind)
        {
            case ConvKind.Array:
                h.AppendLine($"        var t = new {I}LuaTable(v.Length);");
                h.AppendLine($"        foreach (var x in v) t.Add({ToLua(elem, "x")});");
                break;
            case ConvKind.List:
                h.AppendLine($"        var t = new {I}LuaTable(v.Count);");
                h.AppendLine($"        foreach (var x in v) t.Add({ToLua(elem, "x")});");
                break;
            default:
                h.AppendLine($"        var t = new {I}LuaTable(0, v.Count);");
                h.AppendLine($"        foreach (var kv in v) t[kv.Key] = {ToLua(elem, "kv.Value")};");
                break;
        }

        h.AppendLine("        return t;");
        h.AppendLine("    }");
        h.AppendLine();
        _helpers.Append(h);
        return name;
    }

    private string CollectionTryFrom(Conv c)
    {
        var name = $"__TryFromLua_{++_counter}";
        var h = new StringBuilder();
        var elem = c.Element!;
        var t = c.NonNull.Type;
        h.AppendLine($"    private static bool {name}(in {Value} v, out {t} r, ref {Err} e)");
        h.AppendLine("    {");
        h.AppendLine("        r = null!;");
        h.AppendLine("        if (!v.TryGetTable(out var t)) return e.Mismatch(\"table\", v);");
        switch (c.Kind)
        {
            case ConvKind.Array:
            case ConvKind.List:
                h.AppendLine("        var arr = t.ArrayPart;");
                h.AppendLine(c.Kind == ConvKind.Array
                    ? $"        var result = new {elem.Type}[arr.Length];"
                    : $"        var result = new {t}(arr.Length);");
                h.AppendLine("        for (var i = 0; i < arr.Length; i++)");
                h.AppendLine("        {");
                h.AppendLine($"            if (!{TryFrom(elem, "arr[i]", "x", "e")}) return e.AtIndex(i + 1);");
                h.AppendLine(c.Kind == ConvKind.Array ? "            result[i] = x;" : "            result.Add(x);");
                h.AppendLine("        }");
                break;
            default:
                h.AppendLine("        if (t.Length > 0) return e.Fail(\"expected string keys, got array entries\");");
                h.AppendLine($"        var result = new {t}(t.HashCount);");
                h.AppendLine("        var en = t.HashEntries();");
                h.AppendLine("        while (en.MoveNext())");
                h.AppendLine("        {");
                h.AppendLine("            var entry = en.Current;");
                h.AppendLine("            if (!entry.Key.TryGetString(out var key)) return e.Mismatch(\"string key\", entry.Key);");
                h.AppendLine("            var value = entry.Value;");
                h.AppendLine($"            if (!{TryFrom(elem, "value", "x", "e")}) return e.AtKey(key);");
                h.AppendLine("            result[key] = x;");
                h.AppendLine("        }");
                break;
        }

        h.AppendLine("        r = result;");
        h.AppendLine("        return true;");
        h.AppendLine("    }");
        h.AppendLine();
        _helpers.Append(h);
        return name;
    }

    private static string Mangle(string type)
    {
        var sb = new StringBuilder();
        foreach (var ch in type.Replace("global::", "")) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        return sb.ToString();
    }

    private static string Literal(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static void Header(StringBuilder sb, string ns)
    {
        sb.AppendLine("// <auto-generated/> by Looah.Spikes.Generators");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS0618, CS0219, CS1591");
        if (ns.Length > 0) sb.AppendLine($"namespace {ns};");
        sb.AppendLine();
    }

    // ================================================================ shapes

    public static string Shape(ShapeModel m)
    {
        var e = new Emitter();
        var body = new StringBuilder();
        var members = m.Members.Where(x => !x.IsExtra).ToList();
        var extra = m.Members.FirstOrDefault(x => x.IsExtra);

        foreach (var x in members)
            body.AppendLine($"    private static readonly {Value} __k_{x.Name} = {Value}.FromString({Literal(x.Key)});");
        body.AppendLine();

        // ToLua
        body.AppendLine($"    public static {Value} ToLua({m.Fqn} value)");
        body.AppendLine("    {");
        if (!m.IsValueType) body.AppendLine("        if (value is null) return default;");
        body.AppendLine($"        var t = new {I}LuaTable(0, {members.Count});");
        if (extra is not null)
        {
            body.AppendLine($"        if (value.{extra.Name} is {{ }} __extra)");
            body.AppendLine("            foreach (var kv in __extra.Pairs()) t.Set(kv.Key, kv.Value);");
        }

        foreach (var x in members)
            body.AppendLine($"        t.Set(__k_{x.Name}, {e.ToLua(x.Conv, $"value.{x.Name}")});");
        body.AppendLine("        return t;");
        body.AppendLine("    }");
        body.AppendLine();

        // TryFromLua
        body.AppendLine($"    public static bool TryFromLua(in {Value} value, out {m.Fqn} result, ref {Err} e)");
        body.AppendLine("    {");
        body.AppendLine("        result = default!;");
        body.AppendLine("        if (!value.TryGetTable(out var t)) return e.Mismatch(\"table\", value);");
        if (m.UnknownKeys == Unknown.Error)
        {
            body.AppendLine("        if (t.Length > 0) return e.Fail(\"unknown key '1'\");");
            body.AppendLine("        var __en = t.HashEntries();");
            body.AppendLine("        while (__en.MoveNext())");
            body.AppendLine("        {");
            body.AppendLine("            var __key = __en.Current.Key;");
            body.AppendLine("            if (!__key.TryGetString(out var __s) || !__IsKnownKey(__s)) return e.Fail($\"unknown key '{__key}'\");");
            body.AppendLine("        }");
        }

        if (extra is not null)
        {
            body.AppendLine($"        {I}LuaTable? __extraOut = null;");
            body.AppendLine("        foreach (var kv in t.Pairs())");
            body.AppendLine("        {");
            body.AppendLine("            if (kv.Key.TryGetString(out var __s) && __IsKnownKey(__s)) continue;");
            body.AppendLine($"            (__extraOut ??= new {I}LuaTable()).Set(kv.Key, kv.Value);");
            body.AppendLine("        }");
        }

        foreach (var x in members)
        {
            var local = $"__m_{x.Name}";
            body.AppendLine($"        {x.Conv.Type} {local} = default!;");
            if (x.Settable && x.CtorIndex < 0 && !x.Required) body.AppendLine($"        var __has_{x.Name} = false;");
            body.AppendLine($"        var __v_{x.Name} = t.Get(__k_{x.Name});");
            if (x.Required)
            {
                body.AppendLine($"        if (__v_{x.Name}.IsNil) return e.Fail(\"missing required key\") || e.AtKey({Literal(x.Key)});");
                body.AppendLine("        {");
            }
            else
            {
                body.AppendLine($"        if (!__v_{x.Name}.IsNil)");
                body.AppendLine("        {");
            }

            body.AppendLine($"            if (!{e.TryFrom(x.Conv, $"__v_{x.Name}", "__x", "e")}) return e.AtKey({Literal(x.Key)});");
            body.AppendLine($"            {local} = __x;");
            if (x.Settable && x.CtorIndex < 0 && !x.Required) body.AppendLine($"            __has_{x.Name} = true;");
            body.AppendLine("        }");
        }

        var ctorArgs = members.Where(x => x.CtorIndex >= 0).OrderBy(x => x.CtorIndex).Select(x => $"__m_{x.Name}").ToList();
        var inits = members.Where(x => x.CtorIndex < 0 && (!x.Settable || x.Required)).Select(x => $"{x.Name} = __m_{x.Name}").ToList();
        if (extra is not null) inits.Add($"{extra.Name} = __extraOut");
        body.Append($"        var r = new {m.Fqn}({string.Join(", ", ctorArgs)})");
        body.AppendLine(inits.Count > 0 ? $" {{ {string.Join(", ", inits)} }};" : ";");
        foreach (var x in members.Where(x => x.Settable && x.CtorIndex < 0 && !x.Required))
            body.AppendLine($"        if (__has_{x.Name}) r.{x.Name} = __m_{x.Name};");
        body.AppendLine("        result = r;");
        body.AppendLine("        return true;");
        body.AppendLine("    }");

        if (m.UnknownKeys != Unknown.Ignore)
        {
            body.AppendLine();
            body.AppendLine("    private static bool __IsKnownKey(string s) => s switch");
            body.AppendLine("    {");
            if (members.Count > 0) body.AppendLine($"        {string.Join(" or ", members.Select(x => Literal(x.Key)))} => true,");
            body.AppendLine("        _ => false,");
            body.AppendLine("    };");
        }

        var sb = new StringBuilder();
        Header(sb, m.Namespace);
        sb.AppendLine($"partial {m.Keyword} {m.Name} : {I}ILuaShape<{m.Fqn}>");
        sb.AppendLine("{");
        sb.Append(e._helpers);
        sb.Append(body);
        sb.AppendLine("}");
        return sb.ToString();
    }

    // ================================================================ table views

    public static string TableView(TableViewModel m)
    {
        var e = new Emitter();
        var body = new StringBuilder();
        body.AppendLine($"    private readonly {I}LuaTable __t;");
        body.AppendLine();
        body.AppendLine($"    public {m.Name}({I}LuaTable table) => __t = table ?? throw new global::System.ArgumentNullException(nameof(table));");
        body.AppendLine();
        body.AppendLine($"    public {I}LuaTable Table => __t;");
        body.AppendLine();
        body.AppendLine($"    public static {Value} ToLua({m.Fqn} view) => {Value}.FromTable(view.__t);");
        body.AppendLine();
        body.AppendLine($"    public static bool TryFromLua(in {Value} value, out {m.Fqn} result, ref {Err} e)");
        body.AppendLine("    {");
        body.AppendLine("        if (value.TryGetTable(out var t)) { result = new(t); return true; }");
        body.AppendLine("        result = default;");
        body.AppendLine("        return e.Mismatch(\"table\", value);");
        body.AppendLine("    }");
        body.AppendLine();
        foreach (var x in m.Members)
        {
            body.AppendLine($"    private static readonly {Value} __k_{x.Name} = {Value}.FromString({Literal(x.Key)});");
            body.AppendLine();
            body.AppendLine($"    public partial {x.Conv.Type} {x.Name}");
            body.AppendLine("    {");
            body.AppendLine("        get");
            body.AppendLine("        {");
            body.AppendLine($"            var v = __t.Get(__k_{x.Name});");
            if (x.Conv.NullableRef || x.Conv.NullableValue) body.AppendLine("            if (v.IsNil) return null;");
            body.AppendLine($"            var e = default({Err});");
            body.AppendLine($"            if (!{e.TryFrom(x.Conv, "v", "x", "e")}) throw new {I}LuaMarshalException({Literal(x.Key + ": ")} + e.ToString());");
            body.AppendLine("            return x;");
            body.AppendLine("        }");
            if (x.HasSetter) body.AppendLine($"        set => __t.Set(__k_{x.Name}, {e.ToLua(x.Conv, "value")});");
            body.AppendLine("    }");
            body.AppendLine();
        }

        var sb = new StringBuilder();
        Header(sb, m.Namespace);
        sb.AppendLine($"partial struct {m.Name} : {I}ILuaShape<{m.Fqn}>");
        sb.AppendLine("{");
        sb.Append(e._helpers);
        sb.Append(body);
        sb.AppendLine("}");
        return sb.ToString();
    }

    // ================================================================ objects

    public static string Object(ObjectModel m)
    {
        var e = new Emitter();
        var b = new StringBuilder();
        var target = m.TargetFqn;
        var prefix = m.TargetDisplay;

        // Marshalling the object itself.
        b.AppendLine($"    private static {I}LuaTable? __metatable;");
        b.AppendLine();
        b.AppendLine($"    public static {I}LuaTable LuaMetatable => __metatable ??= __BuildMetatable();");
        b.AppendLine();
        var hasGc = m.Metamethods.Any(x => x.Event == "__gc");
        var wrap = (m.Identity, hasGc) switch
        {
            (true, false) => "__identity.Wrap(value, LuaMetatable)",
            (true, true) => "__identity.WrapWithGc(value, LuaMetatable)",
            (false, false) => $"{Value}.FromUserData(new {I}LuaUserData(value, LuaMetatable))",
            (false, true) => $"{Value}.FromUserData(new {I}LuaGcUserData(value, LuaMetatable))",
        };
        if (m.Identity)
        {
            b.AppendLine("    // This wrapper's own identity cache: another wrapper of the same object must not get this metatable.");
            b.AppendLine($"    private static readonly {I}LuaIdentity __identity = new();");
            b.AppendLine();
        }

        b.AppendLine($"    public static {Value} ToLua({target} value) => value is null ? default : {wrap};");
        b.AppendLine();
        b.AppendLine($"    public static bool TryFromLua(in {Value} value, out {target} result, ref {Err} e)");
        b.AppendLine("    {");
        b.AppendLine($"        if (value.TryGetUserData(out var u) && u.Target is {target} t) {{ result = t; return true; }}");
        b.AppendLine("        result = null!;");
        b.AppendLine($"        return e.Mismatch({Literal(prefix)}, value);");
        b.AppendLine("    }");
        b.AppendLine();
        b.AppendLine($"    private static {target} __Self(global::System.ReadOnlySpan<{Value}> a, int i) =>");
        b.AppendLine($"        a.Length > i && a[i].TryGetUserData(out var u) && u.Target is {target} s ? s : throw new {I}LuaRuntimeException($\"bad argument #{{i}}: expected {prefix}\");");
        b.AppendLine();

        // Slots: properties first, then methods.
        var slots = new List<string>();
        slots.AddRange(m.Props.Select(p => p.LuaName));
        slots.AddRange(m.Methods.Select(g => g.LuaName));

        foreach (var g in m.Methods)
            b.AppendLine($"    private static readonly {I}LuaFunction __fn_{Mangle(g.LuaName)} = new({Literal(prefix + "." + g.LuaName)}, __Call_{Mangle(g.LuaName)});");
        b.AppendLine();

        // Slot lookup, per dispatch strategy.
        switch (m.Dispatch)
        {
            case 1:
                b.AppendLine($"    private static readonly global::System.Collections.Frozen.FrozenDictionary<string, int> __slots = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<string, int>");
                b.AppendLine("    {");
                for (var i = 0; i < slots.Count; i++) b.AppendLine($"        [{Literal(slots[i])}] = {i},");
                b.AppendLine("    });");
                b.AppendLine();
                b.AppendLine("    private static int __Slot(string key) => __slots.TryGetValue(key, out var s) ? s : -1;");
                break;
            case 2:
                b.AppendLine("    // Keys compared by identity: string literals are interned, and the core is assumed to intern Lua strings too.");
                b.AppendLine("    private static readonly global::System.Collections.Generic.Dictionary<string, int> __islots = new(global::System.Collections.Generic.ReferenceEqualityComparer.Instance)");
                b.AppendLine("    {");
                for (var i = 0; i < slots.Count; i++) b.AppendLine($"        [{Literal(slots[i])}] = {i},");
                b.AppendLine("    };");
                b.AppendLine();
                b.AppendLine("    private static int __Slot(string key) => __islots.TryGetValue(key, out var s) ? s : __SlotByContent(key);");
                b.AppendLine();
                EmitSwitchSlot(b, slots, "__SlotByContent");
                break;
            default:
                EmitSwitchSlot(b, slots, "__Slot");
                break;
        }

        b.AppendLine();

        // __index
        b.AppendLine($"    private static int __Index(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
        b.AppendLine("    {");
        b.AppendLine("        var self = __Self(a, 0);");
        b.AppendLine("        if (!a[1].TryGetString(out var key)) { r[0] = default; return 1; }");
        b.AppendLine("        switch (__Slot(key))");
        b.AppendLine("        {");
        for (var i = 0; i < m.Props.Length; i++)
        {
            var p = m.Props[i];
            if (p.Get is null) continue;
            b.AppendLine($"            case {i}: r[0] = {e.ToLua(p.Conv, p.Get)}; return 1;");
        }

        for (var j = 0; j < m.Methods.Length; j++)
            b.AppendLine($"            case {m.Props.Length + j}: r[0] = __fn_{Mangle(m.Methods[j].LuaName)}; return 1;");
        b.AppendLine("            default: r[0] = default; return 1;");
        b.AppendLine("        }");
        b.AppendLine("    }");
        b.AppendLine();

        // __newindex
        b.AppendLine($"    private static int __NewIndex(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
        b.AppendLine("    {");
        b.AppendLine("        var self = __Self(a, 0);");
        b.AppendLine($"        var e = default({Err});");
        b.AppendLine("        a[1].TryGetString(out var key);");
        b.AppendLine("        switch (key is null ? -1 : __Slot(key))");
        b.AppendLine("        {");
        for (var i = 0; i < m.Props.Length; i++)
        {
            var p = m.Props[i];
            if (p.Set is null) continue;
            b.AppendLine($"            case {i}:");
            b.AppendLine("            {");
            if (p.Conv.NullableRef || p.Conv.NullableValue)
            {
                b.AppendLine($"                if (a[2].IsNil) {{ {string.Format(p.Set, "null")} return 0; }}");
            }

            b.AppendLine($"                if (!{e.TryFrom(p.Conv, "a[2]", "x", "e")}) throw new {I}LuaRuntimeException({Literal(p.LuaName + ": ")} + e.ToString());");
            b.AppendLine($"                {string.Format(p.Set, "x")}");
            b.AppendLine("                return 0;");
            b.AppendLine("            }");
        }

        b.AppendLine($"            default: throw new {I}LuaRuntimeException($\"cannot set '{{a[1]}}' on {prefix}\");");
        b.AppendLine("        }");
        b.AppendLine("    }");
        b.AppendLine();

        // Methods
        foreach (var g in m.Methods) e.EmitGroup(b, g, prefix, instance: true);

        // Class table: constructors, static methods and static properties (task 3.1).
        if (m.Statics.Length > 0 || m.StaticProps.Length > 0)
            e.EmitClassTable(b, m, prefix);

        // Metamethods
        foreach (var mm in m.Metamethods)
        {
            b.AppendLine($"    private static int __Meta{mm.Event}(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
            b.AppendLine("    {");
            b.AppendLine($"        var e = default({Err});");
            b.AppendLine($"        if (a.Length < {mm.Params.Length}) throw new {I}LuaRuntimeException(\"wrong number of arguments to '{mm.Event}'\");");
            e.EmitCall(b, "        ", mm.Event, mm.Method + "({0})", mm.Params.Select(x => new Param(x)).ToEquatable(), mm.Return, firstArg: 0);
            b.AppendLine("    }");
            b.AppendLine();
        }

        b.AppendLine($"    private static {I}LuaTable __BuildMetatable()");
        b.AppendLine("    {");
        b.AppendLine($"        var mt = new {I}LuaTable();");
        b.AppendLine($"        mt[\"__index\"] = new {I}LuaFunction({Literal(prefix + ".__index")}, __Index);");
        b.AppendLine($"        mt[\"__newindex\"] = new {I}LuaFunction({Literal(prefix + ".__newindex")}, __NewIndex);");
        foreach (var mm in m.Metamethods)
            b.AppendLine($"        mt[\"{mm.Event}\"] = new {I}LuaFunction({Literal(prefix + "." + mm.Event)}, __Meta{mm.Event});");
        b.AppendLine("        return mt;");
        b.AppendLine("    }");

        var sb = new StringBuilder();
        Header(sb, m.Namespace);
        sb.AppendLine(m.IsView ? $"{m.Keyword} {m.Name}" : $"{m.Keyword} {m.Name} : {I}ILuaShape<{m.Fqn}>");
        sb.AppendLine("{");
        sb.Append(e._helpers);
        sb.Append(b);
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitSwitchSlot(StringBuilder b, List<string> slots, string name)
    {
        b.AppendLine($"    private static int {name}(string key) => key switch");
        b.AppendLine("    {");
        for (var i = 0; i < slots.Count; i++) b.AppendLine($"        {Literal(slots[i])} => {i},");
        b.AppendLine("        _ => -1,");
        b.AppendLine("    };");
    }

    /// <summary>
    /// A method group's stub (design D1): a switch on argument count; within a count, the overloads that accept it in
    /// order of specificity, each guarded by tag tests; then an error naming the candidates.
    /// </summary>
    private void EmitGroup(StringBuilder b, MethodGroup g, string prefix, bool instance)
    {
        var first = instance ? 1 : 0;
        var fn = instance ? $"__Call_{Mangle(g.LuaName)}" : $"__Static_{Mangle(g.LuaName)}";
        var ordered = g.Overloads
            .OrderBy(o => o.Params.Any(p => p.Mode is ParamMode.ParamsArray or ParamMode.ParamsSpan) ? 1 : 0)
            .ThenBy(o => string.Join(",", o.Params.Where(p => p.Mode != ParamMode.Out).Select(p => p.Mode == ParamMode.TypeToken ? 0 : Rank(p.Conv))))
            .ToList();
        int Fixed(Overload o) => o.Params.Count(p => p.Mode is not (ParamMode.Out or ParamMode.ParamsArray or ParamMode.ParamsSpan));
        var maxFinite = ordered.Max(o => Analysis.Arity(o) is var (_, max) && max != int.MaxValue ? max : Fixed(o));
        var candidates = string.Join("; ", ordered.Select(o => $"{g.LuaName}({string.Join(", ", o.Params.Where(p => p.Mode != ParamMode.Out).Select(Describe))})"));

        b.AppendLine($"    private static int {fn}(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
        b.AppendLine("    {");
        if (instance) b.AppendLine("        var self = __Self(a, 0);");
        b.AppendLine($"        var e = default({Err});");
        b.AppendLine($"        switch (a.Length - {first})");
        b.AppendLine("        {");
        for (var n = 0; n <= maxFinite + 1; n++)
        {
            var unbounded = n > maxFinite;
            var list = ordered.Where(o => Analysis.Arity(o) is var (min, max) && n >= min && (unbounded ? max == int.MaxValue : n <= max)).ToList();
            if (list.Count == 0) continue;
            b.AppendLine(unbounded ? "            default:" : $"            case {n}:");
            b.AppendLine("            {");
            var guarded = list.Count > 1 || list.Any(o => o.Params.Any(p => p.Mode == ParamMode.TypeToken)) || unbounded;
            foreach (var o in list)
            {
                var indent = "                ";
                if (guarded)
                {
                    var tests = new List<string>();
                    if (unbounded) tests.Add($"a.Length - {first} >= {Analysis.Arity(o).Min}");
                    var j = 0;
                    foreach (var p in o.Params)
                    {
                        if (p.Mode is ParamMode.Out) continue;
                        if (p.Mode is ParamMode.ParamsArray or ParamMode.ParamsSpan) break;
                        if (j >= n && !unbounded) break;
                        var v = $"a[{first + j}]";
                        if (p.Mode == ParamMode.TypeToken) tests.Add($"{I}LuaInterop.TypeArg({v}) == {Literal(p.Token!)}");
                        else if (list.Count > 1) tests.Add(ParamTest(p, v));
                        j++;
                    }

                    if (tests.Count == 0) tests.Add("true");
                    b.AppendLine($"{indent}if ({string.Join(" && ", tests)})");
                    b.AppendLine($"{indent}{{");
                    indent += "    ";
                }

                var label = guarded && list.Count > 1 && o.Params.Any(SoftFail) ? $"__next{n}_{list.IndexOf(o)}" : null;
                EmitCall(b, indent, g.LuaName, o.Call, o.Params, o.Return, firstArg: first, softFail: label);
                if (guarded) b.AppendLine($"{indent.Substring(4)}}}");
                if (label is not null) b.AppendLine($"{indent.Substring(4)}{label}: e = default;");
            }

            if (guarded)
                b.AppendLine($"                throw new {I}LuaRuntimeException($\"bad argument to '{g.LuaName}': no overload takes ({{({I}LuaInterop.TypeList(a, {first}))}}); candidates: {candidates.Replace("{", "{{").Replace("}", "}}")}\");");
            b.AppendLine("            }");
        }

        if (ordered.All(o => Analysis.Arity(o).Max != int.MaxValue))
            b.AppendLine($"            default: throw new {I}LuaRuntimeException(\"wrong number of arguments to '{g.LuaName}'\");");
        b.AppendLine("        }");
        b.AppendLine("    }");
        b.AppendLine();
        if (!instance) return;
    }

    private static string Describe(Param p) => p.Mode switch
    {
        ParamMode.TypeToken => "type " + p.Token,
        ParamMode.ParamsArray or ParamMode.ParamsSpan => p.Conv.Display + "...",
        ParamMode.Span or ParamMode.ReadOnlySpan => p.Conv.Display + "[]",
        _ when p.Default is not null => p.Conv.Display + "?",
        _ => p.Conv.Display,
    };

    /// <summary>The class table (task 3.1): <c>__type</c>, constructors and static methods as functions, static properties through a metatable.</summary>
    private void EmitClassTable(StringBuilder b, ObjectModel m, string prefix)
    {
        foreach (var g in m.Statics) EmitGroup(b, g, prefix, instance: false);

        if (m.StaticProps.Length > 0)
        {
            b.AppendLine($"    private static int __StaticIndex(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
            b.AppendLine("    {");
            b.AppendLine("        a[1].TryGetString(out var key);");
            b.AppendLine("        switch (key)");
            b.AppendLine("        {");
            foreach (var p in m.StaticProps.Where(p => p.Get is not null))
                b.AppendLine($"            case {Literal(p.LuaName)}: r[0] = {ToLua(p.Conv, p.Get!)}; return 1;");
            b.AppendLine("            default: r[0] = default; return 1;");
            b.AppendLine("        }");
            b.AppendLine("    }");
            b.AppendLine();
            b.AppendLine($"    private static int __StaticNewIndex(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
            b.AppendLine("    {");
            b.AppendLine($"        var e = default({Err});");
            b.AppendLine("        a[1].TryGetString(out var key);");
            b.AppendLine("        switch (key)");
            b.AppendLine("        {");
            foreach (var p in m.StaticProps.Where(p => p.Set is not null))
            {
                b.AppendLine($"            case {Literal(p.LuaName)}:");
                b.AppendLine("            {");
                b.AppendLine($"                if (!{TryFrom(p.Conv, "a[2]", "x", "e")}) throw new {I}LuaRuntimeException({Literal(p.LuaName + ": ")} + e.ToString());");
                b.AppendLine($"                {string.Format(p.Set!, "x")}");
                b.AppendLine("                return 0;");
                b.AppendLine("            }");
            }

            b.AppendLine($"            default: throw new {I}LuaRuntimeException($\"cannot set '{{a[1]}}' on class {prefix}\");");
            b.AppendLine("        }");
            b.AppendLine("    }");
            b.AppendLine();
        }

        b.AppendLine($"    private static {I}LuaTable? __class;");
        b.AppendLine();
        b.AppendLine("    /// <summary>The class table a host registers as a global: constructors, static members, and <c>__type</c> for generic selectors.</summary>");
        b.AppendLine($"    public static {I}LuaTable LuaClass => __class ??= __BuildClass();");
        b.AppendLine();
        b.AppendLine($"    private static {I}LuaTable __BuildClass()");
        b.AppendLine("    {");
        b.AppendLine($"        var t = new {I}LuaTable();");
        b.AppendLine($"        t[\"__type\"] = {Literal(prefix)};");
        foreach (var g in m.Statics)
            b.AppendLine($"        t[{Literal(g.LuaName)}] = new {I}LuaFunction({Literal(prefix + "." + g.LuaName)}, __Static_{Mangle(g.LuaName)});");
        if (m.StaticProps.Length > 0)
        {
            b.AppendLine($"        t.Metatable = new {I}LuaTable();");
            b.AppendLine($"        t.Metatable[\"__index\"] = new {I}LuaFunction({Literal(prefix + ".__index")}, __StaticIndex);");
            b.AppendLine($"        t.Metatable[\"__newindex\"] = new {I}LuaFunction({Literal(prefix + ".__newindex")}, __StaticNewIndex);");
        }

        b.AppendLine("        return t;");
        b.AppendLine("    }");
        b.AppendLine();
    }

    /// <summary>
    /// Converts arguments <c>a[firstArg..]</c>, calls, and writes the result, then any <c>ref</c>/<c>out</c> values as
    /// extra results (design D4). Span and <c>params ReadOnlySpan</c> arguments use pooled buffers, returned in a finally.
    /// </summary>
    private void EmitCall(StringBuilder b, string indent, string luaName, string call, EquatableArray<Param> ps, Conv? ret, int firstArg, string? softFail = null)
    {
        var args = new List<string>();
        var outs = new List<(string Name, Conv Conv)>();
        var pooled = new List<(string Buffer, string Length, Param P, int Arg)>();
        var k = firstArg;
        for (var i = 0; i < ps.Length; i++)
        {
            var p = ps[i];
            var c = p.Conv;
            var name = $"__p{i}";
            switch (p.Mode)
            {
                case ParamMode.TypeToken:
                    k++;
                    continue;
                case ParamMode.Out:
                    b.AppendLine($"{indent}{c.Type} {name} = default!;");
                    args.Add($"out {name}");
                    outs.Add((name, c));
                    continue;
                case ParamMode.ParamsArray:
                    b.AppendLine($"{indent}var {name} = {I}LuaInterop.ArrayFromArgs<{c.Type}, {ElemType(c)}>(a, {k}, {Literal(luaName)});");
                    args.Add(name);
                    continue;
                case ParamMode.ParamsSpan:
                    b.AppendLine($"{indent}var {name}b = {I}LuaInterop.RentFromArgs<{c.Type}, {ElemType(c)}>(a, {k}, out var {name}n, {Literal(luaName)});");
                    args.Add($"new global::System.ReadOnlySpan<{c.Type}>({name}b, 0, {name}n)");
                    pooled.Add(($"{name}b", $"{name}n", p, k));
                    continue;
                case ParamMode.Span or ParamMode.ReadOnlySpan:
                    b.AppendLine($"{indent}var {name}b = {I}LuaInterop.RentFromTable<{c.Type}, {ElemType(c)}>(a[{k}], out var {name}n, {Literal(luaName)}, {k});");
                    args.Add($"new global::System.{(p.Mode == ParamMode.Span ? "Span" : "ReadOnlySpan")}<{c.Type}>({name}b, 0, {name}n)");
                    pooled.Add(($"{name}b", $"{name}n", p, k));
                    k++;
                    continue;
            }

            var argIndex = k++;
            var v = $"a[{argIndex}]";
            var bad = softFail is not null && SoftFail(p)
                ? $"goto {softFail};"
                : $"throw new {I}LuaRuntimeException($\"bad argument #{argIndex} to '{luaName}': {{e}}\");";
            if (p.Default is not null)
            {
                b.AppendLine($"{indent}{c.Type} {name} = {p.Default};");
                b.AppendLine($"{indent}if (a.Length > {argIndex} && !{v}.IsNil)");
                b.AppendLine($"{indent}{{");
                b.AppendLine($"{indent}    if (!{TryFrom(c, v, "__x", "e")}) {bad}");
                b.AppendLine($"{indent}    {name} = __x;");
                b.AppendLine($"{indent}}}");
            }
            else if (c.NullableRef || c.NullableValue)
            {
                b.AppendLine($"{indent}{c.Type} {name} = default;");
                b.AppendLine($"{indent}if (!{v}.IsNil)");
                b.AppendLine($"{indent}{{");
                b.AppendLine($"{indent}    if (!{TryFrom(c, v, "__x", "e")}) {bad}");
                b.AppendLine($"{indent}    {name} = __x;");
                b.AppendLine($"{indent}}}");
            }
            else
            {
                b.AppendLine($"{indent}if (!{TryFrom(c, v, name, "e")}) {bad}");
            }

            if (p.Mode == ParamMode.Ref)
            {
                args.Add($"ref {name}");
                outs.Add((name, c));
            }
            else
            {
                args.Add(name);
            }
        }

        var joined = string.Join(", ", args);
        var expr = string.Format(call, joined, args.Count > 0 ? ", " : "");
        var inner = indent;
        if (pooled.Count > 0)
        {
            b.AppendLine($"{indent}try");
            b.AppendLine($"{indent}{{");
            inner += "    ";
        }

        if (ret is null) b.AppendLine($"{inner}{expr};");
        else b.AppendLine($"{inner}var __ret = {expr};");
        foreach (var (buffer, length, p, arg) in pooled)
            if (p.Mode == ParamMode.Span)
                b.AppendLine($"{inner}{I}LuaInterop.CopyBack<{p.Conv.Type}, {ElemType(p.Conv)}>({buffer}, {length}, a[{arg}]);");
        var n = 0;
        if (ret is not null) b.AppendLine($"{inner}r[{n++}] = {ToLua(ret, "__ret")};");
        foreach (var (name, c) in outs)
            b.AppendLine(n == 0 ? $"{inner}r[{n++}] = {ToLua(c, name)};" : $"{inner}{I}LuaInterop.Put(r, {n++}, {ToLua(c, name)});");
        b.AppendLine($"{inner}return {n};");
        if (pooled.Count > 0)
        {
            b.AppendLine($"{indent}}}");
            b.AppendLine($"{indent}finally");
            b.AppendLine($"{indent}{{");
            foreach (var (buffer, _, _, _) in pooled) b.AppendLine($"{indent}    {I}LuaInterop.ReturnSpan({buffer});");
            b.AppendLine($"{indent}}}");
        }
    }

    // ================================================================ enums

    /// <summary>A <c>[LuaEnum]</c> enum as a table of names (task 3.1), so Lua writes <c>Color.Red</c>.</summary>
    public static string EnumTable(EnumModel m)
    {
        var sb = new StringBuilder();
        Header(sb, m.Namespace);
        sb.AppendLine($"public static class {m.Name}Lua");
        sb.AppendLine("{");
        sb.AppendLine($"    private static {I}LuaTable? __table;");
        sb.AppendLine();
        sb.AppendLine($"    public static {I}LuaTable LuaClass => __table ??= __Build();");
        sb.AppendLine();
        sb.AppendLine($"    private static {I}LuaTable __Build()");
        sb.AppendLine("    {");
        sb.AppendLine($"        var t = new {I}LuaTable();");
        sb.AppendLine($"        t[\"__type\"] = {Literal(m.Name)};");
        foreach (var x in m.Members)
            sb.AppendLine(m.AsName
                ? $"        t[{Literal(x.Name)}] = {Literal(x.Name)};"
                : $"        t[{Literal(x.Name)}] = (double)({m.Underlying}){m.Fqn}.{x.Name};");
        sb.AppendLine("        return t;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
