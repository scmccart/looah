using Looah.Tests;

namespace Looah.Conformance.Tests;

/// <summary>
/// A host's count hook over the conformance corpus: compiled code must give each event before the same instruction as the
/// interpreter does (compile-under-count-hook). The expectation is the interpreter, whose own count events
/// <c>debug/</c> compares with PUC-Rio's.
/// </summary>
public sealed class CountHookTests
{
    /// <summary>Each script with each of three periods: within one segment of code, a few, and many.</summary>
    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (var script in Conformance.Scripts())
        {
            data.Add(script, 7);
            data.Add(script, 61);
            data.Add(script, 1009);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Events_come_where_they_do_in_the_interpreter(string script, int count)
    {
        var opened = ConformanceScript.Open(script);
        if (opened.SkipReason is { } reason)
        {
            Assert.Skip(reason);
        }

        var (events, output) = Run(Tier.All[0], opened, count);
        foreach (var tier in Tier.All.Skip(1))
        {
            var (otherEvents, otherOutput) = Run(tier, opened, count);
            Assert.Null(Conformance.Difference(output, otherOutput));
            for (var i = 0; i < Math.Min(events.Count, otherEvents.Count); i++)
            {
                if (events[i] != otherEvents[i])
                {
                    Assert.Fail($"{tier}: event {i + 1} of {events.Count} differs: {events[i]} and {otherEvents[i]}");
                }
            }

            Assert.Equal(events.Count, otherEvents.Count);
        }
    }

    // The place of each event, and a hash of the innermost frames: all of them would take minutes with deep recursion.
    private static (List<(int Line, int Pc, int Depth, int Stack)> Events, byte[] Output) Run(Tier tier, ConformanceScript script, int count)
    {
        var events = new List<(int, int, int, int)>();
        var output = Conformance.Run(tier, script, ReferenceInterpreter.PucRio, engine =>
        {
            var hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
            {
                var thread = c.RunningThread;
                var stack = 0;
                for (var depth = Math.Max(0, thread.HookDepth - 5); depth <= thread.HookDepth; depth++)
                {
                    stack = HashCode.Combine(stack, thread.Frames[depth].Pc, thread.Frames[depth].Base, thread.Frames[depth].Top);
                }

                ref var frame = ref thread.Frames[thread.HookDepth];
                events.Add((((LuaClosure)frame.Function).Proto.LineAt(frame.Pc - 1), frame.Pc, thread.HookDepth, stack));
                return 0;
            });
            engine.MainThread.SetHook(hook, LuaHookMask.Count, count);
        });
        return (events, output);
    }
}
