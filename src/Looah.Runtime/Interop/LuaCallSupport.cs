using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah.Interop;

/// <summary>
/// What generated functions do with a call that functions written by hand don't need: choosing an overload, parameters that
/// aren't one argument each, and events.
/// </summary>
// Apart from LuaCallContext so that code completion on it shows a host only what is for hosts (D-105). It is a ref struct,
// which can't be cast to an interface that would hide these.
public static class LuaCallSupport
{
    // The types a message lists at most: a script can pass a million arguments.
    private const int ShownTypes = 8;

    /// <summary>
    /// The number of arguments up to the last that isn't nil. Overloads are chosen by it, as a script that passes on an
    /// optional argument passes nil for a missing one.
    /// </summary>
    public static int GivenCount(scoped in LuaCallContext c)
    {
        var count = c.ArgumentCount;
        while (count > 0 && c[count - 1].IsNil)
        {
            count--;
        }

        return count;
    }

    /// <summary>
    /// As <see cref="LuaCallContext.Argument{T}(int)"/>, or false if the argument doesn't convert: to choose an overload.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryArgument<T>(scoped in LuaCallContext c, int index, [MaybeNullWhen(false)] out T result)
    {
        var value = c[index];
        if (!LuaConvert<T>.TryFromLua(c.Engine, value, out result))
        {
            return false;
        }

        c.Engine.KeepConverted(value, result);
        return true;
    }

    /// <summary>
    /// As <see cref="LuaCallContext.Argument{T, TMarshaler}(int)"/>, or false if the argument doesn't convert: to choose an
    /// overload.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryArgument<T, TMarshaler>(scoped in LuaCallContext c, int index, [MaybeNullWhen(false)] out T result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(c.Engine);
        if (!TMarshaler.TryFromLua(ref reading, c[index], out result))
        {
            return false;
        }

        reading.KeepResult(result);
        return true;
    }

    /// <summary>The arguments from <paramref name="index"/> to the last that isn't nil, converted, in a new array.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (number expected, got T)".</exception>
    public static T[] Rest<T, TMarshaler>(scoped in LuaCallContext c, int index)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(c.Engine);
        if (!TryRest<T, TMarshaler>(ref reading, in c, index, out var result, out var failed))
        {
            c.ThrowConversionError(failed, reading.Failure, TMarshaler.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="Rest"/>, or false if an argument doesn't convert: to choose an overload.</summary>
    public static bool TryRest<T, TMarshaler>(scoped in LuaCallContext c, int index, [NotNullWhen(true)] out T[]? result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(c.Engine);
        return TryRest<T, TMarshaler>(ref reading, in c, index, out result, out _);
    }

    private static bool TryRest<T, TMarshaler>(
        scoped ref LuaReading reading, scoped in LuaCallContext c, int index, [NotNullWhen(true)] out T[]? result, out int failed)
        where TMarshaler : ILuaMarshaler<T>
    {
        result = null;
        failed = index;
        var count = Math.Max(0, GivenCount(in c) - index);
        if (count > 0 && !LuaSequence.TryTake<T>(ref reading, count))
        {
            return false;
        }

        T[] items = count == 0 ? [] : new T[count];
        if (!LuaSpanArgument<T, TMarshaler>.TryFillRest(ref reading, in c, index, items, out failed))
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
    public static LuaSpanArgument<T, TMarshaler> RestSpan<T, TMarshaler>(scoped in LuaCallContext c, int index)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(c.Engine);
        if (!LuaSpanArgument<T, TMarshaler>.TryReadRest(ref reading, in c, index, out var result, out var failed))
        {
            c.ThrowConversionError(failed, reading.Failure, TMarshaler.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="RestSpan"/>, or false if an argument doesn't convert: to choose an overload.</summary>
    public static bool TryRestSpan<T, TMarshaler>(scoped in LuaCallContext c, int index, out LuaSpanArgument<T, TMarshaler> result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(c.Engine);
        return LuaSpanArgument<T, TMarshaler>.TryReadRest(ref reading, in c, index, out result, out _);
    }

    /// <summary>Argument <paramref name="index"/>, a list, with its items converted in a buffer. Dispose of the result.</summary>
    /// <param name="c">The call.</param>
    /// <param name="index">The argument.</param>
    /// <param name="stored">Whether <see cref="LuaSpanArgument{T, TMarshaler}.Store"/> will be called, which takes a table.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (list expected, got T)", or with the item that is wrong.</exception>
    public static LuaSpanArgument<T, TMarshaler> SpanArgument<T, TMarshaler>(scoped in LuaCallContext c, int index, bool stored)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(c.Engine);
        if (!LuaSpanArgument<T, TMarshaler>.TryRead(ref reading, c[index], stored, out var result))
        {
            c.ThrowConversionError(index, reading.Failure, LuaSequence.Expected);
        }

        return result;
    }

    /// <summary>As <see cref="SpanArgument"/>, or false if the argument doesn't convert: to choose an overload.</summary>
    public static bool TrySpanArgument<T, TMarshaler>(
        scoped in LuaCallContext c, int index, bool stored, out LuaSpanArgument<T, TMarshaler> result)
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = LuaReading.Attempt(c.Engine);
        return LuaSpanArgument<T, TMarshaler>.TryRead(ref reading, c[index], stored, out result);
    }

    /// <summary>
    /// Whether argument <paramref name="index"/> is the name of a type, for a generic method. A type with a binding is
    /// asked there (<see cref="LuaObjectBinding.IsTypeArgument"/>), as its class object names it too.
    /// </summary>
    /// <param name="c">The call.</param>
    /// <param name="index">The argument.</param>
    /// <param name="name">The name, as UTF-8.</param>
    public static bool IsTypeArgument(scoped in LuaCallContext c, int index, ReadOnlySpan<byte> name)
    {
        var value = c[index];
        return value.IsString && value.StringUnchecked.AsSpan().SequenceEqual(name);
    }

    /// <summary>Checks that argument <paramref name="index"/> is the name of a type (<see cref="IsTypeArgument"/>).</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (type int expected, got T)".</exception>
    public static void TypeArgument(scoped in LuaCallContext c, int index, ReadOnlySpan<byte> name)
    {
        if (!IsTypeArgument(in c, index, name))
        {
            c.ThrowTypeError(index, "type " + LuaString.Utf8.GetString(name));
        }
    }

    /// <summary>
    /// Raises the error of a call that no overload takes: "no overload of 'set' takes (boolean): expected (integer) or
    /// (string)".
    /// </summary>
    /// <param name="c">The call.</param>
    /// <param name="name">The method.</param>
    /// <param name="first">The first argument to name, after the object a method is called on.</param>
    /// <param name="expected">What the overloads take.</param>
    /// <returns><see cref="LuaCallContext.Continue"/>, which the function must return.</returns>
    public static int NoOverload(scoped in LuaCallContext c, string name, int first, string expected)
    {
        var text = new StringBuilder("no overload of '").Append(name).Append("' takes (");
        for (var i = first; i < c.ArgumentCount; i++)
        {
            text.Append(i > first ? ", " : "");
            if (i - first == ShownTypes)
            {
                text.Append("...");
                break;
            }

            text.Append(c[i].TypeName);
        }

        text.Append("): expected ").Append(expected);
        return c.Raise(c.Engine.CreateString(text.ToString()), level: 1);
    }

    /// <summary>
    /// A delegate of the function that is argument <paramref name="index"/>, to add to an event. It counts against the memory
    /// limit for as long as .NET has it, and disposing the engine takes it off the event.
    /// </summary>
    /// <param name="c">The call.</param>
    /// <param name="index">The argument.</param>
    /// <param name="source">The object whose event it is, or null for a static event. It is held weakly.</param>
    /// <param name="remove">Takes a delegate off the event of the object. It must hold neither, and be the same each time.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)", or "not enough memory".</exception>
    public static TDelegate Subscribe<TDelegate, THandler>(
        scoped in LuaCallContext c, int index, object? source, Action<object?, Delegate> remove)
        where TDelegate : Delegate
        where THandler : LuaHandler<TDelegate>, new()
    {
        ArgumentNullException.ThrowIfNull(remove);
        var engine = c.Engine;
        var handler = engine.Handler<THandler>(c.CheckFunction(index)).CreateDelegate();
        engine.Subscriptions.Add(engine.Memory, source, handler, remove);
        return handler;
    }

    /// <summary>
    /// A delegate equal to those that <see cref="Subscribe"/> gave for the function that is argument <paramref name="index"/>,
    /// to remove from an event, or null if .NET has none.
    /// </summary>
    /// <remarks>
    /// .NET copies an event's list to take one off. A host's instruction budget couldn't see that work, so it counts as
    /// instructions.
    /// </remarks>
    /// <param name="c">The call.</param>
    /// <param name="index">The argument.</param>
    /// <exception cref="LuaException">"bad argument #n to 'name' (function expected, got T)".</exception>
    public static TDelegate? Unsubscribe<TDelegate, THandler>(scoped in LuaCallContext c, int index)
        where TDelegate : Delegate
        where THandler : LuaHandler<TDelegate>, new()
    {
        var engine = c.Engine;
        if (engine.Handlers.Find<THandler>(c.CheckFunction(index)) is not { } handler)
        {
            return null;
        }

        engine.Current.CountSteps(engine.Subscriptions.CostOfRemoval());
        return handler.CreateDelegate();
    }
}
