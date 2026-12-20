using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Looah.Spikes.Interop;

namespace Looah.Spikes.Reflection;

/// <summary>
/// The reflection baseline (task 3.4): the same rules as the generated and hand-written
/// marshalers, discovered at run time from the same attributes. Metadata is cached per
/// type, so the cost measured is reflection's per-call cost (boxing, <c>Invoke</c>,
/// argument arrays), not discovery.
/// </summary>
[RequiresUnreferencedCode("Reflection baseline: members are discovered at run time.")]
[RequiresDynamicCode("Reflection baseline: generic collections are built at run time.")]
public static class ReflectionMarshal
{
    private static readonly ConcurrentDictionary<Type, ShapeInfo> Shapes = new();
    private static readonly ConcurrentDictionary<Assembly, Dictionary<Type, Type>> AssemblyMarshalers = new();

    public static LuaValue ToLua<T>(T value) => ToLua(value, typeof(T), null);

    public static bool TryFromLua<T>(in LuaValue value, out T result, ref MarshalError e)
    {
        if (TryFromLua(value, typeof(T), null, out var boxed, ref e))
        {
            result = (T)boxed!;
            return true;
        }

        result = default!;
        return false;
    }

    // ------------------------------------------------------------------ conversions

    internal static LuaValue ToLua(object? value, Type type, MemberInfo? member)
    {
        if (value is null) return default;
        if (FindMarshaler(type, member) is { } m)
            return (LuaValue)m.GetMethod("ToLua", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [value])!;

        type = Nullable.GetUnderlyingType(type) ?? type;
        switch (value)
        {
            case double d: return d;
            case float f: return f;
            case int i: return i;
            case short s: return s;
            case byte b: return b;
            case long l: return LuaConvert.FromInt64(l);
            case bool b: return b;
            case string s: return s;
            case LuaTable t: return t;
            case LuaValue v: return v;
        }

        if (type.IsEnum)
        {
            if (type.IsDefined(typeof(LuaEnumAsNameAttribute)))
                return Enum.IsDefined(type, value) ? value.ToString() : throw new LuaMarshalException($"{value} is not a {type.Name}");
            return Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type.IsDefined(typeof(LuaTableAttribute))) return ShapeToLua(value, Shape(type));
        if (type.IsDefined(typeof(LuaObjectAttribute)) || ReflectionObjects.HasView(type)) return ReflectionObjects.ToLua(value);
        if (type.IsArray)
        {
            var arr = (Array)value;
            var t = new LuaTable(arr.Length);
            foreach (var x in arr) t.Add(ToLua(x, type.GetElementType()!, null));
            return t;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (IList)value;
            var t = new LuaTable(list.Count);
            foreach (var x in list) t.Add(ToLua(x, type.GetGenericArguments()[0], null));
            return t;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var dict = (IDictionary)value;
            var t = new LuaTable(0, dict.Count);
            foreach (DictionaryEntry kv in dict) t[(string)kv.Key] = ToLua(kv.Value, type.GetGenericArguments()[1], null);
            return t;
        }

        throw new LuaMarshalException($"no Lua conversion for {type.Name}");
    }

    internal static bool TryFromLua(in LuaValue v, Type type, MemberInfo? member, out object? result, ref MarshalError e)
    {
        result = null;
        if (FindMarshaler(type, member) is { } m)
        {
            object?[] args = [v, null, e];
            var ok = (bool)m.GetMethod("TryFromLua", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args)!;
            e = (MarshalError)args[2]!;
            result = args[1];
            return ok;
        }

        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null || !type.IsValueType)
        {
            if (v.IsNil) return true;
            type = underlying ?? type;
        }

        if (type == typeof(double)) return Box(LuaConvert.TryToDouble(v, out var d, ref e), d, out result);
        if (type == typeof(float)) return Box(LuaConvert.TryToSingle(v, out var f, ref e), f, out result);
        if (type == typeof(int)) return Box(LuaConvert.TryToInt32(v, out var i, ref e), i, out result);
        if (type == typeof(long)) return Box(LuaConvert.TryToInt64(v, out var l, ref e), l, out result);
        if (type == typeof(short)) return Box(LuaConvert.TryToInt16(v, out var s, ref e), s, out result);
        if (type == typeof(byte)) return Box(LuaConvert.TryToByte(v, out var b, ref e), b, out result);
        if (type == typeof(bool)) return Box(LuaConvert.TryToBoolean(v, out var bo, ref e), bo, out result);
        if (type == typeof(string)) return Box(LuaConvert.TryToString(v, out var str, ref e), str, out result);
        if (type == typeof(LuaTable)) return Box(LuaConvert.TryToTable(v, out var tab, ref e), tab, out result);
        if (type == typeof(LuaValue)) return Box(true, v, out result);

        if (type.IsEnum)
        {
            if (type.IsDefined(typeof(LuaEnumAsNameAttribute)))
            {
                if (!v.TryGetString(out var name)) return e.Mismatch($"{type.Name} name", v);
                if (!Enum.TryParse(type, name, false, out result) || !Enum.IsDefined(type, result!)) return e.Fail($"'{name}' is not a {type.Name}");
                return true;
            }

            if (!LuaConvert.TryToInt64(v, out var n, ref e)) return false;
            result = Enum.ToObject(type, n);
            return Enum.IsDefined(type, result) || e.Fail($"{n} is not a {type.Name}");
        }

        if (type.IsDefined(typeof(LuaTableAttribute))) return ShapeFromLua(v, Shape(type), out result, ref e);
        if (type.IsDefined(typeof(LuaObjectAttribute)) || ReflectionObjects.HasView(type))
        {
            if (v.TryGetUserData(out var u) && type.IsInstanceOfType(u.Target))
            {
                result = u.Target;
                return true;
            }

            return e.Mismatch(type.Name, v);
        }

        if (type.IsArray || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)))
        {
            if (!v.TryGetTable(out var t)) return e.Mismatch("table", v);
            var elem = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
            var arr = t.ArrayPart;
            var list = type.IsArray ? (IList)Array.CreateInstance(elem, arr.Length) : (IList)Activator.CreateInstance(type, arr.Length)!;
            for (var k = 0; k < arr.Length; k++)
            {
                if (!TryFromLua(arr[k], elem, null, out var x, ref e)) return e.AtIndex(k + 1);
                if (type.IsArray) list[k] = x;
                else list.Add(x);
            }

            result = list;
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            if (!v.TryGetTable(out var t)) return e.Mismatch("table", v);
            if (t.Length > 0) return e.Fail("expected string keys, got array entries");
            var elem = type.GetGenericArguments()[1];
            var dict = (IDictionary)Activator.CreateInstance(type)!;
            foreach (var kv in t.Pairs())
            {
                if (!kv.Key.TryGetString(out var key)) return e.Mismatch("string key", kv.Key);
                if (!TryFromLua(kv.Value, elem, null, out var x, ref e)) return e.AtKey(key);
                dict[key] = x;
            }

            result = dict;
            return true;
        }

        return e.Fail($"unsupported type {type.Name}");
    }

    private static bool Box<T>(bool ok, T value, out object? result)
    {
        result = ok ? value : null;
        return ok;
    }

    private static Type? FindMarshaler(Type type, MemberInfo? member)
    {
        if (member?.GetCustomAttribute<LuaMarshalAttribute>() is { } a) return a.Marshaler;
        if (member is null) return null;
        var map = AssemblyMarshalers.GetOrAdd(member.Module.Assembly, asm =>
        {
            var d = new Dictionary<Type, Type>();
            foreach (var attr in asm.GetCustomAttributes<LuaMarshalerAttribute>())
            {
                var iface = attr.Marshaler.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ILuaMarshaler<>));
                if (iface is not null) d[iface.GetGenericArguments()[0]] = attr.Marshaler;
            }

            return d;
        });
        return map.GetValueOrDefault(type);
    }

    // ------------------------------------------------------------------ shapes

    private sealed record MemberEntry(PropertyInfo Property, string Key, LuaValue KeyValue, bool Required, int CtorIndex, bool IsExtra);

    private sealed record ShapeInfo(Type Type, MemberEntry[] Members, ConstructorInfo? Ctor, UnknownKeys Unknown, HashSet<string> Keys);

    internal static string KeyFor(Type owner, PropertyInfo p, LuaNaming typeNaming)
    {
        if (p.GetCustomAttribute<LuaNameAttribute>() is { } n) return n.Name;
        var naming = (int)typeNaming >= 0 ? typeNaming : owner.Assembly.GetCustomAttribute<LuaNamingPolicyAttribute>()?.Naming ?? LuaNaming.AsDeclared;
        return Naming.Apply(p.Name, naming);
    }

    private static ShapeInfo Shape(Type type) => Shapes.GetOrAdd(type, t =>
    {
        var attr = t.GetCustomAttribute<LuaTableAttribute>()!;
        var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract" && p.CanRead)
            .ToList();
        var ctor = t.GetConstructors()
            .Where(c => c.GetParameters().Length > 0 &&
                        c.GetParameters().All(cp => props.Any(p => string.Equals(p.Name, cp.Name, StringComparison.OrdinalIgnoreCase))) &&
                        !(c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == t))
            .OrderByDescending(c => c.GetParameters().Length)
            .FirstOrDefault();
        var ctorParams = ctor?.GetParameters() ?? [];
        var nullability = new NullabilityInfoContext();
        var members = new List<MemberEntry>();
        foreach (var p in props)
        {
            var ctorIndex = Array.FindIndex(ctorParams, cp => string.Equals(cp.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (!p.CanWrite && ctorIndex < 0) continue;
            var key = KeyFor(t, p, attr.Naming);
            var nullable = Nullable.GetUnderlyingType(p.PropertyType) is not null || nullability.Create(p).ReadState == NullabilityState.Nullable;
            var required = p.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)) ||
                           (ctorIndex >= 0 && !ctorParams[ctorIndex].HasDefaultValue && !nullable);
            members.Add(new MemberEntry(p, key, key, required, ctorIndex, p.IsDefined(typeof(LuaExtraAttribute))));
        }

        return new ShapeInfo(t, [.. members], ctor, attr.UnknownKeys, [.. members.Where(m => !m.IsExtra).Select(m => m.Key)]);
    });

    private static LuaValue ShapeToLua(object value, ShapeInfo shape)
    {
        var t = new LuaTable(0, shape.Members.Length);
        foreach (var m in shape.Members)
        {
            if (m.IsExtra)
            {
                if (m.Property.GetValue(value) is LuaTable extra)
                    foreach (var kv in extra.Pairs()) t.Set(kv.Key, kv.Value);
                continue;
            }

            t.Set(m.KeyValue, ToLua(m.Property.GetValue(value), m.Property.PropertyType, m.Property));
        }

        return t;
    }

    private static bool ShapeFromLua(in LuaValue v, ShapeInfo shape, out object? result, ref MarshalError e)
    {
        result = null;
        if (!v.TryGetTable(out var t)) return e.Mismatch("table", v);
        LuaTable? extra = null;
        if (shape.Unknown != UnknownKeys.Ignore)
        {
            foreach (var kv in t.Pairs())
            {
                if (kv.Key.TryGetString(out var s) && shape.Keys.Contains(s)) continue;
                if (shape.Unknown == UnknownKeys.Error) return e.Fail($"unknown key '{kv.Key}'");
                (extra ??= new LuaTable()).Set(kv.Key, kv.Value);
            }
        }

        var ctorArgs = new object?[shape.Ctor?.GetParameters().Length ?? 0];
        var values = new (MemberEntry Member, object? Value)[shape.Members.Length];
        var count = 0;
        foreach (var m in shape.Members)
        {
            if (m.IsExtra) continue;
            var raw = t.Get(m.KeyValue);
            if (raw.IsNil)
            {
                if (m.Required) return e.Fail("missing required key") || e.AtKey(m.Key);
                if (m.CtorIndex >= 0) ctorArgs[m.CtorIndex] = m.Property.PropertyType.IsValueType ? Activator.CreateInstance(m.Property.PropertyType) : null;
                continue;
            }

            if (!TryFromLua(raw, m.Property.PropertyType, m.Property, out var x, ref e)) return e.AtKey(m.Key);
            if (m.CtorIndex >= 0) ctorArgs[m.CtorIndex] = x;
            else values[count++] = (m, x);
        }

        var obj = shape.Ctor is not null ? shape.Ctor.Invoke(ctorArgs) : Activator.CreateInstance(shape.Type)!;
        for (var i = 0; i < count; i++) values[i].Member.Property.SetValue(obj, values[i].Value);
        if (extra is not null) shape.Members.First(m => m.IsExtra).Property.SetValue(obj, extra);
        result = obj;
        return true;
    }
}

/// <summary>A reflective live view: members are looked up by C# name on the shape type, converted per access.</summary>
public readonly struct ReflectionTableView(LuaTable table, Type shape)
{
    private static readonly ConcurrentDictionary<(Type, string), (LuaValue Key, PropertyInfo Property)> Keys = new();

    public LuaTable Table => table;

    private (LuaValue Key, PropertyInfo Property) Resolve(string member)
    {
        var t = shape;
        return Keys.GetOrAdd((t, member), k =>
        {
            var p = k.Item1.GetProperty(k.Item2)!;
            var naming = k.Item1.GetCustomAttribute<LuaTableAttribute>()?.Naming ?? (LuaNaming)(-1);
            return (ReflectionMarshal.KeyFor(k.Item1, p, naming), p);
        });
    }

    public T Get<T>(string member)
    {
        var (key, p) = Resolve(member);
        var e = default(MarshalError);
        if (!ReflectionMarshal.TryFromLua(table.Get(key), typeof(T), p, out var x, ref e)) throw new LuaMarshalException($"{member}: {e}");
        return (T)x!;
    }

    public void Set<T>(string member, T value)
    {
        var (key, p) = Resolve(member);
        table.Set(key, ReflectionMarshal.ToLua(value, typeof(T), p));
    }
}

internal static class Naming
{
    public static string Apply(string name, LuaNaming naming)
    {
        switch (naming)
        {
            case LuaNaming.CamelCase:
                return name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
            case LuaNaming.SnakeCase:
                var sb = new System.Text.StringBuilder();
                for (var i = 0; i < name.Length; i++)
                {
                    var ch = name[i];
                    if (char.IsUpper(ch))
                    {
                        if (i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append('_');
                        sb.Append(char.ToLowerInvariant(ch));
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                return sb.ToString();
            default:
                return name;
        }
    }
}
