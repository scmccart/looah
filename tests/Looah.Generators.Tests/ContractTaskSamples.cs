namespace Looah.Generators.Tests;

// Contracts whose methods return tasks, which GeneratedContractTaskTests makes of scripts' tables.

[LuaContract]
public interface IQuest : IAsyncDisposable
{
    string Name { get; }

    Task<int> Travel(string to, double seconds);

    Task Rest(double seconds);

    ValueTask<Beacon?> Find(Beacon among);

    ValueTask Save();

    // Optional ones.
    Task<int> Reward(int gold) => Task.FromResult(gold * 2);

    async ValueTask<string> Describe() => Name + " " + await Travel("home", 1);

    Task Fail() => throw new LuaException(LuaValue.Nil);
}

[LuaContract(PassSelf = false)]
public interface IMenu
{
    Task<string> Choose(string[] among);
}

// A script's table can be its own next, and each walk is two of the next.
[LuaContract]
public interface IFork
{
    IFork? Next { get; }

    Task Walk() => Next is { } next ? Task.WhenAll(next.Walk(), next.Walk()) : Task.CompletedTask;

    async ValueTask<int> Count()
    {
        await Task.WhenAll(Next!.Count().AsTask(), Next.Count().AsTask());
        return 1;
    }

    async Task Run() => await Task.WhenAll(Next!.Run(), Next.Run());
}

[LuaObject]
public sealed partial class QuestHost
{
    // Never registered in the test that uses it.
    [LuaMember]
    public Task<int> Send(IQuest quest) => quest.Travel("cave", 1);
}
