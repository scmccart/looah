namespace MiniVm.Interop;

/// <summary>
/// Typed .NET→Lua calls (design D1): arguments marshal straight into the rented stack slice and the first result
/// marshals out of it, so a call allocates nothing beyond what the marshalers themselves allocate.
/// </summary>
public static class LuaInvoke
{
    public static TResult Invoke<TResult>(this LuaEngine engine, LuaFunction fn)
    {
        var call = engine.BeginCall(fn, 0);
        var r = call.Invoke();
        return LuaMarshal<TResult>.FromLua(r.Length > 0 ? r[0] : default);
    }

    public static void InvokeAction(this LuaEngine engine, LuaFunction fn)
    {
        var call = engine.BeginCall(fn, 0);
        call.Invoke();
    }

    public static TResult Invoke<T1, TResult>(this LuaEngine engine, LuaFunction fn, T1 a1)
    {
        var call = engine.BeginCall(fn, 1);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        var r = call.Invoke();
        return LuaMarshal<TResult>.FromLua(r.Length > 0 ? r[0] : default);
    }

    public static void InvokeAction<T1>(this LuaEngine engine, LuaFunction fn, T1 a1)
    {
        var call = engine.BeginCall(fn, 1);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        call.Invoke();
    }

    public static TResult Invoke<T1, T2, TResult>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2)
    {
        var call = engine.BeginCall(fn, 2);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        var r = call.Invoke();
        return LuaMarshal<TResult>.FromLua(r.Length > 0 ? r[0] : default);
    }

    public static void InvokeAction<T1, T2>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2)
    {
        var call = engine.BeginCall(fn, 2);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        call.Invoke();
    }

    public static TResult Invoke<T1, T2, T3, TResult>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2, T3 a3)
    {
        var call = engine.BeginCall(fn, 3);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        args[2] = LuaMarshal<T3>.ToLua(engine, a3);
        var r = call.Invoke();
        return LuaMarshal<TResult>.FromLua(r.Length > 0 ? r[0] : default);
    }

    public static void InvokeAction<T1, T2, T3>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2, T3 a3)
    {
        var call = engine.BeginCall(fn, 3);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        args[2] = LuaMarshal<T3>.ToLua(engine, a3);
        call.Invoke();
    }

    public static TResult Invoke<T1, T2, T3, T4, TResult>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2, T3 a3, T4 a4)
    {
        var call = engine.BeginCall(fn, 4);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        args[2] = LuaMarshal<T3>.ToLua(engine, a3);
        args[3] = LuaMarshal<T4>.ToLua(engine, a4);
        var r = call.Invoke();
        return LuaMarshal<TResult>.FromLua(r.Length > 0 ? r[0] : default);
    }

    public static void InvokeAction<T1, T2, T3, T4>(this LuaEngine engine, LuaFunction fn, T1 a1, T2 a2, T3 a3, T4 a4)
    {
        var call = engine.BeginCall(fn, 4);
        var args = call.Args;
        args[0] = LuaMarshal<T1>.ToLua(engine, a1);
        args[1] = LuaMarshal<T2>.ToLua(engine, a2);
        args[2] = LuaMarshal<T3>.ToLua(engine, a3);
        args[3] = LuaMarshal<T4>.ToLua(engine, a4);
        call.Invoke();
    }
}
