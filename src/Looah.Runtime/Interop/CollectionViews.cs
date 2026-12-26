using System.Runtime.CompilerServices;

namespace Looah;

// Live views of the host's collections (D-030, D-088): bindings over the interface, so that a collection is one userdata
// whatever type the host declares, with elements that cross by the marshalers of D-087.

/// <summary>What a view of a list does whether or not scripts can change it: <c>v[i]</c>, <c>#v</c> and iteration.</summary>
internal abstract class ListViewBase<TList, T, TMarshaler> : LuaObjectBinding<TList>
    where TList : class
    where TMarshaler : ILuaMarshaler<T>
{
    private readonly LuaFunction _next;

    protected ListViewBase(LuaEngine engine, string typeName)
        : base(engine, typeName)
    {
        _next = engine.CreateFunction("next", Next);
        DefineMethod("iter", Iterate);
        DefineMetamethod("__call", Iterate);
        DefineMetamethod("__len", (ref c) => c.Return(CountOf(Self(ref c))));
    }

    protected abstract int CountOf(TList list);

    protected abstract T ItemOf(TList list, int index);

    /// <summary>The index from 0 that a key means. It may be outside the list. False if the key isn't a whole number.</summary>
    protected static bool TryIndex(LuaValue key, out int index)
    {
        index = 0;
        if (!key.IsNumber)
        {
            return false;
        }

        var number = key.NumberUnchecked;
        var position = (int)number;
        index = unchecked(position - 1);   // of int.MinValue, one past any list
        return position == number;
    }

    protected LuaValue ToLua(T item) => LuaMarshal.ToLua<T, TMarshaler>(Engine, item);

    protected override void SetItem(TList self, LuaValue key, LuaAssignment value) => value.Refuse(ViewText.ReadOnly);

    protected override LuaValue GetItem(TList self, LuaValue key) =>
        TryIndex(key, out var index) && (uint)index < (uint)CountOf(self) ? ToLua(ItemOf(self, index)) : default;

    // for i, x in v:iter(), or v(): the state is the view and the control variable is the index, so a loop allocates nothing.
    private int Iterate(ref LuaCallContext c)
    {
        Self(ref c);
        return c.Return([_next, c[0], 0]);
    }

    private int Next(ref LuaCallContext c)
    {
        var list = Self(ref c);
        var index = c.CheckInt(1);
        return (uint)index < (uint)CountOf(list) ? c.Return(index + 1, ToLua(ItemOf(list, index))) : c.Return(default(LuaValue));
    }
}

/// <summary>A view through which scripts read a list.</summary>
internal sealed class ReadOnlyListView<T, TMarshaler>(LuaEngine engine)
    : ListViewBase<IReadOnlyList<T>, T, TMarshaler>(engine, "read-only list"), ILuaBinding<ReadOnlyListView<T, TMarshaler>>
    where TMarshaler : ILuaMarshaler<T>
{
    public static ReadOnlyListView<T, TMarshaler> Create(LuaEngine engine) => new(engine);

    protected override int CountOf(IReadOnlyList<T> list) => list.Count;

    protected override T ItemOf(IReadOnlyList<T> list, int index) => list[index];
}

/// <summary>A view through which scripts read and change a list.</summary>
internal sealed class ListView<T, TMarshaler> : ListViewBase<IList<T>, T, TMarshaler>, ILuaBinding<ListView<T, TMarshaler>>
    where TMarshaler : ILuaMarshaler<T>
{
    private const string FixedSize = "the list's size is fixed";

    private readonly HostGrowth _growth;

    private ListView(LuaEngine engine)
        : base(engine, "list")
    {
        _growth = new HostGrowth(engine.Memory, static l => ((IList<T>)l).Count, ViewElement<T>.IsLua ? MarkItems : null);
        DefineMethod("insert", Insert);
        DefineMethod("remove", Remove);
    }

    public static ListView<T, TMarshaler> Create(LuaEngine engine) => new(engine);

    protected override int CountOf(IList<T> list) => list.Count;

    protected override T ItemOf(IList<T> list, int index) => list[index];

    protected override void SetItem(IList<T> self, LuaValue key, LuaAssignment value)
    {
        if (!TryIndex(key, out var index))
        {
            value.NoMember();
        }

        var count = self.Count;
        if ((uint)index > (uint)count)
        {
            value.Refuse($"only [1] to [{(long)count + 1}] can");
        }

        // Before the conversion, which may be of a large table. An array says it is read-only, meaning its size.
        if (index == count && self.IsReadOnly)
        {
            value.Refuse(FixedSize);
        }

        var item = value.Convert<T, TMarshaler>(out var size);
        if (index == count)
        {
            Add(self, count, item, size);
        }
        else if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && (size > 0 || ViewElement<T>.IsSized))
        {
            var growth = _growth.Charge(self, size);
            var old = ViewElement<T>.SizeOf(self[index]);
            self[index] = item;
            growth.Replaced(size, old, count);
        }
        else
        {
            self[index] = item;
        }
    }

    private void Add(IList<T> list, int index, T item, long size)
    {
        size += ViewElement<T>.PlaceSize;
        var growth = _growth.Charge(list, size);
        if (index == list.Count)
        {
            list.Add(item);
        }
        else
        {
            list.Insert(index, item);
        }

        growth.Added(size);
    }

    // As table.insert: v:insert(x) or v:insert(position, x).
    private int Insert(ref LuaCallContext c)
    {
        var list = Self(ref c);
        var count = list.Count;
        if (c.ArgumentCount is not (2 or 3))
        {
            c.Error("wrong number of arguments to 'insert'");
        }

        var position = c.ArgumentCount == 2 ? count + 1L : c.CheckInteger(1);
        if (position < 1 || position > count + 1L)
        {
            c.ArgumentError(1, "position out of bounds");
        }

        if (list.IsReadOnly)
        {
            c.Error(FixedSize);
        }

        var item = c.Argument<T, TMarshaler>(c.ArgumentCount - 1, out var size);
        Add(list, (int)position - 1, item, size);
        return 0;
    }

    // As table.remove: gives the element removed, or nothing if there is none.
    private int Remove(ref LuaCallContext c)
    {
        var list = Self(ref c);
        var position = c[1].IsNil ? list.Count : c.CheckInteger(1);
        if (position < 1 || position > list.Count)
        {
            return 0;
        }

        if (list.IsReadOnly)
        {
            c.Error(FixedSize);
        }

        var index = (int)position - 1;
        var item = list[index];
        var removed = ToLua(item);
        list.RemoveAt(index);
        _growth.Known(list)?.Removed(ViewElement<T>.SizeOf(item) + ViewElement<T>.PlaceSize);
        return c.Return(removed);
    }

    internal override void MeasureMemory(MemoryTrace trace)
    {
        base.MeasureMemory(trace);
        _growth.MeasureMemory(trace);
    }

    // Only of .NET's own collections: a measurement runs none of the host's code.
    private void MarkItems(object list, MemoryTrace trace)
    {
        var items = list switch
        {
            T[] array => array,
            List<T> values => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values),
            _ => default(ReadOnlySpan<T>),
        };
        trace.AddScan(items.Length);
        foreach (var item in items)
        {
            trace.Mark(LuaMarshal.ToLua<T, LuaValueMarshaler<T>>(Engine, item));
        }
    }
}

/// <summary>What a view of a dictionary does whether or not scripts can change it: <c>d.key</c>, <c>#d</c> and iteration.</summary>
internal abstract class DictionaryViewBase<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> : LuaObjectBinding<TDictionary>
    where TDictionary : class
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    // The longest key looked up without making a .NET string of it.
    protected const int MaxStackKey = 128;

    private readonly LuaString _iterName;
    private readonly LuaFunction _iterate;

    // "iter" is no member, as a member would hide an entry of that name.
    protected DictionaryViewBase(LuaEngine engine, string typeName)
        : base(engine, typeName)
    {
        _iterName = engine.CreateString("iter");
        _iterate = engine.CreateFunction("iter", Iterate);
        DefineMetamethod("__call", Iterate);
        DefineMetamethod("__len", (ref c) => c.Return(CountOf(Self(ref c))));
    }

    protected abstract int CountOf(TDictionary dictionary);

    protected abstract bool TryGet(TDictionary dictionary, TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value);

    protected abstract IEnumerator<KeyValuePair<TKey, TValue>> Entries(TDictionary dictionary);

    protected override void SetItem(TDictionary self, LuaValue key, LuaAssignment value) => value.Refuse(ViewText.ReadOnly);

    protected override LuaValue GetItem(TDictionary self, LuaValue key)
    {
        if (TryFind(self, key, out var value))
        {
            return LuaMarshal.ToLua<TValue, TValueMarshaler>(Engine, value);
        }

        return key.IsString && key.StringUnchecked.Equals(_iterName) ? _iterate : default(LuaValue);
    }

    private bool TryFind(TDictionary self, LuaValue key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value)
    {
        if (TryLookup(self, key, out var lookup))
        {
            Span<char> text = stackalloc char[MaxStackKey];
            return lookup.TryGetValue(Decode(key, text), out value);
        }

        var reading = new LuaReading(Engine);
        if (TKeyMarshaler.TryFromLua(ref reading, key, out var k))
        {
            return TryGet(self, k, out value);
        }

        value = default;
        return false;
    }

    /// <summary>
    /// A way to look a short string key up without making a .NET string of it, in a <see cref="Dictionary{TKey, TValue}"/>
    /// whose comparer can.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static bool TryLookup(TDictionary self, LuaValue key, out Dictionary<string, TValue>.AlternateLookup<ReadOnlySpan<char>> lookup)
    {
        if (typeof(TKeyMarshaler) == typeof(LuaStringMarshaler) && key.IsString && key.StringUnchecked.Length <= MaxStackKey
            && self is Dictionary<string, TValue> strings)
        {
            return strings.TryGetAlternateLookup(out lookup);
        }

        lookup = default;
        return false;
    }

    /// <summary>A key that <see cref="TryLookup"/> accepted, in a buffer of <see cref="MaxStackKey"/>: UTF-8 has at least a byte for each character.</summary>
    protected static ReadOnlySpan<char> Decode(LuaValue key, Span<char> text) =>
        text[..LuaString.Utf8.GetChars(key.StringUnchecked.AsSpan(), text)];

    // for k, x in d:iter(), or d(): .NET's enumerator can't go on from a key, so each loop has one.
    private int Iterate(ref LuaCallContext c) =>
        c.Return(Engine.CreateFunction("next", new Cursor(Entries(Self(ref c))).Next));

    private sealed class Cursor(IEnumerator<KeyValuePair<TKey, TValue>> entries)
    {
        public int Next(ref LuaCallContext c)
        {
            if (!entries.MoveNext())
            {
                entries.Dispose();
                return c.Return(default(LuaValue));
            }

            var (key, value) = entries.Current;
            return c.Return(TKeyMarshaler.ToLua(c.Engine, key), LuaMarshal.ToLua<TValue, TValueMarshaler>(c.Engine, value));
        }
    }
}

/// <summary>A view through which scripts read a dictionary.</summary>
internal sealed class ReadOnlyDictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>(LuaEngine engine)
    : DictionaryViewBase<IReadOnlyDictionary<TKey, TValue>, TKey, TValue, TKeyMarshaler, TValueMarshaler>(engine, "read-only dictionary"),
        ILuaBinding<ReadOnlyDictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    public static ReadOnlyDictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler> Create(LuaEngine engine) => new(engine);

    protected override int CountOf(IReadOnlyDictionary<TKey, TValue> dictionary) => dictionary.Count;

    protected override bool TryGet(IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value) =>
        dictionary.TryGetValue(key, out value);

    protected override IEnumerator<KeyValuePair<TKey, TValue>> Entries(IReadOnlyDictionary<TKey, TValue> dictionary) => dictionary.GetEnumerator();
}

/// <summary>A view through which scripts read and change a dictionary.</summary>
internal sealed class DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>
    : DictionaryViewBase<IDictionary<TKey, TValue>, TKey, TValue, TKeyMarshaler, TValueMarshaler>,
        ILuaBinding<DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>
    where TKey : notnull
    where TKeyMarshaler : ILuaMarshaler<TKey>
    where TValueMarshaler : ILuaMarshaler<TValue>
{
    // What an entry takes beside its key and value, with its bucket, at most half used.
    private const int EntryOverhead = 24;

    private readonly HostGrowth _growth;

    private DictionaryView(LuaEngine engine)
        : base(engine, "dictionary") =>
        _growth = new HostGrowth(engine.Memory, static d => ((IDictionary<TKey, TValue>)d).Count, ViewElement<TValue>.IsLua ? MarkValues : null);

    public static DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler> Create(LuaEngine engine) => new(engine);

    protected override int CountOf(IDictionary<TKey, TValue> dictionary) => dictionary.Count;

    protected override bool TryGet(IDictionary<TKey, TValue> dictionary, TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value) =>
        dictionary.TryGetValue(key, out value);

    protected override IEnumerator<KeyValuePair<TKey, TValue>> Entries(IDictionary<TKey, TValue> dictionary) => dictionary.GetEnumerator();

    protected override void SetItem(IDictionary<TKey, TValue> self, LuaValue key, LuaAssignment value)
    {
        if (TryReplace(self, key, value))
        {
            return;
        }

        var reading = new LuaReading(Engine);
        if (!TKeyMarshaler.TryFromLua(ref reading, key, out var k))
        {
            value.Refuse($"each key must be {TKeyMarshaler.Expected}");
        }

        if (value.Value.IsNil)
        {
            if (self.TryGetValue(k, out var gone) && self.Remove(k))
            {
                _growth.Known(self)?.Removed(ViewElement<TValue>.SizeOf(gone) + ViewElement<TKey>.SizeOf(k) + PlaceSize);
            }

            return;
        }

        var item = value.Convert<TValue, TValueMarshaler>(out var size);
        if (self.TryGetValue(k, out var old))
        {
            var growth = ChargeReplaced(self, size);
            self[k] = item;
            growth?.Replaced(size, ViewElement<TValue>.SizeOf(old), self.Count);
        }
        else
        {
            size += reading.Bytes + PlaceSize;
            var growth = _growth.Charge(self, size);
            self[k] = item;
            growth.Added(size);
        }
    }

    // Assigns to an entry there is, without making a string of its key.
    private bool TryReplace(IDictionary<TKey, TValue> self, LuaValue key, LuaAssignment value)
    {
        if (value.Value.IsNil || !TryLookup(self, key, out var lookup))
        {
            return false;
        }

        Span<char> buffer = stackalloc char[MaxStackKey];
        var text = Decode(key, buffer);
        if (!lookup.TryGetValue(text, out var old))
        {
            return false;
        }

        var item = value.Convert<TValue, TValueMarshaler>(out var size);
        var growth = ChargeReplaced(self, size);
        lookup[text] = item;
        growth?.Replaced(size, ViewElement<TValue>.SizeOf(old), self.Count);
        return true;
    }

    // Null if the new value takes what the old one did, or nothing that can be told.
    private HostGrowth.Entry? ChargeReplaced(IDictionary<TKey, TValue> self, long size) =>
        RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() && (size > 0 || ViewElement<TValue>.IsSized) ? _growth.Charge(self, size) : null;

    private static long PlaceSize => ViewElement<TKey>.PlaceSize + ViewElement<TValue>.PlaceSize + EntryOverhead;

    internal override void MeasureMemory(MemoryTrace trace)
    {
        base.MeasureMemory(trace);
        _growth.MeasureMemory(trace);
    }

    private void MarkValues(object dictionary, MemoryTrace trace)
    {
        if (dictionary is Dictionary<TKey, TValue> entries)
        {
            trace.AddScan(entries.Count);
            foreach (var (_, item) in entries)
            {
                trace.Mark(LuaMarshal.ToLua<TValue, LuaValueMarshaler<TValue>>(Engine, item));
            }
        }
    }
}

internal static class ViewText
{
    public const string ReadOnly = "scripts can only read it";
}

/// <summary>What an element of a collection takes, as far as its type tells.</summary>
internal static class ViewElement<T>
{
    /// <summary>Whether it is a Lua value, which a measurement marks.</summary>
    public static readonly bool IsLua = typeof(T) == typeof(LuaValue) || typeof(LuaObject).IsAssignableFrom(typeof(T));

    /// <summary>Whether elements differ in size although a conversion counts nothing, as a null string and a Lua value do.</summary>
    public static readonly bool IsSized = IsLua || typeof(T) == typeof(string);

    /// <summary>Its place in a collection that keeps up to half its storage free.</summary>
    public static long PlaceSize => 2 * Unsafe.SizeOf<T>();

    /// <summary>What it takes beside its place, or null if only its conversion told.</summary>
    public static long? SizeOf(T item) =>
        typeof(T) == typeof(string) ? item is null ? 0 : MemoryBudget.TextBytes(Unsafe.As<T, string>(ref item).Length)
        : IsLua || !RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? 0
        : null;
}
