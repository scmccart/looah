namespace Looah.Generators.Tests;

// Methods that return tasks, which GeneratedAsyncTests completes.

[LuaObject]
public sealed partial class Level
{
    [LuaMember]
    public required string Name { get; init; }

    public TaskCompletionSource Saved { get; } = new();

    [LuaMember]
    public Task Save() => Saved.Task;

    [LuaMember]
    public async Task<Level> NextAsync(int by = 1)
    {
        await Saved.Task;
        return new() { Name = Name + by };
    }
}

[LuaModule("levels")]
public sealed partial class Levels
{
    public TaskCompletionSource<Level?> Loading { get; } = new();

    public TaskCompletionSource<int[]> Scores { get; } = new();

    [LuaMember]
    public Task<Level?> Load(string name) => name.Length > 0 ? Loading.Task : throw new ArgumentException("no name", nameof(name));

    // Overloads, of which only one waits.
    [LuaMember]
    public string Find(int index) => "level " + index;

    [LuaMember]
    public ValueTask<string?> Find(string name) => name == "" ? new((string?)null) : new(FindSlowly(name));

    [LuaMember]
    public async ValueTask<IReadOnlyList<int>> GetScores(params int[] extra) => [.. await Scores.Task, .. extra];

    [LuaMember]
    public static ValueTask Nothing(ReadOnlySpan<char> text) => default;

    [LuaMember]
    public static Task<int> Fail() => Task.FromException<int>(new InvalidOperationException("failed"));

    private async Task<string?> FindSlowly(string name) => (await Loading.Task)?.Name + name;
}
