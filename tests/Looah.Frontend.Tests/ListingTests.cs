namespace Looah.Frontend.Tests;

/// <summary>
/// The IR of each script under Fixtures/Listings equals the bytecode PUC-Rio's compiler produces for it, as
/// <c>luac5.1 -l -l</c> recorded it: the same instructions, constants, lines, locals and upvalues (design D3, testing R1).
/// </summary>
public class ListingTests
{
    public static TheoryData<string, string> Scripts()
    {
        var data = new TheoryData<string, string>();
        foreach (var file in Directory.GetFiles(Fixtures.Path("Listings"), "*.lua").Order(StringComparer.Ordinal))
        {
            foreach (var build in new[] { FrontendBuilds.Net10, FrontendBuilds.NetStandard })
            {
                data.Add(Path.GetFileName(file), build);
            }
        }

        return data;
    }

    [Theory, MemberData(nameof(Scripts))]
    public void IR_matches_PUC_Rio(string script, string build)
    {
        var path = Path.Combine(Fixtures.Path("Listings"), script);
        var expected = LuacListing.Normalize(File.ReadAllText(Path.ChangeExtension(path, ".luac")));
        var actual = FrontendBuilds.Get(build).Describe(File.ReadAllBytes(path), "@" + script);
        if (Environment.GetEnvironmentVariable("LOOAH_DUMP") is { } dump) { File.WriteAllText(Path.Combine(dump, script + ".expected"), expected); File.WriteAllText(Path.Combine(dump, script + ".actual"), actual); }
        Assert.Equal(expected, actual);
    }
}

internal static class Fixtures
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}
