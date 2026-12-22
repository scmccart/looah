namespace Looah;

/// <summary>What the <c>io</c> library is given besides its file system (add-host-libraries D4).</summary>
public sealed class LuaIoOptions
{
    /// <summary>What <c>io.stdin</c> reads; without one it reads as an empty file. The host owns the stream.</summary>
    public Stream? Input { get; init; }

    /// <summary>Where <c>io.stderr</c> writes; without one its text is discarded.</summary>
    public ILuaOutput? ErrorOutput { get; init; }

    /// <summary>The most files a script may have open at once, standard files aside; 64 by default.</summary>
    public int MaxOpenFiles { get; init; } = 64;

    /// <summary>
    /// The most bytes an engine may write through <c>io</c> to its file system, or <see langword="null"/> for no
    /// limit; past it, a write fails with "No space left on device" (28). Standard output and error don't count.
    /// </summary>
    public long? MaxBytesWritten { get; init; }

    /// <exception cref="ArgumentOutOfRangeException">A limit is negative, or no file may be open.</exception>
    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxOpenFiles);
        if (MaxBytesWritten is { } quota)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(quota);
        }
    }
}
