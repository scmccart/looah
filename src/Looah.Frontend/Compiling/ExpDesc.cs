namespace Looah.Frontend.Compiling;

/// <summary>Where the value of an expression being compiled is, or how to get it.</summary>
internal enum ExpKind : byte
{
    /// <summary>No value: an empty expression list.</summary>
    Void,

    /// <summary><c>nil</c>.</summary>
    Nil,

    /// <summary><c>true</c>.</summary>
    True,

    /// <summary><c>false</c>.</summary>
    False,

    /// <summary>Constant <see cref="ExpDesc.Info"/>.</summary>
    Constant,

    /// <summary>A number, <see cref="ExpDesc.Number"/>, not yet a constant.</summary>
    Number,

    /// <summary>Local in register <see cref="ExpDesc.Info"/>.</summary>
    Local,

    /// <summary>Upvalue <see cref="ExpDesc.Info"/>.</summary>
    Upvalue,

    /// <summary>A global named by constant <see cref="ExpDesc.Info"/>.</summary>
    Global,

    /// <summary>Table in register <see cref="ExpDesc.Info"/>, key in RK operand <see cref="ExpDesc.Aux"/>.</summary>
    Indexed,

    /// <summary>A comparison; <see cref="ExpDesc.Info"/> is its jump.</summary>
    Jump,

    /// <summary>The instruction at <see cref="ExpDesc.Info"/> computes the value into whatever register its A is set to.</summary>
    Relocatable,

    /// <summary>The value is in register <see cref="ExpDesc.Info"/>.</summary>
    NonRelocatable,

    /// <summary>The call at <see cref="ExpDesc.Info"/>; its result count is still open.</summary>
    Call,

    /// <summary>
    /// The call at <see cref="ExpDesc.Info"/> that ends a chain with <c>?.</c>, and in <see cref="ExpDesc.Aux"/> the jumps
    /// that skip it, taken with nil in the register of its first result. It gives several values only where
    /// a number of them is wanted (add-luajit-3-syntax D4), so it has no <see cref="ExpDesc.HasMultipleResults"/>.
    /// </summary>
    SafeCall,

    /// <summary>The <see cref="Ir.OpCode.VarArg"/> at <see cref="ExpDesc.Info"/>; its count is still open.</summary>
    Vararg,
}

/// <summary>An expression being compiled, with the jumps to take when it is true and when it is false.</summary>
internal struct ExpDesc
{
    public const int NoJump = -1;

    public ExpKind Kind;
    public int Info;
    public int Aux;
    public double Number;

    /// <summary>Jumps to patch to "exit when true".</summary>
    public int True;

    /// <summary>Jumps to patch to "exit when false".</summary>
    public int False;

    public ExpDesc(ExpKind kind, int info)
    {
        Kind = kind;
        Info = info;
        Aux = 0;
        Number = 0;
        True = NoJump;
        False = NoJump;
    }

    public static ExpDesc Of(ExpKind kind, int info = 0) => new(kind, info);

    public static ExpDesc OfNumber(double value) => new(ExpKind.Number, 0) { Number = value };

    public readonly bool HasJumps => True != False;

    public readonly bool HasMultipleResults => Kind is ExpKind.Call or ExpKind.Vararg;

    public readonly bool IsNumeral => Kind == ExpKind.Number && True == NoJump && False == NoJump;
}
