using System.Globalization;
using System.Text;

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

/// <summary>Lexer for the subset: Lua 5.1 tokens, short strings with common escapes, comments, no long strings.</summary>
public sealed class Lexer
{
    private static readonly Dictionary<string, Tok> Keywords = new()
    {
        ["and"] = Tok.And, ["break"] = Tok.Break, ["do"] = Tok.Do, ["else"] = Tok.Else, ["elseif"] = Tok.Elseif,
        ["end"] = Tok.End, ["false"] = Tok.False, ["for"] = Tok.For, ["function"] = Tok.Function, ["if"] = Tok.If,
        ["in"] = Tok.In, ["local"] = Tok.Local, ["nil"] = Tok.Nil, ["not"] = Tok.Not, ["or"] = Tok.Or,
        ["return"] = Tok.Return, ["then"] = Tok.Then, ["true"] = Tok.True, ["while"] = Tok.While,
    };

    private readonly string _src;
    private int _pos;
    private int _line = 1;
    private int _lineStart;

    public Lexer(string source)
    {
        _src = source;
        Next();
    }

    public Tok Token { get; private set; }
    public string Text { get; private set; } = "";
    public double Number { get; private set; }
    public int Line { get; private set; }
    public int Column { get; private set; }

    public LuaSyntaxException Error(string message) => new(message, Line, Column);

    public void Next()
    {
        SkipSpace();
        Line = _line;
        Column = _pos - _lineStart + 1;
        if (_pos >= _src.Length)
        {
            Token = Tok.Eof;
            Text = "<eof>";
            return;
        }

        var c = _src[_pos];
        if (char.IsLetter(c) || c == '_')
        {
            var start = _pos;
            while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
            Text = _src.Substring(start, _pos - start);
            Token = Keywords.TryGetValue(Text, out var kw) ? kw : Tok.Name;
            return;
        }

        if (char.IsDigit(c) || (c == '.' && _pos + 1 < _src.Length && char.IsDigit(_src[_pos + 1])))
        {
            ReadNumber();
            return;
        }

        if (c is '"' or '\'')
        {
            ReadString(c);
            return;
        }

        _pos++;
        Token = c switch
        {
            '+' => Tok.Plus, '-' => Tok.Minus, '*' => Tok.Star, '/' => Tok.Slash, '%' => Tok.Percent, '^' => Tok.Caret,
            '#' => Tok.Hash, '(' => Tok.LParen, ')' => Tok.RParen, '{' => Tok.LBrace, '}' => Tok.RBrace,
            '[' => Tok.LBracket, ']' => Tok.RBracket, ';' => Tok.Semi, ':' => Tok.Colon, ',' => Tok.Comma,
            '=' => Match('=') ? Tok.EqEq : Tok.Assign,
            '<' => Match('=') ? Tok.LtEq : Tok.Lt,
            '>' => Match('=') ? Tok.GtEq : Tok.Gt,
            '~' when Match('=') => Tok.NotEq,
            '.' => Match('.') ? Tok.DotDot : Tok.Dot,
            _ => throw Error($"unexpected symbol '{c}'"),
        };
        Text = _src.Substring(_pos - (Token is Tok.EqEq or Tok.LtEq or Tok.GtEq or Tok.NotEq or Tok.DotDot ? 2 : 1), Token is Tok.EqEq or Tok.LtEq or Tok.GtEq or Tok.NotEq or Tok.DotDot ? 2 : 1);
    }

    private bool Match(char c)
    {
        if (_pos < _src.Length && _src[_pos] == c)
        {
            _pos++;
            return true;
        }

        return false;
    }

    private void SkipSpace()
    {
        while (_pos < _src.Length)
        {
            var c = _src[_pos];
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
            else if (c == '-' && _pos + 1 < _src.Length && _src[_pos + 1] == '-')
            {
                _pos += 2;
                if (_pos + 1 < _src.Length && _src[_pos] == '[' && _src[_pos + 1] == '[')
                {
                    var end = _src.IndexOf("]]", _pos, StringComparison.Ordinal);
                    if (end < 0) throw new LuaSyntaxException("unfinished long comment", _line, _pos - _lineStart + 1);
                    for (var i = _pos; i < end; i++)
                        if (_src[i] == '\n') { _line++; _lineStart = i + 1; }
                    _pos = end + 2;
                }
                else
                {
                    while (_pos < _src.Length && _src[_pos] != '\n') _pos++;
                }
            }
            else
            {
                break;
            }
        }
    }

    private void ReadNumber()
    {
        var start = _pos;
        if (_src[_pos] == '0' && _pos + 1 < _src.Length && (_src[_pos + 1] is 'x' or 'X'))
        {
            _pos += 2;
            while (_pos < _src.Length && Uri.IsHexDigit(_src[_pos])) _pos++;
            Number = long.Parse(_src.Substring(start + 2, _pos - start - 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        else
        {
            while (_pos < _src.Length && (char.IsDigit(_src[_pos]) || _src[_pos] == '.')) _pos++;
            if (_pos < _src.Length && (_src[_pos] is 'e' or 'E'))
            {
                _pos++;
                if (_pos < _src.Length && (_src[_pos] is '+' or '-')) _pos++;
                while (_pos < _src.Length && char.IsDigit(_src[_pos])) _pos++;
            }

            if (!double.TryParse(_src.Substring(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                throw Error("malformed number");
            Number = d;
        }

        Text = _src.Substring(start, _pos - start);
        Token = Tok.Number;
    }

    private void ReadString(char quote)
    {
        _pos++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_pos >= _src.Length || _src[_pos] == '\n') throw Error("unfinished string");
            var c = _src[_pos++];
            if (c == quote) break;
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }

            var e = _src[_pos++];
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
                    for (var i = 0; i < 2 && _pos < _src.Length && char.IsDigit(_src[_pos]); i++) n = n * 10 + (_src[_pos++] - '0');
                    if (n > 255) throw Error("escape too large");
                    sb.Append((char)n);
                    break;
            }
        }

        Text = sb.ToString();
        Token = Tok.String;
    }
}
