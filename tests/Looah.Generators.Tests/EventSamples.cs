namespace Looah.Generators.Tests;

// Classes with events and methods that take delegates, which GeneratedEventTests uses from scripts.

public sealed class MovedArgs(double x) : EventArgs
{
    public double X => x;
}

[LuaBinding(typeof(MovedArgs))]
[LuaInclude("X")]
public partial class MovedArgsBinding;

public delegate string? Namer(Beacon beacon, string? old);

[LuaObject]
public partial class Beacon
{
    private Action? _kept;

    [LuaMember]
    public event Action<int>? Lit;

    [LuaMember]
    public event Func<int, int>? Asked;

    [LuaMember("went")]
    public event EventHandler<MovedArgs>? Moved;

    [LuaMember]
    public event EventHandler? Closed;

    [LuaMember]
    public event Action<string, List<int>, Beacon?>? Mixed;

    [LuaMember]
    public static event Action<double>? Tick;

    [LuaMember]
    public string Name { get; set; } = "beacon";

    public int Handlers => Lit?.GetInvocationList().Length ?? 0;

    [LuaMember]
    public void Light(int power) => Lit?.Invoke(power);

    [LuaMember]
    public event EventHandler? Fallen;

    public int Falls { get; private set; }

    [LuaMember]
    public void Fall()
    {
        Falls++;
        Fallen?.Invoke(this, EventArgs.Empty);
    }

    public int? Ask(int x) => Asked?.Invoke(x);

    public void Move(object? sender, double x) => Moved?.Invoke(sender, new MovedArgs(x));

    public void Close(object? sender) => Closed?.Invoke(sender, EventArgs.Empty);

    public void Mix(string text, List<int> list, Beacon? other) => Mixed?.Invoke(text, list, other);

    public static void RaiseTick(double time) => Tick?.Invoke(time);

    public static int TickHandlers => Tick?.GetInvocationList().Length ?? 0;

    public void ClearLit() => Lit = null;

    [LuaMember]
    public static int Count(int limit, Func<int, bool> test) => Enumerable.Range(1, limit).Count(test);

    [LuaMember]
    public string Rename(Namer? namer = null) => Name = namer?.Invoke(this, Name) ?? "none";

    [LuaMember]
    public static string When(Action action)
    {
        action();
        return "action";
    }

    [LuaMember]
    public static string When(string name) => "string " + name;

    [LuaMember]
    public void Keep(Action action) => _kept = action;

    [LuaMember]
    public static bool Same(Action a, Action b) => a == b;

    public void RunKept() => _kept!();
}

/// <summary>A class the host doesn't own.</summary>
public class Clock
{
    public event Action<double>? Rang;

    public static event Action? Reset;

    public void Ring(double time) => Rang?.Invoke(time);

    public static void RaiseReset() => Reset?.Invoke();
}

[LuaBinding(typeof(Clock))]
[LuaInclude("Rang")]
[LuaInclude("Reset")]
public partial class ClockBinding;
