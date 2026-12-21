namespace MiniVm.Frontend;

/// <summary>
/// AST → register IR, one pass with a Lua-style stack-discipline register allocator:
/// locals occupy the low registers, temporaries sit above <c>freeReg</c> and are released
/// when the expression that needed them is done.
/// </summary>
public sealed class Compiler
{
    public static Proto Compile(string source, string name = "main") => Compile(Parser.Parse(source), name);

    public static Proto Compile(Block chunk, string name = "main")
    {
        var fs = new FuncState(null, name);
        fs.CompileBody([], chunk);
        return fs.Finish();
    }

    private sealed class LocalVar(string name, int reg)
    {
        public string Name { get; } = name;
        public int Reg { get; } = reg;
        public bool Captured { get; set; }
    }

    private sealed class Scope(Scope? parent, int firstReg, int firstActive, bool isLoop)
    {
        public Scope? Parent { get; } = parent;
        public int FirstReg { get; } = firstReg;
        public int FirstActive { get; } = firstActive;
        public bool IsLoop { get; } = isLoop;
        public List<int> Breaks { get; } = [];
    }

    private enum VarKind
    {
        Local,
        Upval,
        Global,
    }

    private sealed class FuncState(FuncState? parent, string name)
    {
        private readonly List<Instr> _code = [];
        private readonly List<object> _k = [];
        private readonly Dictionary<object, int> _kIndex = [];
        private readonly List<UpvalDesc> _upvals = [];
        private readonly List<string> _upvalNames = [];
        private readonly List<Proto> _protos = [];
        private readonly List<LocalVar> _actives = [];
        private Scope? _scope;
        private int _freeReg;
        private int _maxStack = 2;
        private int _numParams;

        public FuncState? Parent { get; } = parent;

        public Proto Finish() => new()
        {
            Name = name,
            NumParams = _numParams,
            MaxStack = _maxStack,
            Code = [.. _code],
            Constants = [.. _k],
            Protos = [.. _protos],
            Upvals = [.. _upvals],
        };

        public void CompileBody(IReadOnlyList<string> parameters, Block body)
        {
            _numParams = parameters.Count;
            EnterScope(false);
            foreach (var p in parameters) Declare(p, Alloc());
            foreach (var s in body.Stats) Statement(s);
            ExitScope();
            Emit(OpCode.Return, 0, 1, 0);
        }

        // ------------------------------------------------------------------ emission

        private int Pc => _code.Count;

        private int Emit(OpCode op, int a, int b, int c)
        {
            _code.Add(new Instr(op, a, b, c));
            return _code.Count - 1;
        }

        private int EmitJump() => Emit(OpCode.Jmp, 0, 0, 0);

        private void PatchTo(int at, int target)
        {
            var i = _code[at];
            _code[at] = new Instr(i.Op, i.A, target - (at + 1), i.C);
        }

        private void PatchHere(List<int> jumps)
        {
            foreach (var j in jumps) PatchTo(j, Pc);
        }

        private int Alloc()
        {
            var r = _freeReg++;
            if (_freeReg > _maxStack) _maxStack = _freeReg;
            if (_freeReg > 250) throw new LuaSyntaxException("function or expression too complex (registers)", 0, 0);
            return r;
        }

        private void Reserve(int upTo)
        {
            if (_freeReg < upTo) _freeReg = upTo;
            if (_freeReg > _maxStack) _maxStack = _freeReg;
        }

        private int Constant(object value)
        {
            if (_kIndex.TryGetValue(value, out var i)) return i;
            _k.Add(value);
            _kIndex[value] = _k.Count - 1;
            return _k.Count - 1;
        }

        // ------------------------------------------------------------------ scopes and names

        private void EnterScope(bool isLoop) => _scope = new Scope(_scope, _freeReg, _actives.Count, isLoop);

        /// <summary>Closes the scope; returns its pending <c>break</c> jumps for the loop statement to patch.</summary>
        private List<int> ExitScope()
        {
            var s = _scope!;
            var captured = false;
            for (var i = s.FirstActive; i < _actives.Count; i++) captured |= _actives[i].Captured;
            if (captured) Emit(OpCode.Close, s.FirstReg, 0, 0);
            _actives.RemoveRange(s.FirstActive, _actives.Count - s.FirstActive);
            _freeReg = s.FirstReg;
            _scope = s.Parent;
            return s.Breaks;
        }

        private void Declare(string name, int reg) => _actives.Add(new LocalVar(name, reg));

        private LocalVar? FindLocal(string name)
        {
            for (var i = _actives.Count - 1; i >= 0; i--)
                if (_actives[i].Name == name) return _actives[i];
            return null;
        }

        private int FindUpval(string name)
        {
            var i = _upvalNames.IndexOf(name);
            if (i >= 0) return i;
            if (Parent is null) return -1;
            var local = Parent.FindLocal(name);
            if (local is not null)
            {
                local.Captured = true;
                _upvals.Add(new UpvalDesc(true, local.Reg));
            }
            else
            {
                var up = Parent.FindUpval(name);
                if (up < 0) return -1;
                _upvals.Add(new UpvalDesc(false, up));
            }

            _upvalNames.Add(name);
            return _upvals.Count - 1;
        }

        private (VarKind Kind, int Index) Resolve(string name)
        {
            if (FindLocal(name) is { } l) return (VarKind.Local, l.Reg);
            var u = FindUpval(name);
            if (u >= 0) return (VarKind.Upval, u);
            return (VarKind.Global, Constant(name));
        }

        // ------------------------------------------------------------------ expressions

        /// <summary>An RK operand: a constant slot, a local's register, or a fresh temporary. Caller restores <c>_freeReg</c>.</summary>
        private int ToRk(Expr e)
        {
            int k;
            switch (e)
            {
                case NumberExpr n:
                    k = Constant(n.Value);
                    break;
                case StringExpr s:
                    k = Constant(s.Value);
                    break;
                default:
                    return ToAnyReg(e);
            }

            if (k < Instr.RkConstant) return k + Instr.RkConstant;
            var r = Alloc();
            Emit(OpCode.LoadK, r, k, 0);
            return r;
        }

        /// <summary>A register holding the value: a local's own register, or a fresh temporary.</summary>
        private int ToAnyReg(Expr e)
        {
            if (e is NameExpr n && FindLocal(n.Name) is { } l) return l.Reg;
            var r = Alloc();
            Into(e, r);
            return r;
        }

        /// <summary>Compiles <paramref name="e"/> so its value ends in register <paramref name="dst"/>.</summary>
        private void Into(Expr e, int dst)
        {
            var save = _freeReg;
            switch (e)
            {
                case ParenExpr paren:
                    Into(paren.Inner, dst);
                    break;
                case NilExpr:
                    Emit(OpCode.LoadNil, dst, 0, 0);
                    break;
                case TrueExpr:
                    Emit(OpCode.LoadBool, dst, 1, 0);
                    break;
                case FalseExpr:
                    Emit(OpCode.LoadBool, dst, 0, 0);
                    break;
                case NumberExpr n:
                    Emit(OpCode.LoadK, dst, Constant(n.Value), 0);
                    break;
                case StringExpr s:
                    Emit(OpCode.LoadK, dst, Constant(s.Value), 0);
                    break;
                case NameExpr name:
                {
                    var (kind, index) = Resolve(name.Name);
                    if (kind == VarKind.Local)
                    {
                        if (index != dst) Emit(OpCode.Move, dst, index, 0);
                    }
                    else
                    {
                        Emit(kind == VarKind.Upval ? OpCode.GetUpval : OpCode.GetGlobal, dst, index, 0);
                    }

                    break;
                }

                case IndexExpr ix:
                {
                    var t = ToAnyReg(ix.Target);
                    var k = ToRk(ix.Key);
                    Emit(OpCode.GetTable, dst, t, k);
                    break;
                }

                case CallExpr call:
                {
                    var f = Call(call, 1);
                    if (f != dst) Emit(OpCode.Move, dst, f, 0);
                    break;
                }

                case FunctionExpr fn:
                    Emit(OpCode.Closure, dst, Function(fn.Body), 0);
                    break;
                case TableExpr table:
                    Table(table, dst);
                    break;
                case UnaryExpr u:
                {
                    var b = ToAnyReg(u.Operand);
                    Emit(u.Op switch { Tok.Minus => OpCode.Unm, Tok.Not => OpCode.Not, _ => OpCode.Len }, dst, b, 0);
                    break;
                }

                case BinaryExpr { Op: Tok.And or Tok.Or } logic:
                {
                    Into(logic.Left, dst);
                    Emit(OpCode.Test, dst, 0, logic.Op == Tok.Or ? 1 : 0);
                    var skip = EmitJump();
                    _freeReg = save;
                    Into(logic.Right, dst);
                    PatchTo(skip, Pc);
                    break;
                }

                case BinaryExpr { Op: Tok.EqEq or Tok.NotEq or Tok.Lt or Tok.Gt or Tok.LtEq or Tok.GtEq } cmp:
                {
                    var whenTrue = Cond(cmp, true);
                    Emit(OpCode.LoadBool, dst, 0, 1);
                    PatchHere(whenTrue);
                    Emit(OpCode.LoadBool, dst, 1, 0);
                    break;
                }

                case BinaryExpr { Op: Tok.DotDot } cat:
                {
                    var b = ToAnyReg(cat.Left);
                    var c = ToAnyReg(cat.Right);
                    Emit(OpCode.Concat, dst, b, c);
                    break;
                }

                case BinaryExpr bin:
                {
                    var b = ToRk(bin.Left);
                    var c = ToRk(bin.Right);
                    Emit(bin.Op switch
                    {
                        Tok.Plus => OpCode.Add,
                        Tok.Minus => OpCode.Sub,
                        Tok.Star => OpCode.Mul,
                        Tok.Slash => OpCode.Div,
                        Tok.Percent => OpCode.Mod,
                        _ => OpCode.Pow,
                    }, dst, b, c);
                    break;
                }

                default:
                    throw new NotSupportedException(e.GetType().Name);
            }

            _freeReg = save;
        }

        private void Table(TableExpr t, int dst)
        {
            var arrayCount = t.Fields.Count(f => f.Key is null);
            Emit(OpCode.NewTable, dst, arrayCount, t.Fields.Count - arrayCount);
            Reserve(dst + 1); // field temporaries must not overwrite the table
            var save = _freeReg;
            var index = 0;
            foreach (var f in t.Fields)
            {
                var k = f.Key is null ? ToRk(new NumberExpr(++index)) : ToRk(f.Key);
                var v = ToRk(f.Value);
                Emit(OpCode.SetTable, dst, k, v);
                _freeReg = save;
            }
        }

        /// <summary>Compiles a call with its function in a fresh register; returns that register (first result).</summary>
        private int Call(CallExpr call, int results, bool tail = false)
        {
            var save = _freeReg;
            var f = Alloc();
            var nargs = call.Args.Count;
            if (call.Method is not null)
            {
                Into(call.Function, f);
                Alloc(); // self
                Emit(OpCode.Self, f, f, ToRk(new StringExpr(call.Method)));
                _freeReg = f + 2;
                nargs++;
            }
            else
            {
                Into(call.Function, f);
            }

            foreach (var a in call.Args)
            {
                var r = Alloc();
                Into(a, r);
            }

            if (tail)
            {
                // Like PUC-Rio's TAILCALL + RETURN: the RETURN marks the function's end for every pass that
                // looks for one; no back end reaches it.
                Emit(OpCode.TailCall, f, nargs + 1, 0);
                Emit(OpCode.Return, f, 0, 0);
            }
            else
            {
                Emit(OpCode.Call, f, nargs + 1, results + 1);
            }

            _freeReg = save;
            return f;
        }

        private int Function(FunctionBody body)
        {
            var child = new FuncState(this, body.Name);
            child.CompileBody(body.Params, body.Body);
            _protos.Add(child.Finish());
            return _protos.Count - 1;
        }

        /// <summary>Emits a conditional; returns the jumps taken when the condition's truth equals <paramref name="jumpIf"/>.</summary>
        private List<int> Cond(Expr e, bool jumpIf)
        {
            var save = _freeReg;
            try
            {
                switch (e)
                {
                    case UnaryExpr { Op: Tok.Not } not:
                        return Cond(not.Operand, !jumpIf);
                    case TrueExpr or NumberExpr or StringExpr:
                        return jumpIf ? [EmitJump()] : [];
                    case NilExpr or FalseExpr:
                        return jumpIf ? [] : [EmitJump()];
                    case BinaryExpr { Op: Tok.And } and:
                        if (!jumpIf) return [.. Cond(and.Left, false), .. Cond(and.Right, false)];
                        {
                            var skip = Cond(and.Left, false);
                            var taken = Cond(and.Right, true);
                            PatchHere(skip);
                            return taken;
                        }

                    case BinaryExpr { Op: Tok.Or } or:
                        if (jumpIf) return [.. Cond(or.Left, true), .. Cond(or.Right, true)];
                        {
                            var skip = Cond(or.Left, true);
                            var taken = Cond(or.Right, false);
                            PatchHere(skip);
                            return taken;
                        }

                    case BinaryExpr { Op: Tok.EqEq or Tok.NotEq or Tok.Lt or Tok.Gt or Tok.LtEq or Tok.GtEq } cmp:
                    {
                        var swap = cmp.Op is Tok.Gt or Tok.GtEq;
                        var b = ToRk(swap ? cmp.Right : cmp.Left);
                        var c = ToRk(swap ? cmp.Left : cmp.Right);
                        var op = cmp.Op switch
                        {
                            Tok.EqEq or Tok.NotEq => OpCode.Eq,
                            Tok.Lt or Tok.Gt => OpCode.Lt,
                            _ => OpCode.Le,
                        };
                        var sense = cmp.Op == Tok.NotEq ? !jumpIf : jumpIf;
                        Emit(op, sense ? 1 : 0, b, c);
                        return [EmitJump()];
                    }

                    default:
                    {
                        var r = ToAnyReg(e);
                        Emit(OpCode.Test, r, 0, jumpIf ? 1 : 0);
                        return [EmitJump()];
                    }
                }
            }
            finally
            {
                _freeReg = save;
            }
        }

        // ------------------------------------------------------------------ statements

        private List<int> Block(Block b, bool isLoop = false)
        {
            EnterScope(isLoop);
            foreach (var s in b.Stats) Statement(s);
            return ExitScope();
        }

        private static bool WritesDestinationEarly(Expr e) => e is TableExpr or BinaryExpr { Op: Tok.And or Tok.Or };

        private void Statement(Stat s)
        {
            switch (s)
            {
                case LocalStat local:
                {
                    var first = _freeReg;
                    for (var i = 0; i < Math.Max(local.Names.Count, local.Values.Count); i++)
                    {
                        var dst = _freeReg;
                        if (i == local.Values.Count - 1 && local.Values[i] is CallExpr tail && local.Names.Count > local.Values.Count)
                        {
                            // A call last in the list fills the remaining names (fixed result count; no varargs in the subset).
                            var want = local.Names.Count - i;
                            Call(tail, want);
                            Reserve(dst + want);
                            break;
                        }

                        if (i < local.Values.Count) Into(local.Values[i], dst);
                        else Emit(OpCode.LoadNil, dst, 0, 0);
                        Reserve(dst + 1);
                    }

                    _freeReg = first + local.Names.Count;
                    for (var i = 0; i < local.Names.Count; i++) Declare(local.Names[i], first + i);
                    break;
                }

                case LocalFunctionStat lf:
                {
                    var r = Alloc();
                    Declare(lf.Name, r);
                    Emit(OpCode.Closure, r, Function(lf.Body), 0);
                    break;
                }

                case AssignStat { Targets.Count: 1, Values.Count: 1 } single:
                    Assign(single.Targets[0], single.Values[0]);
                    break;
                case AssignStat multi:
                {
                    // Lua 5.1: target tables and keys are evaluated before any assignment happens.
                    var save = _freeReg;
                    var prepared = new List<(int Table, int Key)>();
                    foreach (var target in multi.Targets)
                    {
                        if (target is IndexExpr ix)
                        {
                            var t = Alloc();
                            Into(ix.Target, t);
                            var k = Alloc();
                            Into(ix.Key, k);
                            prepared.Add((t, k));
                        }
                        else
                        {
                            prepared.Add((-1, -1));
                        }
                    }

                    var temps = new List<int>();
                    for (var i = 0; i < multi.Values.Count; i++)
                    {
                        if (i == multi.Values.Count - 1 && multi.Values[i] is CallExpr tail && multi.Targets.Count > multi.Values.Count)
                        {
                            var want = multi.Targets.Count - i;
                            var f = Call(tail, want);
                            Reserve(f + want);
                            for (var j = 0; j < want; j++) temps.Add(f + j);
                            break;
                        }

                        var r = Alloc();
                        Into(multi.Values[i], r);
                        temps.Add(r);
                    }

                    for (var i = 0; i < multi.Targets.Count; i++)
                    {
                        var src = i < temps.Count ? temps[i] : NilTemp();
                        if (prepared[i].Table >= 0) Emit(OpCode.SetTable, prepared[i].Table, prepared[i].Key, src);
                        else AssignFromReg(multi.Targets[i], src);
                    }

                    _freeReg = save;
                    break;
                }

                case CallStat cs:
                    Call(cs.Call, 0);
                    break;
                case DoStat d:
                    Block(d.Body);
                    break;
                case WhileStat w:
                {
                    var start = Pc;
                    var exit = Cond(w.Condition, false);
                    var breaks = Block(w.Body, isLoop: true);
                    PatchTo(EmitJump(), start);
                    PatchHere(exit);
                    PatchHere(breaks);
                    break;
                }

                case NumericForStat f:
                {
                    var save = _freeReg;
                    var b = _freeReg;
                    Into(f.Start, b);
                    Reserve(b + 1);
                    Into(f.Limit, b + 1);
                    Reserve(b + 2);
                    if (f.Step is null) Emit(OpCode.LoadK, b + 2, Constant(1.0), 0);
                    else Into(f.Step, b + 2);
                    Reserve(b + 3);
                    var prep = Emit(OpCode.ForPrep, b, 0, 0);
                    var bodyStart = Pc;
                    EnterScope(isLoop: true);
                    Declare(f.Var, Alloc());
                    foreach (var st in f.Body.Stats) Statement(st);
                    var breaks = ExitScope();
                    var loop = Emit(OpCode.ForLoop, b, 0, 0);
                    PatchTo(loop, bodyStart);
                    PatchTo(prep, loop);
                    PatchHere(breaks);
                    _freeReg = save;
                    break;
                }

                case ForInStat f:
                {
                    // Lua 5.1 layout: R(b) iterator, R(b+1) state, R(b+2) control, then the loop variables.
                    var save = _freeReg;
                    var b = _freeReg;
                    for (var i = 0; i < 3; i++)
                    {
                        var dst = b + i;
                        if (i == f.Exprs.Count - 1 && f.Exprs[i] is CallExpr tail)
                        {
                            Call(tail, 3 - i);
                            Reserve(b + 3);
                            break;
                        }

                        if (i < f.Exprs.Count) Into(f.Exprs[i], dst);
                        else Emit(OpCode.LoadNil, dst, 0, 0);
                        Reserve(dst + 1);
                    }

                    _freeReg = b + 3;
                    var toCheck = EmitJump();
                    var bodyStart = Pc;
                    EnterScope(isLoop: true);
                    foreach (var name in f.Names) Declare(name, Alloc());
                    foreach (var st in f.Body.Stats) Statement(st);
                    var breaks = ExitScope();
                    PatchTo(toCheck, Pc);
                    Emit(OpCode.TForLoop, b, 0, f.Names.Count);
                    PatchTo(EmitJump(), bodyStart);
                    PatchHere(breaks);
                    _freeReg = save;
                    break;
                }

                case IfStat i:
                {
                    var ends = new List<int>();
                    for (var c = 0; c < i.Clauses.Count; c++)
                    {
                        var next = Cond(i.Clauses[c].Condition, false);
                        Block(i.Clauses[c].Body);
                        if (c < i.Clauses.Count - 1 || i.Else is not null) ends.Add(EmitJump());
                        PatchHere(next);
                    }

                    if (i.Else is not null) Block(i.Else);
                    PatchHere(ends);
                    break;
                }

                case ReturnStat r:
                {
                    if (r.Values.Count == 1 && r.Values[0] is CallExpr tailCall)
                    {
                        Call(tailCall, 1, tail: true);
                        break;
                    }

                    if (r.Values.Count == 1 && r.Values[0] is NameExpr n && FindLocal(n.Name) is { } l)
                    {
                        Emit(OpCode.Return, l.Reg, 2, 0);
                        break;
                    }

                    var save = _freeReg;
                    var b = _freeReg;
                    foreach (var v in r.Values)
                    {
                        var dst = _freeReg;
                        Into(v, dst);
                        Reserve(dst + 1);
                    }

                    Emit(OpCode.Return, b, r.Values.Count + 1, 0);
                    _freeReg = save;
                    break;
                }

                case BreakStat:
                {
                    var loop = _scope;
                    while (loop is not null && !loop.IsLoop) loop = loop.Parent;
                    if (loop is null) throw new LuaSyntaxException("no loop to break", 0, 0);
                    if (_freeReg > loop.FirstReg) Emit(OpCode.Close, loop.FirstReg, 0, 0);
                    loop.Breaks.Add(EmitJump());
                    break;
                }

                default:
                    throw new NotSupportedException(s.GetType().Name);
            }
        }

        private int NilTemp()
        {
            var r = Alloc();
            Emit(OpCode.LoadNil, r, 0, 0);
            return r;
        }

        private void Assign(Expr target, Expr value)
        {
            var save = _freeReg;
            if (target is NameExpr n)
            {
                var (kind, index) = Resolve(n.Name);
                switch (kind)
                {
                    case VarKind.Local when !WritesDestinationEarly(value):
                        Into(value, index);
                        break;
                    case VarKind.Local:
                    {
                        var t = Alloc();
                        Into(value, t);
                        Emit(OpCode.Move, index, t, 0);
                        break;
                    }

                    default:
                    {
                        var r = ToAnyReg(value);
                        Emit(kind == VarKind.Upval ? OpCode.SetUpval : OpCode.SetGlobal, r, index, 0);
                        break;
                    }
                }
            }
            else
            {
                var ix = (IndexExpr)target;
                var t = ToAnyReg(ix.Target);
                var k = ToRk(ix.Key);
                var v = ToRk(value);
                Emit(OpCode.SetTable, t, k, v);
            }

            _freeReg = save;
        }

        private void AssignFromReg(Expr target, int reg)
        {
            var (kind, index) = Resolve(((NameExpr)target).Name);
            switch (kind)
            {
                case VarKind.Local: Emit(OpCode.Move, index, reg, 0); break;
                case VarKind.Upval: Emit(OpCode.SetUpval, reg, index, 0); break;
                default: Emit(OpCode.SetGlobal, reg, index, 0); break;
            }
        }
    }
}
