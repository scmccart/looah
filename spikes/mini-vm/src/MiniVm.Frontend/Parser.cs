namespace MiniVm.Frontend;

/// <summary>Recursive-descent parser for the subset (proposal's grammar list, plus <c>break</c>).</summary>
public sealed class Parser
{
    private readonly Lexer _lex;

    private Parser(string source) => _lex = new Lexer(source);

    public static Block Parse(string source)
    {
        var p = new Parser(source);
        var block = p.ParseBlock();
        if (p._lex.Token != Tok.Eof) throw p._lex.Error($"'<eof>' expected near '{p._lex.Text}'");
        return block;
    }

    private void Expect(Tok t, string what)
    {
        if (_lex.Token != t) throw _lex.Error($"'{what}' expected near '{_lex.Text}'");
        _lex.Next();
    }

    private bool Accept(Tok t)
    {
        if (_lex.Token != t) return false;
        _lex.Next();
        return true;
    }

    private string Name()
    {
        if (_lex.Token != Tok.Name) throw _lex.Error($"<name> expected near '{_lex.Text}'");
        var n = _lex.Text;
        _lex.Next();
        return n;
    }

    private static bool BlockEnds(Tok t) => t is Tok.Eof or Tok.End or Tok.Else or Tok.Elseif;

    private Block ParseBlock()
    {
        var stats = new List<Stat>();
        while (!BlockEnds(_lex.Token))
        {
            if (_lex.Token == Tok.Return)
            {
                _lex.Next();
                var values = BlockEnds(_lex.Token) || _lex.Token == Tok.Semi ? new List<Expr>() : ExprList();
                Accept(Tok.Semi);
                stats.Add(new ReturnStat(values));
                break;
            }

            stats.Add(Statement());
            Accept(Tok.Semi);
        }

        return new Block(stats);
    }

    private Stat Statement()
    {
        switch (_lex.Token)
        {
            case Tok.Local:
                _lex.Next();
                if (Accept(Tok.Function))
                {
                    var fname = Name();
                    return new LocalFunctionStat(fname, FuncBody(fname));
                }

                var names = new List<string> { Name() };
                while (Accept(Tok.Comma)) names.Add(Name());
                return new LocalStat(names, Accept(Tok.Assign) ? ExprList() : []);
            case Tok.Function:
            {
                _lex.Next();
                var full = Name();
                Expr target = new NameExpr(full);
                while (Accept(Tok.Dot))
                {
                    var field = Name();
                    full += "." + field;
                    target = new IndexExpr(target, new StringExpr(field));
                }

                var isMethod = false;
                if (Accept(Tok.Colon))
                {
                    var method = Name();
                    full += ":" + method;
                    target = new IndexExpr(target, new StringExpr(method));
                    isMethod = true;
                }

                return new AssignStat([target], [new FunctionExpr(FuncBody(full, isMethod))]);
            }

            case Tok.If:
            {
                _lex.Next();
                var clauses = new List<(Expr, Block)>();
                var cond = Expression();
                Expect(Tok.Then, "then");
                clauses.Add((cond, ParseBlock()));
                Block? elseBlock = null;
                while (true)
                {
                    if (Accept(Tok.Elseif))
                    {
                        var c = Expression();
                        Expect(Tok.Then, "then");
                        clauses.Add((c, ParseBlock()));
                    }
                    else if (Accept(Tok.Else))
                    {
                        elseBlock = ParseBlock();
                        Expect(Tok.End, "end");
                        break;
                    }
                    else
                    {
                        Expect(Tok.End, "end");
                        break;
                    }
                }

                return new IfStat(clauses, elseBlock);
            }

            case Tok.While:
            {
                _lex.Next();
                var cond = Expression();
                Expect(Tok.Do, "do");
                var body = ParseBlock();
                Expect(Tok.End, "end");
                return new WhileStat(cond, body);
            }

            case Tok.For:
            {
                _lex.Next();
                var v = Name();
                if (_lex.Token is Tok.Comma or Tok.In)
                {
                    var vars = new List<string> { v };
                    while (Accept(Tok.Comma)) vars.Add(Name());
                    Expect(Tok.In, "in");
                    var exprs = ExprList();
                    Expect(Tok.Do, "do");
                    var forBody = ParseBlock();
                    Expect(Tok.End, "end");
                    return new ForInStat(vars, exprs, forBody);
                }

                Expect(Tok.Assign, "=");
                var start = Expression();
                Expect(Tok.Comma, ",");
                var limit = Expression();
                var step = Accept(Tok.Comma) ? Expression() : null;
                Expect(Tok.Do, "do");
                var body = ParseBlock();
                Expect(Tok.End, "end");
                return new NumericForStat(v, start, limit, step, body);
            }

            case Tok.Do:
            {
                _lex.Next();
                var body = ParseBlock();
                Expect(Tok.End, "end");
                return new DoStat(body);
            }

            case Tok.Break:
                _lex.Next();
                return new BreakStat();
            default:
            {
                var e = SuffixedExpr();
                if (_lex.Token is Tok.Assign or Tok.Comma)
                {
                    var targets = new List<Expr> { CheckAssignable(e) };
                    while (Accept(Tok.Comma)) targets.Add(CheckAssignable(SuffixedExpr()));
                    Expect(Tok.Assign, "=");
                    return new AssignStat(targets, ExprList());
                }

                if (e is CallExpr call) return new CallStat(call);
                throw _lex.Error("syntax error (statement expected)");
            }
        }
    }

    private Expr CheckAssignable(Expr e) => e is NameExpr or IndexExpr ? e : throw _lex.Error("cannot assign to this expression");

    private FunctionBody FuncBody(string name, bool isMethod = false)
    {
        Expect(Tok.LParen, "(");
        var ps = new List<string>();
        if (isMethod) ps.Add("self");
        if (_lex.Token != Tok.RParen)
        {
            ps.Add(Name());
            while (Accept(Tok.Comma)) ps.Add(Name());
        }

        Expect(Tok.RParen, ")");
        var body = ParseBlock();
        Expect(Tok.End, "end");
        return new FunctionBody(name, ps, body);
    }

    private List<Expr> ExprList()
    {
        var list = new List<Expr> { Expression() };
        while (Accept(Tok.Comma)) list.Add(Expression());
        return list;
    }

    private Expr PrimaryExpr()
    {
        if (_lex.Token == Tok.Name) return new NameExpr(Name());
        if (Accept(Tok.LParen))
        {
            var e = Expression();
            Expect(Tok.RParen, ")");
            return e is CallExpr ? new ParenExpr(e) : e;
        }

        throw _lex.Error($"unexpected symbol near '{_lex.Text}'");
    }

    private Expr SuffixedExpr()
    {
        var e = PrimaryExpr();
        while (true)
        {
            switch (_lex.Token)
            {
                case Tok.Dot:
                    _lex.Next();
                    e = new IndexExpr(e, new StringExpr(Name()));
                    break;
                case Tok.LBracket:
                    _lex.Next();
                    var key = Expression();
                    Expect(Tok.RBracket, "]");
                    e = new IndexExpr(e, key);
                    break;
                case Tok.LParen:
                    _lex.Next();
                    var args = _lex.Token == Tok.RParen ? new List<Expr>() : ExprList();
                    Expect(Tok.RParen, ")");
                    e = new CallExpr(e, args);
                    break;
                case Tok.String:
                    e = new CallExpr(e, [new StringExpr(_lex.Text)]);
                    _lex.Next();
                    break;
                case Tok.LBrace:
                    e = new CallExpr(e, [SimpleExpr()]);
                    break;
                case Tok.Colon:
                {
                    _lex.Next();
                    var method = Name();
                    List<Expr> margs;
                    if (_lex.Token == Tok.String)
                    {
                        margs = [new StringExpr(_lex.Text)];
                        _lex.Next();
                    }
                    else if (_lex.Token == Tok.LBrace)
                    {
                        margs = [SimpleExpr()];
                    }
                    else
                    {
                        Expect(Tok.LParen, "(");
                        margs = _lex.Token == Tok.RParen ? [] : ExprList();
                        Expect(Tok.RParen, ")");
                    }

                    e = new CallExpr(e, margs, method);
                    break;
                }
                default:
                    return e;
            }
        }
    }

    private Expr SimpleExpr()
    {
        switch (_lex.Token)
        {
            case Tok.Number:
            {
                var n = _lex.Number;
                _lex.Next();
                return new NumberExpr(n);
            }

            case Tok.String:
            {
                var s = _lex.Text;
                _lex.Next();
                return new StringExpr(s);
            }

            case Tok.Nil: _lex.Next(); return new NilExpr();
            case Tok.True: _lex.Next(); return new TrueExpr();
            case Tok.False: _lex.Next(); return new FalseExpr();
            case Tok.Function:
                _lex.Next();
                return new FunctionExpr(FuncBody("anonymous"));
            case Tok.LBrace:
                return Table();
            default:
                return SuffixedExpr();
        }
    }

    private TableExpr Table()
    {
        Expect(Tok.LBrace, "{");
        var fields = new List<TableField>();
        while (_lex.Token != Tok.RBrace)
        {
            if (Accept(Tok.LBracket))
            {
                var k = Expression();
                Expect(Tok.RBracket, "]");
                Expect(Tok.Assign, "=");
                fields.Add(new TableField(k, Expression()));
            }
            else if (_lex.Token == Tok.Name)
            {
                // Name '=' exp, or an expression starting with a name: needs one token of lookahead.
                var e = Expression();
                if (e is NameExpr n && Accept(Tok.Assign)) fields.Add(new TableField(new StringExpr(n.Name), Expression()));
                else fields.Add(new TableField(null, e));
            }
            else
            {
                fields.Add(new TableField(null, Expression()));
            }

            if (!Accept(Tok.Comma) && !Accept(Tok.Semi)) break;
        }

        Expect(Tok.RBrace, "}");
        return new TableExpr(fields);
    }

    // Lua 5.1 priorities: {left, right}.
    private static (int Left, int Right)? Priority(Tok t) => t switch
    {
        Tok.Or => (1, 1),
        Tok.And => (2, 2),
        Tok.Lt or Tok.Gt or Tok.LtEq or Tok.GtEq or Tok.NotEq or Tok.EqEq => (3, 3),
        Tok.DotDot => (5, 4),
        Tok.Plus or Tok.Minus => (6, 6),
        Tok.Star or Tok.Slash or Tok.Percent => (7, 7),
        Tok.Caret => (10, 9),
        _ => null,
    };

    private const int UnaryPriority = 8;

    private Expr Expression(int limit = 0)
    {
        Expr left;
        if (_lex.Token is Tok.Not or Tok.Minus or Tok.Hash)
        {
            var op = _lex.Token;
            _lex.Next();
            var operand = Expression(UnaryPriority);
            left = op == Tok.Minus && operand is NumberExpr num ? new NumberExpr(-num.Value) : new UnaryExpr(op, operand);
        }
        else
        {
            left = SimpleExpr();
        }

        while (Priority(_lex.Token) is { } p && p.Left > limit)
        {
            var op = _lex.Token;
            _lex.Next();
            var right = Expression(p.Right);
            left = new BinaryExpr(op, left, right);
        }

        return left;
    }
}
