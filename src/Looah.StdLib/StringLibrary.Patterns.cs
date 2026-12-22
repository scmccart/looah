using System.Buffers;
using System.Runtime.CompilerServices;

namespace Looah;

// Patterns (§5.4.1): find, match, gmatch (and gfind) and gsub, on one matcher (add-string-library D1, D2, D6).
// Arguments are checked in the order PUC-Rio 5.1.5's lstrlib checks them, so the first bad one is the one reported.
internal sealed partial class StringLibrary
{
    // str_find_aux's SPECIALS: a pattern without any of them is searched for as plain text.
    private static readonly SearchValues<byte> Specials = SearchValues.Create("^$*+?.([%-"u8);

    private static int Find(ref LuaCallContext c, StringState state) => FindOrMatch(ref c, state, find: true);

    private static int Match(ref LuaCallContext c, StringState state) => FindOrMatch(ref c, state, find: false);

    private static int FindOrMatch(ref LuaCallContext c, StringState state, bool find)
    {
        var subject = c.CheckString(0);
        var pattern = c.CheckString(1);
        var src = subject.AsSpan();
        var pat = pattern.AsSpan();
        var init = Relative(c[2].IsNil ? 1 : c.CheckInteger(2), src.Length) - 1;
        init = Math.Clamp(init, 0, src.Length);

        // As in 5.1, the special characters are looked for only up to a zero byte, but a plain search uses it all.
        var body = PatternMatcher.Body(pat);
        if (find && (c[3].IsTruthy || !body.ContainsAny(Specials)))
        {
            var at = src[(int)init..].IndexOf(pat);
            return at < 0 ? c.Return(LuaValue.Nil) : c.Return(init + at + 1, init + at + pat.Length);
        }

        var anchor = body.Length > 0 && body[0] == '^';
        if (anchor)
        {
            body = body[1..];
        }

        var m = new PatternMatcher(c, state, src, body);
        var s = (int)init;
        do
        {
            var e = m.Match(s);
            if (e >= 0)
            {
                if (!find)
                {
                    return m.ReturnCaptures(ref c, s, e, whole: true);
                }

                var count = m.CaptureCount(whole: false);
                var slots = c.ReturnSlots(2 + count);
                slots[0] = s + 1;
                slots[1] = e;
                for (var i = 0; i < count; i++)
                {
                    slots[2 + i] = m.Capture(i, s, e);
                }

                return 2 + count;
            }
        }
        while (s++ < src.Length && !anchor);

        return c.Return(LuaValue.Nil);
    }

    // gmatch and its 5.0 name gfind. The iterator carries the subject, the pattern and where to go on (D11 allows
    // its allocation). 5.1.5's gmatch has no anchor: a '^' is an ordinary character.
    private static int GMatch(ref LuaCallContext c, StringState state)
    {
        var subject = c.CheckString(0);
        var pattern = c.CheckString(1);
        var position = 0;
        return c.Return(c.Engine.CreateFunction("gmatch", (ref LuaCallContext ic) =>
        {
            var src = subject.AsSpan();
            var m = new PatternMatcher(ic, state, src, PatternMatcher.Body(pattern.AsSpan()));
            for (var s = position; s <= src.Length; s++)
            {
                var e = m.Match(s);
                if (e >= 0)
                {
                    // An empty match moves on by one, so the next call can't find it again.
                    position = e == s ? e + 1 : e;
                    return m.ReturnCaptures(ref ic, s, e, whole: true);
                }
            }

            return 0;
        }));
    }

    private static int GSub(ref LuaCallContext c, StringState state)
    {
        var subject = c.CheckString(0);
        var pattern = c.CheckString(1);
        var replacement = c[2];
        var max = c.OptionalInt(3, subject.Length + 1);
        if (!(replacement.IsNumber || replacement.IsString || replacement.IsFunction || replacement.IsTable))
        {
            c.ArgumentError(2, "string/function/table expected");
        }

        // A number replacement is its text, as lua_tolstring gives it.
        var text = replacement.IsNumber || replacement.IsString ? c.Engine.ToText(replacement) : null;
        var src = subject.AsSpan();
        var body = PatternMatcher.Body(pattern.AsSpan());
        var anchor = body.Length > 0 && body[0] == '^';
        if (anchor)
        {
            body = body[1..];
        }

        var m = new PatternMatcher(c, state, src, body);
        using var b = state.Begin();
        var s = 0;
        var n = 0;
        while (n < max)
        {
            var e = m.Match(s);
            if (e >= 0)
            {
                n++;
                if (text is not null)
                {
                    AppendReplacement(b, ref m, text.AsSpan(), s, e);
                }
                else
                {
                    AppendValue(ref c, b, ref m, state, replacement, s, e);
                }
            }

            if (e > s)
            {
                s = e;
            }
            else if (s < src.Length)
            {
                b.Append(src[s++]);
            }
            else
            {
                break;
            }

            if (anchor)
            {
                break;
            }
        }

        if (n == 0)
        {
            return c.Return(subject, 0);
        }

        b.Append(src[s..]);
        return c.Return(b.ToLuaString(), n);
    }

    // add_s: the replacement text, with %0-%9 for the match and its captures, and % before anything else standing
    // for that character. A '%' at the very end adds a zero byte, as PUC-Rio reads the string's terminator there.
    private static void AppendReplacement(StringBuilderScope b, ref PatternMatcher m, ReadOnlySpan<byte> text, int s, int e)
    {
        while (true)
        {
            var escape = text.IndexOf((byte)'%');
            if (escape < 0)
            {
                b.Append(text);
                return;
            }

            b.Append(text[..escape]);
            var next = escape + 1 < text.Length ? text[escape + 1] : (byte)0;
            if (next is >= (byte)'1' and <= (byte)'9')
            {
                AppendText(b, m.Capture(next - '1', s, e), m);
            }
            else if (next == '0')
            {
                b.Append(m.Subject[s..e]);
            }
            else
            {
                b.Append(next);
            }

            if (escape + 2 >= text.Length)
            {
                return;
            }

            text = text[(escape + 2)..];
        }
    }

    // add_value for a table or function: its result replaces the match, which false or nil keeps.
    private static void AppendValue(ref LuaCallContext c, StringBuilderScope b, ref PatternMatcher m, StringState state, LuaValue replacement, int s, int e)
    {
        LuaValue value;
        if (replacement.TryGetTable(out var table))
        {
            value = Index(ref c, state, table, m.Capture(0, s, e));
        }
        else
        {
            var arguments = default(Arguments);
            var count = m.CaptureCount(whole: true);
            for (var i = 0; i < count; i++)
            {
                arguments[i] = m.Capture(i, s, e);
            }

            // A nested call (D6): a yield inside it is refused by the runtime.
            value = default;
            c.Call(replacement, ((Span<LuaValue>)arguments)[..count], new Span<LuaValue>(ref value));
        }

        if (value.IsFalsy)
        {
            b.Append(m.Subject[s..e]);
        }
        else if (value.IsString || value.IsNumber)
        {
            AppendText(b, value, m);
        }
        else
        {
            c.Error($"invalid replacement value (a {value.TypeName})");
        }
    }

    private static void AppendText(StringBuilderScope b, LuaValue value, in PatternMatcher m) =>
        b.Append(value.TryGetString(out var s) ? s.AsSpan() : m.Engine.ToText(value).AsSpan());

    // lua_gettable: the table's own value, else its __index, followed as the interpreter follows it.
    // The runtime has no public indexing operation with metamethods, so this repeats its rules (see the report).
    private static LuaValue Index(ref LuaCallContext c, StringState state, LuaTable table, LuaValue key)
    {
        LuaValue current = table;
        for (var loop = 0; loop < 100; loop++)
        {
            LuaValue handler;
            if (current.TryGetTable(out var t))
            {
                var value = t.RawGet(key);
                if (!value.IsNil)
                {
                    return value;
                }

                handler = c.Engine.GetMetatable(current)?.RawGet(state.IndexKey) ?? default;
                if (handler.IsNil)
                {
                    return value;
                }
            }
            else
            {
                handler = c.Engine.GetMetatable(current)?.RawGet(state.IndexKey) ?? default;
                if (handler.IsNil)
                {
                    c.Error($"attempt to index a {current.TypeName} value");
                }
            }

            if (handler.IsFunction)
            {
                var result = default(LuaValue);
                Span<LuaValue> arguments = [current, key];
                c.Call(handler, arguments, new Span<LuaValue>(ref result));
                return result;
            }

            current = handler;
        }

        c.Error("loop in gettable");
        return default;
    }

    [InlineArray(PatternMatcher.MaxCaptures)]
    private struct Arguments
    {
        private LuaValue _element;
    }
}
