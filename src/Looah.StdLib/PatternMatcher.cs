using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// Lua 5.1's pattern matcher (§5.4.1) over bytes, for one call of <c>find</c>, <c>match</c>, <c>gsub</c> or one step of
/// a <c>gmatch</c> iterator (add-string-library D1, D2). Where PUC-Rio recurses in C for <c>?</c>, <c>*</c>, <c>+</c>,
/// <c>-</c> and captures, this pushes an entry on the engine's backtrack stack and loops, so no pattern grows the .NET
/// stack. Every item tried at a subject position is a step; past the engine's budget, or past the stack's cap, the
/// call fails with "pattern too complex".
/// </summary>
/// <remarks>
/// As in PUC-Rio 5.1, the pattern ends at its first zero byte, and malformed parts are errors only when matching
/// reaches them. A <c>^</c> is an ordinary character here: callers strip an anchor first.
/// </remarks>
internal ref struct PatternMatcher
{
    /// <summary>LUA_MAXCAPTURES.</summary>
    public const int MaxCaptures = 32;

    private const int Unfinished = -1;
    private const int Position = -2;

    private readonly LuaCallContext _c;
    private readonly StringState _state;
    private readonly ReadOnlySpan<byte> _src;
    private readonly ReadOnlySpan<byte> _pat;
    private long _steps;
    private Choice[] _choices;
    private int _top;
    private Int32s _start;
    private Int32s _length;

    /// <param name="c">The call, for errors positioned as luaL_error positions them.</param>
    /// <param name="state">The engine's string state, which owns the backtrack stack.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="pattern">The pattern without its anchor, already cut at its first zero byte (<see cref="Body"/>).</param>
    public PatternMatcher(LuaCallContext c, StringState state, ReadOnlySpan<byte> subject, ReadOnlySpan<byte> pattern)
    {
        _c = c;
        _state = state;
        _src = subject;
        _pat = pattern;
        _steps = state.Engine.Options.MaxPatternSteps;
        _choices = state.Choices;
        _literal = LiteralStart(pattern);
    }

    // The byte every match must start with, when the pattern begins with a plain character that must occur
    // (not followed by '?', '*' or '-'); else -1.
    private readonly int _literal;

    private static int LiteralStart(ReadOnlySpan<byte> pattern)
    {
        if (pattern.IsEmpty || "^$*+?.([%-"u8.Contains(pattern[0]))
        {
            return -1;
        }

        return pattern.Length > 1 && pattern[1] is (byte)'?' or (byte)'*' or (byte)'-' ? -1 : pattern[0];
    }

    /// <summary>
    /// The first position from <paramref name="s"/> where a match can start. A pattern that starts with a literal byte
    /// skips ahead to it; each position skipped is charged the one step trying it would have cost, so the budget is
    /// spent as without the skip.
    /// </summary>
    public int Skip(int s)
    {
        if (_literal < 0 || s >= _src.Length)
        {
            return s;
        }

        var at = _src[s..].IndexOf((byte)_literal);
        var next = at < 0 ? _src.Length : s + at;
        _steps -= next - s;
        if (_steps < 0)
        {
            Fail("pattern too complex");
        }

        return next;
    }

    /// <summary>The subject.</summary>
    public readonly ReadOnlySpan<byte> Subject => _src;

    /// <summary>The engine.</summary>
    public readonly LuaEngine Engine => _state.Engine;

    /// <summary>The number of captures opened by the last match.</summary>
    public int Level { get; private set; }

    /// <summary>The part of <paramref name="pattern"/> the matcher reads: up to its first zero byte, as in 5.1.</summary>
    public static ReadOnlySpan<byte> Body(ReadOnlySpan<byte> pattern)
    {
        var zero = pattern.IndexOf((byte)0);
        return zero < 0 ? pattern : pattern[..zero];
    }

    /// <summary>
    /// Matches the whole pattern at subject position <paramref name="s"/>: the end of the match, or -1. Captures are
    /// those of the match until the next call.
    /// </summary>
    public int Match(int s)
    {
        Level = 0;
        _top = 0;
        _choices = _state.Choices;
        var result = Run(s);
        if (_choices.Length > StringState.MaxChoices / 4)
        {
            _state.ShrinkChoices();
        }

        return result;
    }

    // The matcher proper: the cases of PUC-Rio's match, as a loop over (s, p) with backtracking through _choices.
    private int Run(int s)
    {
        var src = _src;
        var pat = _pat;
        var p = 0;
        while (true)
        {
            if (--_steps < 0)
            {
                Fail("pattern too complex");
            }

            if (p >= pat.Length)
            {
                return s;
            }

            int ep;
            switch (pat[p])
            {
                case (byte)'(':
                {
                    if (Level >= MaxCaptures)
                    {
                        Fail("too many captures");
                    }

                    var position = p + 1 < pat.Length && pat[p + 1] == ')';
                    _start[Level] = s;
                    _length[Level] = position ? Position : Unfinished;
                    if (_top > 0)
                    {
                        Push(ChoiceKind.UndoOpen, Level, 0, 0, 0);
                    }

                    Level++;
                    p += position ? 2 : 1;
                    continue;
                }

                case (byte)')':
                {
                    var l = CaptureToClose();
                    _length[l] = s - _start[l];
                    if (_top > 0)
                    {
                        Push(ChoiceKind.UndoClose, l, 0, 0, 0);
                    }

                    p++;
                    continue;
                }

                case (byte)'$' when p + 1 == pat.Length:
                    if (s == src.Length)
                    {
                        return s;
                    }

                    goto Backtrack;

                case (byte)'%' when p + 1 < pat.Length && pat[p + 1] == 'b':
                    s = MatchBalance(s, p + 2);
                    if (s < 0)
                    {
                        goto Backtrack;
                    }

                    p += 4;
                    continue;

                case (byte)'%' when p + 1 < pat.Length && pat[p + 1] == 'f':
                {
                    p += 2;
                    if (p >= pat.Length || pat[p] != '[')
                    {
                        Fail("missing '[' after '%f' in pattern");
                    }

                    ep = ClassEnd(p);
                    ChargeSet(p, ep);
                    var previous = s == 0 ? (byte)0 : src[s - 1];
                    var current = s < src.Length ? src[s] : (byte)0;
                    if (MatchBracketClass(previous, p, ep - 1) || !MatchBracketClass(current, p, ep - 1))
                    {
                        goto Backtrack;
                    }

                    p = ep;
                    continue;
                }

                case (byte)'%' when p + 1 < pat.Length && (uint)(pat[p + 1] - '0') <= 9:
                    s = MatchCapture(s, pat[p + 1]);
                    if (s < 0)
                    {
                        goto Backtrack;
                    }

                    p += 2;
                    continue;
            }

            // A single-character item, maybe with a quantifier. Finding a set's end and testing it scans the set, so
            // a set costs its length: a long set can't make a step take unbounded time.
            ep = ClassEnd(p);
            ChargeSet(p, ep);
            var m = s < src.Length && SingleMatch(src[s], p, ep);
            switch (ep < pat.Length ? pat[ep] : (byte)0)
            {
                case (byte)'?':
                    if (m)
                    {
                        Push(ChoiceKind.Optional, s, 0, ep + 1, 0);
                        s++;
                    }

                    p = ep + 1;
                    continue;

                case (byte)'+':
                    if (!m)
                    {
                        goto Backtrack;
                    }

                    s = Greedy(s + 1, p, ep);
                    p = ep + 1;
                    continue;

                case (byte)'*':
                    s = Greedy(s, p, ep);
                    p = ep + 1;
                    continue;

                case (byte)'-':
                    Push(ChoiceKind.Lazy, s, p, ep, 0);
                    p = ep + 1;
                    continue;

                default:
                    if (!m)
                    {
                        goto Backtrack;
                    }

                    s++;
                    p = ep;
                    continue;
            }

        Backtrack:
            // Undo capture changes back to the newest choice point, then take its next alternative.
            while (true)
            {
                if (_top == 0)
                {
                    return -1;
                }

                ref var e = ref _choices[_top - 1];
                switch (e.Kind)
                {
                    case ChoiceKind.UndoOpen:
                        Level = e.Subject;
                        _top--;
                        continue;
                    case ChoiceKind.UndoClose:
                        _length[e.Subject] = Unfinished;
                        _top--;
                        continue;
                    case ChoiceKind.Optional:
                        s = e.Subject;
                        p = e.ItemEnd;
                        _top--;
                        break;
                    case ChoiceKind.Greedy:
                        e.Count--;
                        s = e.Subject + e.Count;
                        p = e.ItemEnd + 1;
                        if (e.Count == 0)
                        {
                            _top--;
                        }

                        break;
                    default:
                        // Lazy: one repetition more, if the item matches there.
                        ChargeSet(e.Item, e.ItemEnd);
                        if (e.Subject < src.Length && SingleMatch(src[e.Subject], e.Item, e.ItemEnd))
                        {
                            e.Subject++;
                            s = e.Subject;
                            p = e.ItemEnd + 1;
                            if (--_steps < 0)
                            {
                                Fail("pattern too complex");
                            }

                            break;
                        }

                        _top--;
                        continue;
                }

                break;
            }
        }
    }

    // max_expand: takes as many repetitions as match and leaves a choice point to give them back one at a time.
    private int Greedy(int s, int p, int ep)
    {
        var src = _src;
        var i = 0;
        while (s + i < src.Length && SingleMatch(src[s + i], p, ep))
        {
            i++;
            ChargeSet(p, ep);
        }

        _steps -= i;
        if (_steps < 0)
        {
            Fail("pattern too complex");
        }

        if (i > 0)
        {
            Push(ChoiceKind.Greedy, s, p, ep, i);
        }

        return s + i;
    }

    // A set item ("[...]") costs its length in steps for each test, which scans it; single characters and classes cost
    // nothing beyond their one step.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ChargeSet(int p, int ep)
    {
        if (_pat[p] == '[' && (_steps -= ep - p) < 0)
        {
            Fail("pattern too complex");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Push(ChoiceKind kind, int subject, int item, int itemEnd, int count)
    {
        if (_top == _choices.Length)
        {
            if (!_state.GrowChoices(_top))
            {
                Fail("pattern too complex");
            }

            _choices = _state.Choices;
        }

        ref var e = ref _choices[_top++];
        e.Kind = kind;
        e.Subject = subject;
        e.Item = item;
        e.ItemEnd = itemEnd;
        e.Count = count;
    }

    private readonly int CaptureToClose()
    {
        for (var l = Level - 1; l >= 0; l--)
        {
            if (_length[l] == Unfinished)
            {
                return l;
            }
        }

        Fail("invalid pattern capture");
        return 0;
    }

    // A back-reference %1-%9: the captured text again. A position capture never matches, as in PUC-Rio, whose
    // unsigned comparison of its length fails.
    private int MatchCapture(int s, byte digit)
    {
        var l = digit - '1';
        if (l < 0 || l >= Level || _length[l] == Unfinished)
        {
            Fail("invalid capture index");
        }

        var length = _length[l];
        _steps -= Math.Max(length, 0);
        if (_steps < 0)
        {
            Fail("pattern too complex");
        }

        return length >= 0 && _src.Length - s >= length && _src.Slice(s, length).SequenceEqual(_src.Slice(_start[l], length))
            ? s + length
            : -1;
    }

    // %bxy: from an x, the shortest text where x and y balance. Each byte scanned is a step.
    private int MatchBalance(int s, int p)
    {
        if (p + 1 >= _pat.Length)
        {
            Fail("unbalanced pattern");
        }

        var src = _src;
        if (s >= src.Length || src[s] != _pat[p])
        {
            return -1;
        }

        var open = _pat[p];
        var close = _pat[p + 1];
        var depth = 1;
        var from = s;
        while (++s < src.Length)
        {
            var b = src[s];
            if (b == close)
            {
                if (--depth == 0)
                {
                    _steps -= s - from;
                    if (_steps < 0)
                    {
                        Fail("pattern too complex");
                    }

                    return s + 1;
                }
            }
            else if (b == open)
            {
                depth++;
            }
        }

        _steps -= s - from;
        if (_steps < 0)
        {
            Fail("pattern too complex");
        }

        return -1;
    }

    // classEnd: the end of the single-character class at p.
    private readonly int ClassEnd(int p)
    {
        var pat = _pat;
        var c = pat[p++];
        if (c == '%')
        {
            if (p >= pat.Length)
            {
                Fail("malformed pattern (ends with '%')");
            }

            return p + 1;
        }

        if (c == '[')
        {
            if (p < pat.Length && pat[p] == '^')
            {
                p++;
            }

            // The first character after '[' (or "[^") is part of the set even if it is ']'.
            do
            {
                if (p >= pat.Length)
                {
                    Fail("malformed pattern (missing ']')");
                }

                if (pat[p++] == '%' && p < pat.Length)
                {
                    p++;
                }
            }
            while (p >= pat.Length || pat[p] != ']');

            return p + 1;
        }

        return p;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly bool SingleMatch(byte c, int p, int ep) => _pat[p] switch
    {
        (byte)'.' => true,
        (byte)'%' => CharacterClasses.Match(c, _pat[p + 1]),
        (byte)'[' => MatchBracketClass(c, p, ep - 1),
        var b => b == c,
    };

    // A set from the '[' at p to the ']' at end.
    private readonly bool MatchBracketClass(byte c, int p, int end)
    {
        var pat = _pat;
        var found = true;
        if (pat[p + 1] == '^')
        {
            found = false;
            p++;
        }

        while (++p < end)
        {
            if (pat[p] == '%')
            {
                p++;
                if (CharacterClasses.Match(c, pat[p]))
                {
                    return found;
                }
            }
            else if (pat[p + 1] == '-' && p + 2 < end)
            {
                p += 2;
                if (pat[p - 2] <= c && c <= pat[p])
                {
                    return found;
                }
            }
            else if (pat[p] == c)
            {
                return found;
            }
        }

        return !found;
    }

    /// <summary>How many values the match gives: its captures, or the whole match if it has none and <paramref name="whole"/>.</summary>
    public readonly int CaptureCount(bool whole) => Level == 0 && whole ? 1 : Level;

    /// <summary>
    /// Capture <paramref name="i"/> of the match from <paramref name="s"/> to <paramref name="e"/> (push_onecapture):
    /// its text, its position for <c>()</c>, or the whole match for capture 0 of a pattern without captures.
    /// </summary>
    public readonly LuaValue Capture(int i, int s, int e)
    {
        if (i >= Level)
        {
            if (i != 0)
            {
                Fail("invalid capture index");
            }

            return _state.Engine.CreateString(_src[s..e]);
        }

        var length = _length[i];
        if (length == Unfinished)
        {
            Fail("unfinished capture");
        }

        return length == Position ? (LuaValue)(_start[i] + 1) : _state.Engine.CreateString(_src.Slice(_start[i], length));
    }

    /// <summary>
    /// Appends capture <paramref name="i"/> as <see cref="Capture"/> gives it, copying a string capture straight from
    /// the subject rather than making a Lua string of it.
    /// </summary>
    public readonly void AppendCapture(StringBuilderScope b, int i, int s, int e)
    {
        if (i < Level && _length[i] >= 0)
        {
            b.Append(_src.Slice(_start[i], _length[i]));
        }
        else if (i >= Level && i == 0)
        {
            b.Append(_src[s..e]);
        }
        else
        {
            // A position capture is a number; the others are errors.
            b.Append(_state.Engine.ToText(Capture(i, s, e)).AsSpan());
        }
    }

    /// <summary>Returns the match's values from the call (push_captures).</summary>
    public readonly int ReturnCaptures(ref LuaCallContext c, int s, int e, bool whole)
    {
        var count = CaptureCount(whole);
        var slots = c.ReturnSlots(count);
        for (var i = 0; i < count; i++)
        {
            slots[i] = Capture(i, s, e);
        }

        return count;
    }

    // luaL_error, after giving back a stack that a long pattern grew (D4).
    [DoesNotReturn]
    private readonly void Fail(string message)
    {
        _state.ShrinkChoices();
        _c.ThrowError(message);
    }

    [InlineArray(MaxCaptures)]
    private struct Int32s
    {
        private int _element;
    }
}

/// <summary>
/// The classes <c>%a %c %d %g %l %p %s %u %w %x %z</c> as the C locale has them (add-string-library D8): bytes 128–255
/// are in none of them. An upper-case letter is the complement; any other character stands for itself.
/// </summary>
internal static class CharacterClasses
{
    private const byte Alpha = 1, Control = 2, Digit = 4, Lower = 8, Punct = 16, Space = 32, Upper = 64, Hex = 128;

    // Immutable static data (engine R9), built once.
    private static readonly byte[] Table = Build();

    private static byte[] Build()
    {
        var t = new byte[256];
        for (var c = 0; c < 128; c++)
        {
            byte bits = 0;
            if (c is >= 'a' and <= 'z')
            {
                bits |= Alpha | Lower;
            }

            if (c is >= 'A' and <= 'Z')
            {
                bits |= Alpha | Upper;
            }

            if (c is >= '0' and <= '9')
            {
                bits |= Digit | Hex;
            }

            if (c is >= 'a' and <= 'f' or >= 'A' and <= 'F')
            {
                bits |= Hex;
            }

            if (c is < 32 or 127)
            {
                bits |= Control;
            }

            if (c is (>= 9 and <= 13) or ' ')
            {
                bits |= Space;
            }

            if (c is (>= 33 and <= 47) or (>= 58 and <= 64) or (>= 91 and <= 96) or (>= 123 and <= 126))
            {
                bits |= Punct;
            }

            t[c] = bits;
        }

        return t;
    }

    /// <summary>Whether <paramref name="c"/> is in the class that the letter <paramref name="cl"/> names (match_class).</summary>
    public static bool Match(byte c, byte cl)
    {
        bool result;
        switch (cl | 0x20)
        {
            case 'a': result = (Table[c] & Alpha) != 0; break;
            case 'c': result = (Table[c] & Control) != 0; break;
            case 'd': result = (Table[c] & Digit) != 0; break;
            case 'g': result = c is > 32 and < 127; break; // LuaJIT 2.1's %g: printable, not space (add-luajit-extensions D4)
            case 'l': result = (Table[c] & Lower) != 0; break;
            case 'p': result = (Table[c] & Punct) != 0; break;
            case 's': result = (Table[c] & Space) != 0; break;
            case 'u': result = (Table[c] & Upper) != 0; break;
            case 'w': result = (Table[c] & (Alpha | Digit)) != 0; break;
            case 'x': result = (Table[c] & Hex) != 0; break;
            case 'z': result = c == 0; break;
            default: return cl == c;
        }

        // An upper-case class letter is the complement.
        return cl is >= (byte)'A' and <= (byte)'Z' ? !result : result;
    }
}
