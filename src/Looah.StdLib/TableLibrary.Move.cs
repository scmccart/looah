namespace Looah;

/// <summary><c>table.move</c> (add-luajit-extensions D4, D-076).</summary>
internal sealed partial class TableLibrary
{
    /// <summary>
    /// How many nil elements, beyond the number of others, <see cref="Move"/> copies one by one before it goes through
    /// the entries that exist instead. It bounds the wasted work of a call, and keeps ordinary moves on the plain loop.
    /// </summary>
    internal const int MaxIdleSteps = 1024;

    // A position strictly between these is the key it truncates to. Any other, NaN included, is the key int.MinValue
    // (CText.ToInt32).
    private const double BelowKeys = int.MinValue;
    private const double AboveKeys = 2147483648.0;

    // table.move(a1, f, e, t [, a2]) as LuaJIT 2.1 runs it (recorded in luajit/move.lua): raw reads and writes, with the
    // positions kept as numbers and each key truncated to a 32-bit integer when it is used, so non-integer positions
    // behave as LuaJIT's do. The copy runs backwards when the ranges overlap with t inside f..e in the same table.
    // Strings convert to numbers. Returns a2. LuaJIT's is a Lua function of five parameters, so a missing argument is
    // reported as nil, not as "no value".
    //
    // LuaJIT's is also bytecode, which a count hook can stop; this is one call that nothing can (engine R4). So the
    // plain loop runs only while it finds entries, and only over positions that are keys: there each step moves on to
    // another key, so what it does is bounded by the entries of a1. MoveEntries does the rest.
    private static int Move(ref LuaCallContext c)
    {
        RequirePresent(ref c, 0, "table");
        var a1 = c.CheckTable(0);
        RequirePresent(ref c, 1, "number");
        var f = c.CheckNumber(1);
        RequirePresent(ref c, 2, "number");
        var e = c.CheckNumber(2);
        RequirePresent(ref c, 3, "number");
        var t = c.CheckNumber(3);
        var a2 = c[4].IsNil ? a1 : c.CheckTable(4);
        if (e >= f)
        {
            var d = t - f;
            var credit = f > BelowKeys && e < AboveKeys ? MaxIdleSteps : 0;
            if (t > e || t <= f || a2 != a1)
            {
                var i = f;
                for (; i <= e && credit > 0; i++)
                {
                    var value = a1.RawGet(CText.ToInt32(i));
                    a2[CText.ToInt32(i + d)] = value;
                    credit += value.IsNil ? -1 : 1;
                }

                if (i <= e)
                {
                    // With t just above e in the same table, both can truncate to one key, which the first step then
                    // writes and the last ones read. So those (at most two, around 0) are copied after the rest.
                    var steps = new Steps(a1, a2, i, e, d, backward: false);
                    var rest = steps with { Last = steps.Last - (t > e && steps.SameTable ? 2 : 0) };
                    MoveEntries(ref c, rest);
                    for (var step = Math.Max(rest.Last + 1, 0); step <= steps.Last; step++)
                    {
                        a2[steps.TargetKey(step)] = a1.RawGet(steps.SourceKey(step));
                    }
                }
            }
            else
            {
                var i = e;
                for (; i >= f && credit > 0; i--)
                {
                    var value = a1.RawGet(CText.ToInt32(i));
                    a2[CText.ToInt32(i + d)] = value;
                    credit += value.IsNil ? -1 : 1;
                }

                // Past the largest key both positions are out of range, since t > f: that copies a key to itself.
                if (i >= AboveKeys)
                {
                    i = i < Steps.Limit ? i - Math.Floor(i - AboveKeys) - 1 : AboveKeys - 1;
                }

                if (i >= f)
                {
                    MoveEntries(ref c, new Steps(a1, a2, i, f, d, backward: true));
                }
            }
        }

        return c.Return(a2);
    }

    /// <summary>
    /// The element-by-element copy's result, for work in proportion to the entries of both tables: the entries to copy
    /// are listed, the target is given the keys it lacks (<see cref="MakeRoom"/>, the only step that may be refused), its
    /// entries in range are cleared, then the listed ones are written. Rare, so it may allocate.
    /// </summary>
    private static void MoveEntries(ref LuaCallContext c, Steps m)
    {
        // The steps whose source, and whose target, is a key of its own. All others read, or write, int.MinValue.
        var (sourceFrom, sourceTo) = m.WithOwnKey(0);
        var (targetFrom, targetTo) = m.WithOwnKey(m.Offset);

        var writes = new List<(int Key, LuaValue Value)>();
        LuaValue key = default;
        while (m.Source.Next(ref key, out var value))
        {
            if (TryGetKey(key, out var k))
            {
                var near = m.Near(k, 0);
                for (var n = -2; n <= 2; n++)
                {
                    var step = near + n;
                    if (step >= sourceFrom && step <= sourceTo && m.SourceKey(step) == k && m.WritesLast(step))
                    {
                        Charged.Add(c.Engine, writes, (m.TargetKey(step), value));
                    }
                }
            }
        }

        // int.MinValue in the target gets the value of the last step that writes it, not counting a copy to itself. The
        // steps to consider form intervals, each ending at the last step or where the source's or target's keys begin
        // or end.
        var smallest = m.Source.RawGet(int.MinValue);
        var last = -1.0;
        Span<double> ends = [m.Last, m.Near(BelowKeys, 0), m.Near(AboveKeys, 0), m.Near(BelowKeys, m.Offset), m.Near(AboveKeys, m.Offset)];
        foreach (var end in ends)
        {
            for (var n = -2; n <= 2; n++)
            {
                var step = end + n;
                if (step > last && step <= m.Last && m.TargetKey(step) == int.MinValue
                    && !(m.SameTable && m.SourceKey(step) == int.MinValue))
                {
                    last = step;
                }
            }
        }

        var written = last >= 0 ? m.Source.RawGet(m.SourceKey(last)) : LuaValue.Nil;

        // The steps that all read int.MinValue: those before the source's own keys, and those after them, where the same
        // table may have a new value there by then.
        AddRepeated(ref c, smallest, targetFrom, Math.Min(targetTo, sourceFrom - 1));
        AddRepeated(ref c, m.SameTable && last >= 0 ? written : smallest, Math.Max(targetFrom, sourceTo + 1), targetTo);

        if (last >= 0 && !written.IsNil)
        {
            Charged.Add(c.Engine, writes, (int.MinValue, written));
        }

        MakeRoom(c.Engine, m.Target, writes);
        key = default;
        while (m.Target.Next(ref key, out _))
        {
            if (TryGetKey(key, out var k) && (k == int.MinValue ? last >= 0 : m.Writes(k)))
            {
                m.Target[k] = LuaValue.Nil;
            }
        }

        foreach (var (k, value) in writes)
        {
            m.Target[k] = value;
        }

        void AddRepeated(ref LuaCallContext c, LuaValue value, double from, double to)
        {
            if (value.IsNil || from > to)
            {
                return;
            }

            // One entry becomes many, so the tables' entries don't bound the work: a limit does. LuaJIT's tables
            // overflow too, at 2^26 entries.
            if (to - from >= MaxPresizedArray)
            {
                c.ThrowError("table overflow");
            }

            for (var step = from; step <= to; step++)
            {
                if (m.WritesLast(step))
                {
                    Charged.Add(c.Engine, writes, (m.TargetKey(step), value));
                }
            }
        }
    }

    private static bool TryGetKey(LuaValue key, out int k)
    {
        k = key.TryGetNumber(out var d) ? CText.ToInt32(d) : 0;
        return key.IsNumber && k == d;
    }

    /// <summary>
    /// The steps of a <c>table.move</c>, numbered 0 to <see cref="Last"/>. Step n copies the element at the start plus n
    /// (or minus n, backwards) to that position plus <see cref="Offset"/>.
    /// </summary>
    private readonly struct Steps
    {
        /// <summary>2^53, from where adding 1 to a position leaves it as it was.</summary>
        public const double Limit = 9007199254740992.0;

        private readonly double _start;
        private readonly double _direction;

        public Steps(LuaTable source, LuaTable target, double start, double end, double offset, bool backward)
        {
            Source = source;
            Target = target;
            Offset = offset;
            _start = start;
            _direction = backward ? -1 : 1;

            // A step that leaves the position as it was would repeat for ever, and change nothing after the first time.
            if (start + _direction != start)
            {
                var last = Math.Min(Math.Floor(Math.Abs(end - start)), Limit - 1);
                var past = (Position(last) - end) * _direction > 0;   // the subtraction rounded up to the next step
                Last = past ? last - 1 : last;
            }
        }

        public LuaTable Source { get; }

        public LuaTable Target { get; }

        public double Offset { get; }

        public double Last { get; init; }

        public bool SameTable => Source == Target;

        public int SourceKey(double step) => CText.ToInt32(Position(step));

        public int TargetKey(double step) => CText.ToInt32(Position(step) + Offset);

        /// <summary>A step within two of any whose position plus <paramref name="offset"/> truncates to <paramref name="position"/>.</summary>
        public double Near(double position, double offset) => Math.Floor((position - (_start + offset)) * _direction);

        /// <summary>
        /// The first and last steps whose position plus <paramref name="offset"/> is strictly between
        /// <see cref="BelowKeys"/> and <see cref="AboveKeys"/>. Without any, the first is past <see cref="Last"/>.
        /// </summary>
        public (double From, double To) WithOwnKey(double offset)
        {
            var at = _start + offset;
            var from = Math.Max(0, Math.Floor(_direction > 0 ? BelowKeys - at : at - AboveKeys) + 1);
            var to = Math.Min(Last, Math.Ceiling(_direction > 0 ? AboveKeys - at : at - BelowKeys) - 1);
            return from <= to ? (from, to) : (Last + 1, Last);
        }

        /// <summary>Whether some step writes <paramref name="key"/>.</summary>
        public bool Writes(int key)
        {
            var near = Near(key, Offset);
            for (var n = -2; n <= 2; n++)
            {
                if (near + n >= 0 && near + n <= Last && TargetKey(near + n) == key)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether the step writes a key other than <c>int.MinValue</c>, which <see cref="MoveEntries"/> handles on its
        /// own, and no later step writes it. Only 0 can have two steps, from positions on both sides of it.
        /// </summary>
        public bool WritesLast(double step)
        {
            var key = TargetKey(step);
            return key != int.MinValue && !(step < Last && TargetKey(step + 1) == key);
        }

        private double Position(double step) => _start + (_direction * step);
    }
}
