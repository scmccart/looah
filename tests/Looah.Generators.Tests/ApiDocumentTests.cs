using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Looah.Generators.Tests;

/// <summary>
/// <c>docs/api.md</c> has every public type of the packages as it is. The document is ordered and explained by hand;
/// only the declarations under its <c>&lt;!-- api Name --&gt;</c> marks are checked. Run this with <c>LOOAH_UPDATE_API=1</c>
/// to write them anew, and add a mark for each new type. It is here because these tests have Roslyn.
/// </summary>
public sealed partial class ApiDocumentTests
{
    [Fact]
    public void The_api_document_has_every_public_type_as_it_is()
    {
        var types = PublicApi.Types();
        var path = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "docs", "api.md");
        var document = File.ReadAllText(path).ReplaceLineEndings("\n");
        var marks = Declaration().Matches(document).Select(m => m.Groups["name"].Value).ToList();
        Assert.Equal(marks.Distinct(), marks);
        var missing = string.Join(", ", types.Keys.Except(marks));
        Assert.True(missing.Length == 0, "Not in docs/api.md: " + missing);
        var stale = string.Join(", ", marks.Except(types.Keys));
        Assert.True(stale.Length == 0, "In docs/api.md but not public: " + stale);

        var current = Declaration().Replace(document, m => $"<!-- api {m.Groups["name"].Value} -->\n```csharp\n{types[m.Groups["name"].Value]}```");
        if (Environment.GetEnvironmentVariable("LOOAH_UPDATE_API") == "1")
        {
            File.WriteAllText(path, current);
            return;
        }

        Assert.True(document == current, "docs/api.md is out of date. Run this test with LOOAH_UPDATE_API=1, and review what changes.");
    }

    // A host's author sees these texts in the editor, where a rule's or a decision's number says nothing.
    [Fact]
    public void Public_documentation_has_no_references_to_looahs_own_records()
    {
        var documentation = PublicApi.Documentation().ToList();
        Assert.Contains(documentation, d => d.Key == "T:Looah.LuaEngine");
        var found = documentation.Where(d => Reference().IsMatch(d.Value))
            .Select(d => $"{d.Key}: {string.Join(", ", Reference().Matches(d.Value).Select(m => m.Value).Distinct())}").ToList();
        Assert.True(found.Count == 0, "Put these in an ordinary comment instead:\n" + string.Join('\n', found));
    }

    [GeneratedRegex(@"\bD-?\d+\b|\bR\d+\b|\bM\d\b|\b(?:decision log|openspec)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Reference();

    [GeneratedRegex(@"<!-- api (?<name>[^\n]+?) -->\n```csharp\n.*?```", RegexOptions.Singleline)]
    private static partial Regex Declaration();

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
