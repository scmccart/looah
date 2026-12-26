using Looah.Frontend.Ir;
using static Looah.Frontend.Ir.Instruction;

namespace Looah.Frontend.Tests;

/// <summary>The IR verifier rejects a prototype that breaks each invariant, and accepts what the compiler produces.</summary>
public class VerifierTests
{
    private static readonly uint Ret = CreateAbc(OpCode.Return, 0, 1, 0);

    private static Proto Make(
        uint[] code,
        LuaConstant[]? constants = null,
        int stack = 2,
        Proto[]? protos = null,
        UpvalueDesc[]? upvalues = null,
        VarargKind varargs = VarargKind.Vararg,
        LocalVarInfo[]? locals = null,
        int[]? lines = null) =>
        new("=t", true, 0, 0, 0, varargs, stack, code, lines ?? new int[code.Length], constants ?? [], protos ?? [], upvalues ?? [], locals ?? []);

    public static TheoryData<string> Cases => [.. BadPrototypes.Keys];

    private static readonly Dictionary<string, Func<Proto>> BadPrototypes = new()
    {
        ["register outside the frame"] = () => Make([CreateAbc(OpCode.Move, 5, 0, 0), Ret]),
        ["constant outside the constants"] = () => Make([CreateABx(OpCode.LoadK, 0, 3), Ret]),
        ["RK constant outside the constants"] = () => Make([CreateAbc(OpCode.Add, 0, RKConstant(1), 0), Ret]),
        ["jump outside the code"] = () => Make([CreateAsBx(OpCode.Jmp, 0, 10), Ret]),
        ["jump before the code"] = () => Make([CreateAsBx(OpCode.Jmp, 0, -2), Ret]),
        ["test not followed by a jump"] = () => Make([CreateAbc(OpCode.Eq, 0, 0, 1), Ret]),
        ["open results not consumed"] = () => Make([CreateAbc(OpCode.Call, 0, 1, 0), Ret]),
        ["open results not produced"] = () => Make([CreateAbc(OpCode.Return, 0, 0, 0)]),
        ["upvalue outside the upvalues"] = () => Make([CreateAbc(OpCode.GetUpval, 0, 3, 0), Ret]),
        ["prototype outside the children"] = () => Make([CreateABx(OpCode.Closure, 0, 1), Ret]),
        ["global name not a string"] = () => Make([CreateABx(OpCode.GetGlobal, 0, 0), Ret], [new LuaConstant.Number(1)]),
        ["vararg in a fixed function"] = () => Make([CreateAbc(OpCode.VarArg, 0, 2, 0), Ret], varargs: VarargKind.None),
        ["no final return"] = () => Make([CreateAbc(OpCode.Move, 0, 1, 0)]),
        ["lines missing"] = () => Make([Ret], lines: []),
        ["LOADNIL range reversed"] = () => Make([CreateAbc(OpCode.LoadNil, 1, 0, 0), Ret]),
        ["CONCAT range empty"] = () => Make([CreateAbc(OpCode.Concat, 0, 1, 1), Ret]),
        ["local range outside the code"] = () => Make([Ret], locals: [new LocalVarInfo("x", 0, 5)]),
        ["call results outside the frame"] = () => Make([CreateAbc(OpCode.Call, 0, 1, 5), Ret]),
        ["for loop registers outside the frame"] = () => Make([CreateAsBx(OpCode.ForPrep, 0, 0), Ret], stack: 3),
        ["frame larger than allowed"] = () => Make([Ret], stack: 251),
        ["upvalue from a missing register"] = () =>
            Make([CreateABx(OpCode.Closure, 0, 0), Ret], protos: [Make([Ret], upvalues: [new UpvalueDesc(true, 7, "u")])]),
        ["upvalue from a missing upvalue"] = () =>
            Make([CreateABx(OpCode.Closure, 0, 0), Ret], protos: [Make([Ret], upvalues: [new UpvalueDesc(false, 0, "u")])]),
        ["main chunk with an upvalue"] = () => Make([Ret], upvalues: [new UpvalueDesc(true, 0, "u")]),
        ["SETLIST data word at the end"] = () => Make([Ret, CreateAbc(OpCode.SetList, 0, 1, 0)]),
    };

    [Theory, MemberData(nameof(Cases))]
    public void Rejects(string invariant) => Assert.NotEmpty(IrVerifier.Verify(BadPrototypes[invariant]()));

    [Theory]
    [InlineData(nameof(OpCode.BAnd))]
    [InlineData(nameof(OpCode.BOr))]
    [InlineData(nameof(OpCode.BXor))]
    [InlineData(nameof(OpCode.Shl))]
    [InlineData(nameof(OpCode.Shr))]
    [InlineData(nameof(OpCode.Sar))]
    [InlineData(nameof(OpCode.BNot))]
    public void Checks_the_operands_of_bit_operators(string name)
    {
        var op = Enum.Parse<OpCode>(name);
        LuaConstant[] constants = [new LuaConstant.Number(1)];
        Assert.Empty(IrVerifier.Verify(Make([CreateAbc(op, 0, 1, 0), Ret], constants)));
        Assert.NotEmpty(IrVerifier.Verify(Make([CreateAbc(op, 2, 0, 0), Ret], constants)));
        Assert.NotEmpty(IrVerifier.Verify(Make([CreateAbc(op, 0, 2, 0), Ret], constants)));
        if (op == OpCode.BNot)
        {
            Assert.NotEmpty(IrVerifier.Verify(Make([CreateAbc(op, 0, RKConstant(0), 0), Ret], constants)));   // R(B) only
            return;
        }

        Assert.Empty(IrVerifier.Verify(Make([CreateAbc(op, 0, RKConstant(0), RKConstant(0)), Ret], constants)));
        Assert.NotEmpty(IrVerifier.Verify(Make([CreateAbc(op, 0, 0, 2), Ret], constants)));
        Assert.NotEmpty(IrVerifier.Verify(Make([CreateAbc(op, 0, 0, RKConstant(1)), Ret], constants)));
    }

    [Fact]
    public void Accepts_a_minimal_function() => Assert.Empty(IrVerifier.Verify(Make([Ret])));

    [Theory, MemberData(nameof(ListingTests.Scripts), MemberType = typeof(ListingTests))]
    public void Accepts_every_listing_script(string script, string build)
    {
        _ = build;
        var source = File.ReadAllBytes(Path.Combine(Fixtures.Path("Listings"), script));
        var compiled = Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile(source, "@" + script));
        IrVerifier.AssertValid(compiled.Main);
    }
}
