using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using Looah.Frontend.Ir;

namespace Looah;

/// <summary>
/// Run-time errors, worded as PUC-Rio 5.1.5 words them (design D3, D-019). Each throws a <see cref="LuaException"/>
/// from a method kept out of line, so the callers on the hot path stay small.
/// </summary>
/// <remarks>
/// A message from the interpreter starts with the position of the running Lua function (<c>mod.lua:3: </c>). A
/// message raised by a .NET function on Lua's behalf starts with the position of the Lua function that called it, as
/// <c>luaL_error</c> does. Variable names are found only when an error happens, by reading the bytecode back from
/// the failing instruction (<see cref="VariableInfo"/>), so code that runs correctly records nothing.
/// </remarks>
internal static class LuaErrors
{
    /// <summary>Raises <paramref name="message"/> with the position of the running Lua frame, if any.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run(LuaThread thread, string message) => throw Create(thread, message, thread.Depth);

    /// <summary>Raises <paramref name="message"/> with the position of the frame that called the running .NET function.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void FromHost(LuaThread thread, string message) =>
        throw new LuaException(new LuaValue(thread.Engine.Strings.Get(WhereLevel(thread, 1) + message)));

    /// <summary>
    /// <paramref name="message"/> prefixed by the position <paramref name="level"/> names (luaL_where), as bytes: a
    /// message that isn't UTF-8 keeps its bytes.
    /// </summary>
    public static LuaString AtLevel(LuaThread thread, int level, LuaString message)
    {
        var d = FrameDepth(thread, level);
        if (d < 0 || thread.Frames[d].Function is not LuaClosure closure)
        {
            return message;
        }

        var line = closure.Proto.LineAt(thread.Frames[d].Pc);
        if (line <= 0)
        {
            return message;
        }

        // "chunk:line: " written as bytes, so neither the chunk name nor the message goes through UTF-16.
        Span<byte> digits = stackalloc byte[11];
        line.TryFormat(digits, out var digitCount, provider: System.Globalization.CultureInfo.InvariantCulture);
        var chunk = closure.Proto.ChunkId;
        var prefix = chunk.Length + 1 + digitCount + 2;
        var length = (long)prefix + message.Length;
        if (length > thread.Engine.Options.MaxStringLength)
        {
            LuaThrow.StringLengthOverflow();
        }

        var bytes = length <= 256 ? stackalloc byte[256] : new byte[length];
        chunk.CopyTo(bytes);
        bytes[chunk.Length] = (byte)':';
        digits[..digitCount].CopyTo(bytes[(chunk.Length + 1)..]);
        bytes[prefix - 2] = (byte)':';
        bytes[prefix - 1] = (byte)' ';
        message.AsSpan().CopyTo(bytes[prefix..]);
        return thread.Engine.Strings.Get(bytes[..(int)length]);
    }

    /// <summary>An error with <paramref name="message"/> prefixed by the position of the Lua frame at <paramref name="depth"/>.</summary>
    public static LuaException Create(LuaThread thread, string message, int depth) =>
        new(new LuaValue(thread.Engine.Strings.Get(Where(thread, depth) + message)));

    /// <summary>
    /// <c>chunk:line: </c> for a Lua frame, or nothing for a .NET frame or none (luaL_where).
    /// </summary>
    public static string Where(LuaThread thread, int depth)
    {
        if (depth < 0 || depth > thread.Depth)
        {
            return "";
        }

        ref var ci = ref thread.Frames[depth];
        if (ci.Function is not LuaClosure closure)
        {
            return "";
        }

        var line = closure.Proto.LineAt(ci.Pc);
        return line > 0 ? $"{Text(closure.Proto.ChunkId)}:{line}: " : "";
    }

    /// <summary>
    /// <c>chunk:line: </c> for the function <paramref name="level"/> levels up from the running .NET function (1 is its
    /// caller), as <c>error(msg, level)</c> and <c>luaL_where</c> count them. Levels count as in PUC-Rio's
    /// <c>lua_getstack</c>: each tail call lost below a frame is a level, and so is <c>pcall</c>, which looah runs as
    /// a flag on the protected frame rather than as a frame of its own. A level that is .NET, a tail call or past the
    /// bottom gives nothing.
    /// </summary>
    public static string WhereLevel(LuaThread thread, int level) => Where(thread, FrameDepth(thread, level));

    /// <summary>
    /// What is at <paramref name="level"/>, counted as <see cref="WhereLevel"/> counts (lua_getstack), and in
    /// <paramref name="frame"/> the depth of the frame it belongs to: the level's own frame, or for
    /// <see cref="LevelKind.ProtectedCall"/> the frame the <c>pcall</c> protects (D-057); -1 for the other kinds.
    /// </summary>
    public static LevelKind FrameAtLevel(LuaThread thread, int level, out int frame)
    {
        frame = -1;
        if (level < 0)
        {
            return LevelKind.None;
        }

        for (var d = thread.Depth; d >= 0; d--)
        {
            if (level == 0)
            {
                frame = d;
                return LevelKind.Frame;
            }

            ref var ci = ref thread.Frames[d];
            var tailCalls = ci.Function is LuaClosure ? ci.TailCalls : 0;
            if (level <= tailCalls)
            {
                return LevelKind.TailCall;
            }

            level -= 1 + tailCalls;
            if (ci.HasProtectedCallLevel)
            {
                if (level == 0)
                {
                    frame = d;
                    return LevelKind.ProtectedCall;
                }

                level--;
            }
        }

        // Below the main thread's frames, the host that entered the engine plays lua.c's C caller, as tracebacks show it.
        return level == 0 && thread.IsMain ? LevelKind.Entry : LevelKind.None;
    }

    // The depth of the frame at level when the level is a frame's own, else -1.
    private static int FrameDepth(LuaThread thread, int level) =>
        FrameAtLevel(thread, level, out var frame) == LevelKind.Frame ? frame : -1;

    /// <summary>"stack overflow", from too many frames or stack slots.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void StackOverflow(LuaThread thread) => Run(thread, "stack overflow");

    /// <summary>"C stack overflow": .NET and Lua calls nested too deeply.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void CStackOverflow(LuaThread thread) => Run(thread, "C stack overflow");

    /// <summary>An error raised while an error handler was running (LUA_ERRERR).</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void ErrorInErrorHandling() => throw new LuaException("error in error handling") { InHandler = true };

    /// <summary>
    /// "attempt to <paramref name="operation"/> a nil value", naming the variable when <paramref name="register"/>
    /// is a register of the running frame (luaG_typeerror).
    /// </summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Type(LuaThread thread, LuaValue value, int register, string operation)
    {
        var info = register >= 0 ? VariableInfo(thread, thread.Depth, register) : null;
        Run(thread, info is null
            ? $"attempt to {operation} a {value.TypeName} value"
            : $"attempt to {operation} {info} (a {value.TypeName} value)");
    }

    /// <summary>Arithmetic on a value that isn't a number: names the first operand that can't be converted.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Arithmetic(LuaThread thread, LuaValue a, int registerA, LuaValue b, int registerB)
    {
        if (!LuaOps.ToNumber(a, out _))
        {
            Type(thread, a, registerA, "perform arithmetic on");
        }

        Type(thread, b, registerB, "perform arithmetic on");
    }

    /// <summary>Concatenation of a value that isn't a string or number: names the first such operand.</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Concatenate(LuaThread thread, LuaValue a, int registerA, LuaValue b, int registerB)
    {
        if (a.IsString || a.IsNumber)
        {
            Type(thread, b, registerB, "concatenate");
        }

        Type(thread, a, registerA, "concatenate");
    }

    /// <summary>"attempt to compare two table values" or "attempt to compare number with nil".</summary>
    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Compare(LuaThread thread, LuaValue a, LuaValue b)
    {
        var t1 = a.TypeName;
        var t2 = b.TypeName;
        Run(thread, t1 == t2 ? $"attempt to compare two {t1} values" : $"attempt to compare {t1} with {t2}");
    }

    /// <summary>
    /// What a register holds, for messages: <c>local 'a'</c>, <c>global 'x'</c>, <c>field 'x'</c>, <c>upvalue 'u'</c>
    /// or <c>method 'm'</c>, or null when it can't be told (getobjname).
    /// </summary>
    public static string? VariableInfo(LuaThread thread, int depth, int register)
    {
        if (depth < 0 || thread.Frames[depth].Function is not LuaClosure closure)
        {
            return null;
        }

        var (kind, name) = ObjectName(closure.Proto, thread.Frames[depth].Pc - 1, register);
        return kind is null ? null : $"{kind} '{name}'";
    }

    /// <summary>The kind and name of what register <paramref name="register"/> holds at instruction <paramref name="pc"/>.</summary>
    public static (string? Kind, string? Name) ObjectName(LuaProto proto, int pc, int register)
    {
        if (LocalName(proto, register + 1, pc) is { } local)
        {
            return ("local", local);
        }

        var at = LastSetter(proto, pc, register);
        if (at < 0)
        {
            return (null, null);
        }

        var i = proto.Code[at];
        switch (Instruction.GetOp(i))
        {
            case OpCode.GetGlobal:
                return ("global", ConstantName(proto, Instruction.GetBx(i)));
            case OpCode.Move:
            {
                var a = Instruction.GetA(i);
                var b = Instruction.GetB(i);
                return b < a ? ObjectName(proto, pc, b) : (null, null);
            }

            case OpCode.GetTable:
                return ("field", KeyName(proto, Instruction.GetC(i)));
            case OpCode.GetUpval:
                return ("upvalue", proto.Upvalues[Instruction.GetB(i)].Name);
            case OpCode.Self:
                return ("method", KeyName(proto, Instruction.GetC(i)));
            default:
                return (null, null);
        }
    }

    /// <summary>The <paramref name="number"/>-th local active at <paramref name="pc"/>, from 1 (luaF_getlocalname).</summary>
    public static string? LocalName(LuaProto proto, int number, int pc)
    {
        var locals = proto.Source.Locals;
        for (var i = 0; i < locals.Length && locals[i].StartPc <= pc; i++)
        {
            if (pc < locals[i].EndPc && --number == 0)
            {
                return locals[i].Name;
            }
        }

        return null;
    }

    private static string ConstantName(LuaProto proto, int index) =>
        proto.Constants[index] is { IsString: true } s ? s.ToString() : "?";

    private static string KeyName(LuaProto proto, int rk) =>
        Instruction.IsConstant(rk) ? ConstantName(proto, Instruction.ConstantIndex(rk)) : "?";

    /// <summary>
    /// The last instruction before <paramref name="lastPc"/> that set <paramref name="register"/>, following forward
    /// jumps that stay before it, as PUC-Rio's symbolic execution does (symbexec); or -1 if it is the final return.
    /// </summary>
    private static int LastSetter(LuaProto proto, int lastPc, int register)
    {
        var code = proto.Code;
        var last = -1;
        for (var pc = 0; pc < lastPc; pc++)
        {
            var i = code[pc];
            var op = Instruction.GetOp(i);
            var a = Instruction.GetA(i);
            if (SetsA(op) && a == register)
            {
                last = pc;
            }

            switch (op)
            {
                case OpCode.LoadNil:
                    if (a <= register && register <= Instruction.GetB(i))
                    {
                        last = pc;
                    }

                    break;
                case OpCode.TForLoop:
                    if (register >= a + 2)
                    {
                        last = pc;
                    }

                    break;
                case OpCode.Jmp:
                {
                    var dest = pc + 1 + Instruction.GetSBx(i);
                    if (pc < dest && dest <= lastPc)
                    {
                        pc += Instruction.GetSBx(i);
                    }

                    break;
                }

                case OpCode.Call:
                case OpCode.TailCall:
                    if (register >= a)
                    {
                        last = pc;
                    }

                    break;
                case OpCode.SetList:
                    if (Instruction.GetC(i) == 0)
                    {
                        pc++;
                    }

                    break;
            }
        }

        return last;
    }

    // Lua 5.1's testAMode: the instructions that write register A.
    private static bool SetsA(OpCode op) => op switch
    {
        OpCode.SetGlobal or OpCode.SetUpval or OpCode.SetTable or OpCode.Jmp or OpCode.Eq or OpCode.Lt or OpCode.Le
            or OpCode.Return or OpCode.TForLoop or OpCode.SetList or OpCode.Close => false,
        _ => true,
    };

    /// <summary>
    /// The traceback of <paramref name="thread"/>'s frames from the running one down to the bottom, in PUC-Rio's
    /// format (db_errorfb): levels up to 11 and, past 22, the last 10, with <c>...</c> between.
    /// </summary>
    /// <param name="thread">The thread.</param>
    /// <param name="level">Levels to leave out from the top, as <c>debug.traceback</c>'s level counts them.</param>
    /// <param name="offset">
    /// The level the running frame has where the traceback is printed from: 0 for <c>debug.traceback</c>, and 1 for an
    /// error's traceback, which is printed as <c>xpcall(f, debug.traceback)</c> prints it, with the handler at level 0.
    /// </param>
    /// <remarks>
    /// Levels are counted first and only the printed ones are formatted, so the cost doesn't grow with the depth or
    /// with the number of tail calls a frame has replaced (engine R4): a script can make both very large.
    /// </remarks>
    public static string Traceback(LuaThread thread, int level = 0, int offset = 0)
    {
        // Each frame is a level, then each tail call it replaced, then the pcall that protects it; then, on the main
        // thread, lua.c's C caller, whose part the host that entered the engine plays. A coroutine has nothing below.
        long total = offset + (thread.IsMain ? 1 : 0);
        for (var d = thread.Depth; d >= 0; d--)
        {
            ref var ci = ref thread.Frames[d];
            total += 1 + (ci.Function is LuaClosure ? ci.TailCalls : 0) + (ci.HasProtectedCallLevel ? 1 : 0);
        }

        // db_errorfb prints levels up to 11, counted from the top whatever the starting level; at the first level from
        // 12 on, if 11 more follow, it prints "..." and only the last 10. Levels are absolute here, from 0.
        long start = Math.Max((long)level + offset, -MaxLostLevels);
        var resume = Math.Max(start, 12);
        var truncate = resume + 11 <= total - 1;
        long index = offset;
        var dots = false;
        var sb = new StringBuilder("stack traceback:");

        // A negative level is a lost tail call to lua_getstack, so PUC-Rio prints one line for each.
        for (var n = start; n < 0; n++)
        {
            sb.Append("\n\t(tail call): ?");
        }

        for (var d = thread.Depth; d >= 0; d--)
        {
            if (Wanted(1) > 0)
            {
                sb.Append("\n\t").Append(FrameLine(thread, d));
            }

            ref var ci = ref thread.Frames[d];
            if (ci.Function is LuaClosure)
            {
                for (long n = ci.TailCalls; n > 0; n--)
                {
                    var take = Wanted(n);
                    if (take > 0)
                    {
                        sb.Append("\n\t(tail call): ?");
                    }

                    n -= Math.Abs(take) - 1;
                }
            }

            if (ci.HasProtectedCallLevel && Wanted(1) > 0)
            {
                // pcall or xpcall, which looah runs as a flag on the frame it protects.
                sb.Append("\n\t").Append(ProtectedCallLine(thread, d));
            }
        }

        if (thread.IsMain && Wanted(1) > 0)
        {
            sb.Append("\n\t[C]: ?");
        }

        return sb.ToString();

        // Consumes levels from a run of up to n: returns 1 if the next level is printed (consuming it), or minus the
        // number of levels skipped (skipped by the level argument, or between the first part and the last 10).
        long Wanted(long n)
        {
            if (index < start)
            {
                var skip = Math.Min(n, start - index);
                index += skip;
                return -skip;
            }

            if (truncate && index >= resume && index < total - 10)
            {
                if (!dots)
                {
                    sb.Append("\n\t...");
                    dots = true;
                }

                var skip = Math.Min(n, total - 10 - index);
                index += skip;
                return -skip;
            }

            index++;
            return 1;
        }
    }

    /// <summary>
    /// The most lines a negative traceback level prints (PUC-Rio prints one per level below 0, without limit): a script
    /// can't make a traceback of unbounded size (engine R4).
    /// </summary>
    public const int MaxLostLevels = 100;

    private static string FrameLine(LuaThread thread, int depth)
    {
        ref var ci = ref thread.Frames[depth];
        var name = FunctionName(thread, depth);
        if (ci.Function is LuaClosure closure)
        {
            var p = closure.Proto;
            var source = Text(p.ChunkId);
            var line = p.LineAt(ci.Pc);
            var where = line > 0 ? $"{source}:{line}:" : $"{source}:";
            if (name is not null)
            {
                return $"{where} in function '{name}'";
            }

            return p.IsMain ? $"{where} in main chunk" : $"{where} in function <{source}:{p.LineDefined}>";
        }

        return name is not null ? $"[C]: in function '{name}'" : "[C]: ?";
    }

    // The line for the pcall that started the protected frame at depth: named by the instruction that called it, if a
    // Lua frame did.
    private static string ProtectedCallLine(LuaThread thread, int depth) =>
        ProtectedCallName(thread, depth).Name is { } name ? $"[C]: in function '{name}'" : "[C]: ?";

    /// <summary>
    /// How the caller named the <c>pcall</c> or <c>xpcall</c> that started the protected frame at
    /// <paramref name="depth"/>: by the instruction that called it, if a Lua frame did.
    /// </summary>
    public static (string? Kind, string? Name) ProtectedCallName(LuaThread thread, int depth)
    {
        ref var ci = ref thread.Frames[depth];
        if (depth > 0 && ci.Kind != FrameKind.Boundary && thread.Frames[depth - 1].Function is LuaClosure caller)
        {
            var pc = thread.Frames[depth - 1].Pc - 1;
            var i = caller.Proto.Code[pc];
            if (Instruction.GetOp(i) is OpCode.Call or OpCode.TailCall
                && ObjectName(caller.Proto, pc, Instruction.GetA(i)) is { Name: not null } named)
            {
                return named;
            }
        }

        return (null, null);
    }

    private static string? FunctionName(LuaThread thread, int depth) => CalledAs(thread, depth).Name;

    /// <summary>
    /// How the caller named the function at <paramref name="depth"/> (getfuncname): its kind (global, local, method,
    /// field, upvalue) and name, if a Lua function called it directly. Nothing for tail-called frames, metamethods,
    /// calls from .NET, or a function <c>pcall</c> called.
    /// </summary>
    public static (string? Kind, string? Name) CalledAs(LuaThread thread, int depth)
    {
        ref var ci = ref thread.Frames[depth];
        if (depth == 0 || ci.Kind == FrameKind.Boundary || ci.Kind == FrameKind.Meta || ci.Protected
            || (ci.Function is LuaClosure && ci.TailCalls > 0))
        {
            return (null, null);
        }

        ref var caller = ref thread.Frames[depth - 1];
        if (caller.Function is not LuaClosure callerClosure)
        {
            return (null, null);
        }

        var pc = caller.Pc - 1;
        var i = callerClosure.Proto.Code[pc];
        var op = Instruction.GetOp(i);
        if (op is not (OpCode.Call or OpCode.TailCall or OpCode.TForLoop))
        {
            return (null, null);
        }

        // For TFORLOOP, register A is the hidden local "(for generator)", as PUC-Rio names the iterator.
        return ObjectName(callerClosure.Proto, pc, Instruction.GetA(i));
    }

    /// <summary>
    /// <c>("metamethod", "__event")</c> for the frame at <paramref name="depth"/> when a Lua instruction of its caller
    /// called it as a metamethod, as LuaJIT 2.1's <c>debug.getinfo</c> names it (add-luajit-extensions D4); else nulls.
    /// </summary>
    public static (string? Kind, string? Name) MetamethodName(LuaThread thread, int depth)
    {
        ref var ci = ref thread.Frames[depth];
        if (depth == 0 || ci.Kind == FrameKind.Boundary || ci.Protected || (ci.Function is LuaClosure && ci.TailCalls > 0))
        {
            return (null, null);
        }

        ref var caller = ref thread.Frames[depth - 1];
        if (caller.Function is not LuaClosure callerClosure || caller.Pc <= 0)
        {
            return (null, null);
        }

        var name = Instruction.GetOp(callerClosure.Proto.Code[caller.Pc - 1]) switch
        {
            OpCode.GetTable or OpCode.GetGlobal or OpCode.Self => "__index",
            OpCode.SetTable or OpCode.SetGlobal => "__newindex",
            OpCode.Add => "__add",
            OpCode.Sub => "__sub",
            OpCode.Mul => "__mul",
            OpCode.Div => "__div",
            OpCode.Mod => "__mod",
            OpCode.Pow => "__pow",
            OpCode.Unm => "__unm",
            OpCode.Len => "__len",
            OpCode.Concat => "__concat",
            OpCode.Eq => "__eq",
            OpCode.Lt => "__lt",
            OpCode.Le => "__le",
            _ => null,
        };
        return name is null ? (null, null) : ("metamethod", name);
    }

    /// <summary>
    /// "bad argument #n to 'name' (message)" for the running .NET function, named as its caller named it
    /// (luaL_argerror). For a method call the self argument isn't counted, and a bad self says so.
    /// </summary>
    public static string BadArgument(LuaThread thread, int index, string message)
    {
        var (kind, name) = CalledAs(thread, thread.Depth);
        var n = index + 1;
        if (kind == "method")
        {
            n--;
            if (n == 0)
            {
                return $"calling '{name}' on bad self ({message})";
            }
        }

        return $"bad argument #{n} to '{name ?? "?"}' ({message})";
    }

    private static string Text(byte[] bytes) => LuaString.Utf8.GetString(bytes);
}
