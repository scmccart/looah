namespace Looah;

// What contracts do with their tables (D-095).
public sealed partial class LuaEngine
{
    // By the contract's class (D-108). As many as the host registers.
    private readonly Dictionary<Type, LuaScheduler> _contractSchedulers = [];

    /// <summary>
    /// Makes the interface <typeparamref name="T"/> convert through its contract in typed calls and
    /// <see cref="LuaConvert{T}"/>, so that <c>engine.Invoke&lt;IPlugin&gt;(function)</c> gives one.
    /// </summary>
    /// <typeparam name="T">The interface, marked <see cref="LuaContractAttribute"/>.</typeparam>
    /// <typeparam name="TContract">The class generated for it.</typeparam>
    /// <param name="scheduler">
    /// Runs the functions of methods that return a task, as jobs. Needed if the interface has such methods, also where it
    /// needs no registration to convert, such as in a bound method's parameter.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The interface has methods that return a task, and no scheduler is given, or it is another engine's.
    /// </exception>
    public void RegisterContract<T, TContract>(LuaScheduler? scheduler = null)
        where T : class
        where TContract : LuaContract, ILuaContract<TContract>, T
    {
        if (scheduler is null && TContract.UsesScheduler)
        {
            throw new ArgumentException($"'{typeof(T)}' has methods that return a task. Give the scheduler that runs their functions.", nameof(scheduler));
        }

        if (scheduler is not null && scheduler.Engine != this)
        {
            throw new ArgumentException("The scheduler was made for another engine.", nameof(scheduler));
        }

        RegisterMarshaler<T, LuaContractMarshaler<T, TContract>>();
        if (scheduler is not null)
        {
            _contractSchedulers[typeof(TContract)] = scheduler;
        }
    }

    /// <summary>The scheduler that the host registered a contract's class with.</summary>
    /// <exception cref="InvalidOperationException">There is none.</exception>
    internal LuaScheduler ContractScheduler(Type contract, string name) => _contractSchedulers.TryGetValue(contract, out var scheduler)
        ? scheduler
        : throw new InvalidOperationException($"A method of {name} that returns a task needs a scheduler: give one to RegisterContract.");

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

        var call = BeginInvoke();
        try
        {
            // As in Lua, this is an instruction: a metamethod can be a host function, which has none to count.
            LuaHooks.CountStep(call.Thread);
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

        var call = BeginInvoke();
        try
        {
            LuaHooks.CountStep(call.Thread); // as above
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
