namespace Looah;

/// <summary>
/// Lua 5.1's <c>string</c> table (§5.4), on the runtime's public API (host-ports R9), and the string metatable that makes
/// <c>s:upper()</c> work (add-string-library D9). Results and messages are PUC-Rio 5.1.5's; positions follow its
/// <c>posrelat</c>. Patterns are in <c>StringLibrary.Patterns.cs</c>, <c>format</c> in <c>StringLibrary.Format.cs</c>.
/// </summary>
internal sealed partial class StringLibrary : LuaLibrary
{
    // PUC-Rio's LUAI_MAXCSTACK: the most slots one C function's arguments and results may take.
    private const int CStackSlots = 8000;

    public override string Name => "string";

    public override void Install(LuaEngine engine)
    {
        // One state per engine, captured by the functions that need scratch space (D4); nothing is static (engine R9).
        var state = new StringState(engine);
        var s = engine.CreateTable(0, 16);
        void Set(string name, LuaHostFunction body) => s[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("byte", Byte);
        Set("char", (ref LuaCallContext c) => Char(ref c, state));
        Set("find", (ref LuaCallContext c) => Find(ref c, state));
        Set("format", (ref LuaCallContext c) => Format(ref c, state));
        Set("gmatch", (ref LuaCallContext c) => GMatch(ref c, state));
        s[engine.CreateString("gfind")] = s[engine.CreateString("gmatch")]; // one function, as in PUC-Rio 5.1.5
        Set("gsub", (ref LuaCallContext c) => GSub(ref c, state));
        Set("len", static (ref LuaCallContext c) => c.Return(c.CheckString(0).Length));
        Set("lower", (ref LuaCallContext c) => MapCase(ref c, state, upper: false));
        Set("match", (ref LuaCallContext c) => Match(ref c, state));
        Set("rep", (ref LuaCallContext c) => Rep(ref c, state));
        Set("reverse", (ref LuaCallContext c) => Reverse(ref c, state));
        Set("sub", Sub);
        Set("upper", (ref LuaCallContext c) => MapCase(ref c, state, upper: true));
        engine.Globals[engine.CreateString("string")] = s;

        // D9: every string indexes the table just installed. Opening the library again replaces both.
        var meta = engine.CreateTable(0, 1);
        meta[engine.CreateString("__index")] = s;
        engine.SetTypeMetatable(LuaType.String, meta);
    }

    // lstrlib's posrelat: a negative position counts from the end; one still before the start is 0.
    internal static long Relative(long position, int length)
    {
        if (position < 0)
        {
            position += length + 1;
        }

        return position >= 0 ? position : 0;
    }

    private static int Sub(ref LuaCallContext c)
    {
        var s = c.CheckString(0);
        var start = Relative(c.CheckInteger(1), s.Length);
        var end = Relative(c[2].IsNil ? -1 : c.CheckInteger(2), s.Length);
        start = Math.Max(start, 1);
        end = Math.Min(end, s.Length);
        if (start > end)
        {
            return c.Return(LuaString.Empty);
        }

        // The whole string is the receiver itself (D5).
        return start == 1 && end == s.Length
            ? c.Return(s)
            : c.Return(c.Engine.CreateString(s.AsSpan()[(int)(start - 1)..(int)end]));
    }

    private static int Byte(ref LuaCallContext c)
    {
        var s = c.CheckString(0);
        var first = Relative(c[1].IsNil ? 1 : c.CheckInteger(1), s.Length);
        var last = Relative(c[2].IsNil ? first : c.CheckInteger(2), s.Length);
        first = Math.Max(first, 1);
        last = Math.Min(last, s.Length);
        if (first > last)
        {
            return 0;
        }

        // luaL_checkstack against LUAI_MAXCSTACK: the function's arguments and results share 8000 slots. The message
        // has no position, as luaL_error's from a C function hasn't.
        var count = (int)(last - first + 1);
        if (count > CStackSlots - c.ArgumentCount)
        {
            throw new LuaException("stack overflow (string slice too long)");
        }

        var slots = c.ReturnSlots(count);
        var bytes = s.AsSpan().Slice((int)first - 1, count);
        for (var i = 0; i < count; i++)
        {
            slots[i] = bytes[i];
        }

        return count;
    }

    // The functions below build their result in the scratch buffer (D4), so it is copied once, into the string (D5).
    private static int Char(ref LuaCallContext c, StringState state)
    {
        using var result = state.Begin();
        for (var i = 0; i < c.ArgumentCount; i++)
        {
            var value = c.CheckInt(i);
            if ((uint)value > 255)
            {
                c.ArgumentError(i, "invalid value");
            }

            result.Append((byte)value);
        }

        return c.Return(result.ToLuaString());
    }

    private static int Rep(ref LuaCallContext c, StringState state)
    {
        var s = c.CheckString(0);
        var n = c.CheckInt(1);
        // LuaJIT 2.1's separator (add-luajit-extensions D4), between the copies.
        var sep = c[2].IsNil ? LuaString.Empty : c.CheckString(2);
        if (n <= 0 || (s.Length == 0 && (sep.Length == 0 || n == 1)))
        {
            return c.Return(LuaString.Empty);
        }

        // D3: refused before anything is built, the separators counted.
        var total = ((long)s.Length * n) + ((long)sep.Length * (n - 1));
        if (total > c.Engine.Options.MaxStringLength)
        {
            throw new LuaException("string length overflow");
        }

        // The source once, then the filled part doubled: log n copies.
        using var result = state.Begin();
        var bytes = result.Extend((int)total);
        var source = s.AsSpan();
        source.CopyTo(bytes);
        if (sep.Length > 0)
        {
            // bytes[..filled] holds k copies joined. What is left is a whole number of "sep s", so a separator always
            // fits, and the copies after it are k, or what is left if fewer: a prefix of the copies already there.
            for (var filled = source.Length; filled < bytes.Length;)
            {
                sep.AsSpan().CopyTo(bytes[filled..]);
                var take = Math.Min(filled, bytes.Length - filled - sep.Length);
                bytes[..take].CopyTo(bytes[(filled + sep.Length)..]);
                filled += sep.Length + take;
            }

            return c.Return(result.ToLuaString());
        }

        for (var filled = source.Length; filled < bytes.Length; filled *= 2)
        {
            bytes[..Math.Min(filled, bytes.Length - filled)].CopyTo(bytes[filled..]);
        }

        return c.Return(result.ToLuaString());
    }

    private static int Reverse(ref LuaCallContext c, StringState state)
    {
        var s = c.CheckString(0);
        using var result = state.Begin();
        var bytes = result.Extend(s.Length);
        s.AsSpan().CopyTo(bytes);
        bytes.Reverse();
        return c.Return(result.ToLuaString());
    }

    // D8: only ASCII letters change, as in the C locale.
    private static int MapCase(ref LuaCallContext c, StringState state, bool upper)
    {
        var s = c.CheckString(0);
        using var result = state.Begin();
        var bytes = result.Extend(s.Length);
        var source = s.AsSpan();
        var changed = false;
        for (var i = 0; i < source.Length; i++)
        {
            var b = source[i];
            var mapped = upper
                ? b is >= (byte)'a' and <= (byte)'z' ? (byte)(b - 32) : b
                : b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
            changed |= mapped != b;
            bytes[i] = mapped;
        }

        return c.Return(changed ? result.ToLuaString() : s);
    }
}
