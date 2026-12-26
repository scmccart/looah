using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Looah.Frontend.Diagnostics;

namespace Looah.Frontend.Lexing;

/// <summary>
/// Reads Lua 5.1 tokens from bytes (design D1). It follows PUC-Rio's scanner closely, because messages quote what that
/// scanner had read and report the line it had reached.
/// </summary>
/// <remarks>
/// Lines: <see cref="LineNumber"/> is the line the scanner has reached, which is where the current token ends (or the
/// lookahead token, once scanned); <see cref="LastLine"/> is where the previously consumed token ended. PUC-Rio's
/// messages and line information use exactly these two. A line directive (<see cref="LineDirective"/>) sets the first, and
/// the name of the chunk with it.
/// </remarks>
internal class Lexer
{
    private const int Eoz = -1;

    // LuaJIT's limits: the first line past the last one, and the largest a directive may give. Without a directive no
    // source is long enough to reach them.
    private const int MaxLine = 0x7FFFFF00;
    private const int MaxDirectiveLine = MaxLine - 13;

    // The source as an array segment, indexed directly: ReadOnlyMemory<T>.Span costs several checks per byte. A
    // PieceLexer replaces the array and moves the end as it reads more; offsets keep their meaning.
    private byte[] _source;
    private readonly int _start;
    private int _end;
    private string _chunkName;
    private int _lineOffset;   // what line directives have taken from LineNumber
    private readonly NameTable _names = new();
    private readonly List<byte> _buffer = new(64);   // what PUC-Rio's scanner saves for the token being read
    private int _pos;
    private int _current;
    private int _lineStart;
    private int _tokenLine;
    private int _tokenColumn;
    private Token _token;
    private Token _lookahead;
    private bool _hasLookahead;
    private (int Line, string ChunkName, int LineOffset)? _afterPeek;   // where the scanner stood after Peek's token

    public Lexer(ReadOnlyMemory<byte> source, string chunkName)
    {
        if (MemoryMarshal.TryGetArray(source, out var segment))
        {
            _source = segment.Array!;
            _start = segment.Offset;
        }
        else
        {
            _source = source.ToArray();
        }

        _end = _start + source.Length;
        _pos = _start;
        _chunkName = chunkName;
        Begin();
        LineNumber = 1;
        LastLine = 1;
    }

    /// <summary>
    /// Stands at the first byte of the chunk, after a UTF-8 byte-order mark if there is one: LuaJIT's lexer skips it for
    /// every loader (D3).
    /// </summary>
    protected void Begin()
    {
        if (_end - _pos >= 3 && _source[_pos] == 0xEF && _source[_pos + 1] == 0xBB && _source[_pos + 2] == 0xBF)
        {
            _pos += 3;
        }

        _lineStart = _pos;
        _current = _pos < _end ? _source[_pos] : Eoz;
    }

    /// <summary>The chunk name in force: the one given, or the last line directive's.</summary>
    public string ChunkName => _chunkName;

    /// <summary>How many line directives have been read.</summary>
    public int Directives { get; private set; }

    /// <summary>
    /// Whether the byte after the current token is <c>=</c>, which makes an operator after a variable an assignment
    /// (add-luajit-3-syntax D5). Only for the last token scanned.
    /// </summary>
    public bool TouchesAssign => _current == '=';

    /// <summary>The current token.</summary>
    public ref readonly Token Current => ref _token;

    /// <summary>The line the scanner has reached.</summary>
    public int LineNumber { get; private set; }

    /// <summary>The line where the last consumed token ended.</summary>
    public int LastLine { get; private set; }

    /// <summary>Moves to the next token.</summary>
    public void Next()
    {
        LastLine = LineNumber;
        if (_hasLookahead)
        {
            _token = _lookahead;
            _hasLookahead = false;
            if (_afterPeek is { } after)
            {
                Position = after;
                _afterPeek = null;
            }
        }
        else
        {
            Scan(ref _token);
            Count(_token);
        }
    }

    /// <summary>What bounds the memory compiling takes, or null for no bound.</summary>
    public CompileMeter? Meter { get; set; }

    /// <summary>Counts <paramref name="bytes"/> about to be allocated, or raises "not enough memory".</summary>
    protected void Hold(long bytes)
    {
        if (Meter is { } meter && !meter.TryHold(bytes))
        {
            ErrorWithoutToken(LuaDiagnosticKind.NotEnoughMemory);
        }
    }

    // A string's bytes are in the token, the tree and the constant, which share one array. A name is a .NET string here
    // and becomes a constant's bytes.
    private void Count(in Token token) =>
        Hold(CompileMeter.TokenWeight + token.Kind switch
        {
            TokenKind.String => token.Value!.Length,
            TokenKind.Name => 3L * token.Name!.Length,
            _ => 0,
        });

    /// <summary>Reads the token after the current one without moving to it.</summary>
    public ref readonly Token Lookahead()
    {
        Scan(ref _lookahead);
        Count(_lookahead);
        _hasLookahead = true;
        return ref _lookahead;
    }

    /// <summary>
    /// The kind of the token after the current one. Unlike <see cref="Lookahead"/>, which PUC-Rio has too and whose line
    /// shows in its messages, it leaves the line where it is: PUC-Rio doesn't look ahead where the parser asks for this
    /// (add-luajit-3-syntax D2).
    /// </summary>
    public TokenKind Peek()
    {
        var before = Position;
        Lookahead();
        _afterPeek = Position;
        Position = before;
        return _lookahead.Kind;
    }

    private (int Line, string ChunkName, int LineOffset) Position
    {
        get => (LineNumber, _chunkName, _lineOffset);
        set => (LineNumber, _chunkName, _lineOffset) = value;
    }

    /// <summary>How PUC-Rio names a kind of token in messages.</summary>
    public static string KindText(TokenKind kind) => kind switch
    {
        TokenKind.Eof => "<eof>",
        TokenKind.Name => "<name>",
        TokenKind.String => "<string>",
        TokenKind.Number => "<number>",
        TokenKind.And => "and",
        TokenKind.Break => "break",
        TokenKind.Do => "do",
        TokenKind.Else => "else",
        TokenKind.ElseIf => "elseif",
        TokenKind.End => "end",
        TokenKind.False => "false",
        TokenKind.For => "for",
        TokenKind.Function => "function",
        TokenKind.If => "if",
        TokenKind.In => "in",
        TokenKind.Local => "local",
        TokenKind.Nil => "nil",
        TokenKind.Not => "not",
        TokenKind.Or => "or",
        TokenKind.Repeat => "repeat",
        TokenKind.Return => "return",
        TokenKind.Then => "then",
        TokenKind.True => "true",
        TokenKind.Until => "until",
        TokenKind.While => "while",
        TokenKind.Concat => "..",
        TokenKind.Dots => "...",
        TokenKind.Eq => "==",
        TokenKind.Ge => ">=",
        TokenKind.Le => "<=",
        TokenKind.Ne => "~=",
        TokenKind.Plus => "+",
        TokenKind.Minus => "-",
        TokenKind.Star => "*",
        TokenKind.Slash => "/",
        TokenKind.Percent => "%",
        TokenKind.Caret => "^",
        TokenKind.Hash => "#",
        TokenKind.Assign => "=",
        TokenKind.Lt => "<",
        TokenKind.Gt => ">",
        TokenKind.LParen => "(",
        TokenKind.RParen => ")",
        TokenKind.LBrace => "{",
        TokenKind.RBrace => "}",
        TokenKind.LBracket => "[",
        TokenKind.RBracket => "]",
        TokenKind.Semicolon => ";",
        TokenKind.Colon => ":",
        TokenKind.Comma => ",",
        TokenKind.Dot => ".",
        TokenKind.DoubleColon => "::",
        TokenKind.Bang => "!",
        TokenKind.BangNe => "!=",
        TokenKind.Ampersand => "&",
        TokenKind.AndAnd => "&&",
        TokenKind.Pipe => "|",
        TokenKind.PipePipe => "||",
        TokenKind.Tilde => "~",
        TokenKind.ShiftLeft => "<<",
        TokenKind.ShiftRight => ">>",
        TokenKind.ShiftRightSigned => "~>>",
        TokenKind.Question => "?",
        TokenKind.SafeDot => "?.",
        TokenKind.Coalesce => "??",
        TokenKind.Arrow => "->",
        TokenKind.Other => throw new ArgumentOutOfRangeException(nameof(kind), kind, "An unknown byte has no fixed text."),
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <summary>The bytes a message quotes for a token, as PUC-Rio's <c>txtToken</c> gives them.</summary>
    public byte[] NearText(in Token token)
    {
        switch (token.Kind)
        {
            case TokenKind.Name:
                return ByteText.NameBytes(token.Name!);   // the bytes as written
            case TokenKind.Number:
                return WithoutUnderscores(_source.AsSpan(token.Offset, token.Length));
            case TokenKind.String:
                return StringText(token);
            case TokenKind.Other:
                return ByteAsText(token.Byte);
            default:
                return ByteText.Utf8(KindText(token.Kind));
        }
    }

    private static byte[] ByteAsText(byte b) =>
        b < 32 || b == 127 ? ByteText.Utf8("char(" + b.ToString(CultureInfo.InvariantCulture) + ")") : [b];

    /// <summary>
    /// What PUC-Rio's buffer held for a string: its delimiters around the decoded value, <c>[==[</c> and <c>]==]</c>
    /// for a long string of level 2.
    /// </summary>
    private static byte[] StringText(in Token token)
    {
        var value = token.Value!;
        var level = token.Length;
        var side = token.Byte == '[' ? level + 2 : 1;
        var text = new byte[value.Length + (2 * side)];
        if (token.Byte == '[')
        {
            text[0] = (byte)'[';
            text[side - 1] = (byte)'[';
            text[text.Length - 1] = (byte)']';
            text[text.Length - side] = (byte)']';
            for (var i = 1; i <= level; i++)
            {
                text[i] = (byte)'=';
                text[text.Length - 1 - i] = (byte)'=';
            }
        }
        else
        {
            text[0] = token.Byte;
            text[text.Length - 1] = token.Byte;
        }

        value.CopyTo(text, side);
        return text;
    }

    /// <summary>Raises a syntax error at the current token.</summary>
    [DoesNotReturn]
    public void SyntaxError(LuaDiagnosticKind kind) =>
        throw Here(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, Current.Column, CurrentNear()));

    /// <summary>Raises "'x' expected" at the current token.</summary>
    [DoesNotReturn]
    public void ErrorExpected(TokenKind expected) =>
        throw Here(new LuaDiagnostic.Expected(KindText(expected), _chunkName, LineNumber, Current.Column, CurrentNear()));

    /// <summary>Raises "'=' expected" at a <c>!=</c>, naming only the <c>!</c>: LuaJIT sees an operator there, and then its <c>=</c>.</summary>
    [DoesNotReturn]
    public void ErrorAssignExpectedAtBang() =>
        throw Here(new LuaDiagnostic.Expected(KindText(TokenKind.Assign), _chunkName, LineNumber, Current.Column, [(byte)'!']));

    /// <summary>Raises an error that names no token, at the line the scanner has reached.</summary>
    [DoesNotReturn]
    public void ErrorWithoutToken(LuaDiagnosticKind kind) =>
        throw Here(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, Current.Column, null));

    /// <summary>The same, at a line before it.</summary>
    [DoesNotReturn]
    public void ErrorWithoutToken(LuaDiagnosticKind kind, int line) =>
        throw At(line, new LuaDiagnostic.Fixed(kind, _chunkName, line, Current.Column, null));

    /// <summary>
    /// Raises an error that names a label or local instead of a token, at <paramref name="line"/>, or, if it is null, at
    /// the line the scanner has reached.
    /// </summary>
    [DoesNotReturn]
    public void NamedError(LuaDiagnosticKind kind, string name, string? local = null, int? line = null)
    {
        HoldMessage(3L * (name.Length + (local?.Length ?? 0)));
        var error = new LuaDiagnostic.Named(kind, name, local, _chunkName, line ?? LineNumber, Current.Column);
        throw line is null ? Here(error) : At(line.Value, error);
    }

    /// <summary>Raises a limit error, at the line the scanner has reached.</summary>
    /// <param name="functionLine">The line of the function that has the limit, or null for the main chunk.</param>
    /// <param name="max">The limit.</param>
    /// <param name="what">What is limited.</param>
    [DoesNotReturn]
    public void ErrorLimit(int? functionLine, int max, string what) =>
        throw Here(new LuaDiagnostic.LimitExceeded(functionLine, max, what, _chunkName, LineNumber, Current.Column));

    /// <summary>Raises "'x' expected (to close 'y' at line n)" at the current token.</summary>
    [DoesNotReturn]
    public void ErrorExpectedToClose(TokenKind expected, TokenKind opener, int openLine) =>
        throw Here(new LuaDiagnostic.ExpectedToClose(
            KindText(expected), KindText(opener), openLine, _chunkName, LineNumber, Current.Column, CurrentNear()));

    // An error at the line the scanner has reached.
    private CompileError Here(LuaDiagnostic error) => new(error with { PhysicalLine = LineNumber + _lineOffset });

    // An error at an earlier line, which may be from before a directive.
    private CompileError At(int line, LuaDiagnostic error) => new(error with { PhysicalLine = Directives == 0 ? line : 0 });

    // PUC-Rio encodes a single-byte token as the byte itself, so a NUL byte is token 0, which its error function takes
    // to mean "no token": the message then names none.
    private byte[]? CurrentNear()
    {
        if (Current is { Kind: TokenKind.Other, Byte: 0 })
        {
            return null;
        }

        HoldMessage(Current.Kind switch
        {
            TokenKind.String => Current.Value!.Length + (2L * (Current.Length + 2)),
            TokenKind.Name => 3L * Current.Name!.Length,
            TokenKind.Number => Current.Length,
            _ => 0,
        });
        return NearText(Current);
    }

    // How many bytes building a message takes for each byte it quotes: the bytes, a list that doubles, and the text
    // as bytes and as a string. A quoted text may be as long as the source.
    private const int MessageWeight = 12;

    // Counts a message that quotes up to length bytes of the source. A short one is bounded, and not counted.
    private void HoldMessage(long length)
    {
        if (length > 256)
        {
            Hold(MessageWeight * length);
        }
    }

    /// <summary>
    /// Reads a token into <paramref name="token"/> and returns its kind. The token is written once, when all of it has
    /// been read: until then an error in it still finds the token before.
    /// </summary>
    private TokenKind Scan(ref Token token)
    {
        while (true)
        {
            _buffer.Clear();
            while (IsSpace(_current))
            {
                Advance();
            }

            _tokenLine = LineNumber;
            _tokenColumn = _pos - _lineStart + 1;
            switch (_current)
            {
                case '\n':
                case '\r':
                    IncLineNumber();
                    continue;
                case '-':
                    Advance();
                    if (_current != '-')
                    {
                        return Either(ref token, '>', TokenKind.Arrow, TokenKind.Minus);
                    }

                    Advance();
                    if (_current == '[')
                    {
                        var sep = SkipSeparator();
                        _buffer.Clear();
                        if (sep >= 0)
                        {
                            ReadLongString(isString: false, sep);
                            continue;
                        }
                    }

                    while (!IsNewline(_current) && _current != Eoz)
                    {
                        Advance();
                    }

                    continue;
                case '[':
                {
                    var sep = SkipSeparator();
                    if (sep >= 0)
                    {
                        var value = ReadLongString(isString: true, sep);
                        return token.SetString(value!, (byte)'[', sep, _tokenLine, _tokenColumn);
                    }

                    if (sep == -1)
                    {
                        return Simple(ref token, TokenKind.LBracket);
                    }

                    throw LexError(LuaDiagnosticKind.InvalidLongStringDelimiter, [.. _buffer]);
                }

                case '=':
                    Advance();
                    return Either(ref token, '=', TokenKind.Eq, TokenKind.Assign);
                case '<':
                    Advance();
                    return _current == '<'
                        ? Either(ref token, '<', TokenKind.ShiftLeft, TokenKind.Lt)
                        : Either(ref token, '=', TokenKind.Le, TokenKind.Lt);
                case '>':
                    Advance();
                    return _current == '>'
                        ? Either(ref token, '>', TokenKind.ShiftRight, TokenKind.Gt)
                        : Either(ref token, '=', TokenKind.Ge, TokenKind.Gt);
                case '~':
                    Advance();
                    if (_current != '>')
                    {
                        return Either(ref token, '=', TokenKind.Ne, TokenKind.Tilde);
                    }

                    Advance();
                    return _current == '>'
                        ? Either(ref token, '>', TokenKind.ShiftRightSigned, TokenKind.Tilde)
                        : throw LexError(LuaDiagnosticKind.UnexpectedSymbol, [(byte)'~']);   // no program has ~ and > in a row
                case ':':
                    Advance();
                    return Either(ref token, ':', TokenKind.DoubleColon, TokenKind.Colon);
                case '!':
                    Advance();
                    return Either(ref token, '=', TokenKind.BangNe, TokenKind.Bang);
                case '&':
                    Advance();
                    return Either(ref token, '&', TokenKind.AndAnd, TokenKind.Ampersand);
                case '|':
                    Advance();
                    return Either(ref token, '|', TokenKind.PipePipe, TokenKind.Pipe);
                case '?':
                    Advance();
                    return _current == '.'
                        ? Either(ref token, '.', TokenKind.SafeDot, TokenKind.Question)
                        : Either(ref token, '?', TokenKind.Coalesce, TokenKind.Question);
                case '#':
                    Advance();
                    if (_tokenColumn == 1 && LineDirective())
                    {
                        continue;
                    }

                    return Simple(ref token, TokenKind.Hash);
                case '"':
                case '\'':
                    return ReadString(ref token, _current);
                case '.':
                    SaveAndAdvance();
                    if (CheckNext('.'))
                    {
                        return CheckNext('.') ? Simple(ref token, TokenKind.Dots) : Simple(ref token, TokenKind.Concat);
                    }

                    if (!IsDigit(_current))
                    {
                        return Simple(ref token, TokenKind.Dot);
                    }

                    return ReadNumeral(ref token, _pos - 1);   // the numeral starts at the dot
                case Eoz:
                    return Simple(ref token, TokenKind.Eof);
                default:
                    if (IsDigit(_current))
                    {
                        return ReadNumeral(ref token, _pos);
                    }

                    if (IsIdentifierStart(_current))
                    {
                        var start = _pos;
                        do
                        {
                            Advance();
                        }
                        while (IsIdentifier(_current));

                        var (name, kind) = _names.Intern(_source.AsSpan(start, _pos - start));
                        return kind == TokenKind.Name
                            ? token.SetName(name, _tokenLine, _tokenColumn)
                            : Simple(ref token, kind);
                    }

                    var c = (byte)_current;
                    Advance();
                    return token.SetSimple(SingleByteKind(c), _tokenLine, _tokenColumn, c);
            }
        }
    }

    private TokenKind Simple(ref Token token, TokenKind kind) => token.SetSimple(kind, _tokenLine, _tokenColumn);

    // The longer token if the next byte is its last one, which is read; otherwise the shorter.
    private TokenKind Either(ref Token token, char last, TokenKind longer, TokenKind shorter)
    {
        if (_current != last)
        {
            return Simple(ref token, shorter);
        }

        Advance();
        return Simple(ref token, longer);
    }

    /// <summary>
    /// Reads a line directive, <c># 12</c> or <c># 12 "name"</c>, from after the <c>#</c> in a line's first column
    /// through the end of the line (add-luajit-3-syntax D9). The next line then has that number, and what follows that
    /// name. False if no number follows, so that the <c>#</c> is an operator; the blanks after it are read by then.
    /// </summary>
    private bool LineDirective()
    {
        SkipBlanks();
        if (!IsDigit(_current))
        {
            return false;
        }

        var number = 0L;
        do
        {
            number = Math.Min((10 * number) + (_current - '0'), int.MaxValue);
            Advance();
        }
        while (IsDigit(_current));

        if (number > MaxDirectiveLine)
        {
            throw Here(new LuaDiagnostic.Fixed(LuaDiagnosticKind.MalformedLineDirective, _chunkName, LineNumber, _tokenColumn, null));
        }

        SkipBlanks();
        if (_current == '"')
        {
            _chunkName = DirectiveName();
            SkipBlanks();
        }

        if (IsNewline(_current))
        {
            IncLineNumber();
        }
        else if (_current != Eoz)
        {
            throw LexError(LuaDiagnosticKind.MalformedLineDirective, ByteAsText((byte)_current));
        }

        var line = (int)number;
        _lineOffset += LineNumber - line;
        LineNumber = line;
        Directives++;
        return true;
    }

    // A name without a chunk name's first character is a file's.
    private string DirectiveName()
    {
        var line = LineNumber;
        SaveAndAdvance();   // the quote
        if (_current is not ('@' or '=' or ' '))
        {
            Save('@');
        }

        ReadQuoted('"');
        if (LineNumber != line)
        {
            throw LexError(LuaDiagnosticKind.MalformedLineDirective, [(byte)'"']);   // \ or \z at the end of the line
        }

        Hold(3L * _buffer.Count);   // the bytes and the string
        var name = ByteText.FromUtf8(BufferSlice(1, _buffer.Count - 1));
        return name == _chunkName ? _chunkName : name;   // a preprocessor repeats it, and each function would keep a copy
    }

    private void SkipBlanks()
    {
        while (_current is ' ' or '\t')
        {
            Advance();
        }
    }

    private static byte[] EofText() => ByteText.Utf8(KindText(TokenKind.Eof));

    private static TokenKind SingleByteKind(byte c) => c switch
    {
        (byte)'+' => TokenKind.Plus,
        (byte)'-' => TokenKind.Minus,
        (byte)'*' => TokenKind.Star,
        (byte)'/' => TokenKind.Slash,
        (byte)'%' => TokenKind.Percent,
        (byte)'^' => TokenKind.Caret,
        (byte)'(' => TokenKind.LParen,
        (byte)')' => TokenKind.RParen,
        (byte)'{' => TokenKind.LBrace,
        (byte)'}' => TokenKind.RBrace,
        (byte)']' => TokenKind.RBracket,
        (byte)';' => TokenKind.Semicolon,
        (byte)':' => TokenKind.Colon,
        (byte)',' => TokenKind.Comma,
        _ => TokenKind.Other,
    };

    private TokenKind ReadNumeral(ref Token token, int start)
    {
        // The numeral is split as LuaJIT's lexer splits it (D3), and read in place: it is contiguous in the source. It
        // runs over name characters and dots, and over a sign after the exponent letter: e or E, or p or P in a numeral
        // starting 0x. Every numeral PUC-Rio's read_numeral accepted splits the same way; only malformed ones and the
        // new hexadecimal forms (0x1p-2, 0x.8) differ. Underscores after the first digit count for nothing.
        var previous = _current;
        var exponent = 'e';
        if (_current == '0')
        {
            Advance();
            while (_current == '_')
            {
                Advance();
            }

            if ((_current | 0x20) == 'x')
            {
                exponent = 'p';
            }
        }

        while (IsIdentifier(_current) || _current == '.' || ((_current is '+' or '-') && (previous | 0x20) == exponent))
        {
            previous = _current == '_' ? previous : _current;
            Advance();
        }

        // tonumber takes no underscores, so a numeral with them fails first, and only then is copied without them.
        var text = _source.AsSpan(start, _pos - start);
        if (!LuaNumber.TryParse(text, out var value))
        {
            Hold(text.Length);
            var digits = WithoutUnderscores(text);
            if (digits.Length == text.Length || !LuaNumber.TryParse(digits, out value))
            {
                throw LexError(LuaDiagnosticKind.MalformedNumber, digits);
            }
        }

        return token.SetNumber(value, start, text.Length, _tokenLine, _tokenColumn);
    }

    private static byte[] WithoutUnderscores(ReadOnlySpan<byte> numeral)
    {
        var digits = new byte[numeral.Length];
        var n = 0;
        foreach (var b in numeral)
        {
            if (b != '_')
            {
                digits[n++] = b;
            }
        }

        Array.Resize(ref digits, n);
        return digits;
    }

    private TokenKind ReadString(ref Token token, int delimiter)
    {
        SaveAndAdvance();
        ReadQuoted(delimiter);
        var value = BufferSlice(1, _buffer.Count - 1);
        return token.SetString(value, (byte)delimiter, 0, _tokenLine, _tokenColumn);
    }

    /// <summary>Reads what follows a string's first quote, through the other one, and saves the bytes it stands for.</summary>
    private void ReadQuoted(int delimiter)
    {
        while (_current != delimiter)
        {
            switch (_current)
            {
                case Eoz:
                    throw LexError(LuaDiagnosticKind.UnfinishedString, EofText());
                case '\n':
                case '\r':
                    throw LexError(LuaDiagnosticKind.UnfinishedString, [.. _buffer]);
                case '\\':
                {
                    Advance();   // the backslash is not saved
                    int c;
                    switch (_current)
                    {
                        case 'a': c = 7; break;
                        case 'b': c = 8; break;
                        case 'f': c = 12; break;
                        case 'n': c = 10; break;
                        case 'r': c = 13; break;
                        case 't': c = 9; break;
                        case 'v': c = 11; break;
                        case '\n':
                        case '\r':
                            Save('\n');
                            IncLineNumber();
                            continue;
                        case 'x':
                            c = HexEscape();
                            break;
                        case 'u':
                            UnicodeEscape();
                            continue;
                        case 'z':
                            // \z skips the white space after it, line breaks included (LuaJIT, D3).
                            Advance();
                            while (IsSpace(_current) || IsNewline(_current))
                            {
                                if (IsNewline(_current))
                                {
                                    IncLineNumber();
                                }
                                else
                                {
                                    Advance();
                                }
                            }

                            continue;
                        case Eoz:
                            continue;   // reported as an unfinished string by the next iteration
                        default:
                            if (!IsDigit(_current))
                            {
                                SaveAndAdvance();   // \\, \", \' and any other byte stand for themselves
                            }
                            else
                            {
                                var i = 0;
                                c = 0;
                                do
                                {
                                    c = (10 * c) + (_current - '0');
                                    Advance();
                                }
                                while (++i < 3 && IsDigit(_current));

                                if (c > 255)
                                {
                                    throw LexError(LuaDiagnosticKind.EscapeSequenceTooLarge, [.. _buffer]);
                                }

                                Save(c);
                            }

                            continue;
                    }

                    Advance();
                    Save(c);
                    continue;
                }

                default:
                    SaveAndAdvance();
                    break;
            }
        }

        Advance();   // the closing delimiter, which the value doesn't include
    }

    // LuaJIT's escapes (D3). A malformed one is "invalid escape sequence", quoting what the string had so far; the
    // backslash, the letter and any digits read aren't part of it.

    /// <summary>Reads <c>\xXX</c> from the <c>x</c>, leaving the second digit current: exactly two hex digits.</summary>
    private int HexEscape()
    {
        Advance();   // the x
        var high = HexDigit(_current);
        Advance();
        var low = HexDigit(_current);
        return (high << 4) | low;
    }

    /// <summary>Reads <c>\u{X...}</c> from the <c>u</c> through the <c>}</c>, saving the code point's UTF-8 bytes.</summary>
    private void UnicodeEscape()
    {
        Advance();   // the u
        if (_current != '{')
        {
            throw LexError(LuaDiagnosticKind.InvalidEscapeSequence, [.. _buffer]);
        }

        Advance();
        var cp = 0;
        do
        {
            cp = (cp << 4) | HexDigit(_current);
            if (cp >= 0x110000)
            {
                throw LexError(LuaDiagnosticKind.InvalidEscapeSequence, [.. _buffer]);   // beyond Unicode
            }

            Advance();
        }
        while (_current != '}');

        if (cp is >= 0xD800 and < 0xE000)
        {
            throw LexError(LuaDiagnosticKind.InvalidEscapeSequence, [.. _buffer]);   // a surrogate
        }

        Span<byte> encoded = stackalloc byte[4];
        foreach (var b in encoded.Slice(0, ByteText.EncodeUtf8(cp, encoded)))
        {
            Save(b);
        }

        Advance();   // the }
    }

    private int HexDigit(int c)
    {
        var value = c == Eoz ? -1 : LuaNumber.HexValue((byte)c);
        return value >= 0 ? value : throw LexError(LuaDiagnosticKind.InvalidEscapeSequence, [.. _buffer]);
    }

    private byte[]? ReadLongString(bool isString, int sep)
    {
        SaveAndAdvance();   // the second '['
        if (IsNewline(_current))
        {
            IncLineNumber();   // a first line break is dropped
        }

        while (true)
        {
            switch (_current)
            {
                case Eoz:
                    throw LexError(
                        isString ? LuaDiagnosticKind.UnfinishedLongString : LuaDiagnosticKind.UnfinishedLongComment,
                        EofText());
                case '[':
                    if (SkipSeparator() == sep)
                    {
                        SaveAndAdvance();
                        if (sep == 0)
                        {
                            throw LexError(LuaDiagnosticKind.NestedLongString, [(byte)'[']);   // LUA_COMPAT_LSTR == 1
                        }
                    }

                    break;
                case ']':
                    if (SkipSeparator() == sep)
                    {
                        SaveAndAdvance();
                        if (!isString)
                        {
                            return null;
                        }

                        var prefix = 2 + sep;
                        return BufferSlice(prefix, _buffer.Count - (2 * prefix));
                    }

                    break;
                case '\n':
                case '\r':
                    Save('\n');
                    IncLineNumber();
                    if (!isString)
                    {
                        _buffer.Clear();
                    }

                    break;
                default:
                    if (isString)
                    {
                        SaveAndAdvance();
                    }
                    else
                    {
                        Advance();
                    }

                    break;
            }
        }
    }

    /// <summary>Reads <c>[</c> or <c>]</c> and any <c>=</c> signs after it.</summary>
    /// <returns>The number of <c>=</c> signs if the same bracket follows; otherwise <c>-count - 1</c>.</returns>
    private int SkipSeparator()
    {
        var count = 0;
        var bracket = _current;
        SaveAndAdvance();
        while (_current == '=')
        {
            SaveAndAdvance();
            count++;
        }

        return _current == bracket ? count : -count - 1;
    }

    private void IncLineNumber()
    {
        var old = _current;
        Advance();
        if (IsNewline(_current) && _current != old)
        {
            Advance();   // \n\r or \r\n
        }

        _lineStart = _pos;
        if (++LineNumber >= MaxLine)
        {
            if (Current.Kind == TokenKind.Eof)
            {
                ErrorWithoutToken(LuaDiagnosticKind.TooManyLines);   // before the first token
            }

            SyntaxError(LuaDiagnosticKind.TooManyLines);
        }
    }

    private bool CheckNext(char c)
    {
        if (_current != c)
        {
            return false;
        }

        SaveAndAdvance();
        return true;
    }

    private void Advance()
    {
        _pos++;
        _current = _pos < _end ? _source[_pos] : AtEnd();
    }

    // The byte after what has been read, or Eoz. Out of line: a source given whole gets here once, at its end.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int AtEnd() => ReadMore(ref _source, ref _end) ? _source[_pos] : Eoz;

    /// <summary>
    /// Appends more source at <paramref name="end"/>, replacing the array if it is full. False if there is no more,
    /// which for this class, given its source whole, is always.
    /// </summary>
    protected virtual bool ReadMore(ref byte[] source, ref int end) => false;

    /// <summary>Reads on if the lexer stands at the end of the source it has.</summary>
    protected void Refill()
    {
        if (_current == Eoz)
        {
            _current = AtEnd();
        }
    }

    private void Save(int c)
    {
        if (_buffer.Count == _buffer.Capacity)
        {
            Hold(2L * _buffer.Capacity);   // the list doubles; a token still being read may be the whole source
        }

        _buffer.Add((byte)c);
    }

    private byte[] BufferSlice(int start, int count)
    {
        var bytes = new byte[count];
        _buffer.CopyTo(start, bytes, 0, count);
        return bytes;
    }

    private void SaveAndAdvance()
    {
        Save(_current);
        Advance();
    }

    // near is a copy of the token as far as it was read, whose buffer has been counted at twice its size.
    private CompileError LexError(LuaDiagnosticKind kind, byte[] near)
    {
        HoldMessage(near.Length);
        return Here(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, _tokenColumn, near));
    }

    private static bool IsNewline(int c) => c is '\n' or '\r';

    private static bool IsDigit(int c) => (uint)(c - '0') <= 9;

    private static bool IsAlpha(int c) => (uint)((c | 0x20) - 'a') <= 'z' - 'a';

    // Name characters: ASCII letters, digits and underscores, and, as in LuaJIT, every byte from 128 to 255 (D3).
    private static bool IsIdentifierStart(int c) => IsAlpha(c) || c == '_' || c >= 0x80;

    private static bool IsIdentifier(int c) => IsIdentifierStart(c) || IsDigit(c);

    // C's isspace in the "C" locale; line breaks are handled before this is asked.
    private static bool IsSpace(int c) => c is ' ' or '\t' or '\v' or '\f';
}
