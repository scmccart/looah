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
        if (Conformance.SkipReason(script) is { } reason)
        {
            Assert.Skip(reason);
        }

        if (Conformance.Check(Tier.All.Single(t => t.Name == tier), script) is { } difference)
        {
            Assert.Fail(difference);
        }
    }

    [Fact]
    public void Every_script_has_recorded_output()
    {
        Assert.NotEmpty(Conformance.Scripts());
        Assert.All(Conformance.Scripts(), script => Assert.True(File.Exists(Path.ChangeExtension(Path.Combine(Conformance.Root, script), ".puc")), script));
    }

    [Fact]
    public void A_changed_fixture_fails()
    {
        var actual = Conformance.Run(Tier.All[0], "base/metatables.lua");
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
        Assert.Equal("needs the nosuch library, not written yet", Conformance.SkipReasonOf(["debug", "nosuch"]));
        Assert.Null(Conformance.SkipReason("tailcalls/traceback.lua"));
        Assert.Null(Conformance.SkipReason("tables/traversal.lua"));
        Assert.Null(Conformance.SkipReason("base/values.lua"));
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
