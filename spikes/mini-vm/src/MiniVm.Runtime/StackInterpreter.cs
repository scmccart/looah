using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// Stack-machine interpreter (design D2's comparison point). Each frame has its registers
/// (locals) at <c>base..base+MaxStack</c> and an operand stack just above them; every value
/// is pushed, operated on and popped back. Non-reentrant frames, same switch style as
/// <see cref="SwitchInterpreter{TWord, TCode, TMode}"/>.
/// </summary>
public static class StackInterpreter
{
    public static void Run(LuaEngine e, LuaClosure entry, int frameBase, int returnTo, int results)
    {
        var th = e.Thread;
        var globals = e.Globals;
        var cl = entry;
        var p = cl.Proto;
        var code = p.StackCode;
        var k = p.K;
        var stack = th.Stack;
        var @base = frameBase;
        var top = @base + p.MaxStack; // next free operand slot (absolute)
        var pc = 0;
        var depth = 0;
        th.Frames[0] = new CallInfo { Closure = cl, Base = @base, ReturnTo = returnTo, Results = results };
        ref var s0 = ref MemoryMarshal.GetArrayDataReference(stack);

        while (true)
        {
            var i = code[pc++];
            switch (i.Op)
            {
                case StackOp.PushR: Unsafe.Add(ref s0, top++) = Unsafe.Add(ref s0, @base + i.A); break;
                case StackOp.PushK: Unsafe.Add(ref s0, top++) = k[i.A]; break;
                case StackOp.PushNil: Unsafe.Add(ref s0, top++) = default; break;
                case StackOp.PushTrue: Unsafe.Add(ref s0, top++) = Value.True; break;
                case StackOp.PushFalse: Unsafe.Add(ref s0, top++) = Value.False; break;
                case StackOp.PushU: Unsafe.Add(ref s0, top++) = cl.Upvals[i.A].Get(); break;
                case StackOp.PushG: Unsafe.Add(ref s0, top++) = globals.Get(k[i.A]); break;
                case StackOp.PopR: Unsafe.Add(ref s0, @base + i.A) = Unsafe.Add(ref s0, --top); break;
                case StackOp.PopU: cl.Upvals[i.A].Set(Unsafe.Add(ref s0, --top)); break;
                case StackOp.PopG: globals.Set(k[i.A], Unsafe.Add(ref s0, --top)); break;
                case StackOp.GetTable:
                {
                    ref var t = ref Unsafe.Add(ref s0, top - 2);
                    ref readonly var key = ref Unsafe.Add(ref s0, top - 1);
                    Value v;
                    if (t.Ref is LuaTable table)
                    {
                        v = table.Get(key);
                        if (v.IsNil && table.Metatable is not null) v = Ops.Index(t, key);
                    }
                    else
                    {
                        v = Ops.Index(t, key);
                    }

                    t = v;
                    top--;
                    break;
                }

                case StackOp.SetTable:
                {
                    ref readonly var t = ref Unsafe.Add(ref s0, top - 3);
                    if (t.Ref is LuaTable { Metatable: null } table) table.Set(Unsafe.Add(ref s0, top - 2), Unsafe.Add(ref s0, top - 1));
                    else Ops.NewIndex(t, Unsafe.Add(ref s0, top - 2), Unsafe.Add(ref s0, top - 1));
                    top -= 3;
                    break;
                }

                case StackOp.NewTable: Unsafe.Add(ref s0, top++) = e.NewTable(i.A, i.B); break;
                case StackOp.Add:
                case StackOp.Sub:
                case StackOp.Mul:
                case StackOp.Div:
                case StackOp.Mod:
                case StackOp.Pow:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 2);
                    ref readonly var y = ref Unsafe.Add(ref s0, top - 1);
                    if (x.IsNumber && y.IsNumber)
                    {
                        var a = x.Number;
                        var b = y.Number;
                        x = Value.FromNumber(i.Op switch
                        {
                            StackOp.Add => a + b,
                            StackOp.Sub => a - b,
                            StackOp.Mul => a * b,
                            StackOp.Div => a / b,
                            StackOp.Mod => Ops.Mod(a, b),
                            _ => Math.Pow(a, b),
                        });
                    }
                    else
                    {
                        x = Ops.Arith(OpCode.Add + (i.Op - StackOp.Add), x, y);
                    }

                    top--;
                    break;
                }

                case StackOp.Unm:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 1);
                    x = x.IsNumber ? Value.FromNumber(-x.Number) : Ops.Unm(x);
                    break;
                }

                case StackOp.Not:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 1);
                    x = Value.FromBool(!x.IsTruthy);
                    break;
                }

                case StackOp.Len:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 1);
                    x = Ops.Len(x);
                    break;
                }

                case StackOp.Concat:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 2);
                    x = Ops.Concat(x, Unsafe.Add(ref s0, top - 1));
                    top--;
                    break;
                }

                case StackOp.Eq:
                case StackOp.Lt:
                case StackOp.Le:
                {
                    ref var x = ref Unsafe.Add(ref s0, top - 2);
                    ref readonly var y = ref Unsafe.Add(ref s0, top - 1);
                    bool r;
                    if (x.IsNumber && y.IsNumber)
                    {
                        r = i.Op == StackOp.Eq ? x.Number == y.Number : i.Op == StackOp.Lt ? x.Number < y.Number : x.Number <= y.Number;
                    }
                    else
                    {
                        r = i.Op == StackOp.Eq ? x.Equals(y) : i.Op == StackOp.Lt ? Ops.Lt(x, y) : Ops.Le(x, y);
                    }

                    x = Value.FromBool(r);
                    top--;
                    break;
                }

                case StackOp.Jmp: pc += i.B; break;
                case StackOp.JmpIf:
                    if (Unsafe.Add(ref s0, --top).IsTruthy) pc += i.B;
                    break;
                case StackOp.JmpIfNot:
                    if (!Unsafe.Add(ref s0, --top).IsTruthy) pc += i.B;
                    break;
                case StackOp.Call:
                {
                    var nargs = i.A;
                    var nres = i.B;
                    var func = top - nargs - 1;
                    var fv = stack[func];
                    if (fv.Ref is LuaClosure callee)
                    {
                        var cp = callee.Proto;
                        var nb = func + 1;
                        if (nb + cp.FrameSize > stack.Length)
                        {
                            th.EnsureStack(nb + cp.FrameSize);
                            stack = th.Stack;
                            s0 = ref MemoryMarshal.GetArrayDataReference(stack);
                        }

                        for (var a = nargs; a < cp.NumParams; a++) stack[nb + a] = default;
                        th.Frames[depth].Pc = pc;
                        depth++;
                        th.EnsureFrames(depth);
                        th.Frames[depth] = new CallInfo { Closure = callee, Base = nb, ReturnTo = func, Results = nres };
                        cl = callee;
                        p = cp;
                        code = p.StackCode;
                        k = p.K;
                        @base = nb;
                        top = nb + p.MaxStack;
                        pc = 0;
                    }
                    else if (fv.Ref is NativeFunction nf)
                    {
                        Ops.CallNative(th, nf, func, nargs, nres);
                        stack = th.Stack;
                        s0 = ref MemoryMarshal.GetArrayDataReference(stack);
                        top = func + nres;
                    }
                    else
                    {
                        throw Ops.NotCallable(fv);
                    }

                    break;
                }

                case StackOp.TailCall:
                {
                    var nargs = i.A;
                    var func = top - nargs - 1;
                    var fv = stack[func];
                    if (fv.Ref is LuaClosure callee)
                    {
                        var cp = callee.Proto;
                        Ops.ReplaceFrame(th, @base, func, nargs, cp);
                        stack = th.Stack;
                        s0 = ref MemoryMarshal.GetArrayDataReference(stack);
                        ref var tci = ref th.Frames[depth];
                        tci.Closure = callee;
                        tci.TailCalls++;
                        cl = callee;
                        p = cp;
                        code = p.StackCode;
                        k = p.K;
                        top = @base + p.MaxStack;
                        pc = 0;
                    }
                    else if (fv.Ref is NativeFunction nf)
                    {
                        var want = th.Frames[depth].Results;
                        Ops.TailNative(th, nf, func, nargs, want);
                        stack = th.Stack;
                        s0 = ref MemoryMarshal.GetArrayDataReference(stack);
                        top = func + want;
                    }
                    else
                    {
                        throw Ops.NotCallable(fv);
                    }

                    break;
                }

                case StackOp.Return:
                {
                    var n = i.A;
                    if (th.OpenUpvals is not null && th.OpenUpvals.Index >= @base) th.CloseUpvals(@base);
                    ref var ci = ref th.Frames[depth];
                    if (n < 0) n = ci.Results;
                    var first = top - n;
                    for (var a = 0; a < ci.Results; a++) stack[ci.ReturnTo + a] = a < n ? stack[first + a] : default;
                    if (depth == 0) return;
                    var resultTop = ci.ReturnTo + ci.Results;
                    depth--;
                    ref var caller = ref th.Frames[depth];
                    cl = caller.Closure;
                    p = cl.Proto;
                    code = p.StackCode;
                    k = p.K;
                    @base = caller.Base;
                    pc = caller.Pc;
                    top = resultTop;
                    break;
                }

                case StackOp.ForPrep:
                {
                    ref var init = ref Unsafe.Add(ref s0, @base + i.A);
                    if (!init.IsNumber || !Unsafe.Add(ref s0, @base + i.A + 1).IsNumber || !Unsafe.Add(ref s0, @base + i.A + 2).IsNumber)
                        throw new LuaException("'for' initial value, limit and step must be numbers");
                    init = Value.FromNumber(init.Number - Unsafe.Add(ref s0, @base + i.A + 2).Number);
                    pc += i.B;
                    break;
                }

                case StackOp.ForLoop:
                {
                    var a = @base + i.A;
                    ref var idx = ref Unsafe.Add(ref s0, a);
                    var step = Unsafe.Add(ref s0, a + 2).Number;
                    var n = idx.Number + step;
                    var limit = Unsafe.Add(ref s0, a + 1).Number;
                    if (step > 0 ? n <= limit : n >= limit)
                    {
                        pc += i.B;
                        idx = Value.FromNumber(n);
                        Unsafe.Add(ref s0, a + 3) = idx;
                    }

                    break;
                }

                case StackOp.Closure: Unsafe.Add(ref s0, top++) = Ops.MakeClosure(th, p.Protos[i.A], cl, @base); break;
                case StackOp.Close: th.CloseUpvals(@base + i.A); break;
                default: throw new InvalidOperationException($"bad opcode {i.Op}");
            }
        }
    }
}
