using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// An argument converted to a span, for generated code: the items of a list, or a call's remaining arguments. They are in a
/// buffer that <see cref="Dispose"/> gives back, so nothing may use the span after that.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <typeparam name="TMarshaler">Converts them.</typeparam>
public ref struct LuaSpanArgument<T, TMarshaler>
    where TMarshaler : ILuaMarshaler<T>
{
    // Longer ones are allocated. .NET's pool is shared by the process, and a script could otherwise fill it with large
    // arrays, by calls nested in calls (engine R4).
    private const int MaxPooledBytes = 64 * 1024;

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
        if (_pooled && items is not null)
        {
            Return(items, _count);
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

            T[] copy = [.. view];
            result = new(copy, copy.Length, pooled: false);
            return true;
        }

        if (!LuaSequence.TryEnter(ref reading, value, out var table, out var count) || !TryRent(ref reading, count, out var items, out var pooled))
        {
            return false;
        }

        if (!LuaSequence.TryFill<T, TMarshaler>(ref reading, table, items.AsSpan(0, count), apart: true))
        {
            Discard(items, count, pooled);
            return false;
        }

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
        var count = Math.Max(0, c.GivenCount - index);
        if (!TryRent(ref reading, count, out var items, out var pooled))
        {
            return false;
        }

        if (!TryFillRest(ref reading, in c, index, items.AsSpan(0, count), out failed))
        {
            Discard(items, count, pooled);
            return false;
        }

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

        if ((long)count * Unsafe.SizeOf<T>() > MaxPooledBytes)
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

    private static void Discard(T[] items, int count, bool pooled)
    {
        if (pooled)
        {
            Return(items, count);
        }
    }

    // Only what was used needs clearing: nobody else leaves references in the rest, or not ones of this process's scripts.
    private static void Return(T[] items, int count)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            Array.Clear(items, 0, count);
        }

        ArrayPool<T>.Shared.Return(items);
    }
}
