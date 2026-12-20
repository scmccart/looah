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
            _ => $"default({Value}) /* unresolved {c.Display} */",
        };
    }

    private static bool IsNullSafe(ConvKind k) => k is ConvKind.String or ConvKind.LuaTable or ConvKind.Shape or ConvKind.Object or ConvKind.View or ConvKind.Array or ConvKind.List or ConvKind.Dictionary;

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
            _ => $"{err}.Fail(\"unsupported type {c.Display}\")",
        };
    }

    /// <summary>A cheap tag test used to pick between same-arity overloads.</summary>
    public static string TagClass(Conv c) => c.NonNull.Kind switch
    {
        ConvKind.Double or ConvKind.Single or ConvKind.Int32 or ConvKind.Int64 or ConvKind.Int16 or ConvKind.Byte => "number",
        ConvKind.Enum => c.EnumAsName ? "string" : "number",
        ConvKind.String => "string",
        ConvKind.Boolean => "boolean",
        ConvKind.Shape or ConvKind.TableView or ConvKind.LuaTable or ConvKind.Array or ConvKind.List or ConvKind.Dictionary => "table",
        ConvKind.Object or ConvKind.View => "userdata:" + c.NonNull.Type,
        _ => "any",
    };

    private static string TagTest(Conv c, string v)
    {
        var tag = TagClass(c);
        var test = tag switch
        {
            "number" => $"{v}.IsNumber",
            "string" => $"{v}.Type == {I}LuaType.String",
            "boolean" => $"{v}.Type == {I}LuaType.Boolean",
            "table" => $"{v}.Type == {I}LuaType.Table",
            "any" => "true",
            _ => $"({v}.RawRef is {I}LuaUserData {{ Target: {c.NonNull.Type} }})",
        };
        return c.NullableRef || c.NullableValue ? $"({v}.IsNil || {test})" : test;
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
        b.AppendLine($"    public static {Value} ToLua({target} value) => value is null ? default : {Value}.FromUserData(new {I}LuaUserData(value, LuaMetatable));");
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
        foreach (var g in m.Methods)
        {
            b.AppendLine($"    private static int __Call_{Mangle(g.LuaName)}(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
            b.AppendLine("    {");
            b.AppendLine("        var self = __Self(a, 0);");
            b.AppendLine($"        var e = default({Err});");
            b.AppendLine("        switch (a.Length - 1)");
            b.AppendLine("        {");
            foreach (var arity in g.Overloads.GroupBy(o => o.Params.Length).OrderBy(x => x.Key))
            {
                b.AppendLine($"            case {arity.Key}:");
                b.AppendLine("            {");
                var list = arity.ToList();
                foreach (var o in list)
                {
                    var indent = "                ";
                    if (list.Count > 1)
                    {
                        var tests = o.Params.Select((p, i) => TagTest(p, $"a[{i + 1}]")).ToList();
                        b.AppendLine($"{indent}if ({string.Join(" && ", tests)})");
                        b.AppendLine($"{indent}{{");
                        indent += "    ";
                    }

                    e.EmitCall(b, indent, g.LuaName, o.Call, o.Params, o.Return, firstArg: 1);
                    if (list.Count > 1) b.AppendLine($"{indent.Substring(4)}}}");
                }

                if (list.Count > 1)
                    b.AppendLine($"                throw new {I}LuaRuntimeException(\"bad argument to '{g.LuaName}': no overload matches the argument types\");");
                b.AppendLine("            }");
            }

            b.AppendLine($"            default: throw new {I}LuaRuntimeException(\"wrong number of arguments to '{g.LuaName}'\");");
            b.AppendLine("        }");
            b.AppendLine("    }");
            b.AppendLine();
        }

        // Metamethods
        foreach (var mm in m.Metamethods)
        {
            b.AppendLine($"    private static int __Meta{mm.Event}(global::System.ReadOnlySpan<{Value}> a, global::System.Span<{Value}> r)");
            b.AppendLine("    {");
            b.AppendLine($"        var e = default({Err});");
            b.AppendLine($"        if (a.Length < {mm.Params.Length}) throw new {I}LuaRuntimeException(\"wrong number of arguments to '{mm.Event}'\");");
            e.EmitCall(b, "        ", mm.Event, mm.Method + "({0})", mm.Params, mm.Return, firstArg: 0);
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

    /// <summary>Converts arguments <c>a[firstArg..]</c>, calls, and writes the result.</summary>
    private void EmitCall(StringBuilder b, string indent, string luaName, string call, EquatableArray<Conv> ps, Conv? ret, int firstArg)
    {
        var args = new List<string>();
        for (var i = 0; i < ps.Length; i++)
        {
            var p = ps[i];
            var argIndex = firstArg + i;
            var name = $"__p{i}";
            if (p.NullableRef || p.NullableValue)
            {
                b.AppendLine($"{indent}{p.Type} {name} = default;");
                b.AppendLine($"{indent}if (!a[{argIndex}].IsNil)");
                b.AppendLine($"{indent}{{");
                b.AppendLine($"{indent}    if (!{TryFrom(p, $"a[{argIndex}]", "__x", "e")}) throw new {I}LuaRuntimeException($\"bad argument #{argIndex} to '{luaName}': {{e}}\");");
                b.AppendLine($"{indent}    {name} = __x;");
                b.AppendLine($"{indent}}}");
            }
            else
            {
                b.AppendLine($"{indent}if (!{TryFrom(p, $"a[{argIndex}]", name, "e")}) throw new {I}LuaRuntimeException($\"bad argument #{argIndex} to '{luaName}': {{e}}\");");
            }

            args.Add(name);
        }

        var joined = string.Join(", ", args);
        var expr = string.Format(call, joined, args.Count > 0 ? ", " : "");
        if (ret is null)
        {
            b.AppendLine($"{indent}{expr};");
            b.AppendLine($"{indent}return 0;");
        }
        else
        {
            b.AppendLine($"{indent}var __ret = {expr};");
            b.AppendLine($"{indent}r[0] = {ToLua(ret, "__ret")};");
            b.AppendLine($"{indent}return 1;");
        }
    }
}
