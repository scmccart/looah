namespace Looah;

/// <summary>
/// The string library's scratch space for one engine (add-string-library D4). Calls nest (a <c>gsub</c> replacement
/// may call <c>gsub</c>), so the buffer works as a stack: each call writes above its caller's part through a
/// <see cref="StringBuilderScope"/>, and gives it back when done.
/// </summary>
internal sealed partial class StringState : ILuaMemoryHolder
{
    public StringState(LuaEngine engine)
    {
        Engine = engine;
        engine.AddMemoryHolder(this);
    }

    public void MeasureMemory(LuaMemoryMeter meter) => meter.AddBytes(Scratch.Length + ((long)Choices.Length * ChoiceSize));

    private const int InitialSize = 4096;
    private const int ShrinkAbove = 1 << 20;

    public LuaEngine Engine { get; }

    /// <summary>The scratch bytes. Index it afresh after anything that appends: growing replaces the array.</summary>
    public byte[] Scratch { get; private set; } = new byte[InitialSize];

    /// <summary>How much of <see cref="Scratch"/> the calls running now hold.</summary>
    public int Used { get; private set; }

    /// <summary>Starts a result above what the calls running now hold.</summary>
    public StringBuilderScope Begin() => new(this, Used);

    internal void Append(int start, ReadOnlySpan<byte> bytes)
    {
        var end = EnsureRoom(start, bytes.Length);
        bytes.CopyTo(Scratch.AsSpan(Used));
        Used = end;
    }

    internal Span<byte> Extend(int start, int count)
    {
        var at = Used;
        Used = EnsureRoom(start, count);
        return Scratch.AsSpan(at, count);
    }

    internal void Append(int start, byte b)
    {
        var end = EnsureRoom(start, 1);
        Scratch[Used] = b;
        Used = end;
    }

    // Room for count more bytes in one step, as far as the string limit allows, so a result whose size is known doesn't
    // grow by doubling; the limit is still checked as each byte is appended.
    internal void Reserve(int start, long count)
    {
        var end = Math.Min(Math.Min((long)Used + count, (long)start + Engine.Options.MaxStringLength), Array.MaxLength);
        if (end > Scratch.Length)
        {
            Engine.ChargeMemory(end);
            var grown = new byte[end];
            Scratch.AsSpan(0, Used).CopyTo(grown);
            Scratch = grown;
        }
    }

    // D3: the result is refused the moment it would pass the string limit, before the buffer grows past it.
    private int EnsureRoom(int start, int count)
    {
        var end = (long)Used + count;
        if (end - start > Engine.Options.MaxStringLength)
        {
            throw new LuaException("string length overflow");
        }

        if (end > Scratch.Length)
        {
            var size = Math.Max(end, Math.Min((long)Scratch.Length * 2, Array.MaxLength));
            Engine.ChargeMemory(size);
            var grown = new byte[size];
            Scratch.AsSpan(0, Used).CopyTo(grown);
            Scratch = grown;
        }

        return (int)end;
    }

    internal void Release(int start)
    {
        Used = start;

        // A large result doesn't pin its buffer for the engine's life (D4).
        if (start == 0 && Scratch.Length > ShrinkAbove)
        {
            Scratch = new byte[InitialSize];
        }
    }
}

/// <summary>One call's result in the scratch buffer. Dispose it, also on errors, to give the space back.</summary>
internal readonly ref struct StringBuilderScope(StringState state, int start)
{
    public int Length => state.Used - start;

    /// <summary>The bytes written so far. Valid until the next append, by this call or one it makes.</summary>
    public ReadOnlySpan<byte> Written => state.Scratch.AsSpan(start, Length);

    public void Append(ReadOnlySpan<byte> bytes) => state.Append(start, bytes);

    public void Append(byte b) => state.Append(start, b);

    /// <summary>Appends <paramref name="text"/> as UTF-8, with no copy of its own.</summary>
    public void Append(string text) => System.Text.Encoding.UTF8.GetBytes(text, Extend(System.Text.Encoding.UTF8.GetByteCount(text)));

    /// <summary>Adds <paramref name="count"/> bytes for the caller to fill. Valid until the next append.</summary>
    public Span<byte> Extend(int count) => state.Extend(start, count);

    /// <summary>Makes room for <paramref name="count"/> more bytes at once, up to the string limit; appends nothing.</summary>
    public void Reserve(long count) => state.Reserve(start, count);

    /// <summary>The result as a Lua string: from the cache up to 40 bytes, else one copy (D5).</summary>
    public LuaString ToLuaString() => state.Engine.CreateString(Written);

    public void Dispose() => state.Release(start);
}
