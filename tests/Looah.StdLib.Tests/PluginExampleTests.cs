using System.Text;
using System.Text.RegularExpressions;

namespace Looah.StdLib.Tests;

/// <summary>
/// The Lua examples of the agent plugin's skills (<c>plugins/src/</c>), so that they don't teach what looah doesn't do. A block
/// marked <c>lua</c> runs with the safe libraries, and prints what its <c>--></c> comments say, in order. One marked
/// <c>lua syntax</c> uses objects of some host, and only has to compile. <see cref="EmbeddingSampleTests"/> has the C# ones.
/// </summary>
public sealed partial class PluginExampleTests
{
    public static TheoryData<string, int> Examples()
    {
        var examples = new TheoryData<string, int>();
        foreach (var page in PluginPages())
        {
            for (var i = 0; i < Blocks(page).Count; i++)
            {
                examples.Add(page, i + 1);
            }
        }

        return examples;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void A_Lua_example_does_what_it_says(string page, int number)
    {
        var block = Blocks(page)[number - 1];
        var source = block.Groups["source"].Value;
        var printed = new MemoryStream();
        using var engine = new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(printed) });
        engine.Open(LuaLibraries.Safe);
        var loaded = engine.Load(source, "=example");
        Assert.True(loaded is LuaLoadResult.Loaded, (loaded as LuaLoadResult.Rejected)?.Message);
        if (block.Groups["kind"].Value == "syntax")
        {
            return;
        }

        engine.Call(((LuaLoadResult.Loaded)loaded).Function);
        var expected = Expected().Matches(source).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, Encoding.UTF8.GetString(printed.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Every_Lua_block_is_of_a_known_kind()
    {
        foreach (var page in PluginPages())
        {
            Assert.Equal(Read(page).Split("```lua").Length - 1, Blocks(page).Count);
        }
    }

    [Fact]
    public void The_build_errors_are_the_guides()
    {
        var guide = GuideLink().Replace(Read("docs/guide/build-errors.md"), "](https://github.com/scmccart/looah/blob/main/docs/guide/$1");
        Assert.Equal(Rows(guide), Rows(Read("plugins/src/plugins/looah/skills/looah-embedding/references/build-errors.md")));

        static List<string> Rows(string page) => page.Split('\n').Where(l => l.StartsWith("| `LUA", StringComparison.Ordinal)).ToList();
    }

    /// <summary>The plugin's pages, as paths from the repository's root.</summary>
    internal static IEnumerable<string> PluginPages() =>
        Directory.GetFiles(Path.Combine(Root, "plugins", "src"), "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(Root, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    private static MatchCollection Blocks(string page) => Block().Matches(Read(page));

    private static string Read(string page) => File.ReadAllText(Path.Combine(Root, page)).ReplaceLineEndings("\n");

    private static string Root => EmbeddingSampleTests.RepositoryRoot();

    [GeneratedRegex(@"\]\(([a-z-]+\.md)")]
    private static partial Regex GuideLink();

    [GeneratedRegex("```lua(?: (?<kind>syntax))?\n(?<source>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Block();

    [GeneratedRegex("--> ([^\n]*)")]
    private static partial Regex Expected();
}
