namespace Looah.Frontend;

/// <summary>
/// A bound on what compiling one chunk allocates, counted by its tokens: the caller gives a limit in bytes, and source
/// that would pass it is refused with "not enough memory".
/// </summary>
internal sealed class CompileMeter
{
    /// <summary>The most bytes one token costs in the tree and the code being generated (measured by the memory spike).</summary>
    public const long TokenWeight = 160;

    /// <summary>The most <see cref="Weight"/> may reach.</summary>
    public long Limit { get; set; } = long.MaxValue;

    /// <summary>An estimate, from above, of the bytes the tokens read so far cost.</summary>
    public long Weight { get; set; }
}
