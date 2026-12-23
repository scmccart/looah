namespace Looah.Frontend;

/// <summary>
/// A bound on what compiling one chunk allocates: the caller gives a limit in bytes, and source that would pass it is
/// refused with "not enough memory". The tree and the code are estimated from the tokens, the buffers are counted.
/// </summary>
internal sealed class CompileMeter
{
    /// <summary>
    /// The most bytes one token costs in the tree and the code being generated. The memory spike (D-080) measured 26 to
    /// 148, the most for calls such as <c>x''</c>.
    /// </summary>
    public const long TokenWeight = 160;

    /// <summary>The most <see cref="Held"/> may reach. A reader of pieces may change it between them.</summary>
    public long Limit { get; set; } = long.MaxValue;

    /// <summary>An estimate, from above, of what compiling holds now, in bytes. It never falls.</summary>
    public long Held { get; private set; }

    /// <summary>Counts <paramref name="bytes"/>; false if that passes the limit.</summary>
    public bool TryHold(long bytes)
    {
        Held += bytes;
        return Held <= Limit;
    }
}
