using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

namespace Looah;

/// <summary>
/// The path policy every file port relies on (add-host-libraries D2, host-ports R6): a pure function from the path a
/// script wrote to a relative path under the port's root, with the same rules on every platform.
/// </summary>
public static class LuaPath
{
    /// <summary>The message a script sees, after its path, for a path the policy refuses, with <see cref="LuaIoResult.AccessDenied"/>.</summary>
    public const string NotAllowed = "path not allowed";

    /// <summary>
    /// The longest path accepted, in UTF-8 bytes: more than any system's own limit (4,096 on Linux, 32,767 characters on
    /// Windows). A script could otherwise make the split into segments cost many times its string.
    /// </summary>
    public const int MaxLength = 32_767;

    private static readonly SearchValues<char> Forbidden = SearchValues.Create("<>\"|?*:");

    /// <summary>The result for a refused path: <see cref="NotAllowed"/> and 13.</summary>
    public static LuaIoResult Refused => LuaIoResult.Failure(LuaIoResult.AccessDenied, NotAllowed);

    /// <summary>
    /// Normalises <paramref name="path"/> to a relative path with <c>/</c> separators and no <c>.</c>, <c>..</c> or empty
    /// segments, or refuses it.
    /// </summary>
    /// <remarks>
    /// Refused: an empty path or one that names the root itself; one longer than <see cref="MaxLength"/>; invalid
    /// UTF-8; a NUL or control byte; a leading <c>/</c> or <c>\</c> (absolute, UNC, <c>\\?\</c> and <c>\\.\</c>); any <c>:</c> (drives and alternate data
    /// streams); <c>&lt; &gt; " | ? *</c>; a Windows device name as a segment, in any case, with or without an extension;
    /// a segment ending in a dot or a space; and <c>..</c> that would leave the root. Both <c>/</c> and <c>\</c>
    /// separate segments.
    /// </remarks>
    public static bool TryNormalize(string path, [NotNullWhen(true)] out string? normalized)
    {
        ArgumentNullException.ThrowIfNull(path);

        // As UTF-8, as Encoding.UTF8.GetBytes gives it (a lone surrogate becomes U+FFFD). Paths are short.
        var count = Encoding.UTF8.GetByteCount(path);
        byte[]? rented = null;
        var bytes = count <= 256 ? stackalloc byte[256] : (rented = ArrayPool<byte>.Shared.Rent(count));
        try
        {
            return TryNormalize(bytes[..Encoding.UTF8.GetBytes(path, bytes)], out normalized);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <inheritdoc cref="TryNormalize(string, out string?)"/>
    /// <param name="path">The path, as the script's bytes.</param>
    /// <param name="normalized">The normalised path, if the policy allows it.</param>
    public static bool TryNormalize(ReadOnlySpan<byte> path, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        if (path.IsEmpty || path.Length > MaxLength || !Utf8.IsValid(path) || path[0] is (byte)'/' or (byte)'\\' || path.ContainsAnyInRange((byte)0, (byte)31))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(path);
        if (text.AsSpan().ContainsAny(Forbidden))
        {
            return false;
        }

        var segments = new List<string>();
        foreach (var range in text.AsSpan().SplitAny('/', '\\'))
        {
            var segment = text[range];
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            if (segment[^1] is '.' or ' ' || IsDeviceName(segment))
            {
                return false;
            }

#pragma warning disable RS0030 // bounded by the path's length, at most MaxLength (engine R4)
            segments.Add(segment);
#pragma warning restore RS0030
        }

        if (segments.Count == 0)
        {
            return false;
        }

        normalized = string.Join('/', segments);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="root"/> or inside it, both already full, resolved paths: the
    /// check a disk adapter makes after following links (D2).
    /// </summary>
    /// <param name="root">The root's real path.</param>
    /// <param name="path">The real path to check.</param>
    /// <param name="comparison">
    /// How names are compared. Ordinal by default, which is the safe choice everywhere: on a case-insensitive volume it
    /// can only refuse a path spelt in another case, while an ignore-case comparison on a case-sensitive volume (Linux,
    /// or a Windows folder with case sensitivity turned on) would accept a sibling such as <c>/Root</c> for <c>/root</c>.
    /// </param>
    /// <remarks>
    /// A name that merely starts with the root's (<c>/rootx</c> for <c>/root</c>) is not inside it. A <c>.</c> or
    /// <c>..</c> segment after the root, which no resolved path has, makes the answer <see langword="false"/> rather
    /// than a guess.
    /// </remarks>
    public static bool IsWithin(string root, string path, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        var r = Path.TrimEndingDirectorySeparator(root);
        var p = Path.TrimEndingDirectorySeparator(path);
        if (r.Length == 0 || !p.StartsWith(r, comparison))
        {
            return false;
        }

        if (p.Length == r.Length)
        {
            return true;
        }

        // r keeps its separator only when it is a file system root ("/", "C:\").
        if (!IsSeparator(r[^1]) && !IsSeparator(p[r.Length]))
        {
            return false;
        }

        foreach (var range in p.AsSpan(r.Length).SplitAny('/', Path.DirectorySeparatorChar))
        {
            var segment = p.AsSpan(r.Length)[range];
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSeparator(char c) => c == '/' || c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

    // CON, PRN, AUX, NUL, COM0-9, LPT0-9 and COM/LPT with a superscript 1, 2 or 3, before any extension and trailing
    // spaces, in any case: Windows opens the device for each of them in any folder. CONIN$ and CONOUT$ name the
    // console's buffers, which newer Windows also opens in any folder.
    private static bool IsDeviceName(string segment)
    {
        var name = segment.AsSpan();
        var dot = name.IndexOf('.');
        if (dot >= 0)
        {
            name = name[..dot];
        }

        name = name.TrimEnd(' ');
        if (name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) || name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (name.Length == 3)
        {
            return name.Equals("CON", StringComparison.OrdinalIgnoreCase)
                || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
                || name.Equals("NUL", StringComparison.OrdinalIgnoreCase);
        }

        return name.Length == 4
            && (name[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || name[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase))
            && (char.IsAsciiDigit(name[3]) || name[3] is '\u00B9' or '\u00B2' or '\u00B3');
    }
}
