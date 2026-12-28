using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah.Interop;

/// <summary>
/// An argument converted to a span, for generated code: the items of a list, or a call's remaining arguments. They can be in
/// a buffer that <see cref="Dispose"/> gives back, so nothing may use the span after that.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <typeparam name="TMarshaler">Converts them.</typeparam>
public ref struct LuaSpanArgument<T, TMarshaler>
    where TMarshaler : ILuaMarshaler<T>
{
    // The memory limit doesn't see a pooled buffer, and a script can nest calls that each hold one (engine R4). So only
    // short ones of plain values are pooled: with the default limit of 200 nested calls, that is 3 MB. An array of the
    // call's own counts for as long as it is used, with the strings and other objects in it.
    private const int MaxPooledBytes = 16 * 1024;

    private readonly int _count;
    private readonly LuaEngine? _engine;
    private readonly LuaTable? _table;
    private readonly bool _pooled;
    private T[]? _items;

    private LuaSpanArgument(T[] items, int count, bool pooled, LuaEngine? engine = null, LuaTable? table = null)
    {
        _items = items;
        _count = count;
        _pooled = pooled;
        _engine = engine;
        _table = table;
    }

    /// <summary>The items.</summary>
    public readonly Span<T> Span => new(_items, 0, _count);

    /// <summary>Stores the items back into the table they came from.</summary>
    public readonly void Store()
    {
        if (_table is null)
        {
            return;
        }

        var items = Span;
        for (var i = 0; i < items.Length; i++)
        {
            _table.RawSet(i + 1, LuaMarshal.ToLua<T, TMarshaler>(_engine!, items[i]));
        }
    }

    /// <summary>Gives the buffer back.</summary>
    public void Dispose()
    {
        var items = _items;
        _items = null;
        if (items is not null)
        {
            Return(items, _pooled);
        }
    }

    /// <summary>Converts a list.</summary>
    /// <param name="reading">The conversion.</param>
    /// <param name="value">The list.</param>
    /// <param name="stored">Whether <see cref="Store"/> will be called, which a script's view of a list doesn't allow.</param>
    /// <param name="result">The items.</param>
    internal static bool TryRead(scoped ref LuaReading reading, LuaValue value, bool stored, out LuaSpanArgument<T, TMarshaler> result)
    {
        result = default;
        if (value.IsUserdata && !stored)
        {
            if (!LuaSequence.TryTakeView<T, TMarshaler>(ref reading, value, out var view))
            {
                return false;
            }

            // As a whole, like a copied array. The view's collection still has the items, and counts them itself.
            T[] copy = [.. view];
            reading.Keep(copy, 0);
            result = new(copy, copy.Length, pooled: false);
            return true;
        }

        if (!LuaSequence.TryEnter(ref reading, value, out var table, out var count) || !TryRent(ref reading, count, out var items, out var pooled))
        {
            return false;
        }

        if (!LuaSequence.TryFill<T, TMarshaler>(ref reading, table, items.AsSpan(0, count), apart: true))
        {
            Return(items, pooled);
            return false;
        }

        KeepOwn(ref reading, items, pooled);
        result = new(items, count, pooled, reading.Engine, table);
        return true;
    }

    /// <summary>Converts the arguments from <paramref name="index"/> to the last that isn't nil.</summary>
    /// <param name="reading">The conversion.</param>
    /// <param name="c">The call.</param>
    /// <param name="index">The first argument.</param>
    /// <param name="result">The items.</param>
    /// <param name="failed">The argument that didn't convert.</param>
    internal static bool TryReadRest(scoped ref LuaReading reading, scoped in LuaCallContext c, int index, out LuaSpanArgument<T, TMarshaler> result, out int failed)
    {
        result = default;
        failed = index;
        var count = Math.Max(0, LuaCallSupport.GivenCount(in c) - index);
        if (!TryRent(ref reading, count, out var items, out var pooled))
        {
            return false;
        }

        if (!TryFillRest(ref reading, in c, index, items.AsSpan(0, count), out failed))
        {
            Return(items, pooled);
            return false;
        }

        KeepOwn(ref reading, items, pooled);
        result = new(items, count, pooled);
        return true;
    }

    /// <summary>Converts the arguments from <paramref name="index"/> on, one for each item.</summary>
    internal static bool TryFillRest(ref LuaReading reading, in LuaCallContext c, int index, Span<T> items, out int failed)
    {
        for (var i = 0; i < items.Length; i++)
        {
            var start = reading.Uncounted;
            if (!TMarshaler.TryFromLua(ref reading, c[index + i], out items[i]!))
            {
                failed = index + i;
                return false;
            }

            reading.KeepResult(items[i], start);
        }

        failed = 0;
        return true;
    }

    private static bool TryRent(ref LuaReading reading, int count, [NotNullWhen(true)] out T[]? items, out bool pooled)
    {
        items = null;
        pooled = false;
        if (count == 0)
        {
            items = [];
            return true;
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() || (long)count * Unsafe.SizeOf<T>() > MaxPooledBytes)
        {
            if (!LuaSequence.TryTake<T>(ref reading, count))
            {
                return false;
            }

            items = new T[count];
            return true;
        }

        if (!reading.TryTake(count))
        {
            return false;
        }

        items = ArrayPool<T>.Shared.Rent(count);
        pooled = true;
        return true;
    }

    // Counts an array of the call's own, with what in it has no entry of its own.
    private static void KeepOwn(ref LuaReading reading, T[] items, bool pooled)
    {
        if (!pooled)
        {
            reading.Keep(items, 0);
        }
    }

    private static void Return(T[] items, bool pooled)
    {
        if (pooled)
        {
            ArrayPool<T>.Shared.Return(items);
        }
    }
}
