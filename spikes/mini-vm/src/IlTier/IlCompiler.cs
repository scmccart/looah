using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using MiniVm.Frontend;
using OpCode = MiniVm.Frontend.OpCode;

namespace MiniVm.IlTier;

/// <summary>Where compiled code keeps registers (design D1).</summary>
public enum RegisterMode
{
    /// <summary>(a) Registers live in the Lua stack, reached through a <c>ref</c> to the frame base.</summary>
    SharedStack,

    /// <summary>
    /// (b) Registers are cached in IL locals and written back to the stack before every call and return. Functions
    /// that create closures or use a generic <c>for</c> (which need registers in the stack) fall back to (a).
    /// </summary>
    Locals,
}

public sealed record TierOptions
{
    public int CallThreshold { get; init; } = 1000;

    public int LoopThreshold { get; init; } = 10_000;

    /// <summary>Compile on a thread-pool thread and keep interpreting meanwhile.</summary>
    public bool Background { get; init; }

    public RegisterMode Mode { get; init; } = RegisterMode.SharedStack;

    /// <summary>How compiled code makes tail calls (tail-call spike, design D3); only the trampoline is unbounded.</summary>
    public TailCallStrategy TailCalls { get; init; } = TailCallStrategy.Trampoline;
}

/// <summary>The tail-call strategies the tail-call spike compares.</summary>
public enum TailCallStrategy
{
    /// <summary>The frame is replaced and the caller's trampoline runs the callee (unbounded).</summary>
    Trampoline,
    /// <summary>(a) Functions that make tail calls are never compiled; the interpreter runs them.</summary>
    Interpret,
    /// <summary>(b) An ordinary .NET call while the stack has room, the trampoline otherwise; bounded by the frame limit, so for measurement only.</summary>
    DirectCall,
}

/// <summary>
/// The baseline compiled tier (tiered IL compiler spike): each Lua function becomes one <see cref="DynamicMethod"/>
/// with the interpreter's frame contract (<see cref="CompiledFunction"/>). Opcodes translate one to one into calls
/// of <see cref="TierOps"/> helpers with constant operands, and jumps into IL branches.
/// </summary>
[RequiresDynamicCode("The IL tier compiles Lua functions with DynamicMethod.")]
public sealed class IlCompiler : ITierCompiler
{
    private readonly ConcurrentDictionary<RtProto, byte> _queued = new();
    private long _compileTicks;
    private long _ilBytes;
    private int _functions;
    private int _instructions;

    public IlCompiler(TierOptions? options = null) => Options = options ?? new TierOptions();

    public TierOptions Options { get; }

    public int CallThreshold => Options.CallThreshold;

    public int LoopThreshold => Options.LoopThreshold;

    /// <summary>Functions compiled so far.</summary>
    public int Functions => _functions;

    /// <summary>Bytecode instructions compiled so far.</summary>
    public int Instructions => _instructions;

    /// <summary>IL bytes emitted so far.</summary>
    public long IlBytes => _ilBytes;

    /// <summary>Time spent emitting IL and creating delegates (the JIT compiles each method later, at its first call).</summary>
    public TimeSpan CompileTime => TimeSpan.FromTicks(_compileTicks);

    /// <summary>Installs a tier on <paramref name="e"/>.</summary>
    public static IlCompiler Install(LuaEngine e, TierOptions? options = null)
    {
        var tier = new IlCompiler(options);
        e.Tier = tier;
        return tier;
    }

    public CompiledFunction? Request(RtProto p)
    {
        if (p.Compiled is { } done) return done;
        if (Options.TailCalls == TailCallStrategy.Interpret && p.Code.Any(i => i.Op == OpCode.TailCall)) return null;
        if (Options.Background)
        {
            if (_queued.TryAdd(p, 0)) ThreadPool.UnsafeQueueUserWorkItem(static s => s.Self.Publish(s.P), (Self: this, P: p), preferLocal: false);
            return null;
        }

        return Publish(p);
    }

    private CompiledFunction Publish(RtProto p)
    {
        var start = Stopwatch.GetTimestamp();
        var fn = Compile(p, Options.Mode, out var ilBytes, Options.TailCalls == TailCallStrategy.DirectCall);
        Interlocked.Add(ref _compileTicks, Stopwatch.GetElapsedTime(start).Ticks);
        Interlocked.Add(ref _ilBytes, ilBytes);
        Interlocked.Add(ref _instructions, p.Code.Length);
        Interlocked.Increment(ref _functions);
        p.Compiled = fn;
        return fn;
    }

    /// <summary>Compiles one function.</summary>
    public static CompiledFunction Compile(RtProto p, RegisterMode mode, out int ilBytes, bool directTailCalls = false)
    {
        var dm = new DynamicMethod("lua:" + p.Name, typeof(CompiledResult), [typeof(LuaEngine), typeof(LuaThread)], typeof(IlCompiler).Module, skipVisibility: true);
        var il = dm.GetILGenerator(p.Code.Length * 24 + 64);
        new Emitter(il, p, mode, directTailCalls).Emit();
        ilBytes = il.ILOffset;
        return dm.CreateDelegate<CompiledFunction>();
    }

    private sealed class Emitter
    {
        private static readonly int Size = Unsafe.SizeOf<Value>();
        private static readonly Type V = typeof(Value);

        private readonly ILGenerator _il;
        private readonly RtProto _p;
        private readonly bool _locals;
        private readonly LocalBuilder _base;
        private readonly LocalBuilder _cl;
        private readonly LocalBuilder _k;
        private readonly LocalBuilder _regs;
        private readonly LocalBuilder[] _r = [];
        private readonly Label[] _labels;
        private readonly Label _yield;

        private readonly bool _directTailCalls;

        public Emitter(ILGenerator il, RtProto p, RegisterMode mode, bool directTailCalls)
        {
            _directTailCalls = directTailCalls;
            _il = il;
            _p = p;
            _locals = mode == RegisterMode.Locals && !p.Code.Any(i => i.Op is OpCode.Closure or OpCode.TForLoop);
            _base = il.DeclareLocal(typeof(int));
            _cl = il.DeclareLocal(typeof(LuaClosure));
            _k = il.DeclareLocal(typeof(Value[]));
            _regs = il.DeclareLocal(V.MakeByRefType());
            if (_locals)
            {
                _r = new LocalBuilder[p.MaxStack];
                for (var i = 0; i < _r.Length; i++) _r[i] = il.DeclareLocal(V);
            }

            _labels = new Label[p.Code.Length];
            for (var i = 0; i < _labels.Length; i++) _labels[i] = il.DefineLabel();
            _yield = il.DefineLabel();
        }

        public void Emit()
        {
            // Prologue: frame base, closure, constants, and (locals variant) the registers out of the stack.
            _il.Emit(OpCodes.Ldarg_1);
            Call(nameof(TierOps.Base));
            _il.Emit(OpCodes.Stloc, _base);
            _il.Emit(OpCodes.Ldarg_1);
            Call(nameof(TierOps.Closure));
            _il.Emit(OpCodes.Stloc, _cl);
            _il.Emit(OpCodes.Ldloc, _cl);
            _il.Emit(OpCodes.Callvirt, typeof(LuaClosure).GetProperty(nameof(LuaClosure.Proto))!.GetMethod!);
            _il.Emit(OpCodes.Callvirt, typeof(RtProto).GetProperty(nameof(RtProto.K))!.GetMethod!);
            _il.Emit(OpCodes.Stloc, _k);
            ReloadRegs();
            if (_locals)
                for (var r = 0; r < _r.Length; r++) LoadLocal(r);

            for (var pc = 0; pc < _p.Code.Length; pc++)
            {
                _il.MarkLabel(_labels[pc]);
                Instruction(pc, _p.Code[pc]);
            }

            _il.MarkLabel(_yield);
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Ret);
        }

        private void Instruction(int pc, Instr i)
        {
            var il = _il;
            switch (i.Op)
            {
                case OpCode.Move:
                    Reg(i.A);
                    Reg(i.B);
                    il.Emit(OpCodes.Ldobj, V);
                    il.Emit(OpCodes.Stobj, V);
                    break;
                case OpCode.LoadK:
                    Reg(i.A);
                    Rk(Instr.RkConstant + i.B);
                    il.Emit(OpCodes.Ldobj, V);
                    il.Emit(OpCodes.Stobj, V);
                    break;
                case OpCode.LoadBool:
                    Reg(i.A);
                    Int(i.B != 0 ? 1 : 0);
                    Call(nameof(TierOps.LoadBool));
                    if (i.C != 0) il.Emit(OpCodes.Br, _labels[pc + 2]);
                    break;
                case OpCode.LoadNil:
                    for (var r = i.A; r <= i.A + i.B; r++)
                    {
                        Reg(r);
                        il.Emit(OpCodes.Initobj, V);
                    }

                    break;
                case OpCode.GetUpval:
                    il.Emit(OpCodes.Ldloc, _cl);
                    Int(i.B);
                    Reg(i.A);
                    Call(nameof(TierOps.GetUpval));
                    break;
                case OpCode.SetUpval:
                    il.Emit(OpCodes.Ldloc, _cl);
                    Int(i.B);
                    Reg(i.A);
                    Call(nameof(TierOps.SetUpval));
                    break;
                case OpCode.GetGlobal:
                    il.Emit(OpCodes.Ldarg_0);
                    Rk(Instr.RkConstant + i.B);
                    Reg(i.A);
                    Call(nameof(TierOps.GetGlobal));
                    break;
                case OpCode.SetGlobal:
                    il.Emit(OpCodes.Ldarg_0);
                    Rk(Instr.RkConstant + i.B);
                    Reg(i.A);
                    Call(nameof(TierOps.SetGlobal));
                    break;
                case OpCode.GetTable:
                    Reg(i.A);
                    Reg(i.B);
                    Rk(i.C);
                    Call(nameof(TierOps.GetTable));
                    break;
                case OpCode.SetTable:
                    Reg(i.A);
                    Rk(i.B);
                    Rk(i.C);
                    Call(nameof(TierOps.SetTable));
                    break;
                case OpCode.NewTable:
                    il.Emit(OpCodes.Ldarg_0);
                    Reg(i.A);
                    Int(i.B);
                    Int(i.C);
                    Call(nameof(TierOps.NewTable));
                    break;
                case OpCode.Self:
                    Reg(i.A);
                    Reg(i.A + 1);
                    Reg(i.B);
                    Rk(i.C);
                    Call(nameof(TierOps.Self));
                    break;
                case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow:
                    Reg(i.A);
                    Rk(i.B);
                    Rk(i.C);
                    Call(i.Op.ToString());
                    break;
                case OpCode.Unm or OpCode.Not or OpCode.Len:
                    Reg(i.A);
                    Reg(i.B);
                    Call(i.Op.ToString());
                    break;
                case OpCode.Concat:
                    Reg(i.A);
                    Reg(i.B);
                    Reg(i.C);
                    Call(nameof(TierOps.Concat));
                    break;
                case OpCode.Jmp:
                    il.Emit(OpCodes.Br, _labels[pc + 1 + i.B]);
                    break;
                case OpCode.Eq or OpCode.Lt or OpCode.Le:
                    // if (result != A) skip the following jump.
                    Rk(i.B);
                    Rk(i.C);
                    Call(i.Op.ToString());
                    il.Emit(i.A != 0 ? OpCodes.Brfalse : OpCodes.Brtrue, _labels[pc + 2]);
                    break;
                case OpCode.Test:
                    Reg(i.A);
                    Call(nameof(TierOps.Truthy));
                    il.Emit(i.C != 0 ? OpCodes.Brfalse : OpCodes.Brtrue, _labels[pc + 2]);
                    break;
                case OpCode.Call:
                    WriteBack(0, _r.Length);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _base);
                    Int(i.A);
                    Int(i.B);
                    Int(i.C);
                    Int(pc + 1);
                    Call(nameof(TierOps.Call));
                    il.Emit(OpCodes.Brtrue, _yield);
                    ReloadRegs();
                    if (_locals)
                        for (var r = i.A; r < i.A + i.C - 1; r++) LoadLocal(r);
                    break;
                case OpCode.TailCall:
                {
                    // Tail-call spike (design D3): TierOps.TailCall replaces the frame (2) or makes an ordinary call (0, or 1 if
                    // it yielded); a non-zero result is this function's CompiledResult, 0 carries on to the RETURN A 0.
                    WriteBack(0, _r.Length);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _base);
                    Int(i.A);
                    Int(i.B);
                    Int(pc + 1);
                    Call(_directTailCalls ? nameof(TierOps.TailCallDirect) : nameof(TierOps.TailCall));
                    var carryOn = il.DefineLabel();
                    il.Emit(OpCodes.Dup);
                    il.Emit(OpCodes.Brfalse, carryOn);
                    il.Emit(OpCodes.Ret);
                    il.MarkLabel(carryOn);
                    il.Emit(OpCodes.Pop);
                    ReloadRegs();
                    break;
                }

                case OpCode.Return:
                {
                    var n = i.B - 1;
                    WriteBack(i.A, i.A + n);
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _base);
                    Int(i.A);
                    Int(n);
                    Call(nameof(TierOps.Return));
                    il.Emit(OpCodes.Ldc_I4_0);
                    il.Emit(OpCodes.Ret);
                    break;
                }

                case OpCode.ForPrep:
                    Reg(i.A);
                    Reg(i.A + 1);
                    Reg(i.A + 2);
                    Call(nameof(TierOps.ForPrep));
                    il.Emit(OpCodes.Br, _labels[pc + 1 + i.B]);
                    break;
                case OpCode.ForLoop:
                    Reg(i.A);
                    Reg(i.A + 1);
                    Reg(i.A + 2);
                    Reg(i.A + 3);
                    Call(nameof(TierOps.ForLoop));
                    il.Emit(OpCodes.Brtrue, _labels[pc + 1 + i.B]);
                    break;
                case OpCode.TForLoop:
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _base);
                    Int(i.A);
                    Int(i.C);
                    Call(nameof(TierOps.TForLoop));
                    il.Emit(OpCodes.Brfalse, _labels[pc + 2]);
                    break;
                case OpCode.Closure:
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _cl);
                    Int(i.B);
                    il.Emit(OpCodes.Ldloc, _base);
                    Reg(i.A);
                    Call(nameof(TierOps.MakeClosure));
                    break;
                case OpCode.Close:
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldloc, _base);
                    Int(i.A);
                    il.Emit(OpCodes.Add);
                    Call(nameof(TierOps.Close));
                    break;
                default:
                    throw new NotSupportedException($"opcode {i.Op}");
            }
        }

        /// <summary>Pushes the address of register <paramref name="r"/>.</summary>
        private void Reg(int r)
        {
            if (_locals)
            {
                _il.Emit(OpCodes.Ldloca, _r[r]);
                return;
            }

            StackReg(r);
        }

        private void StackReg(int r)
        {
            _il.Emit(OpCodes.Ldloc, _regs);
            if (r == 0) return;
            Int(r * Size);
            _il.Emit(OpCodes.Add);
        }

        /// <summary>Pushes the address of an RK operand: a register, or an element of the constant array.</summary>
        private void Rk(int x)
        {
            if (x < Instr.RkConstant)
            {
                Reg(x);
                return;
            }

            _il.Emit(OpCodes.Ldloc, _k);
            Int(x - Instr.RkConstant);
            _il.Emit(OpCodes.Readonly);
            _il.Emit(OpCodes.Ldelema, V);
        }

        private void ReloadRegs()
        {
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldloc, _base);
            Call(nameof(TierOps.Regs));
            _il.Emit(OpCodes.Stloc, _regs);
        }

        private void LoadLocal(int r)
        {
            StackReg(r);
            _il.Emit(OpCodes.Ldobj, V);
            _il.Emit(OpCodes.Stloc, _r[r]);
        }

        /// <summary>Locals variant: copies registers [from, to) back to the stack (the stack may have moved, so the base is reloaded first).</summary>
        private void WriteBack(int from, int to)
        {
            if (!_locals) return;
            ReloadRegs();
            for (var r = from; r < to && r < _r.Length; r++)
            {
                StackReg(r);
                _il.Emit(OpCodes.Ldloc, _r[r]);
                _il.Emit(OpCodes.Stobj, V);
            }
        }

        private void Int(int v) => _il.Emit(OpCodes.Ldc_I4, v);

        private void Call(string name) => _il.Emit(OpCodes.Call, Method(name));

        private static readonly ConcurrentDictionary<string, MethodInfo> Methods = new();

        private static MethodInfo Method(string name) =>
            Methods.GetOrAdd(name, static n => typeof(TierOps).GetMethod(n, BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException(nameof(TierOps), n));
    }
}
