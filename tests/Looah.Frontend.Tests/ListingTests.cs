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
        Assert.Equal(expected, actual);
    }
}

/// <summary>
/// SETLIST past 511 flushes keeps its count in the next word, which luac counts but doesn't print. The whole listing
/// is too big to commit, so this checks its end, recorded from <c>luac5.1 -l -p</c> on the same source.
/// </summary>
public class SetListDataWordTests
{
    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void A_count_past_511_uses_a_data_word(string build)
    {
        var source = "x = {" + string.Concat(Enumerable.Repeat("1,", 25600)) + "f()}";
        var listing = FrontendBuilds.Get(build).Describe(source, "@big.lua");
        Assert.StartsWith("main <big.lua:0,0> (26120 instructions)\n", listing, StringComparison.Ordinal);
        Assert.Contains(
            "\t26112\t[1]\tLOADK    \t50 -2\t; 1\n"
            + "\t26113\t[1]\tSETLIST  \t0 50 0\t; 512\n"
            + "\t26115\t[1]\tGETGLOBAL\t1 -3\t; f\n"
            + "\t26116\t[1]\tCALL     \t1 1 0\n"
            + "\t26117\t[1]\tSETLIST  \t0 0 0\t; 513\n"
            + "\t26119\t[1]\tSETGLOBAL\t0 -1\t; x\n"
            + "\t26120\t[1]\tRETURN   \t0 1\n"
            + "constants (3):\n",
            listing,
            StringComparison.Ordinal);
        if (build == FrontendBuilds.Net10)
        {
            var compiled = Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile(System.Text.Encoding.ASCII.GetBytes(source), "@big.lua"));
            IrVerifier.AssertValid(compiled.Main);
        }
    }
}

internal static class Fixtures
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}
