namespace Looah.Frontend.Lexing;

/// <summary>The kinds of token. Single bytes with no meaning in Lua become <see cref="Other"/>.</summary>
internal enum TokenKind : byte
{
    /// <summary>The end of the source.</summary>
    Eof,

    /// <summary>A name.</summary>
    Name,

    /// <summary>A string literal.</summary>
    String,

    /// <summary>A number literal.</summary>
    Number,

    // Reserved words, in Lua 5.1's order.
#pragma warning disable CS1591 // The names are the words.
    And, Break, Do, Else, ElseIf, End, False, For, Function, If, In, Local, Nil, Not, Or, Repeat, Return, Then, True,
    Until, While,

    /// <summary><c>..</c></summary>
    Concat,

    /// <summary><c>...</c></summary>
    Dots,

    /// <summary><c>==</c></summary>
    Eq,

    /// <summary><c>&gt;=</c></summary>
    Ge,

    /// <summary><c>&lt;=</c></summary>
    Le,

    /// <summary><c>~=</c></summary>
    Ne,

    Plus, Minus, Star, Slash, Percent, Caret, Hash, Assign, Lt, Gt, LParen, RParen, LBrace, RBrace, LBracket, RBracket,
    Semicolon, Colon, Comma, Dot,
#pragma warning restore CS1591

    /// <summary>Any other single byte, kept in <see cref="Token.Byte"/>.</summary>
    Other,
}

/// <summary>A token and where it is.</summary>
internal readonly struct Token
{
    public Token(TokenKind kind, int line, int column, byte b, double number, byte[]? value, byte[]? text, string? name)
    {
        Kind = kind;
        Line = line;
        Column = column;
        Byte = b;
        Number = number;
        Value = value;
        Text = text;
        Name = name;
    }

    /// <summary>The kind.</summary>
    public TokenKind Kind { get; }

    /// <summary>The line the token starts on.</summary>
    public int Line { get; }

    /// <summary>The 1-based byte column the token starts at.</summary>
    public int Column { get; }

    /// <summary>The byte of an <see cref="TokenKind.Other"/> token, or of a punctuation token.</summary>
    public byte Byte { get; }

    /// <summary>The value of a <see cref="TokenKind.Number"/>.</summary>
    public double Number { get; }

    /// <summary>The bytes of a <see cref="TokenKind.String"/>.</summary>
    public byte[]? Value { get; }

    /// <summary>
    /// For a name, string or number, the text PUC-Rio quotes in messages: a number or name as written, a string with its
    /// delimiters and its escapes already decoded.
    /// </summary>
    public byte[]? Text { get; }

    /// <summary>The name of a <see cref="TokenKind.Name"/>, interned for the compilation.</summary>
    public string? Name { get; }
}
