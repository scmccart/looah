namespace MiniVm;

/// <summary>
/// Runs a <c>corpus/frames</c> script the way a game loop would (flyweights spike, design D1): <c>init()</c> once,
/// then <c>frame(dt)</c> per frame, then <c>checksum()</c>. Calls go through the allocation-free call API.
/// </summary>
public sealed class FrameRunner
{
    private readonly LuaFunction _frame;
    private readonly LuaFunction _checksum;
    private readonly Value[] _arg = new Value[1];
    private readonly Value[] _result = new Value[1];

    public FrameRunner(string source, EngineOptions options)
    {
        Engine = new LuaEngine(Variant.Resumable) { Options = options };
        Engine.Run(source);
        Engine.Call(Function("init"), [], []);
        _frame = Function("frame");
        _checksum = Function("checksum");
    }

    public LuaEngine Engine { get; }

    private LuaFunction Function(string name) =>
        Engine.Globals[name].Ref as LuaFunction ?? throw new InvalidOperationException($"frame script has no {name}()");

    public void Frame(double dt)
    {
        _arg[0] = dt;
        Engine.Call(_frame, _arg, []);
    }

    public double Checksum()
    {
        Engine.Call(_checksum, [], _result);
        return _result[0].Number;
    }

    /// <summary>The checksum after <paramref name="frames"/> frames at 60 Hz, as <c>tools/puc-lua.ps1</c> records it.</summary>
    public static double Run(string source, EngineOptions options, int frames = 300)
    {
        var r = new FrameRunner(source, options);
        for (var i = 0; i < frames; i++) r.Frame(1.0 / 60);
        return r.Checksum();
    }
}

/// <summary>How the interop workload hands an entity to Lua (flyweights spike).</summary>
public enum InteropForm
{
    /// <summary>A new table copied from the entity on every call, as a <c>[LuaTable]</c> marshaler does.</summary>
    Copy,
    /// <summary>The entity itself, indexed live through <see cref="ILuaIndexable"/>, as a userdata view does.</summary>
    UserdataView,
    /// <summary>One Lua table per entity, made once and written by the host each frame, as a <c>[LuaTableView]</c> does.</summary>
    TableView,
}

/// <summary>A host entity; as a userdata view it answers <c>x</c>, <c>y</c> and <c>hp</c> through a string switch (D-016).</summary>
public sealed class Entity : ILuaIndexable
{
    public double X;
    public double Y;
    public double Hp;

    public Value Index(in Value key) => key.Ref switch
    {
        "x" => X,
        "y" => Y,
        "hp" => Hp,
        _ => default,
    };

    public void NewIndex(in Value key, in Value value)
    {
        switch (key.Ref)
        {
            case "x": X = value.Number; break;
            case "y": Y = value.Number; break;
            case "hp": Hp = value.Number; break;
            default: throw new LuaException("entity has no field " + key);
        }
    }
}

/// <summary>
/// The interop frame workload: each frame the host moves 200 entities and calls Lua's <c>score(p)</c> on each,
/// passing it in one of the <see cref="InteropForm"/>s. The script is <c>corpus/frames/interop.lua</c>.
/// </summary>
public sealed class InteropWorkload
{
    public const int Count = 200;

    private static readonly Value KeyX = "x";
    private static readonly Value KeyY = "y";
    private static readonly Value KeyHp = "hp";

    private readonly InteropForm _form;
    private readonly Entity[] _entities = new Entity[Count];
    private readonly LuaTable?[] _views = new LuaTable?[Count];
    private readonly LuaFunction _score;
    private readonly Value[] _arg = new Value[1];
    private readonly Value[] _result = new Value[1];
    private double _sum;

    public InteropWorkload(string source, EngineOptions options, InteropForm form)
    {
        _form = form;
        Engine = new LuaEngine(Variant.Resumable) { Options = options };
        Engine.Run(source);
        _score = (LuaFunction)Engine.Globals["score"].Ref!;
        for (var i = 0; i < Count; i++)
        {
            _entities[i] = new Entity { X = i, Y = i % 7, Hp = 100 - i % 30 };
            if (form == InteropForm.TableView) _views[i] = Engine.NewTable(0, 3);
        }
    }

    public LuaEngine Engine { get; }

    public void Frame(double dt)
    {
        for (var i = 0; i < Count; i++)
        {
            var ent = _entities[i];
            ent.X += dt;
            switch (_form)
            {
                case InteropForm.Copy:
                    var t = Engine.NewTable(0, 3);
                    t.Set(KeyX, ent.X);
                    t.Set(KeyY, ent.Y);
                    t.Set(KeyHp, ent.Hp);
                    _arg[0] = t;
                    break;
                case InteropForm.UserdataView:
                    _arg[0] = Value.FromObject(ent);
                    break;
                default:
                    var v = _views[i]!;
                    v.Set(KeyX, ent.X);
                    v.Set(KeyY, ent.Y);
                    v.Set(KeyHp, ent.Hp);
                    _arg[0] = v;
                    break;
            }

            Engine.Call(_score, _arg, _result);
            _sum += _result[0].Number;
        }
    }

    public double Checksum() => _sum;
}
