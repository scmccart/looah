using System.Globalization;
using System.Security.Cryptography;

namespace Looah.Conformance.Tests;

/// <summary>Lines of an official suite file that can't pass, and why (add-official-test-suite D3).</summary>
/// <param name="File">The suite file.</param>
/// <param name="First">The first line skipped, from 1; 0 if the whole file is.</param>
/// <param name="Last">The last line skipped, itself included; 0 if the whole file is.</param>
/// <param name="Hash">The SHA-256, in lower-case hex, of the lines' bytes with their line ends.</param>
/// <param name="Category">One of <see cref="OfficialSkipList.Categories"/>.</param>
/// <param name="Reason">A sentence saying why the lines can't pass.</param>
public sealed record OfficialSkip(string File, int First, int Last, string Hash, string Category, string Reason)
{
    public bool IsWholeFile => First == 0;

    /// <summary>The entry as the list names it, such as <c>gc.lua:205-230</c> or <c>api.lua:*</c>.</summary>
    public string Name => IsWholeFile ? File + ":*" : First == Last ? $"{File}:{First}" : $"{File}:{First}-{Last}";
}

/// <summary>A suite file that a known bug stops, and where (see <c>official-known-failures.txt</c>).</summary>
/// <param name="File">The suite file.</param>
/// <param name="Line">The line of the file's main chunk it stops at.</param>
/// <param name="Reason">The bug, by its triage entry.</param>
public sealed record OfficialKnownFailure(string File, int Line, string Reason);

/// <summary>A mistake in the skip list or the known failures: the message names the entry.</summary>
public sealed class OfficialListException(string message) : Exception(message);

/// <summary>
/// Reads <c>official-skips.txt</c> and <c>official-known-failures.txt</c>, and blanks skipped lines in memory.
/// </summary>
/// <remarks>The NativeAOT harness compiles this file too, so it must not use xunit.</remarks>
public static class OfficialSkipList
{
    /// <summary>The only reasons a line may be skipped. Anything else that fails is a bug to fix.</summary>
    public static IReadOnlySet<string> Categories { get; } =
        new HashSet<string> { "internal", "standalone", "bytecode", "gc", "luajit", "limit", "platform" };

    /// <summary>
    /// Parses the skip list: one entry per line, <c>file:lines hash category reason</c>, where <c>lines</c> is
    /// <c>12</c>, <c>12-15</c> or <c>*</c>. Empty lines and those starting with <c>#</c> are comments.
    /// </summary>
    /// <exception cref="OfficialListException">An entry is malformed, has an unknown category, or overlaps another.</exception>
    public static IReadOnlyList<OfficialSkip> Parse(IEnumerable<string> lines)
    {
        var skips = new List<OfficialSkip>();
        foreach (var line in Entries(lines))
        {
            var fields = line.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (fields.Length < 4)
            {
                throw new OfficialListException($"'{line}': an entry is 'file:lines hash category reason'.");
            }

            var colon = fields[0].IndexOf(':');
            var file = colon < 0 ? "" : fields[0][..colon];
            var range = fields[0][(colon + 1)..];
            var (first, last) = (0, 0);
            if (file.Length == 0 || (range != "*" && !TryParseRange(range, out first, out last)))
            {
                throw new OfficialListException($"{fields[0]}: the lines must be a number, a range such as 12-15, or *.");
            }

            if (!Categories.Contains(fields[2]))
            {
                throw new OfficialListException(
                    $"{fields[0]}: '{fields[2]}' isn't a skip category ({string.Join(", ", Categories)}). A failure outside them is a bug to fix.");
            }

            var skip = new OfficialSkip(file, first, last, fields[1], fields[2], fields[3]);
            if (skips.Find(other => other.File == file
                && (other.IsWholeFile || skip.IsWholeFile || (first <= other.Last && other.First <= last))) is { } overlap)
            {
                throw new OfficialListException($"{skip.Name} overlaps {overlap.Name}.");
            }

            skips.Add(skip);
        }

        return skips;
    }

    /// <summary>Parses the known failures: one per line, <c>file:line reason</c>, with comments as in the skip list.</summary>
    /// <exception cref="OfficialListException">An entry is malformed, or its file has another.</exception>
    public static IReadOnlyDictionary<string, OfficialKnownFailure> ParseKnownFailures(IEnumerable<string> lines)
    {
        var failures = new Dictionary<string, OfficialKnownFailure>();
        foreach (var line in Entries(lines))
        {
            var fields = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var colon = fields[0].IndexOf(':');
            if (fields.Length < 2 || colon <= 0 || !TryParseLine(fields[0].AsSpan(colon + 1), out var at))
            {
                throw new OfficialListException($"'{line}': an entry is 'file:line reason'.");
            }

            var failure = new OfficialKnownFailure(fields[0][..colon], at, fields[1]);
            if (!failures.TryAdd(failure.File, failure))
            {
                throw new OfficialListException($"{failure.File} has two known failures; a file stops at its first.");
            }
        }

        return failures;
    }

    /// <summary>
    /// The entry that skips all of <paramref name="file"/>, or null, with <paramref name="blanked"/> its source without
    /// the text of the lines the others name. Line ends stay, so line numbers do too.
    /// </summary>
    /// <exception cref="OfficialListException">An entry's lines aren't the ones its hash was taken from.</exception>
    public static OfficialSkip? Apply(IReadOnlyList<OfficialSkip> skips, string file, byte[] source, out byte[] blanked)
    {
        blanked = [.. source];
        var starts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n' && i + 1 < source.Length)
            {
                starts.Add(i + 1);
            }
        }

        OfficialSkip? whole = null;
        foreach (var skip in skips.Where(skip => skip.File == file))
        {
            if (skip.Last > starts.Count)
            {
                throw new OfficialListException($"{skip.Name}: the file has only {starts.Count} lines.");
            }

            var start = skip.IsWholeFile ? 0 : starts[skip.First - 1];
            var end = skip.IsWholeFile || skip.Last == starts.Count ? source.Length : starts[skip.Last];
            var hash = Convert.ToHexStringLower(SHA256.HashData(source.AsSpan(start, end - start)));
            if (hash != skip.Hash)
            {
                throw new OfficialListException(
                    $"{skip.Name}: these aren't the lines the entry was written for. Its hash is {skip.Hash}; theirs is {hash}.");
            }

            if (skip.IsWholeFile)
            {
                whole = skip;
                continue;
            }

            foreach (ref var b in blanked.AsSpan(start, end - start))
            {
                if (b != '\n')
                {
                    b = (byte)' ';
                }
            }
        }

        return whole;
    }

    private static IEnumerable<string> Entries(IEnumerable<string> lines) =>
        lines.Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#');

    private static bool TryParseRange(string range, out int first, out int last)
    {
        var dash = range.IndexOf('-');
        last = 0;
        return TryParseLine(dash < 0 ? range : range.AsSpan(0, dash), out first)
            && TryParseLine(range.AsSpan(dash + 1), out last)
            && first <= last;
    }

    private static bool TryParseLine(ReadOnlySpan<char> text, out int line) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out line) && line > 0;
}
