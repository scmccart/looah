namespace Looah;

/// <summary>
/// Reading: 5.1's <c>g_read</c> and its formats. A line or a count that fits in the handle's buffer becomes a string
/// straight from it; longer ones are gathered in the engine's scratch buffer, capped by the string length limit, so a
/// huge count reads only what the file has (D9).
/// </summary>
internal sealed partial class IoLibrary
{
    // file:read(...) and io.read(...): a value per format until one fails, which gives nil and ends the reading.
    private static int Read(ref LuaCallContext c, IoState state, IoFile file, int first) =>
        Read(ref c, state, file, c.Arguments[Math.Min(first, c.ArgumentCount)..], first);

    // The reading of formats, from read's arguments or those a lines iterator keeps; the format at k is argument
    // number + k in messages. The formats are LuaJIT 2.1's (add-luajit-extensions D4): the '*' is optional, only the
    // first letter counts, and "L" keeps the line's newline. A failure to read is nil, the message and the code, or
    // with raise (a lines iterator) an error.
    private static int Read(ref LuaCallContext c, IoState state, IoFile file, ReadOnlySpan<LuaValue> formats, int number, bool raise = false)
    {
        try
        {
            if (formats.IsEmpty)
            {
                return file.Readable ? c.Return(ReadLine(state, file, keepNewline: false) is { } line ? line : LuaValue.Nil) : BadFile(ref c);
            }

            for (var i = 0; i < formats.Length; i++)
            {
                var format = formats[i];
                LuaValue result;
                if (format.TryGetNumber(out var size))
                {
                    // lua_tointeger, then size_t: negative counts, NaN and huge values all read to the end.
                    var count = unchecked((ulong)(size is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (long)size : long.MinValue));
                    if (!file.Readable)
                    {
                        return BadFile(ref c);
                    }

                    result = count == 0 ? (file.Peek() < 0 ? LuaValue.Nil : LuaString.Empty) : ReadCount(state, file, count, all: false);
                }
                else
                {
                    if (!format.TryGetString(out var text))
                    {
                        c.ArgumentError(number + i, "invalid option");
                    }

                    var at = text.Length > 0 && text[0] == (byte)'*' ? 1 : 0;
                    var kind = text.Length > at ? text[at] : 0;
                    if (kind is not ((byte)'n' or (byte)'l' or (byte)'L' or (byte)'a'))
                    {
                        c.ArgumentError(number + i, "invalid format");
                    }

                    if (!file.Readable && kind != (byte)'n')
                    {
                        return BadFile(ref c);
                    }

                    // glibc's fscanf fails on a file not open for reading without setting its error, so *n gives nil.
                    result = kind switch
                    {
                        (byte)'n' => file.Readable && ReadNumber(state, file, out var value) ? value : LuaValue.Nil,
                        (byte)'l' or (byte)'L' => ReadLine(state, file, keepNewline: kind == (byte)'L') is { } line ? line : LuaValue.Nil,
                        _ => ReadCount(state, file, ulong.MaxValue, all: true),
                    };
                }

                c.Push(result);
                if (result.IsNil)
                {
                    return i + 1;
                }
            }

            return formats.Length;
        }
        catch (IOException e) when (raise)
        {
            c.Error(LuaIoResult.FromException(e).Message!);
            return 0;
        }
        catch (IOException e)
        {
            return Fail(ref c, LuaIoResult.FromException(e));
        }
    }

    private static int BadFile(ref LuaCallContext c) => Fail(ref c, LuaIoResult.Failure(LuaIoResult.BadFile));

    /// <summary>
    /// A line without its newline (or with it, <paramref name="keepNewline"/>, LuaJIT 2.1's <c>"L"</c>), or null at the
    /// end of the file with nothing read.
    /// </summary>
    /// <remarks>
    /// Bytes are kept as they are, zero bytes included; PUC-Rio's <c>fgets</c> and <c>strlen</c> drop what follows a
    /// zero byte in each chunk, which 5.2 fixed.
    /// </remarks>
    private static LuaString? ReadLine(IoState state, IoFile file, bool keepNewline)
    {
        using var gathered = state.Text.Begin();
        while (file.Fill())
        {
            var span = file.Buffered;
            var newline = span.IndexOf((byte)'\n');
            var take = newline < 0 ? span : span[..(keepNewline ? newline + 1 : newline)];
            if (newline >= 0 && gathered.Length == 0)
            {
                var line = state.Engine.CreateString(take);
                file.Consume(newline + 1);
                return line;
            }

            gathered.Append(take);
            file.Consume(newline < 0 ? span.Length : newline + 1);
            if (newline >= 0)
            {
                break;
            }
        }

        // Length 0 here is the end of the file: an empty line returned inside the loop.
        return gathered.Length == 0 ? null : gathered.ToLuaString();
    }

    /// <summary>
    /// Up to <paramref name="count"/> bytes: a string, or null if the file had none left (for <c>*a</c>,
    /// <paramref name="all"/>, the empty string instead).
    /// </summary>
    private static LuaValue ReadCount(IoState state, IoFile file, ulong count, bool all)
    {
        using var gathered = state.Text.Begin();
        if (all && file.CanSeek)
        {
            // The rest of a file whose length is known goes into one buffer of that size, not one that doubles to it;
            // a file that grows meanwhile still reads to its end.
            var remaining = file.Length - file.Position;
            if (remaining > 0)
            {
                gathered.Reserve(remaining);
            }
        }

        while (count > 0 && file.Fill())
        {
            var span = file.Buffered;
            var take = (int)Math.Min(count, (ulong)span.Length);
            if (gathered.Length == 0 && (ulong)take == count)
            {
                var whole = state.Engine.CreateString(span[..take]);
                file.Consume(take);
                return whole;
            }

            gathered.Append(span[..take]);
            file.Consume(take);
            count -= (ulong)take;
        }

        return gathered.Length > 0 ? gathered.ToLuaString() : all ? LuaString.Empty : LuaValue.Nil;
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
        using (var scan = new NumberScan(state.Text.Begin(), file))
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
    }

    // The bytes *n has taken, gathered in the scratch buffer, which Dispose gives back.
    private readonly ref struct NumberScan(StringBuilderScope taken, IoFile file)
    {
        private readonly StringBuilderScope _taken = taken;

        public int Peek() => file.Peek();

        public void Take()
        {
            _taken.Append((byte)file.Peek());
            file.Consume(1);
        }

        // A byte that ends inf or nan wrongly: read, and not given back.
        public void Lose()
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

        public bool Convert(out double value) => LuaEngine.TryParseNumber(_taken.Written, out value);

        public void Dispose() => _taken.Dispose();
    }
}
