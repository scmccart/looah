using System.Reflection;
using System.Text.RegularExpressions;

namespace Looah.Architecture.Tests;

/// <summary>
/// Links from the packages' readmes, the pages under <c>docs/</c> and the agent plugin's to files and headings of this repository
/// lead somewhere. The readmes' and the plugin's are absolute, since both are read outside the repository too. Links to other sites aren't checked: that needs a network.
/// </summary>
public sealed partial class DocumentLinkTests
{
    private const string Repository = "https://github.com/scmccart/looah/blob/main/";

    private static readonly string Root =
        typeof(DocumentLinkTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    [Fact]
    public void Links_lead_to_files_and_headings_that_exist()
    {
        var pages = Pages("docs").Concat(PagesUsedElsewhere());
        var broken = pages.SelectMany(BrokenLinks).ToList();
        Assert.True(broken.Count == 0, string.Join("\n", broken));
    }

    [Fact]
    public void Links_of_pages_used_elsewhere_are_absolute()
    {
        var links = PagesUsedElsewhere().SelectMany(p => Link().Matches(Prose(p))).Select(m => m.Groups["to"].Value).ToList();
        Assert.NotEmpty(links);
        Assert.All(links, l => Assert.StartsWith("https://", l, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_guide_page_is_in_the_index()
    {
        var index = File.ReadAllText(Path.Combine(Root, "docs", "README.md"));
        var pages = Directory.GetFiles(Path.Combine(Root, "docs", "guide"), "*.md").Select(p => $"(guide/{Path.GetFileName(p)})");
        Assert.All(pages, p => Assert.Contains(p, index, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("What it doesn't do", "what-it-doesnt-do")]
    [InlineData("3. .NET functions and errors", "3-net-functions-and-errors")]
    [InlineData("Modules and `require`", "modules-and-require")]
    public void An_anchor_is_made_as_GitHub_does(string heading, string anchor) => Assert.Equal(anchor, Anchor(heading));

    private static IEnumerable<string> PagesUsedElsewhere() =>
        Pages("plugins/src").Append(Path.Combine(Root, "README.md")).Append(Path.Combine(Root, "packaging", "Looah.IlTier", "README.md"));

    private static string[] Pages(string folder) => Directory.GetFiles(Path.Combine(Root, folder), "*.md", SearchOption.AllDirectories);

    private static IEnumerable<string> BrokenLinks(string page)
    {
        foreach (Match match in Link().Matches(Prose(page)))
        {
            var link = match.Groups["to"].Value;
            var isHere = link.StartsWith(Repository, StringComparison.Ordinal);
            if (!isHere && link.Contains(':', StringComparison.Ordinal))
            {
                continue;
            }

            var parts = (isHere ? link[Repository.Length..] : link).Split('#', 2);
            var target = parts[0].Length == 0 ? page : Path.GetFullPath(Path.Combine(isHere ? Root : Path.GetDirectoryName(page)!, parts[0]));
            var isFound = File.Exists(target)
                ? parts.Length == 1 || Headings(target).Contains(parts[1])
                : Directory.Exists(target) && parts.Length == 1;
            if (!isFound)
            {
                yield return $"{Path.GetRelativePath(Root, page)}: {link}";
            }
        }
    }

    // A heading that comes twice gets a number the second time.
    private static HashSet<string> Headings(string page)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match heading in Heading().Matches(Prose(page)))
        {
            var anchor = Anchor(heading.Groups["text"].Value);
            for (var (unique, n) = (anchor, 0); !anchors.Add(unique); unique = $"{anchor}-{++n}")
            {
            }
        }

        return anchors;
    }

    private static string Anchor(string heading) => NotInAnchor().Replace(heading.Trim().ToLowerInvariant(), "").Replace(' ', '-');

    private static string Prose(string page) => Fence().Replace(File.ReadAllText(page).ReplaceLineEndings("\n"), "");

    [GeneratedRegex(@"^ *```.*?^ *```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"\]\((?<to>[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^#{1,6} (?<text>[^\n]+)", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInAnchor();
}
