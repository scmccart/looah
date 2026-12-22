using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
/// messages and line information use exactly these two.
/// </remarks>
internal sealed class Lexer
{
    private const int Eoz = -1;

    // The source as an array segment, indexed directly: ReadOnlyMemory<T>.Span costs several checks per byte.
    private readonly byte[] _source;
    private readonly int _start;
    private readonly int _end;
    private readonly string _chunkName;
    private readonly NameTable _names = new();
    private readonly List<byte> _buffer = new(64);   // what PUC-Rio's scanner saves for the token being read
    private int _pos;
    private int _current;
    private int _lineStart;
    private int _tokenLine;
    private int _tokenColumn;
    private Token _lookahead;
    private bool _hasLookahead;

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
        _lineStart = _start;
        _chunkName = chunkName;
        _current = source.Length > 0 ? _source[_start] : Eoz;
        LineNumber = 1;
        LastLine = 1;
    }

    /// <summary>The chunk name, for diagnostics.</summary>
    public string ChunkName => _chunkName;

    /// <summary>The current token.</summary>
    public Token Current { get; private set; }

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
            Current = _lookahead;
            _hasLookahead = false;
        }
        else
        {
            Current = Scan();
        }
    }

    /// <summary>Reads the token after the current one without moving to it.</summary>
    public Token Lookahead()
    {
        _lookahead = Scan();
        _hasLookahead = true;
        return _lookahead;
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
        TokenKind.Other => throw new ArgumentOutOfRangeException(nameof(kind), kind, "An unknown byte has no fixed text."),
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <summary>The bytes a message quotes for a token, as PUC-Rio's <c>txtToken</c> gives them.</summary>
    public byte[] NearText(in Token token)
    {
        switch (token.Kind)
        {
            case TokenKind.Name:
                return ByteText.Utf8(token.Name!);   // ASCII, as written
            case TokenKind.Number:
                return _source.AsSpan(token.Offset, token.Length).ToArray();
            case TokenKind.String:
                return StringText(token);
            case TokenKind.Other:
                var b = token.Byte;
                return b < 32 || b == 127
                    ? ByteText.Utf8("char(" + b.ToString(CultureInfo.InvariantCulture) + ")")
                    : [b];
            default:
                return ByteText.Utf8(KindText(token.Kind));
        }
    }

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
        throw new CompileError(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, Current.Column, CurrentNear()));

    /// <summary>Raises "'x' expected" at the current token.</summary>
    [DoesNotReturn]
    public void ErrorExpected(TokenKind expected) =>
        throw new CompileError(new LuaDiagnostic.Expected(KindText(expected), _chunkName, LineNumber, Current.Column, CurrentNear()));

    /// <summary>Raises an error that names no token, at the line the scanner has reached.</summary>
    [DoesNotReturn]
    public void ErrorWithoutToken(LuaDiagnosticKind kind) =>
        throw new CompileError(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, Current.Column, null));

    /// <summary>Raises a limit error, at the line the scanner has reached.</summary>
    [DoesNotReturn]
    public void ErrorLimit(int functionLine, int max, string what) =>
        throw new CompileError(new LuaDiagnostic.LimitExceeded(functionLine, max, what, _chunkName, LineNumber, Current.Column));

    /// <summary>Raises "'x' expected (to close 'y' at line n)" at the current token.</summary>
    [DoesNotReturn]
    public void ErrorExpectedToClose(TokenKind expected, TokenKind opener, int openLine) =>
        throw new CompileError(new LuaDiagnostic.ExpectedToClose(
            KindText(expected), KindText(opener), openLine, _chunkName, LineNumber, Current.Column, CurrentNear()));

    // PUC-Rio encodes a single-byte token as the byte itself, so a NUL byte is token 0, which its error function takes
    // to mean "no token": the message then names none.
    private byte[]? CurrentNear() => Current is { Kind: TokenKind.Other, Byte: 0 } ? null : NearText(Current);

    private Token Scan()
    {
        _buffer.Clear();
        while (true)
        {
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
                        return Simple(TokenKind.Minus);
                    }

                    Advance();
                    if (_current == '[')
                    {
                        var sep = SkipSeparator();
                        _buffer.Clear();
                        if (sep >= 0)
                        {
                            ReadLongString(isString: false, sep);
                            _buffer.Clear();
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
                        return Token.ForString(value!, (byte)'[', sep, _tokenLine, _tokenColumn);
                    }

                    if (sep == -1)
                    {
                        return Simple(TokenKind.LBracket);
                    }

                    throw LexError(LuaDiagnosticKind.InvalidLongStringDelimiter, [.. _buffer]);
                }

                case '=':
                    Advance();
                    if (_current != '=')
                    {
                        return Simple(TokenKind.Assign);
                    }

                    Advance();
                    return Simple(TokenKind.Eq);
                case '<':
                    Advance();
                    if (_current != '=')
                    {
                        return Simple(TokenKind.Lt);
                    }

                    Advance();
                    return Simple(TokenKind.Le);
                case '>':
                    Advance();
                    if (_current != '=')
                    {
                        return Simple(TokenKind.Gt);
                    }

                    Advance();
                    return Simple(TokenKind.Ge);
                case '~':
                    Advance();
                    if (_current != '=')
                    {
                        return Token.Simple(TokenKind.Other, _tokenLine, _tokenColumn, (byte)'~');
                    }

                    Advance();
                    return Simple(TokenKind.Ne);
                case '"':
                case '\'':
                    return ReadString(_current);
                case '.':
                    SaveAndAdvance();
                    if (CheckNext('.'))
                    {
                        return CheckNext('.') ? Simple(TokenKind.Dots) : Simple(TokenKind.Concat);
                    }

                    if (!IsDigit(_current))
                    {
                        return Simple(TokenKind.Dot);
                    }

                    return ReadNumeral(_pos - 1);   // the numeral starts at the dot
                case Eoz:
                    return Simple(TokenKind.Eof);
                default:
                    if (IsSpace(_current))
                    {
                        Advance();
                        continue;
                    }

                    if (IsDigit(_current))
                    {
                        return ReadNumeral(_pos);
                    }

                    if (IsAlpha(_current) || _current == '_')
                    {
                        var start = _pos;
                        do
                        {
                            Advance();
                        }
                        while (IsAlnum(_current) || _current == '_');

                        var (name, kind) = _names.Intern(_source.AsSpan(start, _pos - start));
                        return kind == TokenKind.Name
                            ? Token.ForName(name, _tokenLine, _tokenColumn)
                            : Simple(kind);
                    }

                    var c = (byte)_current;
                    Advance();
                    return Token.Simple(SingleByteKind(c), _tokenLine, _tokenColumn, c);
            }
        }
    }

    private Token Simple(TokenKind kind) => Token.Simple(kind, _tokenLine, _tokenColumn);

    private static TokenKind SingleByteKind(byte c) => c switch
    {
        (byte)'+' => TokenKind.Plus,
        (byte)'-' => TokenKind.Minus,
        (byte)'*' => TokenKind.Star,
        (byte)'/' => TokenKind.Slash,
        (byte)'%' => TokenKind.Percent,
        (byte)'^' => TokenKind.Caret,
        (byte)'#' => TokenKind.Hash,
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

    private Token ReadNumeral(int start)
    {
        // PUC-Rio's read_numeral, reading the numeral in place: it is contiguous in the source.
        do
        {
            Advance();
        }
        while (IsDigit(_current) || _current == '.');

        if (_current is 'E' or 'e')
        {
            Advance();
            if (_current is '+' or '-')
            {
                Advance();
            }
        }

        while (IsAlnum(_current) || _current == '_')
        {
            Advance();
        }

        var text = _source.AsSpan(start, _pos - start);
        if (!LuaNumber.TryParse(text, out var value))
        {
            throw LexError(LuaDiagnosticKind.MalformedNumber, text.ToArray());
        }

        return Token.ForNumber(value, start, text.Length, _tokenLine, _tokenColumn);
    }

    private Token ReadString(int delimiter)
    {
        SaveAndAdvance();
        while (_current != delimiter)
        {
            switch (_current)
            {
                case Eoz:
                    throw LexError(LuaDiagnosticKind.UnfinishedString, NearText(Simple(TokenKind.Eof)));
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
        var value = BufferSlice(1, _buffer.Count - 1);
        return Token.ForString(value, (byte)delimiter, 0, _tokenLine, _tokenColumn);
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
                        NearText(Simple(TokenKind.Eof)));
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
        if (++LineNumber >= int.MaxValue - 2)
        {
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
        _current = _pos < _end ? _source[_pos] : Eoz;
    }

    private void Save(int c) => _buffer.Add((byte)c);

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

    private CompileError LexError(LuaDiagnosticKind kind, byte[] near) =>
        new(new LuaDiagnostic.Fixed(kind, _chunkName, LineNumber, _tokenColumn, near));

    private static bool IsNewline(int c) => c is '\n' or '\r';

    private static bool IsDigit(int c) => (uint)(c - '0') <= 9;

    private static bool IsAlpha(int c) => (uint)((c | 0x20) - 'a') <= 'z' - 'a';

    private static bool IsAlnum(int c) => IsAlpha(c) || IsDigit(c);

    // C's isspace in the "C" locale; line breaks are handled before this is asked.
    private static bool IsSpace(int c) => c is ' ' or '\t' or '\v' or '\f';
}
