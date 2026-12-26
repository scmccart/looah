using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;
using Looah.Frontend.Syntax;

namespace Looah.Frontend.Compiling;

/// <summary>
/// Compiles a parsed chunk to IR. It walks the tree in source order and calls <see cref="FuncState"/> where PUC-Rio's
/// one-pass compiler generates code, setting each instruction's line from the tree (see <see cref="Ast"/> line fields).
/// Long chains in the tree are lists and are compiled by loops (design D2).
/// </summary>
internal sealed class CodeGenerator
{
    private readonly bool _hasDirectives;
    private FuncState _fs = null!;
    private int _depth;

    private CodeGenerator(bool hasDirectives) => _hasDirectives = hasDirectives;

    /// <exception cref="Diagnostics.CompileError">A function exceeds what the IR can encode.</exception>
    public static Proto Compile(FunctionNode main) => new CodeGenerator(main.HasDirectives).Function(main);

    private Proto Function(FunctionNode node)
    {
        var parent = _fs;
        _fs = new FuncState(node, _hasDirectives) { Line = node.IsMain ? 1 : node.LineDefined };
        _fs.ActivateLocals(0, node.ActiveParams);
        _fs.ReserveRegs(_fs.NActVars);
        Statements(node.Body);
        _fs.Line = node.EndLine;
        _fs.RemoveVars(0);
        _fs.Ret(0, 0);
        _fs.PatchGotos();
        var proto = _fs.Build();
        _fs = parent;
        return proto;
    }

    private void Goto(GotoStmt s)
    {
        _fs.Line = s.Line;
        _fs.Goto(s.Id);
    }

    // ---- Statements ----

    private void Statements(Stmt[] statements)
    {
        foreach (var statement in statements)
        {
            Statement(statement);
            _fs.FreeReg = _fs.NActVars;
        }
    }

    private void Statement(Stmt statement)
    {
        Enter();
        StatementAt(statement);
        _depth--;
    }

    private void StatementAt(Stmt statement)
    {
        switch (statement)
        {
            case LocalStmt s: Local(s); break;
            case LocalFunctionStmt s: LocalFunction(s); break;
            case FunctionStmt s: FunctionStatement(s); break;
            case AssignStmt s: Assign(s); break;
            case CompoundAssignStmt s: CompoundAssign(s); break;
            case CallStmt s:
            {
                var e = Suffixed(s.Call, out var skip);
                _fs.SetCode(e.Info, Instruction.WithC(_fs.GetCode(e.Info), 1));   // no results
                _fs.PatchExits(skip);
                break;
            }

            case DoStmt s: Block(s.Body); break;
            case WhileStmt s: While(s); break;
            case RepeatStmt s: Repeat(s); break;
            case IfStmt s: If(s); break;
            case NumericForStmt s: NumericFor(s); break;
            case GenericForStmt s: GenericFor(s); break;
            case ReturnStmt s: Return(s); break;
            case BreakStmt s: Break(s); break;
            case GotoStmt s: Goto(s); break;
            case LabelStmt s: _fs.Label(s.FirstId, s.Count); break;
            default: throw new System.Diagnostics.UnreachableException();
        }
    }

    // The tree's nesting is capped by the parser, but a small thread can still run out of stack compiling it (D-067).
    // Statements and expressions nest through these two, so they count the depth. The line is the last one generated,
    // close to the nesting that ran out.
    private void Enter()
    {
        if (++_depth > StackGuard.UncheckedLevels && !StackGuard.HasRoom())
        {
            throw _fs.Overflow(LuaDiagnosticKind.TooManySyntaxLevels);
        }
    }

    private void Block(Block block)
    {
        EnterBlock(block.HasUpval, isBreakable: false);
        Statements(block.Statements);
        _fs.Line = block.LastLine;
        LeaveBlock();
    }

    private FuncState.BlockState EnterBlock(bool hasUpval, bool isBreakable)
    {
        var bl = new FuncState.BlockState(_fs.Block, _fs.NActVars, hasUpval, isBreakable);
        _fs.Block = bl;
        return bl;
    }

    private void LeaveBlock()
    {
        var bl = _fs.Block!;
        _fs.Block = bl.Previous;
        _fs.RemoveVars(bl.NActVar);
        if (bl.HasUpval)
        {
            _fs.CodeAbc(OpCode.Close, bl.NActVar, 0, 0);
        }

        _fs.FreeReg = _fs.NActVars;
        _fs.PatchToHere(bl.BreakList);
    }

    private void Local(LocalStmt s)
    {
        var e = ExpressionList(s.Values, out var count);
        _fs.Line = s.AdjustLine;
        AdjustAssign(s.Count, count, ref e);
        _fs.ActivateLocals(s.FirstLocal, s.Count);
    }

    private void LocalFunction(LocalFunctionStmt s)
    {
        var v = ExpDesc.Of(ExpKind.Local, _fs.FreeReg);
        _fs.ReserveRegs(1);
        _fs.ActivateLocals(s.Local, 1);
        var b = Closure(s.Function);
        _fs.StoreVar(in v, ref b);
        _fs.RestartLastLocal();   // debug information sees the variable only from here
    }

    private void FunctionStatement(FunctionStmt s)
    {
        var v = Name(s.Base);
        foreach (var field in s.Path)
        {
            Field(ref v, field);
        }

        var b = Closure(s.Function);
        _fs.StoreVar(in v, ref b);
        _fs.FixLine(s.Line);   // the definition happens on the line of 'function'
    }

    /// <summary>The target of an assignment, which <see cref="FuncState.StoreVar"/> takes.</summary>
    /// <param name="skip">The jumps of a chain with <c>?.</c>, to patch to the statement's end: nothing is evaluated then.</param>
    private ExpDesc Target(Expr target, out int skip)
    {
        skip = ExpDesc.NoJump;
        return target is SuffixedExpr s ? Suffixed(s, out skip) : Expression(target);
    }

    private void CompoundAssign(CompoundAssignStmt s)
    {
        var target = Target(s.Target, out var skip);
        _fs.Line = s.OpLine;
        var e = _fs.OldValue(in target);
        _fs.Infix(s.Op, ref e);
        var value = Expression(s.Value);
        _fs.Line = s.AdjustLine;
        _fs.Postfix(s.Op, ref e, ref value);
        _fs.StoreVar(in target, ref e);
        _fs.PatchExits(skip);
    }

    private void Assign(AssignStmt s)
    {
        var targets = new ExpDesc[s.Targets.Length];
        var skip = ExpDesc.NoJump;   // the parser allows ?. in a single target only
        for (var i = 0; i < targets.Length; i++)
        {
            System.Diagnostics.Debug.Assert(skip == ExpDesc.NoJump);
            targets[i] = Target(s.Targets[i], out skip);
            if (i > 0 && targets[i].Kind == ExpKind.Local)
            {
                _fs.Line = s.Targets[i].EndLine;
                CheckConflict(targets, i);
            }
        }

        var e = ExpressionList(s.Values, out var count);
        _fs.Line = s.AdjustLine;
        var n = targets.Length;
        if (count == n)
        {
            _fs.SetOneReturn(ref e);
            _fs.StoreVar(in targets[n - 1], ref e);
        }
        else
        {
            AdjustAssign(n, count, ref e);
            if (count > n)
            {
                _fs.FreeReg -= count - n;   // drop the extra values
            }

            var top = ExpDesc.Of(ExpKind.NonRelocatable, _fs.FreeReg - 1);
            _fs.StoreVar(in targets[n - 1], ref top);
        }

        for (var i = n - 2; i >= 0; i--)
        {
            var top = ExpDesc.Of(ExpKind.NonRelocatable, _fs.FreeReg - 1);
            _fs.StoreVar(in targets[i], ref top);
        }

        _fs.PatchExits(skip);
    }

    /// <summary>
    /// In <c>a[i], i = 1, 2</c> the earlier target must index with the old <c>i</c>: if a local being assigned is used as
    /// a table or key by an earlier target, that target uses a copy of it made now.
    /// </summary>
    private void CheckConflict(ExpDesc[] targets, int index)
    {
        var local = targets[index].Info;
        var extra = _fs.FreeReg;
        var conflict = false;
        for (var i = index - 1; i >= 0; i--)
        {
            ref var t = ref targets[i];
            if (t.Kind != ExpKind.Indexed)
            {
                continue;
            }

            if (t.Info == local)
            {
                conflict = true;
                t.Info = extra;
            }

            if (t.Aux == local)
            {
                conflict = true;
                t.Aux = extra;
            }
        }

        if (conflict)
        {
            _fs.CodeAbc(OpCode.Move, _fs.FreeReg, local, 0);
            _fs.ReserveRegs(1);
        }
    }

    private void AdjustAssign(int nvars, int nexps, ref ExpDesc e)
    {
        var extra = nvars - nexps;
        if (e.HasMultipleResults || e.Kind == ExpKind.SafeCall)   // one of the places where a?.b() gives all results
        {
            extra++;
            if (extra < 0)
            {
                extra = 0;
            }

            _fs.SetReturns(ref e, extra);
            if (extra > 1)
            {
                _fs.ReserveRegs(extra - 1);
            }
        }
        else
        {
            if (e.Kind != ExpKind.Void)
            {
                _fs.ToNextRegister(ref e);
            }

            if (extra > 0)
            {
                var reg = _fs.FreeReg;
                _fs.ReserveRegs(extra);
                _fs.Nil(reg, extra);
            }
        }
    }

    private int Condition(Expr condition)
    {
        var e = Expression(condition);
        if (e.Kind == ExpKind.Nil)
        {
            e.Kind = ExpKind.False;   // 'falses' are all equal here
        }

        _fs.Line = condition.EndLine;
        _fs.GoIfTrue(ref e);
        return e.False;
    }

    private void While(WhileStmt s)
    {
        var start = _fs.GetLabel();
        ContinueLabel(s.ContinueLabel);
        var exit = Condition(s.Condition);
        EnterBlock(hasUpval: false, isBreakable: true);
        Block(s.Body);
        _fs.Line = s.Body.LastLine;
        _fs.PatchList(_fs.Jump(), start);
        LeaveBlock();
        _fs.PatchToHere(exit);
    }

    /// <summary>Puts the hidden label of a loop's <c>continue</c>s here, if it has any.</summary>
    private void ContinueLabel(int label)
    {
        if (label >= 0)
        {
            _fs.Label(label, 1);
        }
    }

    private void Repeat(RepeatStmt s)
    {
        var start = _fs.GetLabel();
        var loop = EnterBlock(hasUpval: false, isBreakable: true);
        EnterBlock(s.Body.HasUpval, isBreakable: false);
        Statements(s.Body.Statements);
        ContinueLabel(s.ContinueLabel);
        var exit = Condition(s.Condition);
        if (!s.Body.HasUpval)
        {
            LeaveBlock();
            _fs.PatchList(exit, start);
        }
        else
        {
            // Leave through a break so the captured locals are closed on every iteration.
            _fs.CodeAbc(OpCode.Close, loop.NActVar, 0, 0);
            _fs.Prepend(ref loop.BreakList, _fs.Jump());
            _fs.PatchToHere(exit);
            LeaveBlock();
            _fs.PatchList(_fs.Jump(), start);
        }

        LeaveBlock();
    }

    private void If(IfStmt s)
    {
        var escape = ExpDesc.NoJump;
        var falseList = TestThenBlock(s.Clauses[0]);
        for (var i = 1; i < s.Clauses.Length; i++)
        {
            _fs.Line = s.Clauses[i - 1].Then.LastLine;
            _fs.Prepend(ref escape, _fs.Jump());
            _fs.PatchToHere(falseList);
            falseList = TestThenBlock(s.Clauses[i]);
        }

        if (s.Else is not null)
        {
            _fs.Line = s.Clauses[s.Clauses.Length - 1].Then.LastLine;
            _fs.Prepend(ref escape, _fs.Jump());
            _fs.PatchToHere(falseList);
            Block(s.Else);
        }
        else
        {
            _fs.Prepend(ref escape, falseList);
        }

        _fs.PatchToHere(escape);
    }

    private int TestThenBlock(IfClause clause)
    {
        var exit = Condition(clause.Condition);
        Block(clause.Then);
        return exit;
    }

    private void NumericFor(NumericForStmt s)
    {
        EnterBlock(hasUpval: false, isBreakable: true);
        var baseReg = _fs.FreeReg;
        NextRegister(s.Start);
        NextRegister(s.Limit);
        if (s.Step is not null)
        {
            NextRegister(s.Step);
        }
        else
        {
            _fs.Line = s.Limit.EndLine;
            _fs.CodeABx(OpCode.LoadK, _fs.FreeReg, _fs.NumberConstant(1));
            _fs.ReserveRegs(1);
        }

        ForBody(s.FirstLocal, baseReg, s.ForLine, 1, isNumeric: true, s.DoLine, s.ScopeHasUpval, s.Body, s.ContinueLabel);
        LeaveBlock();
    }

    private void GenericFor(GenericForStmt s)
    {
        EnterBlock(hasUpval: false, isBreakable: true);
        var baseReg = _fs.FreeReg;
        var e = ExpressionList(s.Values, out var count);
        _fs.Line = s.AdjustLine;
        AdjustAssign(3, count, ref e);
        _fs.CheckStack(3);   // room to call the generator
        ForBody(s.FirstLocal, baseReg, s.InLine, s.VarCount, isNumeric: false, s.DoLine, s.ScopeHasUpval, s.Body, s.ContinueLabel);
        LeaveBlock();
    }

    private void ForBody(
        int firstLocal, int baseReg, int line, int nvars, bool isNumeric, int doLine, bool scopeHasUpval, Block body, int continueLabel)
    {
        _fs.ActivateLocals(firstLocal, 3);
        _fs.Line = doLine;
        var prep = isNumeric ? _fs.CodeAsBx(OpCode.ForPrep, baseReg, ExpDesc.NoJump) : _fs.Jump();
        EnterBlock(scopeHasUpval, isBreakable: false);
        _fs.ActivateLocals(firstLocal + 3, nvars);
        _fs.ReserveRegs(nvars);
        Block(body);
        _fs.Line = body.LastLine;
        LeaveBlock();
        ContinueLabel(continueLabel);
        _fs.PatchToHere(prep);
        var endFor = isNumeric
            ? _fs.CodeAsBx(OpCode.ForLoop, baseReg, ExpDesc.NoJump)
            : _fs.CodeAbc(OpCode.TForLoop, baseReg, 0, nvars);
        _fs.FixLine(line);   // the loop instruction gets the line of the 'for'
        _fs.PatchList(isNumeric ? endFor : _fs.Jump(), prep + 1);
    }

    private void Return(ReturnStmt s)
    {
        int first, nret;
        if (s.Values.Values.Length == 0)
        {
            first = nret = 0;
        }
        else
        {
            var e = ExpressionList(s.Values, out nret);
            _fs.Line = s.Line;
            if (e.HasMultipleResults)
            {
                _fs.SetMultipleReturns(ref e);
                if (e.Kind == ExpKind.Call && nret == 1)
                {
                    _fs.SetCode(e.Info, Instruction.WithOp(_fs.GetCode(e.Info), OpCode.TailCall));
                }

                first = _fs.NActVars;
                nret = FuncState.MultipleReturns;
            }
            else if (nret == 1)
            {
                first = _fs.ToAnyRegister(ref e);
            }
            else
            {
                _fs.ToNextRegister(ref e);
                first = _fs.NActVars;
            }
        }

        _fs.Line = s.Line;
        _fs.Ret(first, nret);
    }

    private void Break(BreakStmt s)
    {
        var bl = _fs.Block;
        var captured = false;   // here HasUpval is final: it counts captures after the break too
        while (!bl!.IsBreakable)
        {
            captured |= bl.HasUpval;
            bl = bl.Previous;
        }

        _fs.Line = s.Line;
        if (s.NeedsClose || (s.FollowsLabel && captured))
        {
            _fs.CodeAbc(OpCode.Close, bl.NActVar, 0, 0);
        }

        _fs.Prepend(ref bl.BreakList, _fs.Jump());
    }

    // ---- Expressions ----

    private ExpDesc ExpressionList(ExprList list, out int count)
    {
        count = list.Values.Length;
        if (count == 0)
        {
            return ExpDesc.Of(ExpKind.Void);
        }

        var e = Expression(list.Values[0]);
        for (var i = 1; i < count; i++)
        {
            _fs.Line = list.CommaLines[i - 1];
            _fs.ToNextRegister(ref e);
            e = Expression(list.Values[i]);
        }

        return e;
    }

    private void NextRegister(Expr expr)
    {
        var e = Expression(expr);
        _fs.Line = expr.EndLine;
        _fs.ToNextRegister(ref e);
    }

    private ExpDesc Expression(Expr expr)
    {
        Enter();
        var e = ExpressionAt(expr);
        _depth--;
        return e;
    }

    private ExpDesc ExpressionAt(Expr expr)
    {
        switch (expr)
        {
            case NilExpr: return ExpDesc.Of(ExpKind.Nil);
            case TrueExpr: return ExpDesc.Of(ExpKind.True);
            case FalseExpr: return ExpDesc.Of(ExpKind.False);
            case NumberExpr n: return ExpDesc.OfNumber(n.Value);
            case StringExpr s: return ExpDesc.Of(ExpKind.Constant, _fs.StringConstant(s.Value));
            case VarargExpr v:
                _fs.Line = v.EmitLine;
                return ExpDesc.Of(ExpKind.Vararg, _fs.CodeAbc(OpCode.VarArg, 0, 1, 0));
            case FunctionExpr f: return Closure(f.Function);
            case TableExpr t: return Table(t);
            case NameExpr n: return Name(n);
            case ParenExpr p:
            {
                var e = Expression(p.Inner);
                _fs.Line = p.EndLine;
                _fs.DischargeVars(ref e);
                return e;
            }

            case UnaryExpr u:
            {
                var e = Expression(u.Operand);
                _fs.Line = u.Operand.EndLine;
                _fs.Prefix(u.Op, ref e);
                return e;
            }

            case BinaryExpr b:
            {
                var e = Expression(b.First);
                foreach (var term in b.Rest)
                {
                    _fs.Line = term.OpLine;
                    _fs.Infix(term.Op, ref e);
                    var e2 = Expression(term.Right);
                    _fs.Line = term.Right.EndLine;
                    _fs.Postfix(term.Op, ref e, ref e2);
                }

                return e;
            }

            case ConditionalExpr c: return Conditional(c);
            case SuffixedExpr s:
            {
                var e = Suffixed(s, out var exits);
                if (exits != ExpDesc.NoJump)
                {
                    _fs.Line = s.EndLine;
                    _fs.EndSafeChain(ref e, exits);
                }

                return e;
            }

            default: throw new System.Diagnostics.UnreachableException();
        }
    }

    /// <summary>Both operands go to the first free register, and there the result is.</summary>
    private ExpDesc Conditional(ConditionalExpr c)
    {
        var otherwise = Condition(c.Condition);
        var result = Expression(c.Then);
        _fs.Line = c.Then.EndLine;
        _fs.ToNextRegister(ref result);
        var end = _fs.Jump();
        _fs.PatchToHere(otherwise);
        _fs.FreeExp(ref result);
        result = Expression(c.Else);
        _fs.Line = c.EndLine;
        _fs.ToNextRegister(ref result);
        _fs.PatchToHere(end);
        return result;
    }

    private ExpDesc Name(NameExpr n) => n.Var switch
    {
        LocalVar l => ExpDesc.Of(ExpKind.Local, l.Register),
        UpvalueVar u => ExpDesc.Of(ExpKind.Upvalue, u.Index),
        GlobalVar g => ExpDesc.Of(ExpKind.Global, _fs.NameConstant(g.Name)),
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <param name="exits">
    /// The jumps that skip the rest of a chain with <c>?.</c>, taken with nil in the first register that was free before
    /// it. Every step leaves its result there, so that is where each <c>?.</c> tests it (add-luajit-3-syntax D4).
    /// </param>
    private ExpDesc Suffixed(SuffixedExpr s, out int exits)
    {
        exits = ExpDesc.NoJump;
        var v = Expression(s.Primary);
        foreach (var suffix in s.Suffixes)
        {
            if (suffix.IsSafe)
            {
                _fs.Line = suffix.PrevLine;
                _fs.ToNextRegister(ref v);
                _fs.ExitIfNil(v.Info, ref exits);
            }

            switch (suffix)
            {
                case FieldSuffix f:
                    Field(ref v, f);
                    break;
                case IndexSuffix x:
                {
                    _fs.Line = x.PrevLine;
                    _fs.ToAnyRegister(ref v);
                    var key = Expression(x.Key);
                    _fs.Line = x.Key.EndLine;
                    _fs.ToValue(ref key);
                    _fs.Line = x.CloseLine;
                    _fs.Indexed(ref v, ref key);
                    break;
                }

                case MethodSuffix m:
                {
                    _fs.Line = m.NameLine;
                    var key = ExpDesc.Of(ExpKind.Constant, _fs.NameConstant(m.Name));
                    _fs.Self(ref v, ref key);
                    if (m.IsSafeCall)
                    {
                        _fs.ExitIfNil(v.Info, ref exits);
                    }

                    Call(ref v, m.Args);
                    break;
                }

                case CallSuffix c:
                    _fs.Line = c.PrevLine;
                    _fs.ToNextRegister(ref v);
                    Call(ref v, c.Args);
                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }

        return v;
    }

    private void Field(ref ExpDesc v, FieldSuffix f)
    {
        _fs.Line = f.PrevLine;
        _fs.ToAnyRegister(ref v);
        var key = ExpDesc.Of(ExpKind.Constant, _fs.NameConstant(f.Name));
        _fs.Line = f.NameLine;
        _fs.Indexed(ref v, ref key);
    }

    private void Call(ref ExpDesc f, CallArgs args)
    {
        ExpDesc a;
        switch (args)
        {
            case ParenArgs p:
                if (p.Values.Values.Length == 0)
                {
                    a = ExpDesc.Of(ExpKind.Void);
                }
                else
                {
                    a = ExpressionList(p.Values, out _);
                    _fs.SetMultipleReturns(ref a);
                }

                break;
            case TableArgs t:
                a = Table(t.Table);
                break;
            case StringArgs s:
                a = ExpDesc.Of(ExpKind.Constant, _fs.StringConstant(s.Value));
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }

        _fs.Line = args.EndLine;
        var baseReg = f.Info;
        int nparams;
        if (a.HasMultipleResults)
        {
            nparams = FuncState.MultipleReturns;
        }
        else
        {
            if (a.Kind != ExpKind.Void)
            {
                _fs.ToNextRegister(ref a);
            }

            nparams = _fs.FreeReg - (baseReg + 1);
        }

        f = ExpDesc.Of(ExpKind.Call, _fs.CodeAbc(OpCode.Call, baseReg, nparams + 1, 2));
        _fs.FixLine(args.CallLine);
        _fs.FreeReg = baseReg + 1;   // the call leaves one result, at its base
    }

    private ExpDesc Closure(FunctionNode function)
    {
        var proto = Function(function);
        _fs.AddProto(proto);
        _fs.Line = function.EndLine;
        return ExpDesc.Of(ExpKind.Relocatable, _fs.CodeABx(OpCode.Closure, 0, _fs.ProtoCount - 1));
    }

    private ExpDesc Table(TableExpr t)
    {
        _fs.Line = t.NewTableLine;
        var pc = _fs.CodeAbc(OpCode.NewTable, 0, 0, 0);
        var table = ExpDesc.Of(ExpKind.Relocatable, pc);
        _fs.ToNextRegister(ref table);
        var tableReg = table.Info;
        int arrayCount = 0, hashCount = 0, toStore = 0;
        var pending = ExpDesc.Of(ExpKind.Void);   // the last positional item, not yet in its register

        for (var i = 0; i < t.Items.Length; i++)
        {
            if (i > 0 && pending.Kind != ExpKind.Void)
            {
                _fs.Line = t.Items[i - 1].SepLine;
                _fs.ToNextRegister(ref pending);
                pending = ExpDesc.Of(ExpKind.Void);
                if (toStore == Instruction.FieldsPerFlush)
                {
                    _fs.SetList(tableReg, arrayCount, toStore);
                    toStore = 0;
                }
            }

            switch (t.Items[i])
            {
                case ListItem item:
                    pending = Expression(item.Value);
                    arrayCount++;
                    toStore++;
                    break;
                case NamedItem item:
                {
                    var reg = _fs.FreeReg;
                    var key = ExpDesc.Of(ExpKind.Constant, _fs.NameConstant(item.Name));
                    hashCount++;
                    _fs.Line = item.EqLine;
                    var rkKey = _fs.ToRK(ref key);
                    StoreField(tableReg, rkKey, item.Value);
                    _fs.FreeReg = reg;
                    break;
                }

                case KeyedItem item:
                {
                    var reg = _fs.FreeReg;
                    var key = Expression(item.Key);
                    _fs.Line = item.Key.EndLine;
                    _fs.ToValue(ref key);
                    hashCount++;
                    _fs.Line = item.EqLine;
                    var rkKey = _fs.ToRK(ref key);
                    StoreField(tableReg, rkKey, item.Value);
                    _fs.FreeReg = reg;
                    break;
                }

                default:
                    throw new System.Diagnostics.UnreachableException();
            }
        }

        _fs.Line = t.EndLine;
        if (toStore != 0)
        {
            if (pending.HasMultipleResults)
            {
                _fs.SetMultipleReturns(ref pending);
                _fs.SetList(tableReg, arrayCount, FuncState.MultipleReturns);
                arrayCount--;   // the open item is not counted in the size hint
            }
            else
            {
                if (pending.Kind != ExpKind.Void)
                {
                    _fs.ToNextRegister(ref pending);
                }

                _fs.SetList(tableReg, arrayCount, toStore);
            }
        }

        var newTable = _fs.GetCode(pc);
        newTable = Instruction.WithB(newTable, Instruction.IntToFloatingByte(arrayCount));
        newTable = Instruction.WithC(newTable, Instruction.IntToFloatingByte(hashCount));
        _fs.SetCode(pc, newTable);
        return table;
    }

    private void StoreField(int tableReg, int rkKey, Expr valueExpr)
    {
        var value = Expression(valueExpr);
        _fs.Line = valueExpr.EndLine;
        _fs.CodeAbc(OpCode.SetTable, tableReg, rkKey, _fs.ToRK(ref value));
    }
}
