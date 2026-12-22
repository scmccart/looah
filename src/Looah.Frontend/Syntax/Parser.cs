using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;
using Looah.Frontend.Lexing;

namespace Looah.Frontend.Syntax;

/// <summary>
/// Parses Lua 5.1 into a <see cref="FunctionNode"/> (design D2). It follows the structure of PUC-Rio's recursive-descent
/// parser, so that errors are found in the same order and reported with the same text, and it resolves names and scopes
/// as that parser does, recording what the compiler needs.
/// </summary>
internal sealed class Parser
{
    // LUAI_MAXCCALLS bounds syntax nesting. PUC-Rio counts its C call depth too; scripts reach loadstring two C
    // levels deep in the standalone interpreter, so 198 levels remain for the source.
    private const int MaxCCalls = 200;
    private const int CCallsBase = 2;
    private const int MaxVars = 200;
    private const int MaxUpvalues = 60;
    private const int MaxLocalVarEntries = short.MaxValue;
    private const int UnaryPriority = 8;

    private readonly Lexer _lx;
    private ParseFunc _fs = null!;
    private int _level;

    private Parser(Lexer lexer) => _lx = lexer;

    /// <summary>Parses a main chunk.</summary>
    /// <exception cref="CompileError">The source is not valid Lua 5.1.</exception>
    public static FunctionNode ParseChunk(ReadOnlyMemory<byte> source, string chunkName)
    {
        var parser = new Parser(new Lexer(source, chunkName));
        return parser.MainFunction();
    }

    private FunctionNode MainFunction()
    {
        _fs = new ParseFunc(null, 0) { IsVararg = true };
        _lx.Next();
        var body = Chunk();
        Check(TokenKind.Eof);
        return CloseFunction(body, 0);
    }

    private FunctionNode CloseFunction(List<Stmt> body, int lastLineDefined)
    {
        var fs = _fs;
        FixGotos(0, 0, fs.TopUpval, isFunction: true);   // the function's own scope, after its 'end' or <eof>
        var varargs = !fs.IsVararg ? VarargKind.None
            : !fs.HasArg ? VarargKind.Vararg
            : fs.NeedsArg ? VarargKind.VarargWithArgTable
            : VarargKind.VarargWithNilArg;
        var node = new FunctionNode(
            fs.LineDefined, lastLineDefined, fs.NumParams, fs.ActiveParams, varargs,
            [.. fs.LocalNames], [.. fs.Upvalues], [.. body], _lx.LastLine, [.. fs.Gotos], fs.LabelCount);
        _fs = fs.Parent!;
        return node;
    }

    // ---- Statements ----

    private List<Stmt> Chunk()
    {
        var statements = new List<Stmt>();
        EnterLevel();
        var isLast = false;
        while (!isLast && !BlockFollow(_lx.Current.Kind))
        {
            statements.Add(Statement(out isLast));
            TestNext(TokenKind.Semicolon);
        }

        LeaveLevel();
        return statements;
    }

    private Block Block()
    {
        var bl = EnterBlock(isBreakable: false);
        var statements = Chunk();
        var lastLine = _lx.LastLine;
        LeaveBlock();
        return new Block([.. statements], bl.Upval, lastLine);
    }

    private Stmt Statement(out bool isLast)
    {
        isLast = false;
        var line = _lx.LineNumber;
        switch (_lx.Current.Kind)
        {
            case TokenKind.If:
                return IfStatement(line);
            case TokenKind.While:
                return WhileStatement(line);
            case TokenKind.Do:
            {
                _lx.Next();
                var body = Block();
                CheckMatch(TokenKind.End, TokenKind.Do, line);
                return new DoStmt(body);
            }

            case TokenKind.For:
                return ForStatement(line);
            case TokenKind.Repeat:
                return RepeatStatement(line);
            case TokenKind.Function:
                return FunctionStatement(line);
            case TokenKind.Local:
                _lx.Next();
                return TestNext(TokenKind.Function) ? LocalFunction() : LocalStatement();
            case TokenKind.Return:
                isLast = true;
                return ReturnStatement();
            case TokenKind.Break:
                isLast = true;
                _lx.Next();
                return BreakStatement();
            case TokenKind.DoubleColon:
            {
                var ids = new List<int>();
                LabelStatement(ids);
                return new LabelStmt([.. ids]);
            }

            default:
                // goto is a name, except at the start of a statement followed by a name (LuaJIT's 5.1 mode, D2).
                if (_lx.Current is { Kind: TokenKind.Name, Name: "goto" } && _lx.Lookahead().Kind == TokenKind.Name)
                {
                    _lx.Next();
                    return GotoStatement();
                }

                return ExpressionStatement();
        }
    }

    // ---- goto and labels (add-luajit-extensions D2) ----
    //
    // Lua 5.2's rules, as LuaJIT 2.1 implements them: pending gotos and visible labels are kept in source order. A
    // label resolves the pending forward gotos of its block, which include those left over from blocks nested in it;
    // a block's end resolves the backward gotos to its labels, drops its labels and hands its remaining gotos to the
    // enclosing block. A goto still pending at the function's end has no label. A goto that leaves a block with captured
    // locals closes them, and so does a backward one to a label below whose level a closure captured a local.

    private GotoStmt GotoStatement()
    {
        var fs = _fs;
        var name = CheckName();
        var line = _lx.LastLine;
        var id = fs.Gotos.Count;
        fs.Gotos.Add(default);
        fs.Golas.Add(new Gola(name, isLabel: false, fs.NActVars, id, line));
        return new GotoStmt(id, line);
    }

    private void LabelStatement(List<int> ids)
    {
        var fs = _fs;
        _lx.Next();   // '::'
        var name = CheckName();
        var vstart = fs.Block?.VStart ?? 0;
        for (var i = vstart; i < fs.Golas.Count; i++)
        {
            if (fs.Golas[i] is { IsLabel: true } label && label.Name == name)
            {
                _lx.LabelError(LuaDiagnosticKind.DuplicateLabel, name, null, _lx.LineNumber);
            }
        }

        var index = fs.Golas.Count;
        var id = fs.LabelCount++;
        ids.Add(id);
        fs.Golas.Add(new Gola(name, isLabel: true, fs.NActVars, id, 0));
        CheckNext(TokenKind.DoubleColon);

        // Labels and semicolons after it belong to it, so that a label at the end of a block is still the last thing.
        while (true)
        {
            if (_lx.Current.Kind == TokenKind.DoubleColon)
            {
                EnterLevel();
                LabelStatement(ids);
                LeaveLevel();
            }
            else if (!TestNext(TokenKind.Semicolon))
            {
                break;
            }
        }

        // A label that ends its block is outside the scope of the block's locals, unless 'until' can still see them.
        var kind = _lx.Current.Kind;
        if (BlockFollow(kind) && kind != TokenKind.Until)
        {
            fs.Golas[index].Slot = fs.Block?.NActVar ?? 0;
        }

        ResolveForward(vstart, index);
    }

    private void ResolveForward(int vstart, int labelIndex)
    {
        var fs = _fs;
        var label = fs.Golas[labelIndex];
        for (var i = vstart; i < labelIndex; i++)
        {
            var g = fs.Golas[i];
            if (!g.IsLabel && g.Name == label.Name)
            {
                if (g.Slot < label.Slot)
                {
                    _lx.LabelError(LuaDiagnosticKind.JumpIntoScope, g.Name!, fs.ActVar[g.Slot].Name, g.Line);
                }

                Patch(g, label);
            }
        }
    }

    private void Patch(Gola g, Gola label)
    {
        _fs.Gotos[g.Id] = new GotoTarget(label.Id, g.Close);
        g.Name = null;
    }

    /// <summary>Ends the gotos' and labels' view of a block, or of the function when <paramref name="isFunction"/>.</summary>
    private void FixGotos(int vstart, int nactvar, bool upval, bool isFunction)
    {
        var golas = _fs.Golas;
        for (var i = vstart; i < golas.Count; i++)
        {
            var v = golas[i];
            if (v.Name is null)
            {
                continue;
            }

            if (v.IsLabel)
            {
                var name = v.Name;
                v.Name = null;
                for (var j = i + 1; j < golas.Count; j++)
                {
                    var g = golas[j];
                    if (!g.IsLabel && g.Name == name)
                    {
                        if (upval && g.Slot > v.Slot)
                        {
                            g.CloseFrom(v.Slot);
                        }

                        Patch(g, v);
                    }
                }
            }
            else if (!isFunction)
            {
                v.Slot = nactvar;
                if (upval)
                {
                    v.CloseFrom(nactvar);
                }
            }
            else
            {
                _lx.LabelError(LuaDiagnosticKind.UndefinedLabel, v.Name, null, v.Line);
            }
        }

        // Only the gotos handed outwards remain; dropping the rest keeps each block's end linear in what it holds.
        var kept = vstart;
        for (var i = vstart; i < golas.Count; i++)
        {
            if (golas[i].Name is not null)
            {
                golas[kept++] = golas[i];
            }
        }

        golas.RemoveRange(kept, golas.Count - kept);
    }

    private IfStmt IfStatement(int line)
    {
        var clauses = new List<IfClause> { TestThenBlock() };
        while (_lx.Current.Kind == TokenKind.ElseIf)
        {
            clauses.Add(TestThenBlock());
        }

        Block? elseBlock = null;
        if (_lx.Current.Kind == TokenKind.Else)
        {
            _lx.Next();
            elseBlock = Block();
        }

        CheckMatch(TokenKind.End, TokenKind.If, line);
        return new IfStmt([.. clauses], elseBlock);
    }

    private IfClause TestThenBlock()
    {
        _lx.Next();   // if or elseif
        var condition = Expression();
        CheckNext(TokenKind.Then);
        return new IfClause(condition, Block());
    }

    private WhileStmt WhileStatement(int line)
    {
        _lx.Next();
        var condition = Expression();
        EnterBlock(isBreakable: true);
        CheckNext(TokenKind.Do);
        var body = Block();
        CheckMatch(TokenKind.End, TokenKind.While, line);
        LeaveBlock();
        return new WhileStmt(condition, body);
    }

    private RepeatStmt RepeatStatement(int line)
    {
        EnterBlock(isBreakable: true);
        var scope = EnterBlock(isBreakable: false);
        _lx.Next();
        var statements = Chunk();
        var lastLine = _lx.LastLine;
        CheckMatch(TokenKind.Until, TokenKind.Repeat, line);
        var condition = Expression();   // inside the scope block
        var hasUpval = scope.Upval;
        LeaveBlock();
        LeaveBlock();
        return new RepeatStmt(new Block([.. statements], hasUpval, lastLine), condition);
    }

    private Stmt ForStatement(int line)
    {
        EnterBlock(isBreakable: true);
        _lx.Next();
        var name = CheckName();
        Stmt result = _lx.Current.Kind switch
        {
            TokenKind.Assign => NumericFor(name, line),
            TokenKind.Comma or TokenKind.In => GenericFor(name),
            _ => throw SyntaxError(LuaDiagnosticKind.AssignOrInExpected),
        };
        CheckMatch(TokenKind.End, TokenKind.For, line);
        LeaveBlock();
        return result;
    }

    private NumericForStmt NumericFor(string name, int line)
    {
        var first = NewLocal("(for index)", 0);
        NewLocal("(for limit)", 1);
        NewLocal("(for step)", 2);
        NewLocal(name, 3);
        CheckNext(TokenKind.Assign);
        var start = Expression();
        CheckNext(TokenKind.Comma);
        var limit = Expression();
        var step = TestNext(TokenKind.Comma) ? Expression() : null;
        var (doLine, scopeHasUpval, body) = ForBody(1);
        return new NumericForStmt(first, start, limit, step, doLine, scopeHasUpval, body, line);
    }

    private GenericForStmt GenericFor(string indexName)
    {
        var first = NewLocal("(for generator)", 0);
        NewLocal("(for state)", 1);
        NewLocal("(for control)", 2);
        NewLocal(indexName, 3);
        var nvars = 4;
        while (TestNext(TokenKind.Comma))
        {
            NewLocal(CheckName(), nvars++);
        }

        CheckNext(TokenKind.In);
        var inLine = _lx.LineNumber;
        var values = ExpressionList();
        var adjustLine = _lx.LastLine;
        var (doLine, scopeHasUpval, body) = ForBody(nvars - 3);
        return new GenericForStmt(first, nvars - 3, values, adjustLine, inLine, doLine, scopeHasUpval, body);
    }

    private (int DoLine, bool ScopeHasUpval, Block Body) ForBody(int nvars)
    {
        AdjustLocalVars(3);   // the control variables
        CheckNext(TokenKind.Do);
        var doLine = _lx.LastLine;
        var scope = EnterBlock(isBreakable: false);
        AdjustLocalVars(nvars);
        var body = Block();
        var hasUpval = scope.Upval;
        LeaveBlock();
        return (doLine, hasUpval, body);
    }

    private FunctionStmt FunctionStatement(int line)
    {
        _lx.Next();
        var baseName = SingleVar();
        var path = new List<FieldSuffix>();
        while (_lx.Current.Kind == TokenKind.Dot)
        {
            path.Add(Field());
        }

        var needSelf = false;
        if (_lx.Current.Kind == TokenKind.Colon)
        {
            needSelf = true;
            path.Add(Field());
        }

        var function = Body(needSelf, line);
        return new FunctionStmt(baseName, [.. path], function, line);
    }

    private LocalFunctionStmt LocalFunction()
    {
        var local = NewLocal(CheckName(), 0);
        AdjustLocalVars(1);
        var function = Body(needSelf: false, _lx.LineNumber);
        return new LocalFunctionStmt(local, function);
    }

    private LocalStmt LocalStatement()
    {
        var count = 0;
        var first = -1;
        do
        {
            var id = NewLocal(CheckName(), count++);
            if (first < 0)
            {
                first = id;
            }
        }
        while (TestNext(TokenKind.Comma));

        var values = TestNext(TokenKind.Assign) ? ExpressionList() : ExprList.Empty;
        var adjustLine = _lx.LastLine;
        AdjustLocalVars(count);
        return new LocalStmt(first, count, values, adjustLine);
    }

    private Stmt ExpressionStatement()
    {
        var first = PrimaryExpression();
        if (first is SuffixedExpr call && call.Suffixes[call.Suffixes.Length - 1] is CallSuffix or MethodSuffix)
        {
            return new CallStmt(call);
        }

        var targets = new List<Expr> { first };
        CheckAssignable(first);
        while (TestNext(TokenKind.Comma))
        {
            var next = PrimaryExpression();
            var limit = MaxCCalls - (CCallsBase + _level);
            if (targets.Count > limit)
            {
                throw ErrorLimit(limit, "variables in assignment");
            }

            targets.Add(next);
            CheckAssignable(next);
        }

        CheckNext(TokenKind.Assign);
        var values = ExpressionList();
        return new AssignStmt([.. targets], values, _lx.LastLine);
    }

    private void CheckAssignable(Expr target)
    {
        var ok = target is NameExpr
            || (target is SuffixedExpr s && s.Suffixes[s.Suffixes.Length - 1] is FieldSuffix or IndexSuffix);
        if (!ok)
        {
            throw SyntaxError(LuaDiagnosticKind.InvalidAssignment);
        }
    }

    private ReturnStmt ReturnStatement()
    {
        _lx.Next();
        var values = BlockFollow(_lx.Current.Kind) || _lx.Current.Kind == TokenKind.Semicolon
            ? ExprList.Empty
            : ExpressionList();
        return new ReturnStmt(values, _lx.LastLine);
    }

    private BreakStmt BreakStatement()
    {
        var bl = _fs.Block;
        var upval = false;
        while (bl is not null && !bl.IsBreakable)
        {
            upval |= bl.Upval;
            bl = bl.Previous;
        }

        if (bl is null)
        {
            throw SyntaxError(LuaDiagnosticKind.NoLoopToBreak);
        }

        return new BreakStmt(_lx.LastLine, upval);
    }

    // ---- Functions ----

    private FunctionNode Body(bool needSelf, int line)
    {
        _fs = new ParseFunc(_fs, line);
        CheckNext(TokenKind.LParen);
        if (needSelf)
        {
            NewLocal("self", 0);
            AdjustLocalVars(1);
        }

        ParameterList();
        CheckNext(TokenKind.RParen);
        var body = Chunk();
        var lastLineDefined = _lx.LineNumber;
        CheckMatch(TokenKind.End, TokenKind.Function, line);
        return CloseFunction(body, lastLineDefined);
    }

    private void ParameterList()
    {
        var fs = _fs;
        var count = 0;
        if (_lx.Current.Kind != TokenKind.RParen)
        {
            do
            {
                switch (_lx.Current.Kind)
                {
                    case TokenKind.Name:
                        NewLocal(CheckName(), count++);
                        break;
                    case TokenKind.Dots:
                        _lx.Next();
                        NewLocal("arg", count++);   // LUA_COMPAT_VARARG, as PUC-Rio 5.1.5 builds it
                        fs.IsVararg = true;
                        fs.HasArg = true;
                        fs.NeedsArg = true;
                        break;
                    default:
                        throw SyntaxError(LuaDiagnosticKind.NameOrVarargExpected);
                }
            }
            while (!fs.IsVararg && TestNext(TokenKind.Comma));
        }

        AdjustLocalVars(count);
        fs.ActiveParams = fs.NActVars;
        fs.NumParams = fs.NActVars - (fs.HasArg ? 1 : 0);
    }

    // ---- Expressions ----

    private ExprList ExpressionList()
    {
        var values = new List<Expr> { Expression() };
        var commas = new List<int>();
        while (TestNext(TokenKind.Comma))
        {
            commas.Add(_lx.LastLine);
            values.Add(Expression());
        }

        return new ExprList([.. values], [.. commas]);
    }

    private Expr Expression() => SubExpression(0, out _);

    private Expr SubExpression(int limit, out BinaryOp? next)
    {
        EnterLevel();
        Expr left;
        var unary = UnaryOperator(_lx.Current.Kind);
        if (unary is { } uop)
        {
            _lx.Next();
            var operand = SubExpression(UnaryPriority, out _);
            left = new UnaryExpr(uop, operand, _lx.LastLine);
        }
        else
        {
            left = SimpleExpression();
        }

        var op = BinaryOperator(_lx.Current.Kind);
        List<BinaryTerm>? terms = null;
        while (op is { } bop && LeftPriority(bop) > limit)
        {
            _lx.Next();
            var opLine = _lx.LastLine;
            var right = SubExpression(RightPriority(bop), out var following);
            (terms ??= []).Add(new BinaryTerm(bop, opLine, right));
            op = following;
        }

        LeaveLevel();
        next = op;
        return terms is null ? left : new BinaryExpr(left, [.. terms], _lx.LastLine);
    }

    private Expr SimpleExpression()
    {
        var token = _lx.Current;
        switch (token.Kind)
        {
            case TokenKind.Number:
                _lx.Next();
                return new NumberExpr(token.Number, _lx.LastLine);
            case TokenKind.String:
                _lx.Next();
                return new StringExpr(token.Value!, _lx.LastLine);
            case TokenKind.Nil:
                _lx.Next();
                return new NilExpr(_lx.LastLine);
            case TokenKind.True:
                _lx.Next();
                return new TrueExpr(_lx.LastLine);
            case TokenKind.False:
                _lx.Next();
                return new FalseExpr(_lx.LastLine);
            case TokenKind.Dots:
            {
                if (!_fs.IsVararg)
                {
                    throw SyntaxError(LuaDiagnosticKind.VarargOutsideVarargFunction);
                }

                _fs.NeedsArg = false;
                var emitLine = _lx.LastLine;
                _lx.Next();
                return new VarargExpr(emitLine, _lx.LastLine);
            }

            case TokenKind.LBrace:
                return Constructor();
            case TokenKind.Function:
            {
                _lx.Next();
                var function = Body(needSelf: false, _lx.LineNumber);
                return new FunctionExpr(function, _lx.LastLine);
            }

            default:
                return PrimaryExpression();
        }
    }

    private Expr PrimaryExpression()
    {
        var primary = PrefixExpression();
        List<Suffix>? suffixes = null;
        while (true)
        {
            switch (_lx.Current.Kind)
            {
                case TokenKind.Dot:
                    (suffixes ??= []).Add(Field());
                    break;
                case TokenKind.LBracket:
                {
                    var prevLine = _lx.LastLine;
                    var (key, closeLine) = IndexKey();
                    (suffixes ??= []).Add(new IndexSuffix(key, prevLine, closeLine));
                    break;
                }

                case TokenKind.Colon:
                {
                    var prevLine = _lx.LastLine;
                    _lx.Next();
                    var name = CheckName();
                    var nameLine = _lx.LastLine;
                    var args = FunctionArguments();
                    (suffixes ??= []).Add(new MethodSuffix(name, prevLine, nameLine, args));
                    break;
                }

                case TokenKind.LParen:
                case TokenKind.String:
                case TokenKind.LBrace:
                {
                    var prevLine = _lx.LastLine;
                    var args = FunctionArguments();
                    (suffixes ??= []).Add(new CallSuffix(args, prevLine));
                    break;
                }

                default:
                    return suffixes is null ? primary : new SuffixedExpr(primary, [.. suffixes], _lx.LastLine);
            }
        }
    }

    private Expr PrefixExpression()
    {
        switch (_lx.Current.Kind)
        {
            case TokenKind.Name:
                return SingleVar();
            case TokenKind.LParen:
            {
                var line = _lx.LineNumber;
                _lx.Next();
                var inner = Expression();
                CheckMatch(TokenKind.RParen, TokenKind.LParen, line);
                return new ParenExpr(inner, _lx.LastLine);
            }

            default:
                throw SyntaxError(LuaDiagnosticKind.UnexpectedSymbol);
        }
    }

    private FieldSuffix Field()
    {
        var prevLine = _lx.LastLine;
        _lx.Next();   // '.' or ':'
        var name = CheckName();
        return new FieldSuffix(name, prevLine, _lx.LastLine);
    }

    private (Expr Key, int CloseLine) IndexKey()
    {
        _lx.Next();   // '['
        var key = Expression();
        CheckNext(TokenKind.RBracket);
        return (key, _lx.LastLine);
    }

    private CallArgs FunctionArguments()
    {
        var line = _lx.LineNumber;
        switch (_lx.Current.Kind)
        {
            case TokenKind.LParen:
            {
                if (line != _lx.LastLine)
                {
                    throw SyntaxError(LuaDiagnosticKind.AmbiguousSyntax);
                }

                _lx.Next();
                var values = _lx.Current.Kind == TokenKind.RParen ? ExprList.Empty : ExpressionList();
                CheckMatch(TokenKind.RParen, TokenKind.LParen, line);
                return new ParenArgs(values, line, _lx.LastLine);
            }

            case TokenKind.LBrace:
                return new TableArgs(Constructor(), line);
            case TokenKind.String:
            {
                var value = _lx.Current.Value!;
                _lx.Next();
                return new StringArgs(value, line, _lx.LastLine);
            }

            default:
                throw SyntaxError(LuaDiagnosticKind.FunctionArgumentsExpected);
        }
    }

    private TableExpr Constructor()
    {
        var line = _lx.LineNumber;
        var newTableLine = _lx.LastLine;
        CheckNext(TokenKind.LBrace);
        var items = new List<TableItem>();
        do
        {
            if (_lx.Current.Kind == TokenKind.RBrace)
            {
                break;
            }

            switch (_lx.Current.Kind)
            {
                case TokenKind.Name:
                    items.Add(_lx.Lookahead().Kind != TokenKind.Assign ? ListField() : RecordField());
                    break;
                case TokenKind.LBracket:
                    items.Add(RecordField());
                    break;
                default:
                    items.Add(ListField());
                    break;
            }
        }
        while (TestSeparator(items));

        CheckMatch(TokenKind.RBrace, TokenKind.LBrace, line);
        return new TableExpr(newTableLine, [.. items], _lx.LastLine);
    }

    private bool TestSeparator(List<TableItem> items)
    {
        if (!TestNext(TokenKind.Comma) && !TestNext(TokenKind.Semicolon))
        {
            return false;
        }

        var last = items.Count - 1;
        items[last] = items[last] with { SepLine = _lx.LastLine };
        return true;
    }

    private ListItem ListField() => new(Expression(), 0);

    private TableItem RecordField()
    {
        if (_lx.Current.Kind == TokenKind.Name)
        {
            var name = CheckName();
            CheckNext(TokenKind.Assign);
            var eqLine = _lx.LastLine;
            return new NamedItem(name, eqLine, Expression(), 0);
        }

        var (key, _) = IndexKey();
        CheckNext(TokenKind.Assign);
        var keyEqLine = _lx.LastLine;
        return new KeyedItem(key, keyEqLine, Expression(), 0);
    }

    private NameExpr SingleVar()
    {
        var name = CheckName();
        return new NameExpr(Resolve(_fs, name, isBase: true), _lx.LastLine);
    }

    // ---- Scopes ----

    private VarRef Resolve(ParseFunc? fs, string name, bool isBase)
    {
        if (fs is null)
        {
            return new GlobalVar(name);
        }

        var register = fs.Search(name);
        if (register >= 0)
        {
            if (!isBase)
            {
                fs.MarkUpval(register);
            }

            return new LocalVar(register);
        }

        var outer = Resolve(fs.Parent, name, isBase: false);
        if (outer is GlobalVar)
        {
            return outer;
        }

        var (inStack, index) = outer switch
        {
            LocalVar l => (true, l.Register),
            UpvalueVar u => (false, u.Index),
            _ => throw new System.Diagnostics.UnreachableException(),
        };
        for (var i = 0; i < fs.Upvalues.Count; i++)
        {
            if (fs.Upvalues[i].InStack == inStack && fs.Upvalues[i].Index == index)
            {
                return new UpvalueVar(i);
            }
        }

        if (fs.Upvalues.Count + 1 > MaxUpvalues)
        {
            throw ErrorLimit(fs, MaxUpvalues, "upvalues");
        }

        fs.Upvalues.Add(new UpvalueDesc(inStack, index, name));
        return new UpvalueVar(fs.Upvalues.Count - 1);
    }

    private int NewLocal(string name, int n)
    {
        var fs = _fs;
        if (fs.NActVars + n + 1 > MaxVars)
        {
            throw ErrorLimit(MaxVars, "local variables");
        }

        if (fs.LocalNames.Count >= MaxLocalVarEntries)
        {
            _lx.ErrorWithoutToken(LuaDiagnosticKind.TooManyLocalVariables);
        }

        fs.LocalNames.Add(name);
        var id = fs.LocalNames.Count - 1;
        var slot = fs.NActVars + n;
        while (fs.ActVar.Count <= slot)
        {
            fs.ActVar.Add(default);
        }

        fs.ActVar[slot] = (name, id);
        return id;
    }

    private void AdjustLocalVars(int count) => _fs.NActVars += count;

    private ParseBlock EnterBlock(bool isBreakable)
    {
        var bl = new ParseBlock(_fs.Block, _fs.NActVars, isBreakable, _fs.Golas.Count);
        _fs.Block = bl;
        return bl;
    }

    private void LeaveBlock()
    {
        var bl = _fs.Block!;
        _fs.Block = bl.Previous;
        _fs.NActVars = bl.NActVar;
        if (_fs.Golas.Count > bl.VStart)
        {
            FixGotos(bl.VStart, bl.NActVar, bl.Upval, isFunction: false);
        }
    }

    private void EnterLevel()
    {
        if (++_level > MaxCCalls - CCallsBase || (_level > StackGuard.UncheckedLevels && !StackGuard.HasRoom()))
        {
            _lx.ErrorWithoutToken(LuaDiagnosticKind.TooManySyntaxLevels);
        }
    }

    private void LeaveLevel() => _level--;

    // ---- Tokens ----

    private string CheckName()
    {
        Check(TokenKind.Name);
        var name = _lx.Current.Name!;
        _lx.Next();
        return name;
    }

    private void Check(TokenKind kind)
    {
        if (_lx.Current.Kind != kind)
        {
            _lx.ErrorExpected(kind);
        }
    }

    private void CheckNext(TokenKind kind)
    {
        Check(kind);
        _lx.Next();
    }

    private bool TestNext(TokenKind kind)
    {
        if (_lx.Current.Kind != kind)
        {
            return false;
        }

        _lx.Next();
        return true;
    }

    private void CheckMatch(TokenKind what, TokenKind who, int where)
    {
        if (TestNext(what))
        {
            return;
        }

        if (where == _lx.LineNumber)
        {
            _lx.ErrorExpected(what);
        }

        _lx.ErrorExpectedToClose(what, who, where);
    }

    private CompileError SyntaxError(LuaDiagnosticKind kind)
    {
        _lx.SyntaxError(kind);
        return null!;
    }

    private CompileError ErrorLimit(int max, string what) => ErrorLimit(_fs, max, what);

    private CompileError ErrorLimit(ParseFunc fs, int max, string what)
    {
        _lx.ErrorLimit(fs.LineDefined, max, what);
        return null!;
    }

    private static bool BlockFollow(TokenKind kind) =>
        kind is TokenKind.Else or TokenKind.ElseIf or TokenKind.End or TokenKind.Until or TokenKind.Eof;

    private static UnaryOp? UnaryOperator(TokenKind kind) => kind switch
    {
        TokenKind.Not => UnaryOp.Not,
        TokenKind.Minus => UnaryOp.Minus,
        TokenKind.Hash => UnaryOp.Len,
        _ => null,
    };

    private static BinaryOp? BinaryOperator(TokenKind kind) => kind switch
    {
        TokenKind.Plus => BinaryOp.Add,
        TokenKind.Minus => BinaryOp.Sub,
        TokenKind.Star => BinaryOp.Mul,
        TokenKind.Slash => BinaryOp.Div,
        TokenKind.Percent => BinaryOp.Mod,
        TokenKind.Caret => BinaryOp.Pow,
        TokenKind.Concat => BinaryOp.Concat,
        TokenKind.Ne => BinaryOp.Ne,
        TokenKind.Eq => BinaryOp.Eq,
        TokenKind.Lt => BinaryOp.Lt,
        TokenKind.Le => BinaryOp.Le,
        TokenKind.Gt => BinaryOp.Gt,
        TokenKind.Ge => BinaryOp.Ge,
        TokenKind.And => BinaryOp.And,
        TokenKind.Or => BinaryOp.Or,
        _ => null,
    };

    private static int LeftPriority(BinaryOp op) => op switch
    {
        BinaryOp.Add or BinaryOp.Sub => 6,
        BinaryOp.Mul or BinaryOp.Div or BinaryOp.Mod => 7,
        BinaryOp.Pow => 10,
        BinaryOp.Concat => 5,
        BinaryOp.And => 2,
        BinaryOp.Or => 1,
        BinaryOp.Eq or BinaryOp.Ne or BinaryOp.Lt or BinaryOp.Le or BinaryOp.Gt or BinaryOp.Ge => 3,
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    // Only the right-associative operators bind tighter on the left than on the right.
    private static int RightPriority(BinaryOp op) => op is BinaryOp.Pow ? 9 : op is BinaryOp.Concat ? 4 : LeftPriority(op);

    /// <summary>The parser's view of a function being parsed: its locals, blocks and upvalues.</summary>
    private sealed class ParseFunc(ParseFunc? parent, int lineDefined)
    {
        public ParseFunc? Parent { get; } = parent;

        public int LineDefined { get; } = lineDefined;

        public ParseBlock? Block { get; set; }

        public List<string> LocalNames { get; } = [];

        /// <summary>Active locals in register order; entries at <see cref="NActVars"/> and above are declared but not yet active.</summary>
        public List<(string Name, int Id)> ActVar { get; } = [];

        public int NActVars { get; set; }

        public List<UpvalueDesc> Upvalues { get; } = [];

        public bool IsVararg { get; set; }

        public bool HasArg { get; set; }

        public bool NeedsArg { get; set; }

        public int NumParams { get; set; }

        public int ActiveParams { get; set; }

        /// <summary>Pending gotos and visible labels, in source order (LuaJIT's vstack).</summary>
        public List<Gola> Golas { get; } = [];

        /// <summary>Each goto's target, by id, once resolved.</summary>
        public List<GotoTarget> Gotos { get; } = [];

        public int LabelCount { get; set; }

        /// <summary>Whether a closure captures a local of the function's top level, which no block holds.</summary>
        public bool TopUpval { get; set; }

        public int Search(string name)
        {
            for (var i = NActVars - 1; i >= 0; i--)
            {
                if (ReferenceEquals(ActVar[i].Name, name) || ActVar[i].Name == name)
                {
                    return i;
                }
            }

            return -1;
        }

        public void MarkUpval(int level)
        {
            var bl = Block;
            while (bl is not null && bl.NActVar > level)
            {
                bl = bl.Previous;
            }

            if (bl is not null)
            {
                bl.Upval = true;
            }
            else
            {
                TopUpval = true;
            }
        }
    }

    /// <summary>A block being parsed.</summary>
    private sealed class ParseBlock(ParseBlock? previous, int nactvar, bool isBreakable, int vstart)
    {
        public ParseBlock? Previous { get; } = previous;

        public int NActVar { get; } = nactvar;

        public bool IsBreakable { get; } = isBreakable;

        public bool Upval { get; set; }

        /// <summary>Where the block's entries start in <see cref="ParseFunc.Golas"/>.</summary>
        public int VStart { get; } = vstart;
    }

    /// <summary>A pending goto or a visible label.</summary>
    private sealed class Gola(string name, bool isLabel, int slot, int id, int line)
    {
        /// <summary>The label's name; null once the goto is resolved or the label is out of sight.</summary>
        public string? Name { get; set; } = name;

        public bool IsLabel { get; } = isLabel;

        /// <summary>The active locals where it stands; for a goto handed outwards, where it leaves each block.</summary>
        public int Slot { get; set; } = slot;

        /// <summary>The goto's or label's id.</summary>
        public int Id { get; } = id;

        /// <summary>A goto's line.</summary>
        public int Line { get; } = line;

        /// <summary>A goto's close level, as JMP's A: 0, or the first register to close plus one.</summary>
        public int Close { get; private set; }

        public void CloseFrom(int register) => Close = Close == 0 ? register + 1 : Math.Min(Close, register + 1);
    }
}
