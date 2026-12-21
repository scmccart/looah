namespace MiniVm.Frontend;

public enum Tok
{
    Eof, Name, Number, String,
    And, Break, Do, Else, Elseif, End, False, For, Function, If, In, Local, Nil, Not, Or, Return, Then, True, While,
    Plus, Minus, Star, Slash, Percent, Caret, Hash, EqEq, NotEq, LtEq, GtEq, Lt, Gt, Assign,
    LParen, RParen, LBrace, RBrace, LBracket, RBracket, Semi, Colon, Comma, Dot, DotDot,
}

public sealed class LuaSyntaxException(string message, int line, int column)
    : Exception($"{line}:{column}: {message}")
{
    public int Line { get; } = line;
    public int Column { get; } = column;
}
