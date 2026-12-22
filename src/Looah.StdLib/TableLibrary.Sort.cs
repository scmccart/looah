namespace Looah;

/// <summary>
/// <c>table.sort</c>: PUC-Rio 5.1's quicksort, written from the algorithm (add-table-and-math-libraries D2), so that the
/// final order, ties included, and the sequence of comparisons are the same as there.
/// </summary>
/// <remarks>
/// <para>
/// Elements are read and written in the table, raw, at every step, and each value written is one read before the
/// comparison that decided the write, so a comparator that changes the table or errors leaves a table holding the
/// same values in some order (D3). Reads stay within <c>0..n+1</c>, as PUC-Rio's do, and writes within <c>1..n</c>:
/// where an inconsistent comparator would make PUC-Rio swap an element past the end of the range, this raises
/// "invalid order function for sorting" instead.
/// </para>
/// <para>
/// The orders are structs, so each path is compiled on its own. Without a comparator, two numbers or two strings are
/// compared inline, and anything else goes through <see cref="LuaCallContext.LessThan"/>, as <c>lua_lessthan</c> does.
/// Since that compares numbers and strings the same way without looking at a metatable, the inline path gives the same
/// answer for every pair, and a sort that meets only numbers or only strings never leaves it (the fast path of D2).
/// </para>
/// </remarks>
internal sealed partial class TableLibrary
{
    private static int Sort(ref LuaCallContext c, SortProbe? probe)
    {
        var t = c.CheckTable(0);
        var n = t.Length;
        var comparator = c[1];
        if (!comparator.IsNil)
        {
            c.CheckFunction(1);
        }

        if (n < 2)
        {
            return 0;
        }

        if (!comparator.IsNil)
        {
            var order = new FunctionOrder(comparator, probe);
            Sort(ref c, t, 1, n, in order);
        }
        else if (probe is { GeneralOnly: true })
        {
            var order = new MetaOrder(probe);
            Sort(ref c, t, 1, n, in order);
        }
        else
        {
            var order = new InlineOrder(probe);
            Sort(ref c, t, 1, n, in order);
        }

        return 0;
    }

    // Sorts t[lo..up]. Recursion is on the smaller part and the loop goes on with the larger, so .NET depth stays
    // within log2(n).
    private static void Sort<TOrder>(ref LuaCallContext c, LuaTable t, int lo, int up, in TOrder order)
        where TOrder : struct, IOrder
    {
        while (lo < up)
        {
            // The first, middle and last elements, in order.
            var low = t.RawGet(lo);
            var high = t.RawGet(up);
            if (order.Less(ref c, high, low))
            {
                t[lo] = high;
                t[up] = low;
            }

            if (up - lo == 1)
            {
                break;
            }

            var mid = (int)(((long)lo + up) / 2);
            var middle = t.RawGet(mid);
            low = t.RawGet(lo);
            if (order.Less(ref c, middle, low))
            {
                t[mid] = low;
                t[lo] = middle;
            }
            else
            {
                high = t.RawGet(up);
                if (order.Less(ref c, high, middle))
                {
                    t[mid] = high;
                    t[up] = middle;
                }
            }

            if (up - lo == 2)
            {
                break;
            }

            // The median is the pivot; it waits at up - 1, between the two parts, while they are partitioned.
            var pivot = t.RawGet(mid);
            t[mid] = t.RawGet(up - 1);
            t[up - 1] = pivot;

            var i = lo;
            var j = up - 1;
            while (true)
            {
                // Up from the bottom to an element not less than the pivot; a run past up means the order is broken.
                LuaValue below;
                while (order.Less(ref c, below = t.RawGet(++i), pivot))
                {
                    if (i > up)
                    {
                        InvalidOrder(ref c);
                    }
                }

                // Down from the top to an element the pivot isn't less than.
                LuaValue above;
                while (order.Less(ref c, pivot, above = t.RawGet(--j)))
                {
                    if (j < lo)
                    {
                        InvalidOrder(ref c);
                    }
                }

                if (j < i)
                {
                    // Stopping past up happens only when the order is inconsistent; the swap below would write
                    // outside the range.
                    if (i > up)
                    {
                        InvalidOrder(ref c);
                    }

                    break;
                }

                t[i] = above;
                t[j] = below;
            }

            // The pivot goes between the parts.
            var last = t.RawGet(up - 1);
            t[up - 1] = t.RawGet(i);
            t[i] = last;

            if (i - lo < up - i)
            {
                Sort(ref c, t, lo, i - 1, in order);
                lo = i + 1;
            }
            else
            {
                Sort(ref c, t, i + 1, up, in order);
                up = i - 1;
            }
        }
    }

    private static void InvalidOrder(ref LuaCallContext c) => c.Error("invalid order function for sorting");

    private interface IOrder
    {
        bool Less(ref LuaCallContext c, LuaValue a, LuaValue b);
    }

    // No comparator: numbers and strings inline, anything else as the < operator compares it.
    private readonly struct InlineOrder(SortProbe? probe) : IOrder
    {
        public bool Less(ref LuaCallContext c, LuaValue a, LuaValue b)
        {
            if (probe is not null)
            {
                probe.Comparisons++;
            }

            if (a.TryGetNumber(out var x) && b.TryGetNumber(out var y))
            {
                return x < y;
            }

            if (a.TryGetString(out var s) && b.TryGetString(out var r))
            {
                return s.CompareTo(r) < 0;
            }

            return c.LessThan(a, b);
        }
    }

    // No comparator, every pair through the < operator: the general path, which the differential test compares with
    // the inline one.
    private readonly struct MetaOrder(SortProbe? probe) : IOrder
    {
        public bool Less(ref LuaCallContext c, LuaValue a, LuaValue b)
        {
            if (probe is not null)
            {
                probe.Comparisons++;
            }

            return c.LessThan(a, b);
        }
    }

    // The script's comparator, called as a nested call: a yield inside it is refused (D3).
    private readonly struct FunctionOrder(LuaValue comparator, SortProbe? probe) : IOrder
    {
        public bool Less(ref LuaCallContext c, LuaValue a, LuaValue b)
        {
            if (probe is not null)
            {
                probe.Comparisons++;
            }

            return CallTwo(ref c, comparator, a, b).IsTruthy;
        }
    }
}
