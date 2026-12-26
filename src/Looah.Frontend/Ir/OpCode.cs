namespace Looah.Frontend.Ir;

/// <summary>
/// The register IR's instructions: Lua 5.1's set, in Lua 5.1's order (design D3, D-017), and then the bit operators.
/// </summary>
/// <remarks>
/// <para>
/// Notation: <c>R(x)</c> is register <c>x</c> of the frame; <c>K(x)</c> is constant <c>x</c>;
/// <c>RK(x)</c> is <c>K(x - 256)</c> when <c>x &gt;= 256</c> (<see cref="Instruction.IsConstant"/>) and <c>R(x)</c>
/// otherwise; <c>U(x)</c> is upvalue <c>x</c>; <c>P(x)</c> is child prototype <c>x</c>.
/// <c>pc</c> already points at the next instruction when an instruction runs.
/// </para>
/// <para>
/// Invariants the compiler guarantees and <c>IrVerifier</c> checks, on which unchecked register access in
/// the tiers rests (engine R12): every register an instruction names is below <see cref="Proto.MaxStackSize"/>;
/// every <c>K</c>, <c>U</c> and <c>P</c> index is inside its array; every jump target is inside the code;
/// an instruction that leaves an open result list (<c>B = 0</c> or <c>C = 0</c> as described below) is followed,
/// before any other instruction that reads the stack top, by the instruction that consumes it.
/// </para>
/// </remarks>
internal enum OpCode : byte
{
    /// <summary><c>R(A) = R(B)</c>.</summary>
    Move,

    /// <summary><c>R(A) = K(Bx)</c>.</summary>
    LoadK,

    /// <summary><c>R(A) = (B != 0)</c>; if <c>C != 0</c> then <c>pc++</c>.</summary>
    LoadBool,

    /// <summary><c>R(A) .. R(B) = nil</c>, both ends included; <c>A &lt;= B</c>.</summary>
    LoadNil,

    /// <summary><c>R(A) = U(B)</c>.</summary>
    GetUpval,

    /// <summary><c>R(A) = globals[K(Bx)]</c>; <c>K(Bx)</c> is a string.</summary>
    GetGlobal,

    /// <summary><c>R(A) = R(B)[RK(C)]</c>.</summary>
    GetTable,

    /// <summary><c>globals[K(Bx)] = R(A)</c>; <c>K(Bx)</c> is a string.</summary>
    SetGlobal,

    /// <summary><c>U(B) = R(A)</c>.</summary>
    SetUpval,

    /// <summary><c>R(A)[RK(B)] = RK(C)</c>.</summary>
    SetTable,

    /// <summary><c>R(A) = {}</c>, with B array slots and C hash slots as size hints, each encoded by <see cref="Instruction.IntToFloatingByte"/>.</summary>
    NewTable,

    /// <summary><c>R(A+1) = R(B); R(A) = R(B)[RK(C)]</c>.</summary>
    Self,

    /// <summary><c>R(A) = RK(B) + RK(C)</c>.</summary>
    Add,

    /// <summary><c>R(A) = RK(B) - RK(C)</c>.</summary>
    Sub,

    /// <summary><c>R(A) = RK(B) * RK(C)</c>.</summary>
    Mul,

    /// <summary><c>R(A) = RK(B) / RK(C)</c>.</summary>
    Div,

    /// <summary><c>R(A) = RK(B) % RK(C)</c>.</summary>
    Mod,

    /// <summary><c>R(A) = RK(B) ^ RK(C)</c>.</summary>
    Pow,

    /// <summary><c>R(A) = -R(B)</c>.</summary>
    Unm,

    /// <summary><c>R(A) = not R(B)</c>.</summary>
    Not,

    /// <summary><c>R(A) = #R(B)</c>.</summary>
    Len,

    /// <summary><c>R(A) = R(B) .. ... .. R(C)</c>; <c>B &lt; C</c>.</summary>
    Concat,

    /// <summary>
    /// <c>pc += sBx</c>, first closing upvalues from <c>R(A-1)</c> up when <c>A &gt; 0</c>, as in Lua 5.2. Only a
    /// <c>goto</c> sets A (add-luajit-extensions D2); it is 0 in Lua 5.1's code and after every test.
    /// </summary>
    Jmp,

    /// <summary>If <c>(RK(B) == RK(C)) != (A != 0)</c> then <c>pc++</c>. The next instruction is a <see cref="Jmp"/>.</summary>
    Eq,

    /// <summary>If <c>(RK(B) &lt; RK(C)) != (A != 0)</c> then <c>pc++</c>. The next instruction is a <see cref="Jmp"/>.</summary>
    Lt,

    /// <summary>If <c>(RK(B) &lt;= RK(C)) != (A != 0)</c> then <c>pc++</c>. The next instruction is a <see cref="Jmp"/>.</summary>
    Le,

    /// <summary>If <c>truthy(R(A)) != (C != 0)</c> then <c>pc++</c>. The next instruction is a <see cref="Jmp"/>.</summary>
    Test,

    /// <summary>If <c>truthy(R(B)) == (C != 0)</c> then <c>R(A) = R(B)</c>, else <c>pc++</c>. The next instruction is a <see cref="Jmp"/>.</summary>
    TestSet,

    /// <summary>
    /// <c>R(A) .. R(A+C-2) = R(A)(R(A+1) .. R(A+B-1))</c>. <c>B = 0</c>: the arguments run up to the stack top left by the
    /// previous instruction. <c>C = 0</c>: all results are kept and the stack top is set after the last one.
    /// </summary>
    Call,

    /// <summary><c>return R(A)(R(A+1) .. R(A+B-1))</c>, replacing the current frame. B as in <see cref="Call"/>; C is 0.</summary>
    TailCall,

    /// <summary><c>return R(A) .. R(A+B-2)</c>. <c>B = 0</c>: return up to the stack top left by the previous instruction.</summary>
    Return,

    /// <summary><c>R(A) += R(A+2)</c>; if <c>R(A) &lt;?= R(A+1)</c> then <c>pc += sBx; R(A+3) = R(A)</c>.</summary>
    ForLoop,

    /// <summary><c>R(A) -= R(A+2); pc += sBx</c>.</summary>
    ForPrep,

    /// <summary>
    /// <c>R(A+3) .. R(A+2+C) = R(A)(R(A+1), R(A+2))</c>; if <c>R(A+3) ~= nil</c> then <c>R(A+2) = R(A+3)</c> else <c>pc++</c>.
    /// <c>C &gt;= 1</c>. The next instruction is a <see cref="Jmp"/> back to the loop body.
    /// </summary>
    TForLoop,

    /// <summary>
    /// <c>R(A)[(C-1)*50 + i] = R(A+i)</c> for <c>1 &lt;= i &lt;= B</c>. <c>B = 0</c>: up to the stack top left by the previous
    /// instruction. <c>C = 0</c>: the next code word is not an instruction but holds the batch number C itself.
    /// </summary>
    SetList,

    /// <summary>Close every open upvalue that refers to <c>R(A)</c> or a register above it.</summary>
    Close,

    /// <summary>
    /// <c>R(A) = closure(P(Bx))</c>. Each upvalue of the new closure comes from the child prototype's
    /// <see cref="Proto.Upvalues"/>: a register of this frame or an upvalue of this closure. Unlike Lua 5.1, no
    /// pseudo-instructions follow.
    /// </summary>
    Closure,

    /// <summary>
    /// <c>R(A) .. R(A+B-2) = vararg</c>. <c>B = 0</c>: copy all of them and set the stack top after the last.
    /// Only in a function whose <see cref="Proto.Varargs"/> is not <see cref="VarargKind.None"/>.
    /// </summary>
    VarArg,

    // LuaJIT's bit operators (add-luajit-3-syntax D10), after Lua 5.1's instructions, which keep their numbers. Their
    // operands must be numbers: a string isn't converted, and no metamethod is looked up.

    /// <summary><c>R(A) = RK(B) &amp; RK(C)</c>.</summary>
    BAnd,

    /// <summary><c>R(A) = RK(B) | RK(C)</c>.</summary>
    BOr,

    /// <summary><c>R(A) = RK(B) ~ RK(C)</c>, exclusive or.</summary>
    BXor,

    /// <summary><c>R(A) = RK(B) &lt;&lt; RK(C)</c>.</summary>
    Shl,

    /// <summary><c>R(A) = RK(B) &gt;&gt; RK(C)</c>, shifting in zeros.</summary>
    Shr,

    /// <summary><c>R(A) = RK(B) ~&gt;&gt; RK(C)</c>, shifting in the sign.</summary>
    Sar,

    /// <summary><c>R(A) = ~R(B)</c>.</summary>
    BNot,
}

/// <summary>How an instruction's operands are laid out.</summary>
internal enum OpMode : byte
{
    /// <summary>A, B and C.</summary>
    Abc,

    /// <summary>A and the unsigned 18-bit Bx.</summary>
    ABx,

    /// <summary>A and the signed 18-bit sBx.</summary>
    AsBx,
}
