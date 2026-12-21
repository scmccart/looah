#if !STRING_LEXER
using System.Globalization;
using System.Text;

namespace MiniVm.Frontend;

/// <summary>
/// Lexer for the subset over a span (C# modelling spike, design D1): Lua 5.1 tokens, short strings with common escapes,
/// comments, no long strings. Tokens are offsets into the source. Only names and string constants become strings:
/// names go through a per-lexer table seeded with the keywords, so a keyword or a repeated name allocates nothing.
/// </summary>
public sealed class Lexer
{
    /// <summary>Which lexer this build uses (C# modelling spike).</summary>
    public const string Kind = "span";

    private static readonly (string Name, Tok Tok)[] Keywords =
    [
        ("and", Tok.And), ("break", Tok.Break), ("do", Tok.Do), ("else", Tok.Else), ("elseif", Tok.Elseif),
        ("end", Tok.End), ("false", Tok.False), ("for", Tok.For), ("function", Tok.Function), ("if", Tok.If),
        ("in", Tok.In), ("local", Tok.Local), ("nil", Tok.Nil), ("not", Tok.Not), ("or", Tok.Or),
        ("return", Tok.Return), ("then", Tok.Then), ("true", Tok.True), ("while", Tok.While),
    ];

    private static readonly NameTable Seed = NameTable.WithKeywords(Keywords);

    private readonly ReadOnlyMemory<char> _src;
    private readonly NameTable _names = Seed.Clone();
    private StringBuilder? _escaped;
    private int _pos;
    private int _line = 1;
    private int _lineStart;
    private int _tokStart;
    private int _tokLength;
    private string? _text;

    public Lexer(string source)
        : this(source.AsMemory())
    {
    }

    public Lexer(ReadOnlyMemory<char> source)
    {
        _src = source;
        Next();
    }

    public Tok Token { get; private set; }

    /// <summary>The token's text: the name, the string constant's value, or (made on demand, for messages) the source text.</summary>
    public string Text => _text ??= Token == Tok.Eof ? "<eof>" : _src.Span.Slice(_tokStart, _tokLength).ToString();

    public double Number { get; private set; }
    public int Line { get; private set; }
    public int Column { get; private set; }

    public LuaSyntaxException Error(string message) => new(message, Line, Column);

    public void Next()
    {
        var s = _src.Span;
        SkipSpace(s);
        Line = _line;
        Column = _pos - _lineStart + 1;
        _text = null;
        _tokStart = _pos;
        if (_pos >= s.Length)
        {
            Token = Tok.Eof;
            _tokLength = 0;
            return;
        }

        var c = s[_pos];
        if (char.IsLetter(c) || c == '_')
        {
            var start = _pos;
            while (_pos < s.Length && (char.IsLetterOrDigit(s[_pos]) || s[_pos] == '_')) _pos++;
            _tokLength = _pos - start;
            (_text, Token) = _names.Intern(s.Slice(start, _tokLength));
            return;
        }

        if (char.IsDigit(c) || (c == '.' && _pos + 1 < s.Length && char.IsDigit(s[_pos + 1])))
        {
            ReadNumber(s);
            return;
        }

        if (c is '"' or '\'')
        {
            ReadString(s, c);
            return;
        }

        _pos++;
        Token = c switch
        {
            '+' => Tok.Plus, '-' => Tok.Minus, '*' => Tok.Star, '/' => Tok.Slash, '%' => Tok.Percent, '^' => Tok.Caret,
            '#' => Tok.Hash, '(' => Tok.LParen, ')' => Tok.RParen, '{' => Tok.LBrace, '}' => Tok.RBrace,
            '[' => Tok.LBracket, ']' => Tok.RBracket, ';' => Tok.Semi, ':' => Tok.Colon, ',' => Tok.Comma,
            '=' => Match(s, '=') ? Tok.EqEq : Tok.Assign,
            '<' => Match(s, '=') ? Tok.LtEq : Tok.Lt,
            '>' => Match(s, '=') ? Tok.GtEq : Tok.Gt,
            '~' when Match(s, '=') => Tok.NotEq,
            '.' => Match(s, '.') ? Tok.DotDot : Tok.Dot,
            _ => throw Error($"unexpected symbol '{c}'"),
        };
        _tokLength = _pos - _tokStart;
    }

    private bool Match(ReadOnlySpan<char> s, char c)
    {
        if (_pos < s.Length && s[_pos] == c)
        {
            _pos++;
            return true;
        }

        return false;
    }

    private void SkipSpace(ReadOnlySpan<char> s)
    {
        while (_pos < s.Length)
        {
            var c = s[_pos];
            if (c == '\n')
            {
                _pos++;
                _line++;
                _lineStart = _pos;
            }
            else if (char.IsWhiteSpace(c))
            {
                _pos++;
            }
            else if (c == '-' && _pos + 1 < s.Length && s[_pos + 1] == '-')
            {
                _pos += 2;
                if (_pos + 1 < s.Length && s[_pos] == '[' && s[_pos + 1] == '[')
                {
                    var body = s.Slice(_pos);
                    var end = body.IndexOf("]]".AsSpan());
                    if (end < 0) throw new LuaSyntaxException("unfinished long comment", _line, _pos - _lineStart + 1);
                    var comment = body.Slice(0, end);
                    for (var i = 0; i < comment.Length; i++)
                    {
                        if (comment[i] != '\n') continue;
                        _line++;
                        _lineStart = _pos + i + 1;
                    }

                    _pos += end + 2;
                }
                else
                {
                    var nl = s.Slice(_pos).IndexOf('\n');
                    _pos = nl < 0 ? s.Length : _pos + nl;
                }
            }
            else
            {
                break;
            }
        }
    }

    private void ReadNumber(ReadOnlySpan<char> s)
    {
        var start = _pos;
        if (s[_pos] == '0' && _pos + 1 < s.Length && (s[_pos + 1] is 'x' or 'X'))
        {
            _pos += 2;
            long v = 0;
            while (_pos < s.Length && Uri.IsHexDigit(s[_pos])) v = v * 16 + Uri.FromHex(s[_pos++]);
            Number = v;
        }
        else
        {
            while (_pos < s.Length && (char.IsDigit(s[_pos]) || s[_pos] == '.')) _pos++;
            if (_pos < s.Length && (s[_pos] is 'e' or 'E'))
            {
                _pos++;
                if (_pos < s.Length && (s[_pos] is '+' or '-')) _pos++;
                while (_pos < s.Length && char.IsDigit(s[_pos])) _pos++;
            }

            var digits = s.Slice(start, _pos - start);
#if NET
            // netstandard2.0's double.TryParse takes only a string; System.Memory doesn't add the span overload.
            if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
#else
            if (!double.TryParse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
#endif
                throw Error("malformed number");
            Number = d;
        }

        _tokLength = _pos - start;
        Token = Tok.Number;
    }

    private void ReadString(ReadOnlySpan<char> s, char quote)
    {
        _pos++;

        // Most constants have no escapes: find the end in one scan and make one string.
        var rest = s.Slice(_pos);
        var stop = quote == '"' ? rest.IndexOfAny('"', '\\', '\n') : rest.IndexOfAny('\'', '\\', '\n');
        if (stop >= 0 && rest[stop] == quote)
        {
            _text = rest.Slice(0, stop).ToString();
            _pos += stop + 1;
            Token = Tok.String;
            _tokLength = _pos - _tokStart;
            return;
        }

        var sb = _escaped ??= new StringBuilder();
        sb.Clear();
        while (true)
        {
            if (_pos >= s.Length || s[_pos] == '\n') throw Error("unfinished string");
            var c = s[_pos++];
            if (c == quote) break;
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }

            var e = s[_pos++];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case '\\': sb.Append('\\'); break;
                case '"': sb.Append('"'); break;
                case '\'': sb.Append('\''); break;
                case '\n': sb.Append('\n'); _line++; _lineStart = _pos; break;
                default:
                    if (!char.IsDigit(e)) throw Error($"invalid escape '\\{e}'");
                    var n = e - '0';
                    for (var i = 0; i < 2 && _pos < s.Length && char.IsDigit(s[_pos]); i++) n = n * 10 + (s[_pos++] - '0');
                    if (n > 255) throw Error("escape too large");
                    sb.Append((char)n);
                    break;
            }
        }

        _text = sb.ToString();
        Token = Tok.String;
        _tokLength = _pos - _tokStart;
    }

    /// <summary>Open-addressed table from a name's characters to its one string and token (keywords are pre-seeded).</summary>
    private sealed class NameTable
    {
        private string?[] _names;
        private Tok[] _toks;
        private int _count;

        private NameTable(int capacity)
        {
            _names = new string?[capacity];
            _toks = new Tok[capacity];
        }

        public static NameTable WithKeywords((string Name, Tok Tok)[] keywords)
        {
            var t = new NameTable(64);
            foreach (var (name, tok) in keywords) t.Intern(name.AsSpan(), tok);
            return t;
        }

        public NameTable Clone()
        {
            var t = new NameTable(_names.Length);
            Array.Copy(_names, t._names, _names.Length);
            Array.Copy(_toks, t._toks, _toks.Length);
            t._count = _count;
            return t;
        }

        public (string, Tok) Intern(ReadOnlySpan<char> name, Tok tok = Tok.Name)
        {
            var mask = _names.Length - 1;
            for (var i = Hash(name) & mask; ; i = (i + 1) & mask)
            {
                var existing = _names[i];
                if (existing is null)
                {
                    var s = name.ToString();
                    _names[i] = s;
                    _toks[i] = tok;
                    if (++_count * 2 > _names.Length) Grow();
                    return (s, tok);
                }

                if (existing.AsSpan().SequenceEqual(name)) return (existing, _toks[i]);
            }
        }

        private void Grow()
        {
            var (names, toks) = (_names, _toks);
            _names = new string?[names.Length * 2];
            _toks = new Tok[names.Length * 2];
            _count = 0;
            for (var i = 0; i < names.Length; i++)
                if (names[i] is { } n) Intern(n.AsSpan(), toks[i]);
        }

        private static int Hash(ReadOnlySpan<char> s)
        {
            var h = unchecked((int)2166136261);
            foreach (var c in s) h = unchecked((h ^ c) * 16777619);
            return h & int.MaxValue;
        }
    }
}
#endif
