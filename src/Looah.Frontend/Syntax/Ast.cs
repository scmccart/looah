using Looah.Frontend.Ir;

namespace Looah.Frontend.Syntax;

// The syntax tree (design D2). The parser resolves names and scopes as PUC-Rio's parser does, so the compiler only
// generates code. Line fields named *Line hold the line of the last token consumed at the point where PUC-Rio's
// one-pass compiler emits the corresponding code (its `lastline`); the compiler gives emitted instructions that line,
// which keeps line information identical to PUC-Rio's. Every expression's EndLine is that line just after it.

/// <summary>An expression.</summary>
internal abstract record Expr(int EndLine);

/// <summary><c>nil</c>.</summary>
internal sealed record NilExpr(int EndLine) : Expr(EndLine);

/// <summary><c>true</c>.</summary>
internal sealed record TrueExpr(int EndLine) : Expr(EndLine);

/// <summary><c>false</c>.</summary>
internal sealed record FalseExpr(int EndLine) : Expr(EndLine);

/// <summary>A number literal.</summary>
internal sealed record NumberExpr(double Value, int EndLine) : Expr(EndLine);

/// <summary>A string literal.</summary>
internal sealed record StringExpr(byte[] Value, int EndLine) : Expr(EndLine);

/// <summary><c>...</c>.</summary>
/// <param name="EmitLine">The line before <c>...</c>, where PUC-Rio emits <see cref="OpCode.VarArg"/>.</param>
internal sealed record VarargExpr(int EmitLine, int EndLine) : Expr(EndLine);

/// <summary>A function expression.</summary>
internal sealed record FunctionExpr(FunctionNode Function, int EndLine) : Expr(EndLine);

/// <summary>A table constructor.</summary>
/// <param name="NewTableLine">The line before <c>{</c>, where <see cref="OpCode.NewTable"/> is emitted.</param>
internal sealed record TableExpr(int NewTableLine, TableItem[] Items, int EndLine) : Expr(EndLine);

/// <summary>A variable name, resolved.</summary>
internal sealed record NameExpr(VarRef Var, int EndLine) : Expr(EndLine);

/// <summary>A parenthesized expression, which keeps one value.</summary>
internal sealed record ParenExpr(Expr Inner, int EndLine) : Expr(EndLine);

/// <summary>A unary operator.</summary>
internal sealed record UnaryExpr(UnaryOp Op, Expr Operand, int EndLine) : Expr(EndLine);

/// <summary>
/// Binary operators parsed in one loop of PUC-Rio's <c>subexpr</c>: <c>((First op1 R1) op2 R2) ...</c>. Stored as a list
/// so that a long left-associative chain compiles without recursion.
/// </summary>
internal sealed record BinaryExpr(Expr First, BinaryTerm[] Rest, int EndLine) : Expr(EndLine);

/// <summary>One operator and its right operand in a <see cref="BinaryExpr"/>.</summary>
/// <param name="OpLine">The operator's line, where the left operand is prepared.</param>
internal sealed record BinaryTerm(BinaryOp Op, int OpLine, Expr Right);

/// <summary>A name or parenthesized expression followed by fields, indexes and calls, stored as a list (design D2).</summary>
internal sealed record SuffixedExpr(Expr Primary, Suffix[] Suffixes, int EndLine) : Expr(EndLine);

/// <summary>A suffix of a <see cref="SuffixedExpr"/>.</summary>
/// <param name="PrevLine">The line before the suffix's first token.</param>
internal abstract record Suffix(int PrevLine);

/// <summary><c>.name</c>.</summary>
internal sealed record FieldSuffix(string Name, int PrevLine, int NameLine) : Suffix(PrevLine);

/// <summary><c>[key]</c>.</summary>
internal sealed record IndexSuffix(Expr Key, int PrevLine, int CloseLine) : Suffix(PrevLine);

/// <summary><c>:name args</c>.</summary>
internal sealed record MethodSuffix(string Name, int PrevLine, int NameLine, CallArgs Args) : Suffix(PrevLine);

/// <summary>A call's arguments.</summary>
internal sealed record CallSuffix(CallArgs Args, int PrevLine) : Suffix(PrevLine);

/// <summary>A call's arguments.</summary>
/// <param name="CallLine">Where the arguments start; the call instruction gets this line.</param>
/// <param name="EndLine">The line after the arguments.</param>
internal abstract record CallArgs(int CallLine, int EndLine);

/// <summary><c>(a, b)</c>.</summary>
internal sealed record ParenArgs(ExprList Values, int CallLine, int EndLine) : CallArgs(CallLine, EndLine);

/// <summary><c>{...}</c>.</summary>
internal sealed record TableArgs(TableExpr Table, int CallLine) : CallArgs(CallLine, Table.EndLine);

/// <summary><c>"s"</c>.</summary>
internal sealed record StringArgs(byte[] Value, int CallLine, int EndLine) : CallArgs(CallLine, EndLine);

/// <summary>Expressions separated by commas.</summary>
/// <param name="CommaLines">For each expression but the last, the line of the comma after it.</param>
internal sealed record ExprList(Expr[] Values, int[] CommaLines)
{
    public static ExprList Empty { get; } = new([], []);
}

/// <summary>An item of a table constructor.</summary>
/// <param name="SepLine">The line of the separator after the item, or 0 if none.</param>
internal abstract record TableItem(int SepLine);

/// <summary>A positional item.</summary>
internal sealed record ListItem(Expr Value, int SepLine) : TableItem(SepLine);

/// <summary><c>name = value</c>.</summary>
internal sealed record NamedItem(string Name, int EqLine, Expr Value, int SepLine) : TableItem(SepLine);

/// <summary><c>[key] = value</c>.</summary>
internal sealed record KeyedItem(Expr Key, int EqLine, Expr Value, int SepLine) : TableItem(SepLine);

/// <summary>Where a name refers to.</summary>
internal abstract record VarRef
{
    private protected VarRef()
    {
    }
}

/// <summary>A local of the current function.</summary>
internal sealed record LocalVar(int Register) : VarRef;

/// <summary>An upvalue of the current function.</summary>
internal sealed record UpvalueVar(int Index) : VarRef;

/// <summary>A global.</summary>
internal sealed record GlobalVar(string Name) : VarRef;

/// <summary>Unary operators.</summary>
internal enum UnaryOp : byte
{
    /// <summary><c>-</c></summary>
    Minus,

    /// <summary><c>not</c></summary>
    Not,

    /// <summary><c>#</c></summary>
    Len,
}

/// <summary>Binary operators, in PUC-Rio's order.</summary>
internal enum BinaryOp : byte
{
#pragma warning disable CS1591
    Add, Sub, Mul, Div, Mod, Pow, Concat, Ne, Eq, Lt, Le, Gt, Ge, And, Or,
#pragma warning restore CS1591
}

/// <summary>A statement.</summary>
internal abstract record Stmt;

/// <summary><c>local a, b = x, y</c>.</summary>
/// <param name="FirstLocal">The first of the consecutive locals declared, as an index into <see cref="FunctionNode.LocalNames"/>.</param>
/// <param name="AdjustLine">Where values are adjusted to the names.</param>
internal sealed record LocalStmt(int FirstLocal, int Count, ExprList Values, int AdjustLine) : Stmt;

/// <summary><c>local function f() end</c>.</summary>
internal sealed record LocalFunctionStmt(int Local, FunctionNode Function) : Stmt;

/// <summary><c>function a.b:c() end</c>.</summary>
/// <param name="Line">The line of <c>function</c>, which the store gets.</param>
internal sealed record FunctionStmt(NameExpr Base, FieldSuffix[] Path, FunctionNode Function, int Line) : Stmt;

/// <summary><c>a, b.c = x, y</c>. Each target is a <see cref="NameExpr"/> or a <see cref="SuffixedExpr"/> ending in a field or index.</summary>
internal sealed record AssignStmt(Expr[] Targets, ExprList Values, int AdjustLine) : Stmt;

/// <summary>A call used as a statement.</summary>
internal sealed record CallStmt(SuffixedExpr Call) : Stmt;

/// <summary><c>do ... end</c>.</summary>
internal sealed record DoStmt(Block Body) : Stmt;

/// <summary><c>while cond do ... end</c>.</summary>
internal sealed record WhileStmt(Expr Condition, Block Body) : Stmt;

/// <summary><c>repeat ... until cond</c>. The body's locals are visible in the condition.</summary>
internal sealed record RepeatStmt(Block Body, Expr Condition) : Stmt;

/// <summary><c>if ... elseif ... else ... end</c>.</summary>
internal sealed record IfStmt(IfClause[] Clauses, Block? Else) : Stmt;

/// <summary>A condition and its block.</summary>
internal sealed record IfClause(Expr Condition, Block Then);

/// <summary><c>for i = a, b, c do ... end</c>.</summary>
/// <param name="FirstLocal">The first of four locals: index, limit, step and the loop variable.</param>
/// <param name="ScopeHasUpval">Whether a closure captures the loop variable.</param>
internal sealed record NumericForStmt(
    int FirstLocal, Expr Start, Expr Limit, Expr? Step, int DoLine, bool ScopeHasUpval, Block Body, int ForLine) : Stmt;

/// <summary><c>for a, b in f, s, c do ... end</c>.</summary>
/// <param name="FirstLocal">The first of the locals: generator, state, control and the <paramref name="VarCount"/> variables.</param>
/// <param name="InLine">The line after <c>in</c>, which the loop instruction gets.</param>
internal sealed record GenericForStmt(
    int FirstLocal, int VarCount, ExprList Values, int AdjustLine, int InLine, int DoLine, bool ScopeHasUpval, Block Body) : Stmt;

/// <summary><c>return a, b</c>.</summary>
internal sealed record ReturnStmt(ExprList Values, int Line) : Stmt;

/// <summary><c>break</c>.</summary>
/// <param name="NeedsClose">Whether a block it leaves had captured locals when the break was parsed.</param>
/// <param name="FollowsLabel">
/// Whether its function has a label before it. A backward <c>goto</c> can then reach the break after a capture that is
/// later in the source, so it also closes if a block it leaves has captured locals at that block's end.
/// </param>
internal sealed record BreakStmt(int Line, bool NeedsClose, bool FollowsLabel) : Stmt;

/// <summary><c>goto name</c> (LuaJIT, add-luajit-extensions D2), resolved by the parser.</summary>
/// <param name="Id">An index into <see cref="FunctionNode.Gotos"/>, which says where it goes and what it closes.</param>
/// <param name="Line">The line of the label's name, which the jump gets.</param>
internal sealed record GotoStmt(int Id, int Line) : Stmt;

/// <summary>One or more labels in a row, <c>::a:: ::b::</c>, which all mark the same instruction.</summary>
/// <param name="FirstId">The first label's id: labels are numbered from 0 in each function in the order they appear.</param>
/// <param name="Count">How many labels there are, with consecutive ids.</param>
internal sealed record LabelStmt(int FirstId, int Count) : Stmt;

/// <summary>Where a <c>goto</c> jumps, and whether it closes upvalues on the way.</summary>
/// <param name="Label">The label's id.</param>
/// <param name="Close">The JMP's A field: 0, or one more than the first register whose upvalues it closes.</param>
internal readonly record struct GotoTarget(int Label, int Close);

/// <summary>A block: a scope for locals.</summary>
/// <param name="HasUpval">Whether a closure captures one of its locals.</param>
/// <param name="LastLine">The line of the block's last token, or of the token before an empty block.</param>
internal sealed record Block(Stmt[] Statements, bool HasUpval, int LastLine);

/// <summary>A function: the main chunk or a function body.</summary>
/// <param name="ActiveParams">Locals active on entry: <c>self</c>, the parameters and the compatibility <c>arg</c>.</param>
/// <param name="LocalNames">Every local in declaration order.</param>
/// <param name="EndLine">The line of the final return: the <c>end</c>, or the main chunk's last token.</param>
/// <param name="Gotos">For each <see cref="GotoStmt"/>, by id, its resolved target.</param>
/// <param name="LabelCount">How many labels the function has.</param>
internal sealed record FunctionNode(
    int LineDefined,
    int LastLineDefined,
    int NumParams,
    int ActiveParams,
    VarargKind Varargs,
    string[] LocalNames,
    UpvalueDesc[] Upvalues,
    Stmt[] Body,
    int EndLine,
    GotoTarget[] Gotos,
    int LabelCount);
