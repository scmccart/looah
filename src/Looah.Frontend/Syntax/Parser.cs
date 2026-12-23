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
    public static FunctionNode ParseChunk(ReadOnlyMemory<byte> source, string chunkName, CompileMeter? meter = null) =>
        new Parser(new Lexer(source, chunkName) { Meter = meter }).MainFunction();

    /// <summary>Parses a main chunk that <paramref name="reader"/> gives in pieces, reading no further than the first error.</summary>
    /// <exception cref="CompileError">The source is not valid Lua 5.1.</exception>
    public static FunctionNode ParsePieces(SourceReader reader, string chunkName, CompileMeter? meter = null) =>
        new Parser(new PieceLexer(reader, chunkName) { Meter = meter }).MainFunction();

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
        GotoTarget[] gotos = [];
        if (fs.Labels is { } labels)
        {
            EndLabels(labels, null, fs.TopUpval);   // the function's own scope, after its 'end' or <eof>
            gotos = GotoTargets(labels);
        }

        var varargs = !fs.IsVararg ? VarargKind.None
            : !fs.HasArg ? VarargKind.Vararg
            : fs.NeedsArg ? VarargKind.VarargWithArgTable
            : VarargKind.VarargWithNilArg;
        var node = new FunctionNode(
            fs.LineDefined, lastLineDefined, fs.NumParams, fs.ActiveParams, varargs,
            [.. fs.LocalNames], [.. fs.Upvalues], [.. body], _lx.LastLine, gotos, fs.Labels?.Count ?? 0);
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
                return LabelStatement();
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
    // Lua 5.2's rules, as LuaJIT 2.1 implements them. A label resolves the pending forward gotos of its block, which
    // include those left over from blocks nested in it; a block's end resolves the backward gotos to its labels, drops
    // its labels and leaves its remaining gotos to the enclosing block. A goto still pending at the function's end has
    // no label. A goto that leaves a block with captured locals closes them, and so does a backward one to a label below
    // whose level a closure captured a local.
    //
    // Scripts are untrusted and no hook can fire inside load, so the work must stay near-linear in the source (engine
    // R4, D-076). Pending gotos and visible labels are therefore found by name, each goto is resolved once, and a
    // block's end doesn't visit the gotos it leaves pending: Goto.LeaveTo works out later which blocks a goto left.

    private GotoStmt GotoStatement()
    {
        var fs = _fs;
        var name = CheckName();
        var line = _lx.LastLine;
        var labels = fs.Labels ??= new FunctionLabels();
        var uses = labels.UsesOf(name);
        var g = new Goto(name, labels.Gotos.Count, fs.NActVars, fs.Block, line, uses.Pending);
        uses.Pending = g;
        labels.Gotos.Add(g);
        return new GotoStmt(g.Id, line);
    }

    // One or more labels in a row. Labels and semicolons after a label belong to it, so that a label at the end of a
    // block is still the last thing in it.
    private LabelStmt LabelStatement()
    {
        var fs = _fs;
        var labels = fs.Labels ??= new FunctionLabels();
        var firstId = labels.Count;
        var first = labels.Visible.Count;
        DeclareLabel(labels);
        while (true)
        {
            if (_lx.Current.Kind == TokenKind.DoubleColon)
            {
                EnterLevel();   // each further label nests in LuaJIT, so a long row is too many syntax levels
                DeclareLabel(labels);
            }
            else if (!TestNext(TokenKind.Semicolon))
            {
                break;
            }
        }

        var count = labels.Count - firstId;
        _level -= count - 1;

        // A label that ends its block is outside the scope of the block's locals, unless 'until' can still see them.
        var kind = _lx.Current.Kind;
        var slot = BlockFollow(kind) && kind != TokenKind.Until ? fs.Block?.NActVar ?? 0 : fs.NActVars;

        // The last label first, as in LuaJIT: the order decides which jump into a local's scope is reported.
        for (var i = labels.Visible.Count - 1; i >= first; i--)
        {
            labels.Visible[i].Slot = slot;
            ResolveGotos(labels.Visible[i], fs.Block, captured: false);
        }

        return new LabelStmt(firstId, count);
    }

    private void DeclareLabel(FunctionLabels labels)
    {
        _lx.Next();   // '::'
        var name = CheckName();
        var uses = labels.UsesOf(name);
        if (uses.Visible is { } visible && visible.Index >= (_fs.Block?.FirstLabel ?? 0))
        {
            _lx.LabelError(LuaDiagnosticKind.DuplicateLabel, name, null, _lx.LineNumber);
        }

        var label = new Label(uses, labels.Count++, labels.Visible.Count, uses.Visible);
        uses.Visible = label;
        labels.Visible.Add(label);
        CheckNext(TokenKind.DoubleColon);
    }

    /// <summary>Points the gotos pending in <paramref name="block"/> (null: the function's top level) that name the label at it.</summary>
    /// <param name="captured">At the block's end, whether a closure captured one of its locals; false at the label.</param>
    private void ResolveGotos(Label label, ParseBlock? block, bool captured)
    {
        var firstGoto = block?.FirstGoto ?? 0;
        Goto? intoScope = null;
        var g = label.Uses.Pending;
        for (; g is not null && g.Id >= firstGoto; g = g.Earlier)
        {
            g.LeaveTo(block);
            if (g.Slot < label.Slot)
            {
                intoScope = g;   // of several, the first in the source is reported
            }
            else if (captured && g.Slot > label.Slot)
            {
                g.Close = label.Slot + 1;   // at or below the level of every block it left
            }

            g.LabelId = label.Id;
        }

        label.Uses.Pending = g;
        if (intoScope is not null)
        {
            _lx.LabelError(LuaDiagnosticKind.JumpIntoScope, intoScope.Name, _fs.ActVar[intoScope.Slot].Name, intoScope.Line);
        }
    }

    /// <summary>Resolves the backward gotos to a block's labels, or the function's own, and takes the labels out of sight.</summary>
    private void EndLabels(FunctionLabels labels, ParseBlock? block, bool captured)
    {
        var visible = labels.Visible;
        var first = block?.FirstLabel ?? 0;
        for (var i = first; i < visible.Count; i++)
        {
            ResolveGotos(visible[i], block, captured);
            visible[i].Uses.Visible = visible[i].Shadowed;
        }

        visible.RemoveRange(first, visible.Count - first);
    }

    /// <summary>Every goto's target, once the function's labels are resolved.</summary>
    private GotoTarget[] GotoTargets(FunctionLabels labels)
    {
        var targets = new GotoTarget[labels.Gotos.Count];
        for (var i = 0; i < targets.Length; i++)
        {
            var g = labels.Gotos[i];
            if (g.LabelId < 0)
            {
                _lx.LabelError(LuaDiagnosticKind.UndefinedLabel, g.Name, null, g.Line);
            }

            targets[i] = new GotoTarget(g.LabelId, g.Close);
        }

        return targets;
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

        // Without a label before it, a break can't be reached after a capture that comes later in the source: 5.1's rule
        // is enough, and keeps its code. After one, a backward goto may do that, so the compiler asks the finished blocks.
        return new BreakStmt(_lx.LastLine, upval, FollowsLabel: _fs.Labels is { Count: > 0 });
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
        var labels = _fs.Labels;
        var bl = new ParseBlock(_fs.Block, _fs.NActVars, isBreakable, labels?.Gotos.Count ?? 0, labels?.Visible.Count ?? 0);
        _fs.Block = bl;
        return bl;
    }

    private void LeaveBlock()
    {
        var bl = _fs.Block!;
        _fs.Block = bl.Previous;
        _fs.NActVars = bl.NActVar;
        if (_fs.Labels is { } labels)
        {
            EndLabels(labels, bl, bl.Upval);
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

        /// <summary>The function's gotos and labels; null until it has one, as almost every function does.</summary>
        public FunctionLabels? Labels { get; set; }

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
    private sealed class ParseBlock(ParseBlock? previous, int nactvar, bool isBreakable, int firstGoto, int firstLabel)
    {
        private ParseBlock? _outer = previous;
        private int _leftClose;

        public ParseBlock? Previous { get; } = previous;

        public int NActVar { get; } = nactvar;

        public bool IsBreakable { get; } = isBreakable;

        public bool Upval { get; set; }

        /// <summary>The id of the first goto in the block, if it has any.</summary>
        public int FirstGoto { get; } = firstGoto;

        /// <summary>Where the block's labels start in <see cref="FunctionLabels.Visible"/>.</summary>
        public int FirstLabel { get; } = firstLabel;

        /// <summary>For a goto that left this block and those around it so far (<see cref="LeaveTo"/>): the locals still active.</summary>
        public int LeftSlot { get; private set; } = nactvar;

        /// <summary>For the same goto, its close level as JMP's A: 0, or one more than the first register to close.</summary>
        public int LeftClose => _leftClose != 0 ? _leftClose : Upval ? NActVar + 1 : 0;

        /// <summary>
        /// Extends what a goto leaves to every block inside <paramref name="outer"/>, an open block (or null, the
        /// function's top level); this one and all between have ended, so their captures are known. Each block passed is
        /// pointed straight at <paramref name="outer"/>, so that many gotos don't walk the same nesting again. It
        /// recurses at most as deep as the blocks nest, which the syntax limit bounds.
        /// </summary>
        public void LeaveTo(ParseBlock? outer)
        {
            if (_outer == outer)
            {
                return;
            }

            var next = _outer!;
            next.LeaveTo(outer);
            LeftSlot = next.LeftSlot;
            _leftClose = next.LeftClose != 0 ? next.LeftClose : LeftClose;
            _outer = outer;
        }
    }

    /// <summary>A function's gotos and labels.</summary>
    private sealed class FunctionLabels
    {
        private readonly Dictionary<string, LabelUses> _uses = new(StringComparer.Ordinal);

        /// <summary>Every goto, by id.</summary>
        public List<Goto> Gotos { get; } = [];

        /// <summary>The labels of the blocks still open, in source order.</summary>
        public List<Label> Visible { get; } = [];

        /// <summary>How many labels there have been: the next one's id.</summary>
        public int Count { get; set; }

        public LabelUses UsesOf(string name)
        {
            if (!_uses.TryGetValue(name, out var uses))
            {
                _uses.Add(name, uses = new LabelUses());
            }

            return uses;
        }
    }

    /// <summary>What uses one label name at this point: the innermost visible label, and the latest pending goto.</summary>
    private sealed class LabelUses
    {
        public Label? Visible { get; set; }

        public Goto? Pending { get; set; }
    }

    /// <summary>A label.</summary>
    private sealed class Label(LabelUses uses, int id, int index, Label? shadowed)
    {
        public LabelUses Uses { get; } = uses;

        public int Id { get; } = id;

        /// <summary>Its index in <see cref="FunctionLabels.Visible"/>.</summary>
        public int Index { get; } = index;

        /// <summary>The label of the same name in an enclosing block.</summary>
        public Label? Shadowed { get; } = shadowed;

        /// <summary>The locals active at the label.</summary>
        public int Slot { get; set; }
    }

    /// <summary>A goto.</summary>
    private sealed class Goto(string name, int id, int slot, ParseBlock? block, int line, Goto? earlier)
    {
        public string Name { get; } = name;

        public int Id { get; } = id;

        public int Line { get; } = line;

        /// <summary>The goto before it that was pending on the same name.</summary>
        public Goto? Earlier { get; } = earlier;

        /// <summary>The locals active where it stands, then where it has left the blocks it leaves.</summary>
        public int Slot { get; private set; } = slot;

        /// <summary>Its close level, as JMP's A: 0, or one more than the first register to close.</summary>
        public int Close { get; set; }

        /// <summary>Its label's id; -1 until it is resolved.</summary>
        public int LabelId { get; set; } = -1;

        /// <summary>Takes the goto out of the blocks inside <paramref name="outer"/>. Done once, when it is resolved.</summary>
        public void LeaveTo(ParseBlock? outer)
        {
            if (block != outer)
            {
                block!.LeaveTo(outer);
                Slot = block.LeftSlot;
                Close = block.LeftClose;
            }
        }
    }
}
