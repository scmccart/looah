using System.Runtime.CompilerServices;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// The semantics of each operation, written once (engine R2): coercion, arithmetic, comparison, length, indexing,
/// concatenation, and the metamethods each of them consults (§2.8). The interpreter takes the fast paths inline and
/// calls these for everything else; later tiers call the same methods.
/// </summary>
/// <remarks>
/// <para>
/// Methods that may call a metamethod take <c>frames</c>. When it is true (the interpreter) and the metamethod is a
/// Lua function, they push a frame for it and return false; the interpreter runs that frame and its return completes
/// the interrupted instruction (design D2). Otherwise they call the metamethod at once and return true, with the
/// result. A <c>register</c> argument is the operand's register in the running frame, used to name it in an error
/// message, or -1 when it isn't one.
/// </para>
/// </remarks>
internal static class LuaOps
{
    /// <summary>The most <c>__index</c> or <c>__newindex</c> steps before "loop in gettable" (MAXTAGLOOP).</summary>
    public const int MaxTagLoop = 100;

    /// <summary>A number, or a string that converts to one (§2.2.1).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ToNumber(LuaValue value, out double number)
    {
        if (value.IsNumber)
        {
            number = value.NumberUnchecked;
            return true;
        }

        return ToNumberSlow(value, out number);
    }

    private static bool ToNumberSlow(LuaValue value, out double number)
    {
        if (value.IsString)
        {
            return value.StringUnchecked.TryParseNumber(out number);
        }

        number = 0;
        return false;
    }

    /// <summary>Lua's <c>%</c>: <c>a - floor(a/b)*b</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double a, double b) => a - Math.Floor(a / b) * b;

    /// <summary>Arithmetic on two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Arith(OpCode op, double x, double y) => op switch
    {
        OpCode.Add => x + y,
        OpCode.Sub => x - y,
        OpCode.Mul => x * y,
        OpCode.Div => x / y,
        OpCode.Mod => Mod(x, y),
        OpCode.Pow => Math.Pow(x, y),
        OpCode.Unm => -x,
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <summary>The metatable of any value: a table's or userdata's own, or the engine's for the type.</summary>
    public static LuaTable? GetMetatable(LuaEngine engine, LuaValue value)
    {
        if (value.TryGetTable(out var table))
        {
            return table.Metatable;
        }

        if (value.TryGetUserdata(out var userdata))
        {
            return userdata.Metatable;
        }

        return engine.TypeMetatable(value.Type);
    }

    /// <summary>A value's metamethod for <paramref name="method"/>, or nil (luaT_gettmbyobj).</summary>
    public static LuaValue GetMetamethod(LuaEngine engine, LuaValue value, MetaMethod method) =>
        GetMetatable(engine, value)?.GetMetamethod(method) ?? default;

    // Raw access to one key, for Index and NewIndex: by the key alone, or first where a compiled instruction last found it.
    private interface IRawAccess
    {
        LuaValue Get(LuaTable table, LuaValue key);

        void Set(LuaTable table, LuaValue key, LuaValue value);
    }

    private readonly struct ByKey : IRawAccess
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public LuaValue Get(LuaTable table, LuaValue key) => table.RawGet(key);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Set(LuaTable table, LuaValue key, LuaValue value) => table.RawSet(key, value);
    }

    // The key is a string.
    private readonly ref struct BySite(ref FieldSite site) : IRawAccess
    {
        private readonly ref FieldSite _site = ref site;

        public LuaValue Get(LuaTable table, LuaValue key) => table.RawGet(key.StringUnchecked, ref _site);

        public void Set(LuaTable table, LuaValue key, LuaValue value) => table.RawSet(key.StringUnchecked, in value, ref _site);
    }

    /// <summary><c>t[key]</c> with <c>__index</c> (luaV_gettable).</summary>
    public static bool Index(LuaThread thread, LuaValue t, LuaValue key, int register, bool frames, out LuaValue result) =>
        Index(thread, t, key, register, frames, missed: false, default(ByKey), out result);

    /// <summary>
    /// <see cref="Index(LuaThread, LuaValue, LuaValue, int, bool, out LuaValue)"/> for a compiled instruction with a string
    /// constant. <paramref name="missed"/> says that <paramref name="t"/> is a table just found not to have the key.
    /// </summary>
    public static bool IndexField(
        LuaThread thread, LuaValue t, LuaValue key, int register, bool frames, bool missed, ref FieldSite site, out LuaValue result) =>
        Index(thread, t, key, register, frames, missed, new BySite(ref site), out result);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Index<TAccess>(
        LuaThread thread, LuaValue t, LuaValue key, int register, bool frames, bool missed, TAccess access, out LuaValue result)
        where TAccess : struct, IRawAccess, allows ref struct
    {
        for (var loop = 0; loop < MaxTagLoop; loop++)
        {
            LuaValue tm;
            if (t.TryGetTable(out var table))
            {
                var value = missed ? default : access.Get(table, key);
                missed = false;
                if (!value.IsNil || table.Metatable is not { } mt || (tm = mt.GetMetamethod(MetaMethod.Index)).IsNil)
                {
                    result = value;
                    return true;
                }
            }
            else if ((tm = GetMetamethod(thread.Engine, t, MetaMethod.Index)).IsNil)
            {
                LuaErrors.Type(thread, t, register, "index");
            }

            if (tm.IsFunction)
            {
                if (tm.AsObject() is MemberAccessor accessor)
                {
                    result = accessor.Binding.Index(thread, t, key);
                    return true;
                }

                return CallMeta(thread, tm, t, key, frames, aux: 0, out result);
            }

            t = tm;
            register = -1;
        }

        LuaErrors.Run(thread, "loop in gettable");
        result = default;
        return true;
    }

    /// <summary><c>t[key] = value</c> with <c>__newindex</c> (luaV_settable).</summary>
    public static bool NewIndex(LuaThread thread, LuaValue t, LuaValue key, LuaValue value, int register, bool frames) =>
        NewIndex(thread, t, key, value, register, frames, default(ByKey));

    /// <summary><see cref="NewIndex(LuaThread, LuaValue, LuaValue, LuaValue, int, bool)"/> for a compiled instruction with a string constant.</summary>
    public static bool NewIndexField(
        LuaThread thread, LuaValue t, LuaValue key, LuaValue value, int register, bool frames, ref FieldSite site) =>
        NewIndex(thread, t, key, value, register, frames, new BySite(ref site));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NewIndex<TAccess>(
        LuaThread thread, LuaValue t, LuaValue key, LuaValue value, int register, bool frames, TAccess access)
        where TAccess : struct, IRawAccess, allows ref struct
    {
        for (var loop = 0; loop < MaxTagLoop; loop++)
        {
            LuaValue tm;
            if (t.TryGetTable(out var table))
            {
                CheckKey(thread, key);
                if (table.Metatable is not { } mt || !access.Get(table, key).IsNil
                    || (tm = mt.GetMetamethod(MetaMethod.NewIndex)).IsNil)
                {
                    access.Set(table, key, value);
                    return true;
                }
            }
            else if ((tm = GetMetamethod(thread.Engine, t, MetaMethod.NewIndex)).IsNil)
            {
                LuaErrors.Type(thread, t, register, "index");
            }

            if (tm.IsFunction)
            {
                if (tm.AsObject() is MemberAccessor accessor)
                {
                    accessor.Binding.NewIndex(thread, t, key, value);
                    return true;
                }

                return CallMeta(thread, tm, t, key, value, frames);
            }

            t = tm;
            register = -1;
        }

        LuaErrors.Run(thread, "loop in settable");
        return true;
    }

    /// <summary>Raises PUC-Rio's positioned error for a nil or NaN table key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CheckKey(LuaThread thread, LuaValue key)
    {
        if (key.IsNil)
        {
            LuaErrors.Run(thread, "table index is nil");
        }

        if (key.IsNumber && double.IsNaN(key.NumberUnchecked))
        {
            LuaErrors.Run(thread, "table index is NaN");
        }
    }

    /// <summary>Arithmetic with coercion and metamethods (luaV_arith). <c>Unm</c> passes its operand twice, as 5.1 does.</summary>
    public static bool Arith(LuaThread thread, OpCode op, LuaValue a, int registerA, LuaValue b, int registerB, bool frames, out LuaValue result)
    {
        if (ToNumber(a, out var x) && ToNumber(b, out var y))
        {
            result = Arith(op, x, y);
            return true;
        }

        var method = MetaCache.EventOf(op) ?? throw new System.Diagnostics.UnreachableException();
        var tm = GetMetamethod(thread.Engine, a, method);
        if (tm.IsNil)
        {
            tm = GetMetamethod(thread.Engine, b, method);
        }

        if (tm.IsNil)
        {
            LuaErrors.Arithmetic(thread, a, registerA, b, registerB);
        }

        return CallMeta(thread, tm, a, b, frames, aux: 0, out result);
    }

    /// <summary><c>#v</c>: a string's length, a table's border, or <c>__len</c> for other types (Lua 5.1 ignores it for tables).</summary>
    public static bool Length(LuaThread thread, LuaValue value, int register, bool frames, out LuaValue result)
    {
        if (value.IsString)
        {
            result = value.StringUnchecked.Length;
            return true;
        }

        if (value.TryGetTable(out var table))
        {
            result = table.Length;
            return true;
        }

        var tm = GetMetamethod(thread.Engine, value, MetaMethod.Len);
        if (tm.IsNil)
        {
            LuaErrors.Type(thread, value, register, "get length of");
        }

        return CallMeta(thread, tm, value, default, frames, aux: 0, out result);
    }

    /// <summary>
    /// <c>a == b</c> (luaV_equalval). For tables and userdata with different identities, <c>__eq</c> is used only when
    /// both have the same one. When a frame is pushed, its truthiness is the answer.
    /// </summary>
    public static bool Equal(LuaThread thread, LuaValue a, LuaValue b, bool frames, out bool result)
    {
        if (LuaValue.RawEquals(a, b))
        {
            result = true;
            return true;
        }

        result = false;
        if (a.Type != b.Type || !(a.IsTable || a.IsUserdata))
        {
            return true;
        }

        var tm = EqualityMetamethod(GetMetatable(thread.Engine, a), GetMetatable(thread.Engine, b));
        if (tm.IsNil)
        {
            return true;
        }

        var done = CallMeta(thread, tm, a, b, frames, aux: 0, out var value);
        result = value.IsTruthy;
        return done;
    }

    // get_compTM: the metamethod both metatables agree on, or nil.
    private static LuaValue EqualityMetamethod(LuaTable? mt1, LuaTable? mt2)
    {
        if (mt1 is null)
        {
            return default;
        }

        var tm1 = mt1.GetMetamethod(MetaMethod.Eq);
        if (tm1.IsNil || ReferenceEquals(mt1, mt2))
        {
            return tm1;
        }

        if (mt2 is null)
        {
            return default;
        }

        var tm2 = mt2.GetMetamethod(MetaMethod.Eq);
        return !tm2.IsNil && LuaValue.RawEquals(tm1, tm2) ? tm1 : default;
    }

    /// <summary><c>a &lt; b</c> (luaV_lessthan): numbers, strings by bytes, or a shared <c>__lt</c>.</summary>
    public static bool LessThan(LuaThread thread, LuaValue a, LuaValue b, bool frames, out bool result)
    {
        if (a.Type != b.Type)
        {
            LuaErrors.Compare(thread, a, b);
        }

        if (a.IsNumber)
        {
            result = a.NumberUnchecked < b.NumberUnchecked;
            return true;
        }

        if (a.IsString)
        {
            result = a.StringUnchecked.CompareTo(b.StringUnchecked) < 0;
            return true;
        }

        var tm = OrderMetamethod(thread, a, b, MetaMethod.Lt);
        if (tm.IsNil)
        {
            LuaErrors.Compare(thread, a, b);
        }

        var done = CallMeta(thread, tm, a, b, frames, aux: 0, out var value);
        result = value.IsTruthy;
        return done;
    }

    /// <summary><c>a &lt;= b</c> (lessequal): as <see cref="LessThan"/>, with <c>__le</c>, or <c>not (b &lt; a)</c> through <c>__lt</c>.</summary>
    public static bool LessEqual(LuaThread thread, LuaValue a, LuaValue b, bool frames, out bool result)
    {
        if (a.Type != b.Type)
        {
            LuaErrors.Compare(thread, a, b);
        }

        if (a.IsNumber)
        {
            result = a.NumberUnchecked <= b.NumberUnchecked;
            return true;
        }

        if (a.IsString)
        {
            result = a.StringUnchecked.CompareTo(b.StringUnchecked) <= 0;
            return true;
        }

        LuaValue value;
        bool done;
        var tm = OrderMetamethod(thread, a, b, MetaMethod.Le);
        if (!tm.IsNil)
        {
            done = CallMeta(thread, tm, a, b, frames, aux: 0, out value);
            result = value.IsTruthy;
            return done;
        }

        tm = OrderMetamethod(thread, b, a, MetaMethod.Lt);
        if (tm.IsNil)
        {
            LuaErrors.Compare(thread, a, b);
        }

        // Aux 1: the frame's result is negated when it completes the comparison.
        done = CallMeta(thread, tm, b, a, frames, aux: 1, out value);
        result = !value.IsTruthy;
        return done;
    }

    // call_orderTM: both operands' metamethods must be the same value.
    private static LuaValue OrderMetamethod(LuaThread thread, LuaValue a, LuaValue b, MetaMethod method)
    {
        var tm1 = GetMetamethod(thread.Engine, a, method);
        if (tm1.IsNil)
        {
            return default;
        }

        var tm2 = GetMetamethod(thread.Engine, b, method);
        return LuaValue.RawEquals(tm1, tm2) ? tm1 : default;
    }

    /// <summary>
    /// Concatenates stack slots <paramref name="first"/> to <paramref name="last"/> right to left, leaving the result in
    /// <paramref name="first"/> (luaV_concat). Runs of strings and numbers are joined in one step; any other pair uses
    /// <c>__concat</c>. When a metamethod frame is pushed, its <c>Aux</c> is the slot its result belongs in, and the
    /// frame's return continues from there, so the progress lives in the registers (design D2).
    /// </summary>
    public static bool Concat(LuaThread thread, int first, int last, int registerBase, bool frames)
    {
        while (last > first)
        {
            var stack = thread.Stack;
            var a = stack[last - 1];
            var b = stack[last];
            if (!IsStringLike(a) || !IsStringLike(b))
            {
                var tm = GetMetamethod(thread.Engine, a, MetaMethod.Concat);
                if (tm.IsNil)
                {
                    tm = GetMetamethod(thread.Engine, b, MetaMethod.Concat);
                }

                if (tm.IsNil)
                {
                    LuaErrors.Concatenate(thread, a, last - 1 - registerBase, b, last - registerBase);
                }

                if (!CallMeta(thread, tm, a, b, frames, aux: last - 1, out var value))
                {
                    return false;
                }

                thread.Stack[last - 1] = value;
                last--;
                continue;
            }

            // n: how many slots ending at last hold strings or numbers (at least the two just checked).
            var n = 2;
            while (last - n >= first && IsStringLike(stack[last - n]))
            {
                n++;
            }

            stack[last - n + 1] = Join(thread, stack, last - n + 1, n);
            last -= n - 1;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsStringLike(LuaValue v) => v.IsString || v.IsNumber;

    /// <summary>
    /// Joins the <paramref name="count"/> strings and numbers from <paramref name="first"/> in <paramref name="stack"/>
    /// (numbers as <c>%.14g</c>) into one string, through the engine's cache.
    /// </summary>
    /// <remarks>The parts aren't passed as a span: with a stackalloc in the method, every call would stall (D-083).</remarks>
    [SkipLocalsInit]
    private static LuaString Join(LuaThread thread, LuaValue[] stack, int first, int count)
    {
        var strings = thread.Engine.Strings;
        var parts = stack.AsSpan(first, count);
        if (parts.Length == 2 && parts[0].IsString && parts[1].IsString)
        {
            return strings.Concat(parts[0].StringUnchecked, parts[1].StringUnchecked);
        }

        // The length at most, taking each number as long as any can be. Only if that is too much for the buffer is the
        // exact length found, which formats each number twice.
        const int BufferSize = 256;
        Span<byte> buffer = stackalloc byte[BufferSize];
        long length = 0;
        foreach (ref readonly var part in parts)
        {
            length += part.IsString ? part.StringUnchecked.Length : NumberFormatter.MaxLength;
        }

        if (length > BufferSize)
        {
            length = 0;
            foreach (ref readonly var part in parts)
            {
                length += part.IsString ? part.StringUnchecked.Length : NumberFormatter.Format(part.NumberUnchecked, buffer);
            }
        }

        if (length <= BufferSize)
        {
            var written = Fill(parts, buffer);
            CheckJoined(thread, written);
            return strings.Get(buffer[..written]);
        }

        // Too long to share, so the array becomes the string, with no second copy.
        CheckJoined(thread, length);
        strings.Memory?.Charge(MemoryBudget.StringBytes((int)length));
        var bytes = new byte[length];
        Fill(parts, bytes);
        return new LuaString(bytes);

        static int Fill(ReadOnlySpan<LuaValue> parts, Span<byte> buffer)
        {
            var at = 0;
            foreach (ref readonly var part in parts)
            {
                if (part.IsString)
                {
                    part.StringUnchecked.AsSpan().CopyTo(buffer[at..]);
                    at += part.StringUnchecked.Length;
                }
                else
                {
                    at += NumberFormatter.Format(part.NumberUnchecked, buffer[at..]);
                }
            }

            return at;
        }

        static void CheckJoined(LuaThread thread, long length)
        {
            if (length > thread.Engine.Strings.MaxLength)
            {
                LuaErrors.Run(thread, "string length overflow");
            }
        }
    }

    /// <summary>A value as a string for concatenation or <c>tostring</c> of numbers: strings as they are, numbers formatted.</summary>
    public static bool ToStringCoerce(LuaEngine engine, LuaValue value, out LuaString text)
    {
        if (value.IsString)
        {
            text = value.StringUnchecked;
            return true;
        }

        if (value.IsNumber)
        {
            text = NumberFormatter.ToLuaString(value.NumberUnchecked, engine.Strings);
            return true;
        }

        text = LuaString.Empty;
        return false;
    }

    // Calls a binary metamethod for one result: as a frame (returns false) or at once.
    private static bool CallMeta(LuaThread thread, LuaValue tm, LuaValue a, LuaValue b, bool frames, int aux, out LuaValue result)
    {
        if (frames && tm.AsObject() is LuaClosure closure)
        {
            Interpreter.PushMetaFrame(thread, closure, a, b, default, nargs: 2, results: 1, aux);
            result = default;
            return false;
        }

        result = Interpreter.CallNow(thread, tm, a, b, default, nargs: 2, results: 1);
        return true;
    }

    // __newindex: three arguments, no result.
    private static bool CallMeta(LuaThread thread, LuaValue tm, LuaValue t, LuaValue key, LuaValue value, bool frames)
    {
        if (frames && tm.AsObject() is LuaClosure closure)
        {
            Interpreter.PushMetaFrame(thread, closure, t, key, value, nargs: 3, results: 0, aux: 0);
            return false;
        }

        Interpreter.CallNow(thread, tm, t, key, value, nargs: 3, results: 0);
        return true;
    }
}
