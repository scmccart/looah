namespace Looah.Generators.Tests;

// Contracts, which GeneratedContractTests makes of scripts' tables.

public interface INamed
{
    string Name { get; }

    string Title => "the " + Name;

    int Rank => 0;
}

[LuaContract]
public interface IPlugin : INamed, IDisposable
{
    double Speed { get; set; }

    int? Level { get; set; }

    void OnLoad();

    double Score(double hp, string? target = null);

    Beacon? Choose(IReadOnlyList<Beacon> among);

    // Two that are one function.
    string Say(int number);

    string Say(string text);

    // Optional ones: they use each other, and this.
    void OnTick(double delta) => Speed += delta * Factor;

    double Factor
    {
        get => 2;
        set => throw new InvalidOperationException("only a table can keep this");
    }

    void Join(PluginHost host) => host.Add(this);

    [LuaIgnore]
    void Raise(EventHandler handler) => handler(this, EventArgs.Empty);

    // A base's member, which only this makes optional.
    int INamed.Rank => 5;

    void IDisposable.Dispose() => Speed = 0;
}

[LuaContract(PassSelf = false)]
internal interface IFormatter
{
    [LuaMember("fmt")]
    string Format(string text);

    IFormatter? Next { get; }

    [LuaIgnore]
    string this[int index] => "";
}

// Bodies that a script's tables make call each other, overloads that only 'in' tells apart, and marks on a base's members.
[LuaContract]
internal interface INode : IDisposable, ILabelled
{
    INode? Next { get; }

    int Depth => 1 + (Next?.Depth ?? 0);

    string Pick(in int number) => "in";

    string Pick(int number) => "value";

    [LuaIgnore]
    void IDisposable.Dispose()
    {
    }

    [LuaMember("tag")]
    string ILabelled.Label() => "none";
}

internal interface ILabelled
{
    string Label();
}

[LuaObject]
public sealed partial class PluginHost
{
    public List<IPlugin> Plugins { get; } = [];

    [LuaMember]
    public IPlugin? Current { get; set; }

    [LuaMember]
    public void Add(IPlugin plugin) => Plugins.Add(plugin);

    [LuaMember]
    public void AddAll(IPlugin[] plugins) => Plugins.AddRange(plugins);

    [LuaMember]
    public IPlugin? Find(string name) => Plugins.Find(p => p.Name == name);

    [LuaMember]
    public bool Remove(IPlugin plugin) => Plugins.Remove(plugin);
}
