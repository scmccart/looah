using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Looah.Frontend;
using Looah.Frontend.Ir;

namespace Looah.CompilerServices;

/// <summary>
/// What compiled code calls (add-il-tier D7). For looah's compilers only: a call with other arguments than theirs can
/// corrupt memory. An instruction has a fast path here that the JIT inlines, with constant operands, and a slow one that
/// isn't inlined and does what the interpreter's loop does in the same case, through the same helpers (engine R2).
/// </summary>
/// <remarks>
/// <para>
/// Slow paths take the instruction and the pc after it, which they save in the frame before anything that can call, throw
/// or leave. They return a <see cref="CompiledResult"/>: <see cref="CompiledResult.Returned"/> to go on with the next
/// instruction, otherwise what the compiled function must return at once. All can move the stack.
/// </para>
/// <para>
/// Unchecked access rests on the front end's verified invariants, as in <see cref="Interpreter"/> (engine R12): the
/// compiler passes only registers, constants and children that the verified code names, and takes the reference to the
/// registers again after each slow path.
/// </para>
/// <para>
/// Slow paths are <see cref="MethodImplOptions.AggressiveOptimization"/>, as compiled code is optimized at once: unoptimized
/// helpers held it back for its first calls (D-032).
/// </para>
/// <para>
/// What is public here is what code generated at build time calls, from the host's assembly. When the meaning of one
/// changes, so does the contract's version in <see cref="ProtoFingerprint"/>.
/// </para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CompiledOps
{
    /// <summary>
    /// How far from <see cref="LuaEngine.StackStart"/> compiled code still starts, in bytes of .NET stack, over all of
    /// the engine's nested loops (D6). A deeper call goes through the loop, with its compiled frames off the stack; in
    /// loops nested deeper, functions are interpreted. It is measured since the JIT decides how large a frame is, and is
    /// half of the 128 KB, or 64 KB in a 32-bit process, that .NET makes sure of when a loop is nested
    /// (<see cref="LuaEngine.EnterNested"/>).
    /// </summary>
    internal static nuint MaxStack
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (nuint)nuint.Size * 8 * 1024;
    }

    /// <summary>Whether compiled code may start here on the .NET stack.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool HasStack(LuaEngine engine) =>
        engine.StackStart - StackPointer() < MaxStack;   // unsigned, so false on another .NET thread's stack too

    /// <summary>An address in the caller's part of the .NET stack, or close below it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe nuint StackPointer()
    {
        byte here = 0;
        return (nuint)(&here);
    }

    private const MethodImplOptions Slow = MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization;

    // ---- The frame ----

    /// <summary>The slot of register 0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Base(LuaThread th) => th.Frames[th.Depth].Base;

    /// <summary>Where the frame is to go on.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Pc(LuaThread th) => th.Frames[th.Depth].Pc;

    /// <summary>The running function.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaFunction Closure(LuaThread th) => Running(th);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static LuaClosure Running(LuaThread th) => Unsafe.As<LuaClosure>(th.Frames[th.Depth].Function);

    /// <summary>Register 0. The stack can move, so this is taken again after each slow path.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref LuaValue Registers(LuaThread th, int @base) =>
        ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(th.Stack), @base);

    /// <summary>Constant <paramref name="index"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref LuaValue Constant(CompiledData data, int index) =>
        ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data.Constants), index);

    /// <summary>Site <paramref name="index"/>, one of those that the compiler has counted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref FieldSite Site(CompiledData data, int index) =>
        ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data.Sites), index);

    /// <summary>The code was entered at a pc that isn't one of its <see cref="CompiledCode.Entries"/>: a bug.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static CompiledResult BadEntry(LuaThread th) =>
        throw new System.Diagnostics.UnreachableException($"Compiled code has no entry at {Pc(th)}.");

    // After a slow path that pushed no frame: the interpreter's AfterSlow. A .NET metamethod may have asked for the loop
    // to be left, and may have moved the frames.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledResult After(LuaThread th, int pc)
    {
        if (!th.Engine.Interrupted)
        {
            return CompiledResult.Returned;
        }

        th.Frames[th.Depth].Pc = pc;
        return CompiledResult.Stopped;
    }

    // A Lua frame was pushed by something that may also have run .NET code, which may have set a hook (D-075).
    private static CompiledResult Pushed(LuaThread th) =>
        th.Engine.Interrupted ? CompiledResult.Stopped : CompiledResult.Switched;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref readonly LuaValue RK(LuaThread th, ref CallInfo ci, int x) =>
        ref Instruction.IsConstant(x)
            ? ref Unsafe.As<LuaClosure>(ci.Function).Proto.Constants[Instruction.ConstantIndex(x)]
            : ref th.Stack[ci.Base + x];

    // ---- Loads and variables ----

    /// <summary>MOVE, and LOADK of a constant that isn't a number.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Move(ref LuaValue to, ref LuaValue from) => to = from;

    /// <summary>LOADBOOL, without its jump.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LoadBool(ref LuaValue to, bool value) => to = value;

    /// <summary>LOADK of a number, and the result of an operation on numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LoadNumber(ref LuaValue to, double value) => LuaValue.StoreNumber(ref to, value);

    /// <summary>LOADNIL of <paramref name="count"/> registers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LoadNil(ref LuaValue from, int count) => MemoryMarshal.CreateSpan(ref from, count).Clear();

    // Below, "closure" is what Closure gave: the running function, which is always a Lua function, so that the unchecked
    // casts are right (engine R12).

    /// <summary>GETUPVAL.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetUpvalue(ref LuaValue to, LuaFunction closure, int index) =>
        to = Unsafe.As<LuaClosure>(closure).Upvalues[index].Value;

    /// <summary>SETUPVAL.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetUpvalue(ref LuaValue from, LuaFunction closure, int index) =>
        Unsafe.As<LuaClosure>(closure).Upvalues[index].Value = from;

    /// <summary>GETGLOBAL of a name that is where it was, in an environment with nodes: more than a few names, as most have.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool GetGlobal(ref LuaValue to, LuaFunction closure, ref LuaValue name, ref FieldSite site)
    {
        var env = Unsafe.As<LuaClosure>(closure).Env;
        if (!env.HasNodeAt(name.StringUnchecked, ref site))
        {
            return false;
        }

        ref var value = ref env.NodeAt(ref site);
        if (value.IsNil)
        {
            return false;
        }

        to = value;
        return true;
    }

    /// <summary>The rest of <see cref="GetGlobal"/>.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult GetGlobalSlow(LuaThread th, uint i, int pc, CompiledData data, int index)
    {
        ref var site = ref Site(data, index);
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var to = ci.Base + Instruction.GetA(i);
        var closure = Unsafe.As<LuaClosure>(ci.Function);
        var name = closure.Proto.Constants[Instruction.GetBx(i)];
        if (TryGetRaw(closure.Env, name, ref site, ref th.Stack[to]))
        {
            return CompiledResult.Returned;
        }

        if (!LuaOps.IndexField(th, closure.Env, name, -1, frames: true, missed: true, ref site, out var value))
        {
            return CompiledResult.Switched;
        }

        th.Stack[to] = value;
        return After(th, pc);
    }

    /// <summary>SETGLOBAL of a name that is where it was, as <see cref="GetGlobal"/>, unless a metamethod may have a say.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetGlobal(LuaThread th, ref LuaValue from, LuaFunction closure, ref LuaValue name, ref FieldSite site)
    {
        var env = Unsafe.As<LuaClosure>(closure).Env;
        return env.HasNodeAt(name.StringUnchecked, ref site) && SetInPlace(th, env, ref env.NodeAt(ref site), ref from);
    }

    // Gets the field when no metamethod can have a say. The instruction is then done, without a look at whether the loop is
    // to be left (After): the interpreter doesn't look either, and what waits for it, such as __gc, comes at the same calls.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetRaw(LuaTable table, LuaValue name, ref FieldSite site, ref LuaValue to)
    {
        var value = table.RawGet(name.StringUnchecked, ref site);
        if (value.IsNil && table.Metatable is not null)
        {
            return false;
        }

        to = value;
        return true;
    }

    // The same for a store.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TrySetRaw(LuaTable table, in LuaValue name, in LuaValue value, ref FieldSite site)
    {
        if (table.Metatable is not null)
        {
            return false;
        }

        table.RawSet(name.StringUnchecked, in value, ref site);
        return true;
    }

    // Writes to a slot that has the key, unless the value is absent and __newindex may be asked, or the table's cached
    // metamethods must be dropped. With a metatable, the interpreter looks at whether the loop is to be left even if no
    // metamethod ran, so the slow path does it here.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SetInPlace(LuaThread th, LuaTable table, ref LuaValue slot, ref LuaValue value)
    {
        if (table.HasMetaCache || (table.Metatable is not null && (slot.IsNil || th.Engine.Interrupted)))
        {
            return false;
        }

        slot = value;
        return true;
    }

    /// <summary>The rest of <see cref="SetGlobal"/>.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult SetGlobalSlow(LuaThread th, uint i, int pc, CompiledData data, int index)
    {
        ref var site = ref Site(data, index);
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var closure = Unsafe.As<LuaClosure>(ci.Function);
        var name = closure.Proto.Constants[Instruction.GetBx(i)];
        var value = th.Stack[ci.Base + Instruction.GetA(i)];
        if (TrySetRaw(closure.Env, name, value, ref site))
        {
            return CompiledResult.Returned;
        }

        return LuaOps.NewIndexField(th, closure.Env, name, value, -1, frames: true, ref site) ? After(th, pc) : CompiledResult.Switched;
    }

    // ---- Tables ----

    /// <summary>GETTABLE when the table has the key, or has no metatable.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool GetTable(ref LuaValue to, ref LuaValue t, ref LuaValue key)
    {
        if (!t.TryGetTable(out var table))
        {
            return false;
        }

        var value = table.RawGet(key);
        if (value.IsNil && table.Metatable is not null)
        {
            return false;
        }

        to = value;
        return true;
    }

    /// <summary>GETTABLE with a string constant, when it is where it was in a table with a shape.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool GetField(ref LuaValue to, ref LuaValue t, ref FieldSite site)
    {
        if (!t.TryGetTable(out var table) || !table.HasFieldAt(ref site))
        {
            return false;
        }

        ref var value = ref table.FieldAt(ref site);
        if (value.IsNil)
        {
            return false;
        }

        to = value;
        return true;
    }

    /// <summary>The rest of <see cref="GetField"/>, for GETTABLE and SELF, as <see cref="IndexSlow"/>.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult GetFieldSlow(LuaThread th, uint i, int pc, CompiledData data, int index)
    {
        ref var site = ref Site(data, index);
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var to = ci.Base + Instruction.GetA(i);
        var b = Instruction.GetB(i);
        var name = Unsafe.As<LuaClosure>(ci.Function).Proto.Constants[Instruction.ConstantIndex(Instruction.GetC(i))];
        var t = th.Stack[ci.Base + b];
        var isTable = t.TryGetTable(out var table);
        if (isTable && TryGetRaw(table!, name, ref site, ref th.Stack[to]))
        {
            return CompiledResult.Returned;
        }

        if (!LuaOps.IndexField(th, t, name, b, frames: true, missed: isTable, ref site, out var value))
        {
            return CompiledResult.Switched;
        }

        th.Stack[to] = value;
        return After(th, pc);
    }

    /// <summary>The slow path of GETTABLE and SELF, which has copied R(B) to R(A+1) already.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult IndexSlow(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var to = ci.Base + Instruction.GetA(i);
        var b = Instruction.GetB(i);
        if (!LuaOps.Index(th, th.Stack[ci.Base + b], RK(th, ref ci, Instruction.GetC(i)), b, frames: true, out var value))
        {
            return CompiledResult.Switched;
        }

        th.Stack[to] = value;
        return After(th, pc);
    }

    /// <summary>SETTABLE for a table without a metatable and a key that can be one.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetTable(ref LuaValue t, ref LuaValue key, ref LuaValue value)
    {
        if (!t.TryGetTable(out var table) || table.Metatable is not null || key.IsNil
            || (key.IsNumber && double.IsNaN(key.NumberUnchecked)))
        {
            return false;
        }

        table.RawSet(key, value);
        return true;
    }

    /// <summary>
    /// <see cref="SetTable"/> in code that counts: only what can't charge memory, whose measurement comes out of the
    /// countdown (compile-under-count-hook D3). That is a slot of the array part.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool SetItem(ref LuaValue t, ref LuaValue key, ref LuaValue value) =>
        key.IsNumber && t.TryGetTable(out var table) && table.Metatable is null && table.TrySetItem(key.NumberUnchecked, in value);

    /// <summary>The rest of <see cref="SetTable"/>.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult SetTableSlow(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var a = Instruction.GetA(i);
        return LuaOps.NewIndex(
            th, th.Stack[ci.Base + a], RK(th, ref ci, Instruction.GetB(i)), RK(th, ref ci, Instruction.GetC(i)), a, frames: true)
            ? After(th, pc)
            : CompiledResult.Switched;
    }

    /// <summary><see cref="SetTableSlow"/> after <see cref="SetItem"/>, which leaves more to it than <see cref="SetTable"/> does.</summary>
    [MethodImpl(Slow)]
    internal static CompiledResult SetTableSlowCounting(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var t = th.Stack[ci.Base + Instruction.GetA(i)];
        var key = RK(th, ref ci, Instruction.GetB(i));
        var value = RK(th, ref ci, Instruction.GetC(i));
        return SetTable(ref t, ref key, ref value)
            ? CompiledResult.Returned   // without a look at whether to leave, as in TryGetRaw
            : SetTableSlow(th, i, pc);
    }

    /// <summary>SETTABLE with a string constant for the key, as <see cref="GetField"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetField(LuaThread th, ref LuaValue t, ref FieldSite site, ref LuaValue value) =>
        t.TryGetTable(out var table) && table.HasFieldAt(ref site) && SetInPlace(th, table, ref table.FieldAt(ref site), ref value);

    /// <summary>The rest of <see cref="SetField"/>.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult SetFieldSlow(LuaThread th, uint i, int pc, CompiledData data, int index)
    {
        ref var site = ref Site(data, index);
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var a = Instruction.GetA(i);

        // No copies on the way to the table: a constructor sets each of its fields here.
        ref var t = ref th.Stack[ci.Base + a];
        ref readonly var name = ref RK(th, ref ci, Instruction.GetB(i));
        ref readonly var value = ref RK(th, ref ci, Instruction.GetC(i));
        if (t.TryGetTable(out var table) && TrySetRaw(table, in name, in value, ref site))
        {
            return CompiledResult.Returned;
        }

        return LuaOps.NewIndexField(th, t, name, value, a, frames: true, ref site) ? After(th, pc) : CompiledResult.Switched;
    }

    /// <summary>SETLIST.</summary>
    [MethodImpl(Slow)]
    public static void SetList(LuaThread th, int a, int b, int batch)
    {
        ref var ci = ref th.Frames[th.Depth];
        Interpreter.SetList(th, ref ci, a, b, batch);
    }

    // ---- Arithmetic ----

    /// <summary>Whether an operand is a number, as the fast path needs.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumber(ref LuaValue value) => value.IsNumber;

    /// <summary>The number in a register just tested with <see cref="IsNumber"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Number(ref LuaValue value) => value.NumberUnchecked;

    /// <summary>MOD of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Mod(double x, double y) => LuaOps.Mod(x, y);

    /// <summary>POW of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Pow(double x, double y) => Math.Pow(x, y);

    /// <summary>An arithmetic instruction on what aren't both numbers.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult ArithSlow(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var to = ci.Base + Instruction.GetA(i);
        var op = Instruction.GetOp(i);
        var b = Instruction.GetB(i);
        var c = op == OpCode.Unm ? b : Instruction.GetC(i);   // -x is an operation on x and x (§2.8)
        var (rb, rc) = (Interpreter.RegisterOf(b), Interpreter.RegisterOf(c));
        if (!LuaOps.Arith(th, op, RK(th, ref ci, b), rb, RK(th, ref ci, c), rc, frames: true, out var value))
        {
            return CompiledResult.Switched;
        }

        th.Stack[to] = value;
        return After(th, pc);
    }

    /// <summary>BAND of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double BAnd(double x, double y) => LuaArithmetic.BAnd(x, y);

    /// <summary>BOR of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double BOr(double x, double y) => LuaArithmetic.BOr(x, y);

    /// <summary>BXOR of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double BXor(double x, double y) => LuaArithmetic.BXor(x, y);

    /// <summary>SHL of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Shl(double x, double y) => LuaArithmetic.Shl(x, y);

    /// <summary>SHR of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Shr(double x, double y) => LuaArithmetic.Shr(x, y);

    /// <summary>SAR of two numbers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Sar(double x, double y) => LuaArithmetic.Sar(x, y);

    /// <summary>BNOT of a number.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double BNot(double x) => LuaArithmetic.BNot(x);

    /// <summary>A bit operator on what isn't a number. They have no metamethods, so this raises the error.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult BitsSlow(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        Interpreter.Bits(th, i, ref th.Stack[ci.Base], Unsafe.As<LuaClosure>(ci.Function).Proto.Constants);
        return CompiledResult.Returned;
    }

    /// <summary>NOT.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Not(ref LuaValue to, ref LuaValue value) => to = !value.IsTruthy;

    /// <summary>LEN of a table.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Length(ref LuaValue to, ref LuaValue value)
    {
        if (!value.TryGetTable(out var table))
        {
            return false;
        }

        to = table.Length;
        return true;
    }

    /// <summary>LEN of what isn't a table.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult LengthSlow(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var to = ci.Base + Instruction.GetA(i);
        var b = Instruction.GetB(i);
        if (!LuaOps.Length(th, th.Stack[ci.Base + b], b, frames: true, out var value))
        {
            return CompiledResult.Switched;
        }

        th.Stack[to] = value;
        return After(th, pc);
    }

    /// <summary>CONCAT.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult Concat(LuaThread th, uint i, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var @base = ci.Base;
        var b = Instruction.GetB(i);
        if (!LuaOps.Concat(th, @base + b, @base + Instruction.GetC(i), @base, frames: true))
        {
            return CompiledResult.Switched;
        }

        th.Stack[@base + Instruction.GetA(i)] = th.Stack[@base + b];
        return After(th, pc);
    }

    // ---- Tests ----

    /// <summary>TEST and TESTSET, without what follows from it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTruthy(ref LuaValue value) => value.IsTruthy;

    /// <summary>EQ with nil.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNil(ref LuaValue value) => value.IsNil;

    /// <summary>EQ with another constant that isn't a number. None has a metamethod.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EqualConstant(ref LuaValue value, ref LuaValue constant) => LuaValue.RawEquals(value, constant);

    /// <summary>
    /// EQ, LT or LE of operands that aren't both numbers. Returns 0 or 1 for the comparison's result, or the
    /// <see cref="CompiledResult"/> to return with, which is larger: a comparison never makes a tail call. When it stops
    /// after comparing, the saved pc is where the test leads.
    /// </summary>
    [MethodImpl(Slow)]
    public static int CompareSlow(LuaThread th, uint i, int pc) => Compare(th, i, pc, counting: false);

    /// <summary>The same from code that counts: the saved pc is past the JMP, as in the hooked loop.</summary>
    [MethodImpl(Slow)]
    internal static int CompareSlowCounting(LuaThread th, uint i, int pc) => Compare(th, i, pc, counting: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Compare(LuaThread th, uint i, int pc, bool counting)
    {
        ref var ci = ref th.Frames[th.Depth];
        ref readonly var x = ref RK(th, ref ci, Instruction.GetB(i));
        ref readonly var y = ref RK(th, ref ci, Instruction.GetC(i));
        var op = Instruction.GetOp(i);
        bool result, done;
        if (op == OpCode.Eq)
        {
            if (LuaValue.RawEquals(x, y))
            {
                return 1;
            }

            if (x.Type != y.Type || !(x.IsTable || x.IsUserdata))
            {
                return 0;
            }

            ci.Pc = pc;
            done = LuaOps.Equal(th, x, y, frames: true, out result);
        }
        else
        {
            ci.Pc = pc;
            done = op == OpCode.Lt
                ? LuaOps.LessThan(th, x, y, frames: true, out result)
                : LuaOps.LessEqual(th, x, y, frames: true, out result);
        }

        if (!done)
        {
            return (int)CompiledResult.Switched;
        }

        var next = result != (Instruction.GetA(i) != 0) ? pc + 1
            : counting ? Interpreter.TakeJump(Running(th).Proto.Code, pc)
            : pc;
        var stopped = After(th, next);
        return stopped == CompiledResult.Returned ? (result ? 1 : 0) : (int)stopped;
    }

    // ---- Loops ----

    /// <summary>
    /// FORPREP. Returns with three numbers in the registers from <paramref name="a"/>, which only FORLOOP changes, so
    /// that <see cref="ForLoop"/> need not test them.
    /// </summary>
    [MethodImpl(Slow)]
    public static void ForPrep(LuaThread th, int a, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        Interpreter.ForPrep(th, ref ci, ref th.Stack[ci.Base + a], pc);
    }

    /// <summary>FORLOOP on the registers from <paramref name="index"/>. True while the loop goes on.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ForLoop(ref LuaValue index)
    {
        var step = Unsafe.Add(ref index, 2).NumberUnchecked;
        var next = index.NumberUnchecked + step;
        var limit = Unsafe.Add(ref index, 1).NumberUnchecked;
        if (!(step > 0 ? next <= limit : limit <= next))
        {
            return false;
        }

        LuaValue.StoreNumber(ref index, next);
        LuaValue.StoreNumber(ref Unsafe.Add(ref index, 3), next);
        return true;
    }

    /// <summary>
    /// TFORLOOP. Returns 1 to go on with the body, whose pc is <paramref name="body"/>, 0 when the loop is done, or the
    /// <see cref="CompiledResult"/> to return with.
    /// </summary>
    [MethodImpl(Slow)]
    public static int ForIn(LuaThread th, uint i, int pc, int body)
    {
        var depth = th.Depth;
        ref var ci = ref th.Frames[depth];
        var a = Instruction.GetA(i);
        var func = ci.Base + a + 3;
        var results = Instruction.GetC(i);
        var stack = th.Stack;
        stack[func + 2] = stack[func - 1];
        stack[func + 1] = stack[func - 2];
        stack[func] = stack[func - 3];
        ci.Pc = pc;
        th.Top = func + 3;
        if (stack[func].AsObject() is LuaClosure iterator)
        {
            Interpreter.PushLuaFrame(th, iterator, func, 2, results, FrameKind.ForIn);
            return (int)CompiledResult.Switched;
        }

        if (Interpreter.CallOther(th, func, 2, results, a + 3, FrameKind.ForIn))
        {
            return (int)Pushed(th);
        }

        if (th.Leaving != LeaveReason.None)
        {
            // A yield, whose resume completes this step, or a raised error.
            return (int)CompiledResult.Stopped;
        }

        stack = th.Stack;
        var more = !stack[func].IsNil;
        if (more)
        {
            stack[func - 1] = stack[func];
        }

        if (th.Engine.Interrupted)
        {
            LuaHooks.LeaveForIn(th, depth, more ? body : pc + 1);
            return (int)CompiledResult.Stopped;
        }

        return more ? 1 : 0;
    }

    // ---- Functions ----

    /// <summary>CALL. <paramref name="b"/> and <paramref name="c"/> are the instruction's, plus one of what they count.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult Call(LuaThread th, int a, int b, int c, int pc) => Call(th, a, b, c, pc, counting: false);

    /// <summary><see cref="Call(LuaThread, int, int, int, int)"/> in code that counts, for a function in the same form.</summary>
    [MethodImpl(Slow)]
    internal static CompiledResult CallCounting(LuaThread th, int a, int b, int c, int pc) => Call(th, a, b, c, pc, counting: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledResult Call(LuaThread th, int a, int b, int c, int pc, bool counting)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var func = ci.Base + a;
        var nargs = b != 0 ? b - 1 : th.Top - func - 1;
        if (th.Stack[func].AsObject() is not LuaClosure callee)
        {
            return counting ? CallOtherCounting(th, func, nargs, c - 1, a) : CallOther(th, func, nargs, c - 1, a);
        }

        if (b == 0 || !Interpreter.TryPushLuaFrame(th, callee, func, nargs, c - 1))
        {
            Interpreter.PushLuaFrame(th, callee, func, nargs, c - 1, FrameKind.Call);
        }

        return Run(th, callee, counting);
    }

    /// <summary>
    /// Code that counts has found that an event may come in the segment at <paramref name="pc"/>
    /// (compile-under-count-hook D2).
    /// </summary>
    [MethodImpl(Slow)]
    internal static CompiledResult Due(LuaThread th, int pc)
    {
        th.Frames[th.Depth].Pc = pc;
        return CompiledResult.Due;
    }

    /// <summary>
    /// Takes the <paramref name="count"/> instructions that a segment has from <paramref name="pc"/> on from the
    /// countdown, after a slow path in its middle gave them back. <see cref="CompiledResult.Returned"/> if no event comes in them.
    /// </summary>
    [MethodImpl(Slow)]
    internal static CompiledResult PayRest(LuaThread th, int pc, int count)
    {
        if (th.HookCountdown <= count)
        {
            return Due(th, pc);
        }

        th.HookCountdown -= count;
        return CompiledResult.Returned;
    }

    // Runs the frame just pushed for the function, from its start, if it is compiled. The loop does otherwise.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledResult Run(LuaThread th, LuaClosure callee, bool counting)
    {
        if (callee.Proto.CompiledFor(counting) is not { } code || !HasStack(th.Engine))
        {
            return CompiledResult.Switched;
        }

        // Entries has pc 0 always.
        var result = code.Function(th);
        return result == CompiledResult.TailCall ? RunTailCalls(th, counting) : result;
    }

    // Runs what tail calls put in the frame, while it is compiled (D-042).
    [MethodImpl(Slow)]
    private static CompiledResult RunTailCalls(LuaThread th, bool counting)
    {
        while (Running(th).Proto.CompiledFor(counting) is { } code)
        {
            var result = code.Function(th);
            if (result != CompiledResult.TailCall)
            {
                return result;
            }
        }

        return CompiledResult.Switched;
    }

    // Calls what isn't a Lua function, for all or a number of results. Two methods, so that neither has to keep which it is
    // over the call.
    [MethodImpl(Slow)]
    private static CompiledResult CallOther(LuaThread th, int func, int nargs, int results, int register) =>
        CallOther(th, func, nargs, results, register, counting: false);

    [MethodImpl(Slow)]
    private static CompiledResult CallOtherCounting(LuaThread th, int func, int nargs, int results, int register) =>
        CallOther(th, func, nargs, results, register, counting: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledResult CallOther(LuaThread th, int func, int nargs, int results, int register, bool counting)
    {
        var depth = th.Depth;
        if (Interpreter.CallOther(th, func, nargs, results, register, FrameKind.Call))
        {
            // pcall's function, one with __call, or one that a .NET function asked for. If it is this call's, it returns
            // here as from Call; otherwise its return goes on in the loop (FinishReturn). An error in it does so too.
            return th.Engine.Interrupted ? CompiledResult.Stopped : Run(th, Running(th), counting);
        }

        if (!th.Engine.Interrupted)
        {
            return CompiledResult.Returned;
        }

        Interpreter.Leave(th, results >= 0 ? func + results : th.Top, th.Frames[depth].Top);
        return CompiledResult.Stopped;
    }

    /// <summary>
    /// TAILCALL. <see cref="CompiledResult.Returned"/> after a .NET function, whose results the RETURN that follows
    /// returns.
    /// </summary>
    [MethodImpl(Slow)]
    public static CompiledResult TailCall(LuaThread th, int a, int b, int pc) => TailCall(th, a, b, pc, counting: false);

    /// <summary>TAILCALL from code that counts.</summary>
    [MethodImpl(Slow)]
    internal static CompiledResult TailCallCounting(LuaThread th, int a, int b, int pc) => TailCall(th, a, b, pc, counting: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledResult TailCall(LuaThread th, int a, int b, int pc, bool counting)
    {
        ref var ci = ref th.Frames[th.Depth];
        ci.Pc = pc;
        var func = ci.Base + a;
        var nargs = b != 0 ? b - 1 : th.Top - func - 1;
        if (!th.Stack[func].IsFunction)
        {
            Interpreter.ResolveCallable(th, func, ref nargs, a);
        }

        if (th.Stack[func].AsObject() is LuaClosure callee)
        {
            Interpreter.ReplaceFrame(th, callee, func, nargs);
            return CompiledResult.TailCall;
        }

        return counting ? CallOtherCounting(th, func, nargs, -1, a) : CallOther(th, func, nargs, -1, a);
    }

    /// <summary>RETURN.</summary>
    [MethodImpl(Slow)]
    public static CompiledResult Return(LuaThread th, int a, int b)
    {
        var depth = th.Depth;
        ref var ci = ref th.Frames[depth];
        var @base = ci.Base;
        var first = @base + a;
        th.CloseUpvalues(@base);
        if (b is 1 or 2 && Interpreter.TryReturnOne(th, ref ci, depth, first, hasResult: b == 2))
        {
            return CompiledResult.Returned;
        }

        var count = b != 0 ? b - 1 : th.Top - first;
        var kind = Interpreter.Return(th, depth, first, count, out var target, out var aux);
        return kind == FrameKind.Call ? CompiledResult.Returned : FinishReturn(th, kind, target, aux);
    }

    // The frame was one that only the loop starts, so it goes on from here, or stops.
    [MethodImpl(Slow)]
    private static CompiledResult FinishReturn(LuaThread th, FrameKind kind, int func, int aux)
    {
        switch (kind)
        {
            case FrameKind.Boundary:
                return CompiledResult.Stopped;
            case FrameKind.Meta:
                // Code that counts runs under a hook and no other does, as a change of the hook makes both leave.
                Interpreter.CompleteMeta(th, func, aux, takeJump: th.HookMask != LuaHookMask.None);
                return CompiledResult.Switched;
            case FrameKind.ForIn:
                Interpreter.CompleteForIn(th);
                return CompiledResult.Switched;
            case FrameKind.Continue:
                return Interpreter.ContinueAfterReturn(th) ? Pushed(th) : CompiledResult.Stopped;
            default:
                throw new System.Diagnostics.UnreachableException($"A Lua frame of kind {kind} returned.");
        }
    }

    /// <summary>CLOSE, and a JMP that closes, from the stack slot <paramref name="level"/> up.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Close(LuaThread th, int level) => th.CloseUpvalues(level);

    /// <summary>NEWTABLE.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NewTable(LuaThread th, ref LuaValue to, uint i) => Interpreter.NewTable(th, ref to, i);

    /// <summary>CLOSURE.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NewClosure(LuaThread th, LuaFunction closure, int @base, ref LuaValue to, int index) =>
        Interpreter.NewClosure(th, Unsafe.As<LuaClosure>(closure), @base, ref to, index);

    /// <summary>VARARG. Can move the stack.</summary>
    [MethodImpl(Slow)]
    public static void VarArg(LuaThread th, int a, int b, int pc)
    {
        ref var ci = ref th.Frames[th.Depth];
        Interpreter.VarArg(th, ref ci, a, b, pc);
    }
}
