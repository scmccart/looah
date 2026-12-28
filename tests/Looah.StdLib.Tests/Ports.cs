namespace Looah.StdLib.Tests;

/// <summary>A clock the test sets: its time, its timestamp (in milliseconds) and its zone, UTC by default.</summary>
internal sealed class TestClock(DateTimeOffset now, TimeZoneInfo? zone = null) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public long Timestamp { get; set; }

    public override DateTimeOffset GetUtcNow() => Now;

    public override long GetTimestamp() => Timestamp;

    public override long TimestampFrequency => 1000;

    public override TimeZoneInfo LocalTimeZone => zone ?? TimeZoneInfo.Utc;
}

/// <summary>A clock that moves a millisecond each time its timestamp is looked at.</summary>
internal sealed class SteppingClock : TimeProvider
{
    private long _now;

    public override long TimestampFrequency => 1_000;

    public override long GetTimestamp() => ++_now;
}

/// <summary>An environment with one variable a script may see,<c>GAME_LANG=fr</c>, that records what was asked.</summary>
internal sealed class AllowList : ILuaEnvironment
{
    public List<string> Asked { get; } = [];

    public string? Get(string name)
    {
        Asked.Add(name);
        return name == "GAME_LANG" ? "fr" : null;
    }
}

/// <summary>An environment port with a bug: every call throws.</summary>
internal sealed class ThrowingEnvironment : ILuaEnvironment
{
    public string? Get(string name) => throw new InvalidOperationException("port failure");
}

/// <summary>A process that runs nothing: it records the commands and exits, and answers <see cref="Answer"/>.</summary>
internal sealed class RecordingProcess : ILuaProcess
{
    public int Answer { get; set; }

    public List<string?> Commands { get; } = [];

    public List<int> Exits { get; } = [];

    public int Execute(string? command)
    {
        Commands.Add(command);
        return Answer;
    }

    public void Exit(int code) => Exits.Add(code);
}
