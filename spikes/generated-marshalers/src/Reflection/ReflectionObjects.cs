using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Looah.Spikes.Interop;

namespace Looah.Spikes.Reflection;

/// <summary>
/// Reflective Lua-facing objects: one metatable per type, built from <c>[LuaMember]</c>
/// (owned types) or a <c>[LuaView]</c> class (foreign types). <c>__index</c> looks the key
/// up in a dictionary; calls convert arguments into an <c>object[]</c> and use <c>Invoke</c>.
/// </summary>
[RequiresUnreferencedCode("Reflection baseline: members are discovered at run time.")]
[RequiresDynamicCode("Reflection baseline.")]
public static class ReflectionObjects
{
    private static readonly ConcurrentDictionary<Type, LuaTable> Metatables = new();
    private static readonly ConcurrentDictionary<Type, Type?> Views = new();

    public static LuaValue ToLua(object target) => LuaValue.FromUserData(new LuaUserData(target, Metatable(target.GetType())));

    public static LuaTable Metatable(Type type) => Metatables.GetOrAdd(type, Build);

    internal static bool HasView(Type type) => ViewFor(type) is not null;

    private static Type? ViewFor(Type type) => Views.GetOrAdd(type, t =>
        t.Assembly.GetTypes().FirstOrDefault(v => v.GetCustomAttribute<LuaViewAttribute>()?.Target == t));

    private sealed class Prop
    {
        public Type Type = typeof(object);
        public MemberInfo? Member;
        public Func<object, object?>? Get;
        public Action<object, object?>? Set;
    }

    private static LuaTable Build(Type type)
    {
        var view = type.IsDefined(typeof(LuaObjectAttribute)) ? null : ViewFor(type) ?? throw new LuaMarshalException($"{type.Name} has no Lua exposure");
        var props = new Dictionary<string, Prop>();
        var methods = new Dictionary<string, List<MethodInfo>>();
        var metas = new List<(string Event, MethodInfo Method)>();
        var source = view ?? type;
        foreach (var m in source.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (m.GetCustomAttribute<LuaMetamethodAttribute>() is { } meta && m is MethodInfo mm)
            {
                metas.Add((Event(meta.Metamethod), mm));
                continue;
            }

            var member = m.GetCustomAttribute<LuaMemberAttribute>();
            var property = m.GetCustomAttribute<LuaPropertyAttribute>();
            if (view is null && member is not null)
            {
                var name = member.Name ?? m.Name;
                switch (m)
                {
                    case PropertyInfo p:
                        props[name] = new Prop
                        {
                            Type = p.PropertyType, Member = p,
                            Get = p.GetMethod is { IsPublic: true } ? p.GetValue : null,
                            Set = p.SetMethod is { IsPublic: true } ? p.SetValue : null,
                        };
                        break;
                    case MethodInfo method when !method.IsStatic:
                        Add(methods, name, method);
                        break;
                }
            }
            else if (view is not null && m is MethodInfo vm && vm.IsStatic)
            {
                if (property is not null)
                {
                    if (!props.TryGetValue(property.Name, out var p)) props[property.Name] = p = new Prop();
                    if (vm.GetParameters().Length == 1)
                    {
                        p.Type = vm.ReturnType;
                        p.Get = o => vm.Invoke(null, [o]);
                    }
                    else
                    {
                        p.Type = vm.GetParameters()[1].ParameterType;
                        p.Set = (o, x) => vm.Invoke(null, [o, x]);
                    }
                }
                else if (member is not null)
                {
                    Add(methods, member.Name ?? vm.Name, vm);
                }
            }
        }

        var fns = methods.ToDictionary(kv => kv.Key, kv => new LuaFunction(kv.Key, (a, r) => CallGroup(kv.Key, kv.Value, view is not null, a, r)));
        var mt = new LuaTable();
        mt["__index"] = new LuaFunction("__index", (a, r) =>
        {
            var self = a[0].TryGetUserData(out var u) ? u.Target : throw new LuaRuntimeException("bad self");
            if (!a[1].TryGetString(out var key)) { r[0] = default; return 1; }
            if (props.TryGetValue(key, out var p) && p.Get is not null) r[0] = ReflectionMarshal.ToLua(p.Get(self), p.Type, p.Member);
            else r[0] = fns.TryGetValue(key, out var f) ? f : default;
            return 1;
        });
        mt["__newindex"] = new LuaFunction("__newindex", (a, r) =>
        {
            var self = a[0].TryGetUserData(out var u) ? u.Target : throw new LuaRuntimeException("bad self");
            if (!a[1].TryGetString(out var key) || !props.TryGetValue(key, out var p) || p.Set is null)
                throw new LuaRuntimeException($"cannot set '{a[1]}' on {type.Name}");
            var e = default(MarshalError);
            if (!ReflectionMarshal.TryFromLua(a[2], p.Type, p.Member, out var x, ref e)) throw new LuaRuntimeException($"{key}: {e}");
            p.Set(self, x);
            return 0;
        });
        foreach (var (evt, method) in metas)
        {
            mt[evt] = new LuaFunction(evt, (a, r) =>
            {
                var ps = method.GetParameters();
                var args = new object?[ps.Length];
                var e = default(MarshalError);
                for (var i = 0; i < ps.Length; i++)
                    if (!ReflectionMarshal.TryFromLua(i < a.Length ? a[i] : default, ps[i].ParameterType, null, out args[i], ref e))
                        throw new LuaRuntimeException($"bad argument #{i} to '{evt}': {e}");
                var ret = method.Invoke(null, args);
                if (method.ReturnType == typeof(void)) return 0;
                r[0] = ReflectionMarshal.ToLua(ret, method.ReturnType, null);
                return 1;
            });
        }

        return mt;
    }

    private static int CallGroup(string name, List<MethodInfo> overloads, bool isView, ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = a.Length > 0 && a[0].TryGetUserData(out var u) ? u.Target : throw new LuaRuntimeException("bad self");
        var argc = a.Length - 1;
        string? firstError = null;
        foreach (var m in overloads)
        {
            var ps = m.GetParameters();
            var offset = isView ? 1 : 0;
            if (ps.Length - offset != argc) continue;
            var args = new object?[ps.Length];
            if (isView) args[0] = self;
            var e = default(MarshalError);
            var ok = true;
            for (var i = 0; i < argc && ok; i++)
                ok = ReflectionMarshal.TryFromLua(a[i + 1], ps[i + offset].ParameterType, null, out args[i + offset], ref e);
            if (!ok)
            {
                firstError ??= $"bad argument to '{name}': {e}";
                continue;
            }

            var ret = m.Invoke(isView ? null : self, args);
            if (m.ReturnType == typeof(void)) return 0;
            r[0] = ReflectionMarshal.ToLua(ret, m.ReturnType, null);
            return 1;
        }

        throw new LuaRuntimeException(firstError ?? $"wrong number of arguments to '{name}'");
    }

    private static void Add(Dictionary<string, List<MethodInfo>> d, string name, MethodInfo m)
    {
        if (!d.TryGetValue(name, out var list)) d[name] = list = [];
        list.Add(m);
    }

    private static string Event(LuaMetamethods m) => m switch
    {
        LuaMetamethods.ToString => "__tostring",
        LuaMetamethods.Eq => "__eq",
        LuaMetamethods.Lt => "__lt",
        LuaMetamethods.Le => "__le",
        LuaMetamethods.Add => "__add",
        LuaMetamethods.Sub => "__sub",
        LuaMetamethods.Mul => "__mul",
        LuaMetamethods.Div => "__div",
        LuaMetamethods.Unm => "__unm",
        LuaMetamethods.Len => "__len",
        LuaMetamethods.Call => "__call",
        _ => "__concat",
    };
}
