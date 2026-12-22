namespace Looah;

/// <summary>
/// Reading: 5.1's <c>g_read</c> and its formats. A line or a count that fits in the handle's buffer becomes a string
/// straight from it; longer ones are gathered in the engine's scratch buffer, capped by the string length limit, so a
/// huge count reads only what the file has (D9).
/// </summary>
internal sealed partial class IoLibrary
{
    // file:read(...) and io.read(...): a value per format until one fails, which gives nil and ends the reading.
    private static int Read(ref LuaCallContext c, IoState state, IoFile file, int first)
    {
        try
        {
            if (c.ArgumentCount <= first)
            {
                return file.Readable ? c.Return(ReadLine(state, file) is { } line ? line : LuaValue.Nil) : BadFile(ref c);
            }

            for (var i = first; i < c.ArgumentCount; i++)
            {
                var format = c[i];
                LuaValue result;
                if (format.IsNumber)
                {
                    // lua_tointeger, then size_t: negative counts, NaN and huge values all read to the end.
                    var n = format.AsNumber();
                    var count = unchecked((ulong)(n is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (long)n : long.MinValue));
                    if (!file.Readable)
                    {
                        return BadFile(ref c);
                    }

                    result = count == 0 ? (file.Peek() < 0 ? LuaValue.Nil : LuaString.Empty) : ReadCount(state, file, count, all: false);
                }
                else
                {
                    if (!format.TryGetString(out var text) || text.Length == 0 || text[0] != (byte)'*')
                    {
                        c.ArgumentError(i, "invalid option");
                    }

                    var kind = text.Length > 1 ? text[1] : 0;
                    if (kind is not ((byte)'n' or (byte)'l' or (byte)'a'))
                    {
                        c.ArgumentError(i, "invalid format");
                    }

                    if (!file.Readable && kind != (byte)'n')
                    {
                        return BadFile(ref c);
                    }

                    // glibc's fscanf fails on a file not open for reading without setting its error, so *n gives nil.
                    result = kind switch
                    {
                        (byte)'n' => file.Readable && ReadNumber(state, file, out var number) ? number : LuaValue.Nil,
                        (byte)'l' => ReadLine(state, file) is { } line ? line : LuaValue.Nil,
                        _ => ReadCount(state, file, ulong.MaxValue, all: true),
                    };
                }

                c.Push(result);
                if (result.IsNil)
                {
                    return i - first + 1;
                }
            }

            return c.ArgumentCount - first;
        }
        catch (IOException e)
        {
            return Fail(ref c, IoState.FromException(e));
        }
    }

    private static int BadFile(ref LuaCallContext c) => Fail(ref c, LuaIoResult.Failure(LuaIoResult.BadFile));

    /// <summary>A line without its newline, or null at the end of the file with nothing read.</summary>
    /// <remarks>
    /// Bytes are kept as they are, zero bytes included; PUC-Rio's <c>fgets</c> and <c>strlen</c> drop what follows a
    /// zero byte in each chunk, which 5.2 fixed.
    /// </remarks>
    private static LuaString? ReadLine(IoState state, IoFile file)
    {
        var length = 0;
        try
        {
            while (file.Fill())
            {
                var span = file.Buffered;
                var newline = span.IndexOf((byte)'\n');
                var take = newline < 0 ? span : span[..newline];
                if (newline >= 0 && length == 0)
                {
                    var line = state.Engine.CreateString(take);
                    file.Consume(newline + 1);
                    return line;
                }

                state.Grow((long)length + take.Length);
                take.CopyTo(state.Scratch.AsSpan(length));
                length += take.Length;
                file.Consume(newline < 0 ? span.Length : newline + 1);
                if (newline >= 0)
                {
                    break;
                }
            }

            // Length 0 here is the end of the file: an empty line returned inside the loop.
            return length == 0 ? null : state.Engine.CreateString(state.Scratch.AsSpan(0, length));
        }
        finally
        {
            if (length > 0)
            {
                state.ReleaseScratch();
            }
        }
    }

    /// <summary>
    /// Up to <paramref name="count"/> bytes: a string, or null if the file had none left (for <c>*a</c>,
    /// <paramref name="all"/>, the empty string instead).
    /// </summary>
    private static LuaValue ReadCount(IoState state, IoFile file, ulong count, bool all)
    {
        var length = 0;
        try
        {
            while (count > 0 && file.Fill())
            {
                var span = file.Buffered;
                var take = (int)Math.Min(count, (ulong)span.Length);
                if (length == 0 && (ulong)take == count)
                {
                    var whole = state.Engine.CreateString(span[..take]);
                    file.Consume(take);
                    return whole;
                }

                state.Grow((long)length + take);
                span[..take].CopyTo(state.Scratch.AsSpan(length));
                length += take;
                file.Consume(take);
                count -= (ulong)take;
            }

            return length > 0 ? state.Engine.CreateString(state.Scratch.AsSpan(0, length)) : all ? LuaString.Empty : LuaValue.Nil;
        }
        finally
        {
            if (length > 0)
            {
                state.ReleaseScratch();
            }
        }
    }

    /// <summary>
    /// <c>*n</c>: what glibc's <c>fscanf("%lf")</c> reads, converted as <c>tonumber</c> converts (D-049). It skips C white
    /// space and takes the longest prefix that can start a number: a sign, then <c>inf</c>, <c>infinity</c>,
    /// <c>nan</c>, <c>nan(chars)</c> in any case, or decimal or <c>0x</c> hex digits with an optional point and
    /// exponent. The byte that ends a numeral is left unread; inside <c>inf</c> and <c>nan</c> a byte that doesn't fit
    /// is taken and lost, as glibc does. What was taken before a failure stays taken (C's one byte of push-back).
    /// </summary>
    private static bool ReadNumber(IoState state, IoFile file, out double value)
    {
        value = 0;
        var scan = new NumberScan(state, file);
        try
        {
            while (scan.Peek() is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
            {
                file.Consume(1);
            }

            if (scan.Peek() is '+' or '-')
            {
                scan.Take();
            }

            var c = scan.Peek() | 0x20;
            if (c == 'i')
            {
                scan.Take();
                if (!scan.Expect("nf"))
                {
                    return false;
                }

                if ((scan.Peek() | 0x20) == 'i')
                {
                    scan.Take();
                    if (!scan.Expect("nity"))
                    {
                        return false;
                    }
                }

                return scan.Convert(out value);
            }

            if (c == 'n')
            {
                scan.Take();
                if (!scan.Expect("an"))
                {
                    return false;
                }

                if (scan.Peek() == '(')
                {
                    scan.Take();
                    while (scan.Peek() is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_')
                    {
                        scan.Take();
                    }

                    if (scan.Peek() != ')')
                    {
                        scan.Lose();
                        return false;
                    }

                    scan.Take();
                }

                return scan.Convert(out value);
            }

            var hex = false;
            var digits = 0;
            if (scan.Peek() == '0')
            {
                scan.Take();
                digits = 1;
                if ((scan.Peek() | 0x20) == 'x')
                {
                    scan.Take();
                    hex = true;
                    digits = 0;
                }
            }

            digits += scan.TakeDigits(hex);
            if (scan.Peek() == '.')
            {
                scan.Take();
                digits += scan.TakeDigits(hex);
            }

            if (digits == 0)
            {
                return false;
            }

            if ((scan.Peek() | 0x20) == (hex ? 'p' : 'e'))
            {
                scan.Take();
                if (scan.Peek() is '+' or '-')
                {
                    scan.Take();
                }

                if (scan.TakeDigits(hex: false) == 0)
                {
                    return false;
                }
            }

            return scan.Convert(out value);
        }
        finally
        {
            scan.Release();
        }
    }

    // The bytes *n has taken, gathered in the scratch buffer.
    private ref struct NumberScan(IoState state, IoFile file)
    {
        private int _length;

        public readonly int Peek() => file.Peek();

        public void Take()
        {
            state.Grow(_length + 1L);
            state.Scratch[_length++] = (byte)file.Peek();
            file.Consume(1);
        }

        // A byte that ends inf or nan wrongly: read, and not given back.
        public readonly void Lose()
        {
            if (file.Peek() >= 0)
            {
                file.Consume(1);
            }
        }

        public bool Expect(string rest)
        {
            foreach (var expected in rest)
            {
                var c = file.Peek();
                if (c < 0)
                {
                    return false;
                }

                if ((c | 0x20) != expected)
                {
                    file.Consume(1);
                    return false;
                }

                Take();
            }

            return true;
        }

        public int TakeDigits(bool hex)
        {
            var count = 0;
            while (Peek() is var c && (c is >= '0' and <= '9' || (hex && (c | 0x20) is >= 'a' and <= 'f')))
            {
                Take();
                count++;
            }

            return count;
        }

        public readonly bool Convert(out double value) =>
            state.Engine.CreateString(state.Scratch.AsSpan(0, _length)).TryParseNumber(out value);

        public readonly void Release()
        {
            if (_length > 0)
            {
                state.ReleaseScratch();
            }
        }
    }
}
