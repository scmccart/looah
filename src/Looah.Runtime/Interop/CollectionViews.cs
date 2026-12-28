using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

/// <summary>What can be read of a view whether or not scripts can change it.</summary>
internal static class Views
{
    /// <summary>The list that <paramref name="value"/> is a view of either kind of, with these elements.</summary>
    public static bool TryRead<T, TMarshaler>(LuaEngine engine, LuaValue value, [NotNullWhen(true)] out IEnumerable<T>? items, out int count)
        where TMarshaler : ILuaMarshaler<T>
    {
        (items, count) = engine.Binding<ListView<T, TMarshaler>>().TryFromLua(value, out var writable) ? (writable, writable.Count)
            : engine.Binding<ReadOnlyListView<T, TMarshaler>>().TryFromLua(value, out var fixedItems) ? (fixedItems, fixedItems.Count)
            : ((IEnumerable<T>?)null, 0);
        return items is not null;
    }

    /// <summary>The dictionary that <paramref name="value"/> is a view of either kind of, with these entries.</summary>
    public static bool TryRead<TKey, TValue, TKeyMarshaler, TValueMarshaler>(
        LuaEngine engine, LuaValue value, [NotNullWhen(true)] out IEnumerable<KeyValuePair<TKey, TValue>>? entries, out int count)
        where TKey : notnull
        where TKeyMarshaler : ILuaMarshaler<TKey>
        where TValueMarshaler : ILuaMarshaler<TValue>
    {
        (entries, count) = engine.Binding<DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>().TryFromLua(value, out var writable) ? (writable, writable.Count)
            : engine.Binding<ReadOnlyDictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler>>().TryFromLua(value, out var fixedEntries) ? (fixedEntries, fixedEntries.Count)
            : ((IEnumerable<KeyValuePair<TKey, TValue>>?)null, 0);
        return entries is not null;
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

    private ListView(LuaEngine engine)
        : base(engine, "list")
    {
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

        var item = value.Convert<T, TMarshaler>(ViewElement<T>.IsNoted, out var made);
        if (index == count)
        {
            Add(self, count, item, made);
            return;
        }

        if (Engine.Growth.Prepare(self, ListKind<T>.Instance, count, 0, item, made) is not { } growth)
        {
            self[index] = item;
            return;
        }

        // Noted first, as a list that tells others it changed may call a script, or throw after it has changed.
        var taken = growth.Replaced(ViewElement<T>.SizeOf(item, made), ViewElement<T>.SizeOf(self[index]), count);
        try
        {
            self[index] = item;
        }
        catch
        {
            growth.Restore(taken);
            throw;
        }
    }

    private void Add(IList<T> list, int index, T item, in Made made)
    {
        // The conversion may have called the host, and so changed it.
        var count = list.Count;
        var grows = ListKind<T>.GrowthOf(list);
        if (Engine.Growth.Prepare(list, ListKind<T>.Instance, count, grows, item, made) is not { } growth)
        {
            Put(list, index, count, item);
            return;
        }

        var size = ViewElement<T>.SizeOf(item, made);
        growth.Added(size, 0, grows, count + 1);
        try
        {
            Put(list, index, count, item);
        }
        catch when (list.Count <= count)
        {
            growth.Removed(size, 0, count);
            throw;
        }

        static void Put(IList<T> list, int index, int count, T item)
        {
            if (index == count)
            {
                list.Add(item);
            }
            else
            {
                list.Insert(index, item);
            }
        }
    }

    // As table.insert: v:insert(x) or v:insert(position, x).
    private int Insert(ref LuaCallContext c)
    {
        var list = Self(ref c);
        var count = list.Count;
        if (c.ArgumentCount is not (2 or 3))
        {
            c.ThrowError("wrong number of arguments to 'insert'");
        }

        var position = c.ArgumentCount == 2 ? count + 1L : c.CheckInteger(1);
        if (position < 1 || position > count + 1L)
        {
            c.ThrowArgumentError(1, "position out of bounds");
        }

        if (list.IsReadOnly)
        {
            c.ThrowError(FixedSize);
        }

        var item = c.Argument<T, TMarshaler>(c.ArgumentCount - 1, ViewElement<T>.IsNoted, out var made);
        Add(list, (int)position - 1, item, made);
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
            c.ThrowError(FixedSize);
        }

        var index = (int)position - 1;
        var item = list[index];
        var removed = ToLua(item);
        var count = list.Count;
        try
        {
            list.RemoveAt(index);
        }
        finally
        {
            if (Engine.Growth.Known(list) is { } growth && list.Count is var left && left < count)
            {
                growth.Removed(ViewElement<T>.SizeOf(item), 0, left);
            }
        }

        return c.Return(removed);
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

    protected abstract bool TryGet(TDictionary dictionary, TKey key, [MaybeNullWhen(false)] out TValue value);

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

    [SkipLocalsInit]
    private bool TryFind(TDictionary self, LuaValue key, [MaybeNullWhen(false)] out TValue value)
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
            && self.GetType() == typeof(Dictionary<string, TValue>))
        {
            // Not one derived from it, which may implement the interface its own way.
            var strings = Unsafe.As<Dictionary<string, TValue>>(self);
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

    private sealed class Cursor(IEnumerator<KeyValuePair<TKey, TValue>> entries) : ILuaMemoryHolder
    {
        // About what .NET's enumerators take: the largest is that of a sorted dictionary, which has a stack.
        private const int Size = 256;

        public void MeasureMemory(LuaMemoryMeter meter) => meter.AddBytes(Size);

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

    protected override bool TryGet(IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, [MaybeNullWhen(false)] out TValue value) =>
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
    private DictionaryView(LuaEngine engine)
        : base(engine, "dictionary")
    {
    }

    public static DictionaryView<TKey, TValue, TKeyMarshaler, TValueMarshaler> Create(LuaEngine engine) => new(engine);

    protected override int CountOf(IDictionary<TKey, TValue> dictionary) => dictionary.Count;

    protected override bool TryGet(IDictionary<TKey, TValue> dictionary, TKey key, [MaybeNullWhen(false)] out TValue value) =>
        dictionary.TryGetValue(key, out value);

    protected override IEnumerator<KeyValuePair<TKey, TValue>> Entries(IDictionary<TKey, TValue> dictionary) => dictionary.GetEnumerator();

    protected override void SetItem(IDictionary<TKey, TValue> self, LuaValue key, LuaAssignment value)
    {
        if (TrySetShort(self, key, value))
        {
            return;
        }

        var reading = new LuaReading(Engine);
        reading.BeginMade(holds: !ViewElement<TKey>.IsLua);
        if (!TKeyMarshaler.TryFromLua(ref reading, key, out var k))
        {
            value.Refuse($"each key must be {TKeyMarshaler.Expected}");
        }

        if (value.Value.IsNil)
        {
            Remove(self, k);
            return;
        }

        var item = value.Convert<TValue, TValueMarshaler>(ViewElement<TValue>.IsNoted, out var made);
        if (!self.TryGetValue(k, out var old))
        {
            Add(self, k, reading.EndMade(default, apart: false), item, made);
            return;
        }

        var count = self.Count;
        if (Engine.Growth.Prepare(self, DictionaryKind<TKey, TValue>.Instance, count, 0, item, made) is not { } growth)
        {
            self[k] = item;
            return;
        }

        var taken = growth.Replaced(ViewElement<TValue>.SizeOf(item, made), ViewElement<TValue>.SizeOf(old), count);
        try
        {
            self[k] = item;
        }
        catch
        {
            growth.Restore(taken);
            throw;
        }
    }

    private void Remove(IDictionary<TKey, TValue> self, TKey key)
    {
        if (!self.TryGetValue(key, out var gone))
        {
            return;
        }

        var count = self.Count;
        try
        {
            self.Remove(key);
        }
        finally
        {
            if (Engine.Growth.Known(self) is { } growth && self.Count is var left && left < count)
            {
                growth.Removed(ViewElement<TValue>.SizeOf(gone), ViewElement<TKey>.SizeOf(key) ?? 0, left);
            }
        }
    }

    private void Add(IDictionary<TKey, TValue> self, TKey key, in Made keyMade, TValue item, in Made made)
    {
        Engine.Growth.RefuseUnmarked(self, DictionaryKind<TKey, TValue>.Instance, key, keyMade);
        var count = self.Count;
        var grows = DictionaryKind<TKey, TValue>.GrowthOf(self);

        // At least 1 if it isn't a plain value, so that there is an entry by which a measurement finds a Lua value.
        var keySize = ViewElement<TKey>.IsNoted ? Math.Max(1, ViewElement<TKey>.IsObject ? keyMade.Bytes : ViewElement<TKey>.SizeOf(key, keyMade)) : 0;
        if (Engine.Growth.Prepare(self, DictionaryKind<TKey, TValue>.Instance, count, grows, item, made, keySize) is not { } growth)
        {
            self[key] = item;
            return;
        }

        var size = ViewElement<TValue>.SizeOf(item, made);
        growth.Added(size, keySize, grows, count + 1);
        try
        {
            self[key] = item;
        }
        catch when (self.Count <= count)
        {
            growth.Removed(size, keySize, count);
            throw;
        }
    }

    // Changes the entry of a short string key, and makes a .NET string of it only if the entry is new.
    [SkipLocalsInit]
    private bool TrySetShort(IDictionary<TKey, TValue> self, LuaValue key, LuaAssignment value)
    {
        if (!TryLookup(self, key, out var lookup))
        {
            return false;
        }

        Span<char> buffer = stackalloc char[MaxStackKey];
        var text = Decode(key, buffer);
        if (value.Value.IsNil)
        {
            if (lookup.Remove(text, out var known, out var gone))
            {
                Engine.Growth.Known(self)?.Removed(ViewElement<TValue>.SizeOf(gone), MemoryBudget.TextBytes(known.Length), lookup.Dictionary.Count);
            }

            return true;
        }

        // Before the entry is looked up: it may run a host's marshaler.
        var item = value.Convert<TValue, TValueMarshaler>(ViewElement<TValue>.IsNoted, out var made);
        ref var place = ref CollectionsMarshal.GetValueRefOrNullRef(lookup, text);
        if (Unsafe.IsNullRef(ref place))
        {
            var name = new string(text);
            Add(self, Unsafe.As<string, TKey>(ref name), default, item, made);   // TryLookup accepts only string keys
            return true;
        }

        // Nothing here changes the dictionary, so the place stays valid.
        var growth = Engine.Growth.Prepare(self, DictionaryKind<TKey, TValue>.Instance, lookup.Dictionary.Count, 0, item, made);
        growth?.Replaced(ViewElement<TValue>.SizeOf(item, made), ViewElement<TValue>.SizeOf(place), lookup.Dictionary.Count);
        place = item;
        return true;
    }
}

internal static class ViewText
{
    public const string ReadOnly = "scripts can only read it";
}
