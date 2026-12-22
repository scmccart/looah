namespace Looah;

/// <summary>
/// Lua 5.1's <c>string</c> table (§5.4), on the runtime's public API (host-ports R9), and the string metatable that makes
/// <c>s:upper()</c> work (add-string-library D9). Results and messages are PUC-Rio 5.1.5's; positions follow its
/// <c>posrelat</c>. Patterns are in <c>StringLibrary.Patterns.cs</c>, <c>format</c> in <c>StringLibrary.Format.cs</c>.
/// </summary>
internal sealed partial class StringLibrary : LuaLibrary
{
    public override string Name => "string";

    public override void Install(LuaEngine engine)
    {
        // One state per engine, captured by the functions that need scratch space (D4); nothing is static (engine R9).
        var state = new StringState(engine);
        var s = engine.CreateTable(0, 16);
        void Set(string name, LuaHostFunction body) => s[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("byte", Byte);
        Set("char", Char);
        Set("find", (ref LuaCallContext c) => Find(ref c, state));
        Set("format", (ref LuaCallContext c) => Format(ref c, state));
        Set("gmatch", (ref LuaCallContext c) => GMatch(ref c, state));
        s[engine.CreateString("gfind")] = s[engine.CreateString("gmatch")]; // one function, as in PUC-Rio 5.1.5
        Set("gsub", (ref LuaCallContext c) => GSub(ref c, state));
        Set("len", static (ref LuaCallContext c) => c.Return(c.CheckString(0).Length));
        Set("lower", static (ref LuaCallContext c) => MapCase(ref c, upper: false));
        Set("match", (ref LuaCallContext c) => Match(ref c, state));
        Set("rep", Rep);
        Set("reverse", Reverse);
        Set("sub", Sub);
        Set("upper", static (ref LuaCallContext c) => MapCase(ref c, upper: true));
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

        var count = (int)(last - first + 1);
        var slots = c.ReturnSlots(count);
        var bytes = s.AsSpan().Slice((int)first - 1, count);
        for (var i = 0; i < count; i++)
        {
            slots[i] = bytes[i];
        }

        return count;
    }

    private static int Char(ref LuaCallContext c)
    {
        var count = c.ArgumentCount;
        var builder = count <= 256 ? stackalloc byte[count] : new byte[count];
        for (var i = 0; i < count; i++)
        {
            var value = c.CheckInt(i);
            if ((uint)value > 255)
            {
                c.ArgumentError(i, "invalid value");
            }

            builder[i] = (byte)value;
        }

        return c.Return(c.Engine.CreateString(builder));
    }

    private static int Rep(ref LuaCallContext c)
    {
        var s = c.CheckString(0);
        var n = c.CheckInt(1);
        if (n <= 0 || s.Length == 0)
        {
            return c.Return(LuaString.Empty);
        }

        // D3: refused before anything is built.
        var total = (long)s.Length * n;
        if (total > c.Engine.Options.MaxStringLength)
        {
            throw new LuaException("string length overflow");
        }

        var length = (int)total;
        var bytes = length <= 256 ? stackalloc byte[length] : new byte[length];
        var source = s.AsSpan();
        if (source.Length == 1)
        {
            bytes.Fill(source[0]);
        }
        else
        {
            for (var at = 0; at < length; at += source.Length)
            {
                source.CopyTo(bytes[at..]);
            }
        }

        return c.Return(c.Engine.CreateString(bytes));
    }

    private static int Reverse(ref LuaCallContext c)
    {
        var s = c.CheckString(0);
        var bytes = s.Length <= 256 ? stackalloc byte[s.Length] : new byte[s.Length];
        s.AsSpan().CopyTo(bytes);
        bytes.Reverse();
        return c.Return(c.Engine.CreateString(bytes));
    }

    // D8: only ASCII letters change, as in the C locale.
    private static int MapCase(ref LuaCallContext c, bool upper)
    {
        var s = c.CheckString(0);
        var bytes = s.Length <= 256 ? stackalloc byte[s.Length] : new byte[s.Length];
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

        return c.Return(changed ? c.Engine.CreateString(bytes) : s);
    }
}
