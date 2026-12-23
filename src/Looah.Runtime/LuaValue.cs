using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A Lua value: nil, a boolean, a number, or a reference to a <see cref="LuaObject"/>. It is 16 bytes, copying it
/// never allocates, and <c>default</c> is nil (D-009).
/// </summary>
/// <remarks>
/// <para>
/// Scalars are NaN-boxed in <see cref="_bits"/>: a number is its IEEE 754 bits, every NaN made the one positive quiet
/// NaN, and the other kinds are tags among the negative quiet NaNs that numbers then never use. The stored bits are the
/// decoded bits XOR <see cref="Key"/>, so all-zero is nil. A reference also keeps its kind in the tag, so asking for a
/// value's type reads only the value (design D1). The layout stays inside this type and its helpers (engine R11).
/// </para>
/// <para>
/// Values aren't thread-safe: a torn write could pair one value's kind with another's object. Engines are
/// single-threaded (engine R8), so this can only happen to a host that shares values between threads without a lock.
/// </para>
/// <para>
/// <see cref="op_Equality"/> and <see cref="RawEquals"/> are Lua's raw equality, in which NaN isn't equal to itself.
/// <see cref="Equals(LuaValue)"/> differs only there, as <see cref="double.Equals(double)"/> does, so that the value
/// works as a .NET dictionary key.
/// </para>
/// </remarks>
public readonly struct LuaValue : IEquatable<LuaValue>
{
    // Decoded tags: negative quiet NaNs, which a number never has after canonicalisation. The low bits are the tag code.
    private const ulong TagBase = 0xFFF8_0000_0000_0000UL;
    private const ulong FalseTag = TagBase | 0;
    private const ulong NilTag = TagBase | 1;
    private const ulong TrueTag = TagBase | 2;
    private const ulong Key = NilTag;
    private const ulong CanonicalNaN = 0x7FF8_0000_0000_0000UL;

    // Stored forms of the scalar tags: nil is 0 and false is 1, so "nil or false" is one compare.
    private const ulong StoredNil = 0;
    private const ulong StoredFalse = FalseTag ^ Key;
    private const ulong StoredTrue = TrueTag ^ Key;

    // A reference's tag code is its LuaType, which keeps clear of the scalar codes 0 to 2.
    private const ulong StoredString = (TagBase | (ulong)LuaType.String) ^ Key;
    private const ulong StoredTable = (TagBase | (ulong)LuaType.Table) ^ Key;
    private const ulong StoredFunction = (TagBase | (ulong)LuaType.Function) ^ Key;
    private const ulong StoredThread = (TagBase | (ulong)LuaType.Thread) ^ Key;
    private const ulong StoredUserdata = (TagBase | (ulong)LuaType.Userdata) ^ Key;

    // Type by tag code. Codes 0 and 2 are false and true; 1 is nil; 3 to 7 are the reference types.
    private static ReadOnlySpan<byte> TypeByCode =>
    [
        (byte)LuaType.Boolean, (byte)LuaType.Nil, (byte)LuaType.Boolean, (byte)LuaType.String,
        (byte)LuaType.Table, (byte)LuaType.Function, (byte)LuaType.Thread, (byte)LuaType.Userdata,
    ];

    // Invariant: _ref is non-null exactly when the tag is a reference type, and its runtime type is that type's class.
    // Only the constructors below pair a tag with an object, so the Unsafe.As casts after a tag check are sound.
    private readonly LuaObject? _ref;
    private readonly ulong _bits;

    private LuaValue(LuaObject? reference, ulong stored)
    {
        _ref = reference;
        _bits = stored;
    }

    /// <summary>Creates a number. Every NaN becomes the same NaN; every other double keeps its bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaValue(double number)
        : this(null, Encode(number))
    {
    }

    // A number's stored bits: every NaN as the one NaN, then the key.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Encode(double number) =>
        (double.IsNaN(number) ? CanonicalNaN : BitConverter.DoubleToUInt64Bits(number)) ^ Key;

    /// <summary>Creates a boolean.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaValue(bool boolean)
    {
        _ref = null;
        _bits = boolean ? StoredTrue : StoredFalse;
    }

    /// <summary>Creates a string value, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaString? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : StoredString;
    }

    /// <summary>Creates a table value, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaTable? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : StoredTable;
    }

    /// <summary>Creates a function value, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaFunction? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : StoredFunction;
    }

    /// <summary>Creates a thread value, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaThread? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : StoredThread;
    }

    /// <summary>Creates a userdata value, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaUserdata? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : StoredUserdata;
    }

    /// <summary>Creates a value for any Lua object, or nil if <paramref name="value"/> is null.</summary>
    public LuaValue(LuaObject? value)
    {
        _ref = value;
        _bits = value is null ? StoredNil : (TagBase | (ulong)value.Type) ^ Key;
    }

    /// <summary>nil, the same as <c>default</c>.</summary>
    public static LuaValue Nil => default;

    /// <summary>The boolean <c>true</c>.</summary>
    public static LuaValue True => new(null, StoredTrue);

    /// <summary>The boolean <c>false</c>.</summary>
    public static LuaValue False => new(null, StoredFalse);

    /// <summary>The value's Lua type.</summary>
    public LuaType Type
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var decoded = _bits ^ Key;
            return decoded < TagBase ? LuaType.Number : (LuaType)TypeByCode[(int)(decoded & 7)];
        }
    }

    /// <summary>The name Lua's <c>type</c> function gives this value's type.</summary>
    public string TypeName => Type.Name();

    /// <summary>Whether the value is nil.</summary>
    public bool IsNil => _bits == StoredNil;

    /// <summary>Whether the value is a boolean.</summary>
    public bool IsBoolean => _bits is StoredFalse or StoredTrue;

    /// <summary>Whether the value is a number.</summary>
    public bool IsNumber
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_bits ^ Key) < TagBase;
    }

    /// <summary>Whether the value is a string.</summary>
    public bool IsString => _bits == StoredString;

    /// <summary>Whether the value is a table.</summary>
    public bool IsTable => _bits == StoredTable;

    /// <summary>Whether the value is a function.</summary>
    public bool IsFunction => _bits == StoredFunction;

    /// <summary>Whether the value is a thread.</summary>
    public bool IsThread => _bits == StoredThread;

    /// <summary>Whether the value is userdata.</summary>
    public bool IsUserdata => _bits == StoredUserdata;

    /// <summary>Lua's truth (§2.4.4): false for nil and <c>false</c>, true for everything else, 0 and "" included.</summary>
    public bool IsTruthy
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _bits > StoredFalse;
    }

    /// <summary>Lua's falsehood: true only for nil and <c>false</c>.</summary>
    public bool IsFalsy => _bits <= StoredFalse;

    /// <summary>The number, which must be one. Its bits are as stored, except that every NaN reads as one NaN.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a number.</exception>
    public double AsNumber()
    {
        if (!IsNumber)
        {
            LuaThrow.WrongType(LuaType.Number, Type);
        }

        return NumberUnchecked;
    }

    /// <summary>The boolean, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a boolean.</exception>
    public bool AsBoolean()
    {
        if (!IsBoolean)
        {
            LuaThrow.WrongType(LuaType.Boolean, Type);
        }

        return _bits == StoredTrue;
    }

    /// <summary>The string, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a string.</exception>
    public LuaString AsString() => IsString ? Unsafe.As<LuaString>(_ref!) : Wrong<LuaString>(LuaType.String);

    /// <summary>The table, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a table.</exception>
    public LuaTable AsTable() => IsTable ? Unsafe.As<LuaTable>(_ref!) : Wrong<LuaTable>(LuaType.Table);

    /// <summary>The function, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a function.</exception>
    public LuaFunction AsFunction() => IsFunction ? Unsafe.As<LuaFunction>(_ref!) : Wrong<LuaFunction>(LuaType.Function);

    /// <summary>The thread, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't a thread.</exception>
    public LuaThread AsThread() => IsThread ? Unsafe.As<LuaThread>(_ref!) : Wrong<LuaThread>(LuaType.Thread);

    /// <summary>The userdata, which must be one.</summary>
    /// <exception cref="InvalidOperationException">The value isn't userdata.</exception>
    public LuaUserdata AsUserdata() => IsUserdata ? Unsafe.As<LuaUserdata>(_ref!) : Wrong<LuaUserdata>(LuaType.Userdata);

    /// <summary>The object behind a reference value, or null for nil, booleans and numbers.</summary>
    public LuaObject? AsObject() => _ref;

    /// <summary>Gets the number if the value is one.</summary>
    public bool TryGetNumber(out double number)
    {
        number = IsNumber ? NumberUnchecked : 0;
        return IsNumber;
    }

    /// <summary>Gets the boolean if the value is one.</summary>
    public bool TryGetBoolean(out bool boolean)
    {
        boolean = _bits == StoredTrue;
        return IsBoolean;
    }

    /// <summary>Gets the string if the value is one.</summary>
    public bool TryGetString([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LuaString? value) => TryGet(StoredString, out value);

    /// <summary>Gets the table if the value is one.</summary>
    public bool TryGetTable([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LuaTable? value) => TryGet(StoredTable, out value);

    /// <summary>Gets the function if the value is one.</summary>
    public bool TryGetFunction([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LuaFunction? value) => TryGet(StoredFunction, out value);

    /// <summary>Gets the thread if the value is one.</summary>
    public bool TryGetThread([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LuaThread? value) => TryGet(StoredThread, out value);

    /// <summary>Gets the userdata if the value is one.</summary>
    public bool TryGetUserdata([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LuaUserdata? value) => TryGet(StoredUserdata, out value);

    /// <summary>
    /// Stores a number into <paramref name="slot"/> field by field. Assigning a new value goes through a stack
    /// temporary in the interpreter's large loop, where the JIT doesn't promote it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void StoreNumber(ref LuaValue slot, double number)
    {
        // Sound: a null reference with a number's stored bits is exactly what the double constructor makes, so the
        // invariant above holds after both writes, and nothing reads the slot between them.
        Unsafe.AsRef(in slot._ref) = null;
        Unsafe.AsRef(in slot._bits) = Encode(number);
    }

    /// <summary>The number without a type check, for callers that have just checked <see cref="IsNumber"/>.</summary>
    internal double NumberUnchecked
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => BitConverter.UInt64BitsToDouble(_bits ^ Key);
    }

    /// <summary>The string without a type check, for callers that have just checked <see cref="IsString"/>.</summary>
    internal LuaString StringUnchecked
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Unsafe.As<LuaString>(_ref!);
    }

    /// <summary>Lua's raw equality (§2.5.2): numbers by value, strings by content, other references by identity.</summary>
    public static bool RawEquals(LuaValue a, LuaValue b)
    {
        if (a.IsNumber)
        {
            return b.IsNumber && a.NumberUnchecked == b.NumberUnchecked;
        }

        if (a._bits != b._bits)
        {
            return false;
        }

        return ReferenceEquals(a._ref, b._ref)
            || (a._bits == StoredString && Unsafe.As<LuaString>(a._ref!).Equals(Unsafe.As<LuaString>(b._ref!)));
    }

    /// <summary>Lua's raw equality. See <see cref="RawEquals"/>.</summary>
    public static bool operator ==(LuaValue a, LuaValue b) => RawEquals(a, b);

    /// <summary>The negation of Lua's raw equality.</summary>
    public static bool operator !=(LuaValue a, LuaValue b) => !RawEquals(a, b);

    /// <summary>Raw equality, except that NaN equals NaN, as for <see cref="double.Equals(double)"/>.</summary>
    public bool Equals(LuaValue other) => RawEquals(this, other) || (IsNumber && other.IsNumber && double.IsNaN(NumberUnchecked) && double.IsNaN(other.NumberUnchecked));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is LuaValue other && Equals(other);

    /// <summary>A hash that agrees with both equalities: 0 and -0 hash alike, strings by content.</summary>
    /// <remarks>
    /// A script can build any number of strings or numbers with one hash. looah's tables bound what that costs (D-082); a
    /// host's own dictionary with keys from a script does not, unless its comparer hashes them another way.
    /// </remarks>
    public override int GetHashCode()
    {
        if (IsNumber)
        {
            // double.GetHashCode hashes 0 and -0 alike, and every NaN alike.
            return NumberUnchecked.GetHashCode();
        }

        return _bits switch
        {
            StoredNil => 0,
            StoredFalse => 1,
            StoredTrue => 2,
            StoredString => Unsafe.As<LuaString>(_ref!).GetHashCode(),
            _ => RuntimeHelpers.GetHashCode(_ref!),
        };
    }

    /// <summary>
    /// Text for the value as Lua's <c>tostring</c> gives it without metamethods: numbers as <c>%.14g</c>, strings as
    /// UTF-8, and other references as their type and an identity.
    /// </summary>
    public override string ToString() => Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => _bits == StoredTrue ? "true" : "false",
        LuaType.Number => NumberFormatter.ToString(NumberUnchecked),
        LuaType.String or LuaType.Table or LuaType.Function or LuaType.Thread or LuaType.Userdata => _ref!.ToString()!,
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <summary>A number.</summary>
    public static implicit operator LuaValue(double number) => new(number);

    /// <summary>A boolean.</summary>
    public static implicit operator LuaValue(bool boolean) => new(boolean);

    /// <summary>A string, or nil for null.</summary>
    public static implicit operator LuaValue(LuaString? value) => new(value);

    /// <summary>A table, or nil for null.</summary>
    public static implicit operator LuaValue(LuaTable? value) => new(value);

    /// <summary>A function, or nil for null.</summary>
    public static implicit operator LuaValue(LuaFunction? value) => new(value);

    /// <summary>A thread, or nil for null.</summary>
    public static implicit operator LuaValue(LuaThread? value) => new(value);

    /// <summary>A userdata, or nil for null.</summary>
    public static implicit operator LuaValue(LuaUserdata? value) => new(value);

    private bool TryGet<T>(ulong stored, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? value)
        where T : LuaObject
    {
        if (_bits == stored)
        {
            value = Unsafe.As<T>(_ref!);
            return true;
        }

        value = null;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private T Wrong<T>(LuaType expected)
    {
        LuaThrow.WrongType(expected, Type);
        return default!;
    }
}
