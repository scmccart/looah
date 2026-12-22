using Looah.Frontend.Ir;
using static Looah.Frontend.Ir.Instruction;

namespace Looah.Frontend.Tests;

/// <summary>Every opcode packs and unpacks at its operand limits, and values outside them are refused (design D3).</summary>
public class InstructionTests
{
    public static TheoryData<string> OpCodes => [.. Enum.GetNames<OpCode>()];

    [Theory, MemberData(nameof(OpCodes))]
    public void Round_trips_at_the_operand_limits(string name)
    {
        var op = Enum.Parse<OpCode>(name);
        switch (ModeOf(op))
        {
            case OpMode.Abc:
                foreach (var (a, b, c) in new[] { (0, 0, 0), (MaxA, MaxB, MaxC), (1, MaxB, 0), (MaxA, 0, MaxC) })
                {
                    var i = CreateAbc(op, a, b, c);
                    Assert.Equal((op, a, b, c), (GetOp(i), GetA(i), GetB(i), GetC(i)));
                }

                break;
            case OpMode.ABx:
                foreach (var (a, bx) in new[] { (0, 0), (MaxA, MaxBx), (7, 1) })
                {
                    var i = CreateABx(op, a, bx);
                    Assert.Equal((op, a, bx), (GetOp(i), GetA(i), GetBx(i)));
                }

                break;
            case OpMode.AsBx:
                foreach (var (a, sbx) in new[] { (0, 0), (MaxA, MaxSBx), (3, -MaxSBx), (0, -1) })
                {
                    var i = CreateAsBx(op, a, sbx);
                    Assert.Equal((op, a, sbx), (GetOp(i), GetA(i), GetSBx(i)));
                }

                break;
            default:
                throw new InvalidOperationException();
        }
    }

    [Theory, MemberData(nameof(OpCodes))]
    public void Refuses_operands_outside_the_limits(string name)
    {
        var op = Enum.Parse<OpCode>(name);
        switch (ModeOf(op))
        {
            case OpMode.Abc:
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, MaxA + 1, 0, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, 0, MaxB + 1, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, 0, 0, MaxC + 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, -1, 0, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateABx(op, 0, 0));
                break;
            case OpMode.ABx:
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateABx(op, 0, MaxBx + 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateABx(op, 0, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, 0, 0, 0));
                break;
            case OpMode.AsBx:
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAsBx(op, 0, -MaxSBx - 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAsBx(op, 0, MaxSBx + 2));
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateAbc(op, 0, 0, 0));
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    [Fact]
    public void Setters_keep_the_other_fields()
    {
        var i = CreateAbc(OpCode.Call, 3, 4, 5);
        Assert.Equal((OpCode.Call, 9, 4, 5), (GetOp(WithA(i, 9)), GetA(WithA(i, 9)), GetB(WithA(i, 9)), GetC(WithA(i, 9))));
        Assert.Equal((3, 0, 5), (GetA(WithB(i, 0)), GetB(WithB(i, 0)), GetC(WithB(i, 0))));
        Assert.Equal((3, 4, 1), (GetA(WithC(i, 1)), GetB(WithC(i, 1)), GetC(WithC(i, 1))));
        Assert.Equal(OpCode.TailCall, GetOp(WithOp(i, OpCode.TailCall)));
        var j = CreateAsBx(OpCode.ForLoop, 7, -1);
        Assert.Equal((7, 200), (GetA(WithSBx(j, 200)), GetSBx(WithSBx(j, 200))));
    }

    [Fact]
    public void RK_operands_name_registers_or_constants()
    {
        Assert.False(IsConstant(255));
        Assert.True(IsConstant(RKConstant(0)));
        Assert.Equal(MaxRKConstant, ConstantIndex(RKConstant(MaxRKConstant)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(8, 8)]
    [InlineData(15, 15)]
    [InlineData(16, 16)]
    [InlineData(17, 18)]
    [InlineData(100, 104)]
    [InlineData(1000, 1024)]
    public void Size_hints_round_up(int size, int decoded) =>
        Assert.Equal(decoded, FloatingByteToInt(IntToFloatingByte(size)));
}
