namespace Looah.Frontend.Ir;

/// <summary>
/// A compiled function: its code, constants, child functions, upvalue descriptors and debug information (design D3, D4).
/// Immutable once the compiler returns it (pure-core R3).
/// </summary>
internal sealed class Proto
{
    private readonly uint[] _code;
    private readonly int[] _lines;
    private readonly LuaConstant[] _constants;
    private readonly Proto[] _protos;
    private readonly UpvalueDesc[] _upvalues;
    private readonly LocalVarInfo[] _locals;

    internal Proto(
        string source,
        bool isMain,
        int lineDefined,
        int lastLineDefined,
        int numParams,
        VarargKind varargs,
        int maxStackSize,
        uint[] code,
        int[] lines,
        LuaConstant[] constants,
        Proto[] protos,
        UpvalueDesc[] upvalues,
        LocalVarInfo[] locals)
    {
        Source = source;
        IsMain = isMain;
        LineDefined = lineDefined;
        LastLineDefined = lastLineDefined;
        NumParams = numParams;
        Varargs = varargs;
        MaxStackSize = maxStackSize;
        _code = code;
        _lines = lines;
        _constants = constants;
        _protos = protos;
        _upvalues = upvalues;
        _locals = locals;
    }

    /// <summary>
    /// The chunk name the source was compiled with, as given (<c>=name</c>, <c>@file</c> or source text), or the name of the
    /// last line directive before the function's end. The caller of the compiler knows the name it gave.
    /// </summary>
    public string Source { get; }

    /// <summary>Whether this is a main chunk. A line directive can define any function on line 0, so the line doesn't tell.</summary>
    public bool IsMain { get; }

    /// <summary>The line of the function's definition; 0 for a main chunk. After line directives, its smallest line.</summary>
    public int LineDefined { get; }

    /// <summary>The line of the function's <c>end</c>; 0 for a main chunk. After line directives, its largest line.</summary>
    public int LastLineDefined { get; }

    /// <summary>The number of fixed parameters, which arrive in registers 0 to <c>NumParams - 1</c>.</summary>
    public int NumParams { get; }

    /// <summary>Whether the function takes extra arguments, and whether it has Lua 5.1's compatibility <c>arg</c> local.</summary>
    public VarargKind Varargs { get; }

    /// <summary>The number of registers the function needs, at most 250. Every register an instruction names is below it.</summary>
    public int MaxStackSize { get; }

    /// <summary>The instructions (see <see cref="Instruction"/>).</summary>
    public ReadOnlySpan<uint> Code => _code;

    /// <summary>The source line of each instruction, the same length as <see cref="Code"/>.</summary>
    public ReadOnlySpan<int> Lines => _lines;

    /// <summary>The constants that <c>K</c> operands index.</summary>
    public ReadOnlySpan<LuaConstant> Constants => _constants;

    /// <summary>The functions defined inside this one, which <see cref="OpCode.Closure"/> indexes.</summary>
    public ReadOnlySpan<Proto> Protos => _protos;

    /// <summary>Where each upvalue of a closure of this function comes from, and its name.</summary>
    public ReadOnlySpan<UpvalueDesc> Upvalues => _upvalues;

    /// <summary>The local variables in declaration order, with the instruction range in which each is active.</summary>
    public ReadOnlySpan<LocalVarInfo> Locals => _locals;
}

/// <summary>Whether a function takes variable arguments.</summary>
internal enum VarargKind : byte
{
    /// <summary>Only fixed parameters.</summary>
    None,

    /// <summary>Takes <c>...</c>; a main chunk, or a function that uses <c>...</c>.</summary>
    Vararg,

    /// <summary>
    /// Takes <c>...</c> and, as PUC-Rio 5.1.5 builds it (LUA_COMPAT_VARARG), has a local <c>arg</c> in register
    /// <see cref="Proto.NumParams"/> that holds a table of the extra arguments with their count in field <c>n</c>.
    /// The function's body doesn't use <c>...</c>.
    /// </summary>
    VarargWithArgTable,

    /// <summary>
    /// Takes <c>...</c> and its body uses it, so the local <c>arg</c> in register <see cref="Proto.NumParams"/> exists
    /// but starts as nil.
    /// </summary>
    VarargWithNilArg,
}

/// <summary>Where a closure's upvalue comes from when <see cref="OpCode.Closure"/> creates it.</summary>
/// <param name="InStack">True: register <paramref name="Index"/> of the enclosing frame; false: upvalue <paramref name="Index"/> of the enclosing closure.</param>
/// <param name="Index">The register or upvalue.</param>
/// <param name="Name">The variable's name, for messages.</param>
internal readonly record struct UpvalueDesc(bool InStack, int Index, string Name);

/// <summary>A local variable and the instructions in which it is active.</summary>
/// <param name="Name">The name; internal variables have names in parentheses, such as <c>(for index)</c>.</param>
/// <param name="StartPc">The first instruction at which it is active.</param>
/// <param name="EndPc">The first instruction at which it is no longer active.</param>
internal readonly record struct LocalVarInfo(string Name, int StartPc, int EndPc);
