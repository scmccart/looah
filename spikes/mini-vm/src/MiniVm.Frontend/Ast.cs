namespace MiniVm.Frontend;

public abstract record Expr;

public sealed record NilExpr : Expr;

public sealed record TrueExpr : Expr;

public sealed record FalseExpr : Expr;

public sealed record NumberExpr(double Value) : Expr;

public sealed record StringExpr(string Value) : Expr;

public sealed record NameExpr(string Name) : Expr;

public sealed record IndexExpr(Expr Target, Expr Key) : Expr;

/// <summary>A call; with <see cref="Method"/> set it is <c>Function:Method(Args)</c> (the object is passed as the first argument).</summary>
public sealed record CallExpr(Expr Function, IReadOnlyList<Expr> Args, string? Method = null) : Expr;

/// <summary>A parenthesized call, kept so <c>return (f(x))</c> is not a tail call and adjusts to one value.</summary>
public sealed record ParenExpr(Expr Inner) : Expr;

public sealed record FunctionExpr(FunctionBody Body) : Expr;

public sealed record BinaryExpr(Tok Op, Expr Left, Expr Right) : Expr;

public sealed record UnaryExpr(Tok Op, Expr Operand) : Expr;

public sealed record TableField(Expr? Key, Expr Value);

public sealed record TableExpr(IReadOnlyList<TableField> Fields) : Expr;

public sealed record FunctionBody(string Name, IReadOnlyList<string> Params, Block Body);

public sealed record Block(IReadOnlyList<Stat> Stats);

public abstract record Stat;

public sealed record LocalStat(IReadOnlyList<string> Names, IReadOnlyList<Expr> Values) : Stat;

public sealed record LocalFunctionStat(string Name, FunctionBody Body) : Stat;

public sealed record AssignStat(IReadOnlyList<Expr> Targets, IReadOnlyList<Expr> Values) : Stat;

public sealed record CallStat(CallExpr Call) : Stat;

public sealed record DoStat(Block Body) : Stat;

public sealed record WhileStat(Expr Condition, Block Body) : Stat;

public sealed record ForInStat(IReadOnlyList<string> Names, IReadOnlyList<Expr> Exprs, Block Body) : Stat;

public sealed record NumericForStat(string Var, Expr Start, Expr Limit, Expr? Step, Block Body) : Stat;

public sealed record IfStat(IReadOnlyList<(Expr Condition, Block Body)> Clauses, Block? Else) : Stat;

public sealed record ReturnStat(IReadOnlyList<Expr> Values) : Stat;

public sealed record BreakStat : Stat;
