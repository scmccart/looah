namespace Looah;

/// <summary>
/// <c>getfenv</c> and <c>setfenv</c> (§5.1), opened apart from the base functions (D-066). They read and replace the
/// environment of any Lua function a script can reach, and of the functions that called it. That is no escape while
/// every function shares the globals, but a host that loads code with an environment of its own and lets scripts
/// reach that code or be called by it would hand them that environment. Level 0 is the running thread's
/// (<see cref="LuaThread.Environment"/>), a default for what scripts load later: the engine's globals and what the host
/// loads never change.
/// </summary>
internal sealed class EnvironmentLibrary : LuaLibrary
{
    /// <summary>setfenv's refusal, which <c>debug.setfenv</c> shares.</summary>
    public const string SetFenvRefused = "'setfenv' cannot change environment of given object";

    public override string Name => "fenv";

    public override void Install(LuaEngine engine)
    {
        engine.Globals[engine.CreateString("getfenv")] = engine.CreateFunction("getfenv", GetFenv);
        engine.Globals[engine.CreateString("setfenv")] = engine.CreateFunction("setfenv", SetFenv);
    }

    // getfenv([f]): a function's environment, or the one of the function at level f (default 1). Level 0 and .NET
    // functions give the running thread's (luaB_getfenv).
    private static int GetFenv(ref LuaCallContext c)
    {
        var function = FunctionArgument(ref c, defaultLevel: 1);
        var env = function is null ? null : c.Engine.GetEnvironment(function);
        return c.Return(env ?? c.ThreadEnvironment);
    }

    // setfenv(f, table): returns the function, or nothing for level 0, the running thread's environment.
    private static int SetFenv(ref LuaCallContext c)
    {
        var env = c.CheckTable(1);
        var function = FunctionArgument(ref c, defaultLevel: 0);

        // Exactly 0: a fraction that truncates to it names setfenv itself, as in PUC-Rio, and is refused.
        if (!c[0].IsFunction && c.CheckNumber(0) == 0)
        {
            c.ThreadEnvironment = env;
            return 0;
        }

        if (function is null || !c.Engine.TrySetEnvironment(function, env))
        {
            c.ThrowError(SetFenvRefused);
        }

        return c.Return(function!);
    }

    // The function argument 1 names: a function, or a level of the caller's calls. Null for level 0 and for a pcall
    // level, which have no function of their own.
    private static LuaFunction? FunctionArgument(ref LuaCallContext c, int defaultLevel)
    {
        if (c[0].TryGetFunction(out var function))
        {
            return function;
        }

        var level = c[0].IsNil && defaultLevel > 0 ? defaultLevel : c.CheckInt(0);
        if (level < 0)
        {
            c.ThrowArgumentError(0, "level must be non-negative");
        }

        if (level == 0)
        {
            return null;
        }

        var at = c.GetLevel(level);
        if (!at.Exists)
        {
            c.ThrowArgumentError(0, "invalid level");
        }

        if (at.IsTailCall)
        {
            c.ThrowError($"no function environment for tail call at level {level}");
        }

        return at.Function;
    }
}
