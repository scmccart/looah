namespace MiniVm.Interop.Tests;

/// <summary>A Lua object seen from .NET: methods are called as <c>obj:Method(...)</c>, so Lua classes with metatables work.</summary>
[LuaContract]
public interface IEnemyAi
{
    double Score(double hp, string target);

    [LuaName("on_hit")]
    void OnHit(double damage);

    string Name();
}

/// <summary>A Lua function seen from .NET.</summary>
[LuaContract]
public delegate double Scorer(double x, double y);

[LuaContract]
public delegate void Notify(string message);

/// <summary>.NET functions exposed to Lua, including an async one that yields the calling coroutine.</summary>
public static partial class GameApi
{
    public static int HostThreadCalls;
    public static int OtherThreadCalls;
    public static int HostThread;

    [LuaExport]
    public static double Add(double a, double b) => a + b;

    [LuaExport]
    [LuaName("record_thread")]
    public static void RecordThread()
    {
        if (Environment.CurrentManagedThreadId == HostThread) HostThreadCalls++;
        else OtherThreadCalls++;
    }

    [LuaExport]
    public static async Task<double> LoadAsync(string name)
    {
        // Completes on the thread pool: the scheduler must still resume Lua on the host's thread.
        await Task.Delay(5).ConfigureAwait(false);
        return name.Length * 10;
    }

    [LuaExport]
    public static Task<double> Ready(double x) => Task.FromResult(x * 2);

    [LuaExport]
    public static async Task FailAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException("load failed");
    }
}
