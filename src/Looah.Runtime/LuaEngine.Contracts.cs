namespace Looah;

// What contracts do with their tables (D-095).
public sealed partial class LuaEngine
{
    /// <summary>
    /// Makes the interface <typeparamref name="T"/> convert through its contract in typed calls and
    /// <see cref="LuaConvert{T}"/>, so that <c>engine.Invoke&lt;IPlugin&gt;(function)</c> gives one.
    /// </summary>
    /// <typeparam name="T">The interface, marked <see cref="LuaContractAttribute"/>.</typeparam>
    /// <typeparam name="TContract">The class generated for it.</typeparam>
    public void RegisterContract<T, TContract>()
        where T : class
        where TContract : LuaContract, ILuaContract<TContract>, T => RegisterMarshaler<T, LuaContractMarshaler<T, TContract>>();

    /// <summary><c>table[key]</c> as a script has it. An <c>__index</c> function runs as a call from .NET.</summary>
    internal LuaValue IndexTable(LuaTable table, LuaString key)
    {
        EnterChecked();
        var value = table.RawGet(key);
        ExitChecked();
        if (!value.IsNil || table.Metatable is null)
        {
            return value;
        }

        // Counts as an instruction, as it does in Lua: a metamethod can be a host function, which has none to count.
        Current.CountSteps(1);
        var call = BeginInvoke();
        try
        {
            LuaOps.Index(call.Thread, new LuaValue(table), key, register: -1, frames: false, out value);
            return value;
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }

    /// <summary><c>table[key] = value</c> as a script does it.</summary>
    internal void SetIndexOfTable(LuaTable table, LuaString key, LuaValue value)
    {
        if (table.Metatable is null)
        {
            EnterChecked();
            try
            {
                table.RawSet(key, value);
                return;
            }
            finally
            {
                ExitChecked();
            }
        }

        Current.CountSteps(1); // as above
        var call = BeginInvoke();
        try
        {
            LuaOps.NewIndex(call.Thread, new LuaValue(table), key, value, register: -1, frames: false);
        }
        catch (LuaException e) when (AttachTraceback(call.Thread, call.Depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            EndInvoke(ref call);
        }
    }
}
