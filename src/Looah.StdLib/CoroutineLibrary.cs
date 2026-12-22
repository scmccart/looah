namespace Looah;

/// <summary>
/// Lua 5.1's <c>coroutine</c> table (§5.2), on the runtime's public resume and yield (host-ports R9). Unlike PUC-Rio 5.1,
/// a coroutine may yield inside <c>pcall</c>, metamethods and iterators, and its function may be a .NET function
/// (add-coroutines-and-host-calls D2).
/// </summary>
internal sealed class CoroutineLibrary : LuaLibrary
{
    public override string Name => "coroutine";

    public override void Install(LuaEngine engine)
    {
        var co = engine.CreateTable(0, 6);
        void Set(string name, LuaHostFunction body) => co[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("create", static (ref LuaCallContext c) => c.Return(c.Engine.CreateThread(Function(ref c))));
        Set("resume", Resume);
        Set("running", static (ref LuaCallContext c) => c.Thread.IsMain ? c.Return(LuaValue.Nil) : c.Return(c.Thread));
        Set("status", Status);
        Set("wrap", Wrap);
        Set("yield", static (ref LuaCallContext c) => c.Yield(c.Arguments, static (ref LuaCallContext c, bool succeeded, int count) => count));
        engine.Globals[engine.CreateString("coroutine")] = co;
    }

    private static int Resume(ref LuaCallContext c)
    {
        var co = Coroutine(ref c);
        var arguments = c.Arguments[1..];
        c.Push(true);
        var result = c.Resume(co, arguments);
        if (result.Succeeded)
        {
            return result.Count + 1;
        }

        c.Pop(1);
        c.Push(false);
        c.Push(result.Error);
        return 2;
    }

    private static int Status(ref LuaCallContext c)
    {
        var co = Coroutine(ref c);
        var status = co.Status switch
        {
            LuaThreadStatus.Suspended => "suspended",
            LuaThreadStatus.Running => "running",
            LuaThreadStatus.Normal => "normal",
            _ => "dead",
        };
        return c.Return(c.Engine.CreateString(status));
    }

    private static int Wrap(ref LuaCallContext c)
    {
        var co = c.Engine.CreateThread(Function(ref c));
        return c.Return(c.Engine.CreateFunction("wrap", (ref LuaCallContext c) =>
        {
            var result = c.Resume(co, c.Arguments);
            if (result.Succeeded)
            {
                return result.Count;
            }

            // As lbaselib's auxwrap: a string (or number) error gets the position of the wrap function's caller.
            var error = result.Error;
            if (error.IsString || error.IsNumber)
            {
                c.Error(c.Engine.ToText(error), 1);
            }

            throw new LuaException(error, result.Exception?.InnerException);
        }));
    }

    // lbaselib's check for create and wrap, with its message; a .NET function is accepted too (D2).
    private static LuaFunction Function(ref LuaCallContext c)
    {
        if (!c[0].TryGetFunction(out var function))
        {
            c.ArgumentError(0, "Lua function expected");
        }

        return function;
    }

    // lbaselib's getco: "coroutine expected", without the type found.
    private static LuaThread Coroutine(ref LuaCallContext c)
    {
        if (!c[0].TryGetThread(out var co))
        {
            c.ArgumentError(0, "coroutine expected");
        }

        return co;
    }
}
