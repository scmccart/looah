using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

// What generated code uses for overloads, and for parameters that aren't one argument each (D-091).
public ref partial struct LuaCallContext
{
    // The types a message lists at most: a script can pass a million arguments.
    private const int ShownTypes = 8;

    /// <summary>
    /// The number of arguments up to the last that isn't nil. Overloads are chosen by it, as a script that passes on an
    /// optional argument passes nil for a missing one.
    /// </summary>
    public readonly int GivenCount
    {
        get
        {
            var count = ArgumentCount;
            while (count > 0 && this[count - 1].IsNil)
            {
                count--;
            }

            return count;
        }
    }

    /// <summary>As <see cref="Argument{T}(int)"/>, or false if the argument doesn't convert: to choose an overload.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool TryArgument<T>(int index, [MaybeNullWhen(false)] out T result)
    {
        var value = this[index];
        if (!LuaConvert<T>.TryFromLua(Engine, value, out result))
        {
            return false;
        }

        Engine.KeepConverted(value, result);
        return true;
    }

    /// <summary>As <see cref="Argument{T, TMarshaler}(int)"/>, or false if the argument doesn't convert: to choose an overload.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool TryArgument<T, TMarshaler>(int index, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(Engine);
        if (!TMarshaler.TryFromLua(ref reading, this[index], out result))
        {
            return false;
        }

        reading.KeepResult(result);
        return true;
    }

    /// <summary>The arguments from <paramref name="index"/> to the last that isn't nil, converted, in a new array.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (number expected, got T)".</exception>
    public readonly T[] Rest<T, TMarshaler>(int index)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(Engine);
        if (!TryRest<T, TMarshaler>(ref reading, index, out var result, out var failed))
        {
            ConversionError(failed, reading.Failure, TMarshaler.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="Rest{T, TMarshaler}(int)"/>, or false if an argument doesn't convert: to choose an overload.</summary>
    public readonly bool TryRest<T, TMarshaler>(int index, [NotNullWhen(true)] out T[]? result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(Engine);
        return TryRest<T, TMarshaler>(ref reading, index, out result, out _);
    }

    private readonly bool TryRest<T, TMarshaler>(ref LuaReading reading, int index, [NotNullWhen(true)] out T[]? result, out int failed)
        where TMarshaler : ILuaMarshaler<T>
    {
        result = null;
        failed = index;
        var count = Math.Max(0, GivenCount - index);
        if (count > 0 && !LuaSequence.TryTake<T>(ref reading, count))
        {
            return false;
        }

        T[] items = count == 0 ? [] : new T[count];
        if (!LuaSpanArgument<T, TMarshaler>.TryFillRest(ref reading, in this, index, items, out failed))
        {
            return false;
        }

        reading.Keep(items, 0);
        result = items;
        return true;
    }

    /// <summary>
    /// The arguments from <paramref name="index"/> to the last that isn't nil, converted, in a buffer. Dispose of the result.
    /// </summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (number expected, got T)".</exception>
    public readonly LuaSpanArgument<T, TMarshaler> RestSpan<T, TMarshaler>(int index)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(Engine);
        if (!LuaSpanArgument<T, TMarshaler>.TryReadRest(ref reading, in this, index, out var result, out var failed))
        {
            ConversionError(failed, reading.Failure, TMarshaler.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="RestSpan"/>, or false if an argument doesn't convert: to choose an overload.</summary>
    public readonly bool TryRestSpan<T, TMarshaler>(int index, out LuaSpanArgument<T, TMarshaler> result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(Engine);
        return LuaSpanArgument<T, TMarshaler>.TryReadRest(ref reading, in this, index, out result, out _);
    }

    /// <summary>Argument <paramref name="index"/>, a list, with its items converted in a buffer. Dispose of the result.</summary>
    /// <param name="index">The argument.</param>
    /// <param name="stored">Whether <see cref="LuaSpanArgument{T, TMarshaler}.Store"/> will be called, which takes a table.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (list expected, got T)", or with the item that is wrong.</exception>
    public readonly LuaSpanArgument<T, TMarshaler> SpanArgument<T, TMarshaler>(int index, bool stored)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(Engine);
        if (!LuaSpanArgument<T, TMarshaler>.TryRead(ref reading, this[index], stored, out var result))
        {
            ConversionError(index, reading.Failure, LuaSequence.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="SpanArgument"/>, or false if the argument doesn't convert: to choose an overload.</summary>
    public readonly bool TrySpanArgument<T, TMarshaler>(int index, bool stored, out LuaSpanArgument<T, TMarshaler> result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(Engine);
        return LuaSpanArgument<T, TMarshaler>.TryRead(ref reading, this[index], stored, out result);
    }

    /// <summary>
    /// Whether argument <paramref name="index"/> is the name of a type, for a generic method. A type with a binding is
    /// asked there (<see cref="LuaObjectBinding.IsTypeArgument"/>), as its class object names it too.
    /// </summary>
    /// <param name="index">The argument.</param>
    /// <param name="name">The name, as UTF-8.</param>
    public readonly bool IsTypeArgument(int index, ReadOnlySpan<byte> name)
    {
        var value = this[index];
        return value.IsString && value.StringUnchecked.AsSpan().SequenceEqual(name);
    }

    /// <summary>Checks that argument <paramref name="index"/> is the name of a type (<see cref="IsTypeArgument"/>).</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (type int expected, got T)".</exception>
    public readonly void TypeArgument(int index, ReadOnlySpan<byte> name)
    {
        if (!IsTypeArgument(index, name))
        {
            TypeError(index, "type " + LuaString.Utf8.GetString(name));
        }
    }

    /// <summary>
    /// Raises the error of a call that no overload takes: "no overload of 'set' takes (boolean): expected (integer) or
    /// (string)".
    /// </summary>
    /// <param name="name">The method.</param>
    /// <param name="first">The first argument to name, after the object a method is called on.</param>
    /// <param name="expected">What the overloads take.</param>
    /// <returns><see cref="Continue"/>, which the function must return.</returns>
    public readonly int NoOverload(string name, int first, string expected)
    {
        var text = new StringBuilder("no overload of '").Append(name).Append("' takes (");
        for (var i = first; i < ArgumentCount; i++)
        {
            text.Append(i > first ? ", " : "");
            if (i - first == ShownTypes)
            {
                text.Append("...");
                break;
            }

            text.Append(this[i].TypeName);
        }

        text.Append("): expected ").Append(expected);
        return Raise(Engine.CreateString(text.ToString()), level: 1);
    }
}
