using System.Security.Cryptography;
using System.Text;

namespace Looah.Conformance.Tests;

/// <summary>The official suite's skip list: hashes, categories and blanking (add-official-test-suite D3).</summary>
public sealed class SkipListTests
{
    private const string Source = "one = 1\nerror 'two'\nassert(one == 1)\n";

    [Fact]
    public void Blanking_keeps_every_line_number_and_nothing_else_changes()
    {
        Assert.Null(OfficialSkipList.Apply([Skip(2, 2, "error 'two'\n")], "sort.lua", Bytes(Source), out var blanked));
        Assert.Equal("one = 1\n           \nassert(one == 1)\n", Encoding.Latin1.GetString(blanked));

        // The last line, with no line end; bytes above 127; and entries of other files, which aren't looked at.
        var skips = new[] { Skip(2, 3, "b\u00e9\nc"), new OfficialSkip("other.lua", 1, 9, "", "gc", "x") };
        Assert.Null(OfficialSkipList.Apply(skips, "sort.lua", Bytes("a\nb\u00e9\nc"), out blanked));
        Assert.Equal("a\n  \n ", Encoding.Latin1.GetString(blanked));
    }

    [Fact]
    public void A_skipped_line_does_not_run()
    {
        using var scratch = new ScratchSuite("sort.lua", Source);
        Assert.IsType<OfficialResult.Failed>(scratch.Run());
        Assert.IsType<OfficialResult.Passed>(scratch.Run(Entry("sort.lua:2", "error 'two'\n")));
    }

    [Fact]
    public void A_skipped_file_does_not_run_and_says_why()
    {
        using var scratch = new ScratchSuite("sort.lua", Source);
        var skipped = Assert.IsType<OfficialResult.Skipped>(scratch.Run(Entry("sort.lua:*", Source)));
        Assert.Equal(("sort.lua:*", "gc", "because of this"), (skipped.Skip.Name, skipped.Skip.Category, skipped.Skip.Reason));
    }

    [Theory]
    [InlineData("sort.lua:3")] // the lines moved
    [InlineData("sort.lua:1-2")]
    [InlineData("sort.lua:*")]
    [InlineData("sort.lua:4")] // past the end
    public void An_entry_whose_lines_are_not_the_hashed_ones_fails_and_is_named(string at)
    {
        using var scratch = new ScratchSuite("sort.lua", Source);
        var error = Assert.Throws<OfficialListException>(() => scratch.Run(Entry(at, "error 'two'\n")));
        Assert.StartsWith(at + ":", error.Message);
    }

    [Fact]
    public void Blanking_part_of_a_statement_fails_with_a_message_that_says_so()
    {
        using var scratch = new ScratchSuite("sort.lua", "if true then\n  x = 1\nend\n");
        var failed = Assert.IsType<OfficialResult.Failed>(scratch.Run(Entry("sort.lua:3", "end\n")));
        Assert.Contains("'end' expected", failed.Error);
        Assert.Contains("must cover whole statements", failed.Error);
    }

    [Theory]
    [InlineData("sort.lua:2 abc bug It is broken.", "'bug' isn't a skip category")]
    [InlineData("sort.lua:2 abc GC Wrong case.", "'GC' isn't a skip category")]
    [InlineData("sort.lua:2 abc gc", "an entry is")] // no reason
    [InlineData("sort.lua abc gc No lines.", "the lines must be")]
    [InlineData("sort.lua:0 abc gc No such line.", "the lines must be")]
    [InlineData("sort.lua:5-4 abc gc Backwards.", "the lines must be")]
    [InlineData("sort.lua:1-2-3 abc gc Two ranges.", "the lines must be")]
    public void A_malformed_entry_fails(string entry, string message) =>
        Assert.Contains(message, Assert.Throws<OfficialListException>(() => OfficialSkipList.Parse([entry])).Message);

    [Theory]
    [InlineData("sort.lua:2-4", "sort.lua:4-6")]
    [InlineData("sort.lua:*", "sort.lua:4")]
    [InlineData("sort.lua:4", "sort.lua:*")]
    public void Overlapping_entries_fail(string first, string second) =>
        Assert.Contains("overlaps", Assert.Throws<OfficialListException>(
            () => OfficialSkipList.Parse([$"{first} abc gc x", $"{second} abc gc x"])).Message);

    [Fact]
    public void Comments_and_empty_lines_are_ignored() =>
        Assert.Equal("sort.lua:2-4", Assert.Single(OfficialSkipList.Parse(["# comment", "", "  ", "sort.lua:2-4 abc gc A reason."])).Name);

    [Fact]
    public void A_known_failure_names_a_line_and_a_reason_once_per_file()
    {
        Assert.Equal(
            new OfficialKnownFailure("sort.lua", 12, "a bug"),
            Assert.Single(OfficialSkipList.ParseKnownFailures(["# comment", "sort.lua:12 a bug"])).Value);
        Assert.Throws<OfficialListException>(() => OfficialSkipList.ParseKnownFailures(["sort.lua:12"]));
        Assert.Throws<OfficialListException>(() => OfficialSkipList.ParseKnownFailures(["sort.lua a bug"]));
        Assert.Throws<OfficialListException>(() => OfficialSkipList.ParseKnownFailures(["sort.lua:1 a bug", "sort.lua:2 a bug"]));
    }

    // Every entry is checked against its file even when the file is known to fail before reaching it.
    [Fact]
    public void Every_entry_matches_its_file() =>
        Assert.All(OfficialSuite.Skips, skip =>
            OfficialSkipList.Apply([skip], skip.File, File.ReadAllBytes(Path.Combine(OfficialSuite.Root, skip.File)), out _));

    private static OfficialSkip Skip(int first, int last, string text) => new("sort.lua", first, last, Hash(text), "gc", "x");

    private static string Entry(string at, string text) => $"{at} {Hash(text)} gc because of this";

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Bytes(text)));

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);
}
