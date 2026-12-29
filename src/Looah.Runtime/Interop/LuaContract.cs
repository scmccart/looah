using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Looah.Interop;

/// <summary>
/// A Lua table that .NET uses through an interface. The class for each interface marked <see cref="LuaContractAttribute"/> is
/// generated, and derives from this one.
/// </summary>
/// <remarks>
/// <para>Members are looked up at each use, as a script's <c>object.name</c> does: through <c>__index</c>, so that the table
/// can be an object of a Lua class. A script that replaces a function replaces it for the host too.</para>
/// <para>What the script does wrong is a <see cref="LuaException"/> for the caller. It doesn't go to
/// <see cref="LuaEngineOptions.HandlerError"/>. A method that returns a task doesn't throw it: the task fails with it.</para>
/// <para>In the body that an interface has for a member, <c>this</c> is an object that stands for the contract. It equals the
/// contract, and its other members are the contract's, but that one member is always the body, also once the table has a
/// function for it. So a host that keeps objects should keep the one it converted, not a body's <c>this</c>.</para>
/// </remarks>
public abstract class LuaContract
{
    private readonly Type _type;

    /// <summary>Makes the contract of a table.</summary>
    /// <param name="engine">The engine the table belongs to.</param>
    /// <param name="table">The table.</param>
    protected LuaContract(LuaEngine engine, LuaTable table)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(table);
        (Engine, Table, _type) = (engine, table, GetType());
    }

    /// <summary>
    /// Makes an object that stands for a contract, and equals it: the <c>this</c> of a body in the interface, which runs for
    /// a member the table doesn't have.
    /// </summary>
    /// <param name="contract">The contract.</param>
    protected LuaContract(LuaContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        (Engine, Table, _type) = (contract.Engine, contract.Table, contract._type);
    }

    /// <summary>The engine the table belongs to.</summary>
    public LuaEngine Engine { get; }

    /// <summary>The table.</summary>
    public LuaTable Table { get; }

    /// <summary>Whether another is of the same class, over the same table.</summary>
    /// <param name="obj">The other one.</param>
    public sealed override bool Equals(object? obj) =>
        obj is LuaContract other && ReferenceEquals(other.Table, Table) && other._type == _type;

    /// <inheritdoc/>
    public sealed override int GetHashCode() => RuntimeHelpers.GetHashCode(Table);

    /// <summary>The value of a member, or nil if the table has none.</summary>
    /// <typeparam name="TKeys">The contract's keys.</typeparam>
    /// <param name="key">The key's index.</param>
    /// <exception cref="LuaException">An <c>__index</c> function raised an error.</exception>
    protected LuaValue Find<TKeys>(int key)
        where TKeys : ILuaTableKeys => Engine.IndexTable(Table, Engine.TableKeys<TKeys>()[key]);

    /// <summary>Calls a function that <see cref="Find"/> found, and drops its results.</summary>
    /// <typeparam name="TKeys">The contract's keys.</typeparam>
    /// <param name="key">The index of the function's key, for messages.</param>
    /// <param name="contract">The interface's name, for messages.</param>
    /// <param name="function">The function.</param>
    /// <param name="arguments">Its arguments, with the table first if it takes that.</param>
    /// <exception cref="LuaException">The function raised an error, or it isn't one.</exception>
    protected void Call<TKeys>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments)
        where TKeys : ILuaTableKeys => Call<TKeys>(key, contract, function, arguments, []);

    /// <summary>As <see cref="Call{TKeys}(int, string, LuaValue, ReadOnlySpan{LuaValue})"/>, and converts the first result.</summary>
    /// <exception cref="LuaException">The function raised an error, or it isn't one, or its result doesn't convert.</exception>
    protected T Call<TKeys, T, TMarshaler>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        LuaValue value = default;
        Call<TKeys>(key, contract, function, arguments, new Span<LuaValue>(ref value));
        return Engine.CalledResult<T, TMarshaler>(function, value);
    }

    /// <summary>
    /// Runs a function that <see cref="Find"/> found as a job, on the scheduler given to
    /// <see cref="LuaEngine.RegisterContract{T, TContract}"/>. The task is done when the function returns.
    /// </summary>
    /// <typeparam name="TKeys">The contract's keys.</typeparam>
    /// <param name="key">The index of the function's key, for messages.</param>
    /// <param name="contract">The interface's name, for messages.</param>
    /// <param name="function">The function.</param>
    /// <param name="arguments">Its arguments, with the table first if it takes that.</param>
    /// <returns>A task as <see cref="LuaScheduler.RunAsync"/> gives it, which fails with the function's error.</returns>
    /// <exception cref="LuaException">It isn't a function.</exception>
    /// <exception cref="InvalidOperationException">The contract was registered without a scheduler, or not at all.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler or the engine is disposed.</exception>
    protected Task CallAsync<TKeys>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments)
        where TKeys : ILuaTableKeys
    {
        var called = Callable<TKeys>(key, contract, function, ref arguments);
        return Engine.ContractScheduler(_type, contract).RunAsync(called, arguments);
    }

    /// <summary>As <see cref="CallAsync{TKeys}"/>, for the first result, converted.</summary>
    protected Task<T> CallAsync<TKeys, T, TMarshaler>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        var called = Callable<TKeys>(key, contract, function, ref arguments);
        return Engine.ContractScheduler(_type, contract).RunAsync<T, TMarshaler>(called, arguments);
    }

    /// <summary>Converts the value of a property, which <see cref="Find"/> found.</summary>
    /// <typeparam name="TKeys">The contract's keys.</typeparam>
    /// <typeparam name="T">The property's type.</typeparam>
    /// <typeparam name="TMarshaler">What converts it.</typeparam>
    /// <param name="key">The key's index, for messages.</param>
    /// <param name="contract">The interface's name, for messages.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="LuaException">It is missing or has another type.</exception>
    protected T Read<TKeys, T, TMarshaler>(int key, string contract, LuaValue value)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T>
    {
        var reading = new LuaReading(Engine);
        if (!TMarshaler.TryFromLua(ref reading, value, out var result))
        {
            throw LuaTableAccess.Error<TKeys, T, TMarshaler>(ref reading, value, key, contract);
        }

        reading.KeepResult(result);
        return result;
    }

    /// <summary>Assigns to a property, as a script does: through <c>__newindex</c>. Null is nil.</summary>
    /// <typeparam name="TKeys">The contract's keys.</typeparam>
    /// <typeparam name="T">The property's type.</typeparam>
    /// <typeparam name="TMarshaler">What converts it.</typeparam>
    /// <param name="key">The key's index.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="LuaException">A <c>__newindex</c> function raised an error.</exception>
    protected void Write<TKeys, T, TMarshaler>(int key, T? value)
        where TKeys : ILuaTableKeys
        where TMarshaler : ILuaMarshaler<T> =>
        Engine.SetIndexOfTable(Table, Engine.TableKeys<TKeys>()[key], LuaMarshal.ToLua<T, TMarshaler>(Engine, value));

    /// <summary>
    /// Begins the body that the interface has for a member. It counts as a call from Lua does, toward the count hook and
    /// <see cref="LuaEngineOptions.MaxNesting"/>: a script's tables can make bodies call each other without end.
    /// </summary>
    /// <exception cref="LuaException">Calls are nested too deeply.</exception>
    protected void EnterDefault()
    {
        // An entry, so that bodies that call each other share one time limit, also if the host called the first.
        Engine.EnterChecked();
        try
        {
            var thread = Engine.Current;
            LuaHooks.CountStep(thread);
            Engine.EnterNested(thread);
        }
        catch
        {
            Engine.ExitChecked();
            throw;
        }
    }

    /// <summary>Ends what <see cref="EnterDefault"/> began, also if the body threw.</summary>
    protected void LeaveDefault()
    {
        Engine.LeaveNested();
        Engine.ExitChecked();
    }

    /// <summary>
    /// Gives the task of a body that the interface has for a member, unless that failed with what no script can catch, such as
    /// a time limit: an <c>async</c> body has that in its task, and this throws it, so that it stops the script's caller too.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <exception cref="LuaExitException">The task failed with it.</exception>
    [SuppressMessage("Performance", "CA1822", Justification = "Generated code calls it as base.Unstopped.")]
    protected Task Unstopped(Task task)
    {
        ThrowStop(task);
        return task;
    }

    /// <inheritdoc cref="Unstopped(Task)"/>
    [SuppressMessage("Performance", "CA1822", Justification = "Generated code calls it as base.Unstopped.")]
    protected Task<T> Unstopped<T>(Task<T> task)
    {
        ThrowStop(task);
        return task;
    }

    /// <inheritdoc cref="Unstopped(Task)"/>
    protected ValueTask Unstopped(ValueTask task) => task.IsFaulted ? new ValueTask(Unstopped(task.AsTask())) : task;

    /// <inheritdoc cref="Unstopped(Task)"/>
    protected ValueTask<T> Unstopped<T>(ValueTask<T> task) => task.IsFaulted ? new ValueTask<T>(Unstopped(task.AsTask())) : task;

    // A body can return null, which is for its caller to find.
    private static void ThrowStop(Task? task)
    {
        if (task is { IsFaulted: true })
        {
            foreach (var error in task.Exception!.InnerExceptions)
            {
                if (error is LuaExitException)
                {
                    ExceptionDispatchInfo.Throw(error);
                }
            }
        }
    }

    private void Call<TKeys>(int key, string contract, LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results)
        where TKeys : ILuaTableKeys
    {
        FunctionOf<TKeys>(key, contract, function);

        // Counts as an instruction, as a call that Lua makes does: a script's call can make the host call many objects.
        Engine.EnterChecked();
        try
        {
            LuaHooks.CountStep(Engine.Current);
            Engine.Call(function, arguments, results);
        }
        finally
        {
            Engine.ExitChecked();
        }
    }

    // The function for a job, which can't start with another value: a __call metamethod takes that as its first argument.
    private LuaFunction Callable<TKeys>(int key, string contract, LuaValue value, ref ReadOnlySpan<LuaValue> arguments)
        where TKeys : ILuaTableKeys
    {
        var function = FunctionOf<TKeys>(key, contract, value);
        if (!value.IsFunction)
        {
            LuaValue[] withValue = [value, .. arguments];
            arguments = withValue;
        }

        return function;
    }

    // Gives the function that a call of a value runs: the value itself, or its __call metamethod.
    private LuaFunction FunctionOf<TKeys>(int key, string contract, LuaValue value)
        where TKeys : ILuaTableKeys =>
        value.TryGetFunction(out var function) || LuaOps.GetMetamethod(Engine, value, MetaMethod.Call).TryGetFunction(out function)
            ? function
            : throw NoFunction(contract, Engine.TableKeys<TKeys>()[key], value);

    // The table's contents are the script's doing, so this is a Lua error, as for a view (D-089).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LuaException NoFunction(string contract, LuaString key, LuaValue value) =>
        new($"'{key}' of {contract} is {LuaConversion.Describe(value)} where a function was expected");
}

/// <summary>A contract that <see cref="LuaContractMarshaler{T, TContract}"/> can make of a table.</summary>
/// <typeparam name="TSelf">The contract itself.</typeparam>
public interface ILuaContract<TSelf> : ILuaTableKeys
    where TSelf : LuaContract, ILuaContract<TSelf>
{
    /// <summary>Makes the contract of a table.</summary>
    static abstract TSelf Create(LuaEngine engine, LuaTable table);

    /// <summary>Whether it has methods that return a task, whose functions a scheduler runs.</summary>
    static virtual bool UsesScheduler => false;
}

/// <summary>Converts between a Lua table and an interface, through the contract generated for it.</summary>
/// <typeparam name="T">The interface.</typeparam>
/// <typeparam name="TContract">The contract generated for it.</typeparam>
public readonly struct LuaContractMarshaler<T, TContract> : ILuaMarshaler<T>
    where T : class
    where TContract : LuaContract, ILuaContract<TContract>, T
{
    /// <inheritdoc/>
    public static string Expected => "a table";

    /// <summary>The table that a contract is of.</summary>
    /// <exception cref="InvalidOperationException">The object is no contract, or of another engine's table.</exception>
    public static LuaValue ToLua(LuaEngine engine, T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value is not LuaContract contract
                ? throw new InvalidOperationException($"A '{value.GetType()}' can't be given to scripts as a '{typeof(T)}': it isn't made of a Lua table. Bind its class, and pass it as that.")
            : ReferenceEquals(contract.Engine, engine) ? new LuaValue(contract.Table)
            : throw new InvalidOperationException("The contract is of a table of another engine.");
    }

    /// <inheritdoc/>
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        // Counted, as a script's table can have one entry very many times.
        if (!value.TryGetTable(out var table) || !reading.Hold(value) || !reading.TryAdd(LuaReading.ObjectSize))
        {
            result = null;
            return false;
        }

        result = TContract.Create(reading.Engine, table);
        return true;
    }
}
