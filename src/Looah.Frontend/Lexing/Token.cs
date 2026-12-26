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

    /// <summary><c>::</c>, around a label (LuaJIT's <c>goto</c>, add-luajit-extensions D2).</summary>
    DoubleColon,

    // LuaJIT 3's operators (add-luajit-3-syntax D1).

    /// <summary><c>!</c></summary>
    Bang,

    /// <summary><c>!=</c>. Not <see cref="Ne"/>, which can also mean an assignment with <c>~</c>.</summary>
    BangNe,

    /// <summary><c>&amp;</c></summary>
    Ampersand,

    /// <summary><c>&amp;&amp;</c></summary>
    AndAnd,

    /// <summary><c>|</c></summary>
    Pipe,

    /// <summary><c>||</c>: <c>or</c>, or the empty parameters of a short function.</summary>
    PipePipe,

    /// <summary><c>~</c></summary>
    Tilde,

    /// <summary><c>&lt;&lt;</c></summary>
    ShiftLeft,

    /// <summary><c>&gt;&gt;</c></summary>
    ShiftRight,

    /// <summary><c>~&gt;&gt;</c></summary>
    ShiftRightSigned,

    /// <summary><c>?</c></summary>
    Question,

    /// <summary><c>?.</c></summary>
    SafeDot,

    /// <summary><c>??</c></summary>
    Coalesce,

    /// <summary><c>-&gt;</c></summary>
    Arrow,

    /// <summary>Any other single byte, kept in <see cref="Token.Byte"/>.</summary>
    Other,
}

/// <summary>A token and where it is.</summary>
/// <remarks>
/// <para>Written in place and read by reference (D-083). Returned by value, each token was built from narrow writes and at
/// once copied with wide reads, which the processor can't forward: that stall was over half the time of lexing.</para>
/// <para>What a message quotes for it is rebuilt only when a message needs it (<see cref="Lexer.NearText"/>): a name from
/// <see cref="Name"/>, a number from its source text, a string from its delimiter and value.</para>
/// </remarks>
internal struct Token
{
    private object? _payload;

    private TokenKind Set(TokenKind kind, int line, int column, byte b, double number, object? payload, int offset, int length)
    {
        Kind = kind;
        Line = line;
        Column = column;
        Byte = b;
        Number = number;
        _payload = payload;
        Offset = offset;
        Length = length;
        return kind;
    }

    /// <summary>The kind.</summary>
    public TokenKind Kind { get; private set; }

    /// <summary>The line the token starts on.</summary>
    public int Line { get; private set; }

    /// <summary>The 1-based byte column the token starts at.</summary>
    public int Column { get; private set; }

    /// <summary>
    /// The byte of an <see cref="TokenKind.Other"/> token; for a string, its opening delimiter: <c>'</c>, <c>"</c> or
    /// <c>[</c> for a long string.
    /// </summary>
    public byte Byte { get; private set; }

    /// <summary>The value of a <see cref="TokenKind.Number"/>.</summary>
    public double Number { get; private set; }

    /// <summary>For a number, where its text starts in the source.</summary>
    public int Offset { get; private set; }

    /// <summary>For a number, the length of its text in the source; for a long string, its level (the <c>=</c> count).</summary>
    public int Length { get; private set; }

    /// <summary>The bytes of a <see cref="TokenKind.String"/>.</summary>
    public readonly byte[]? Value => _payload as byte[];

    /// <summary>The name of a <see cref="TokenKind.Name"/>, interned for the compilation.</summary>
    public readonly string? Name => _payload as string;

    public TokenKind SetSimple(TokenKind kind, int line, int column, byte b = 0) => Set(kind, line, column, b, 0, null, 0, 0);

    public TokenKind SetName(string name, int line, int column) => Set(TokenKind.Name, line, column, 0, 0, name, 0, 0);

    public TokenKind SetNumber(double value, int offset, int length, int line, int column) =>
        Set(TokenKind.Number, line, column, 0, value, null, offset, length);

    public TokenKind SetString(byte[] value, byte delimiter, int level, int line, int column) =>
        Set(TokenKind.String, line, column, delimiter, 0, value, 0, level);
}
