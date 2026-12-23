namespace Looah.Conformance.Tests;

/// <summary>Every script in tests/conformance, on every tier, against PUC-Rio 5.1.5's recorded output.</summary>
public sealed class ConformanceTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var tier in Tier.All)
        {
            foreach (var script in Conformance.Scripts())
            {
                data.Add(tier.Name, script);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Output_matches_PUC_Rio(string tier, string script)
    {
        var opened = ConformanceScript.Open(script);
        if (opened.SkipReason is { } reason)
        {
            Assert.Skip(reason);
        }

        if (Conformance.Check(Tier.All.Single(t => t.Name == tier), opened) is { } difference)
        {
            Assert.Fail(difference);
        }
    }

    [Fact]
    public void Every_script_has_recorded_output()
    {
        Assert.NotEmpty(Conformance.Scripts());
        // luajit/ is recorded from LuaJIT only, and everything else from PUC-Rio only (add-luajit-extensions D1).
        Assert.Contains(Conformance.Scripts(), script => script.StartsWith("luajit/", StringComparison.Ordinal));
        Assert.All(Conformance.Scripts(), script =>
        {
            var stem = Path.ChangeExtension(Path.Combine(Conformance.Root, script), null);
            var luajit = script.StartsWith("luajit/", StringComparison.Ordinal);
            Assert.True(File.Exists(stem + (luajit ? ".luajit" : ".puc")), script);
            Assert.False(File.Exists(stem + (luajit ? ".puc" : ".luajit")), script);
        });
    }

    [Fact]
    public void A_pending_script_is_skipped_with_its_task()
    {
        var path = Path.Combine(Path.GetTempPath(), $"looah-pending-{Guid.NewGuid():N}.lua");
        File.WriteAllText(path, "-- A test.\n-- pending: add-luajit-extensions 3.3\nprint(1)\n");
        try
        {
            Assert.Equal("pending: add-luajit-extensions 3.3", ConformanceScript.Open(path).SkipReason);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_changed_fixture_fails()
    {
        var actual = Conformance.Run(Tier.All[0], ConformanceScript.Open("base/metatables.lua"), ReferenceInterpreter.PucRio);
        var changed = (byte[])actual.Clone();
        changed[0] ^= 1;
        Assert.Null(Conformance.Difference(actual, actual));
        Assert.Contains("line 1:", Conformance.Difference(changed, actual));
        Assert.NotNull(Conformance.Difference([.. actual, (byte)'\n'], actual));
        Assert.NotNull(Conformance.Difference(actual.Replace("\n"u8, "\r\n"u8), actual));
    }

    [Fact]
    public void A_script_needing_a_missing_library_is_skipped_with_its_reason()
    {
        Assert.Equal(
            "needs the nosuch library, not written yet",
            new ConformanceScript("x.lua", ["debug", "nosuch"], TimeZoneInfo.Utc, Pending: null).SkipReason);
        Assert.Null(ConformanceScript.Open("tailcalls/traceback.lua").SkipReason);
        Assert.Null(ConformanceScript.Open("tables/traversal.lua").SkipReason);
        Assert.Null(ConformanceScript.Open("base/values.lua").SkipReason);
    }
}

internal static class Bytes
{
    public static byte[] Replace(this byte[] bytes, ReadOnlySpan<byte> from, ReadOnlySpan<byte> to)
    {
        var result = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes.AsSpan(i).StartsWith(from))
            {
                result.AddRange(to);
                i += from.Length - 1;
            }
            else
            {
                result.Add(bytes[i]);
            }
        }

        return [.. result];
    }
}
