using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>The bound on what compiling a chunk may take (D-080).</summary>
public sealed class CompileMeterTests
{
    private static CompileResult Compile(string source, CompileMeter meter) => LuaCompiler.Compile(Encoding.UTF8.GetBytes(source), "=x", meter);

    [Theory]
    [InlineData("return 1", 3, 0)]                            // with the end of the source
    [InlineData("x = 1", 4, 3)]
    [InlineData("return 'abcdef'", 3, 6)]
    public void Tokens_names_and_strings_are_counted(string source, int tokens, int bytes)
    {
        var meter = new CompileMeter();
        Assert.IsType<CompileResult.Compiled>(Compile(source, meter));
        Assert.InRange(meter.Held, (tokens * CompileMeter.TokenWeight) + bytes, (tokens * CompileMeter.TokenWeight) + bytes + 1024);
    }

    // The buffer a long string is gathered in doubles as it grows, and its last copy is the constant.
    [Fact]
    public void A_long_strings_buffer_is_counted()
    {
        var meter = new CompileMeter();
        Assert.IsType<CompileResult.Compiled>(Compile("return '" + new string('x', 100_000) + "'", meter));
        Assert.InRange(meter.Held, 200_000, 700_000);
    }

    [Theory]
    [InlineData("x = 1 ")]
    [InlineData("f{} ")]
    [InlineData("--[[ comment ]] x = 'a string' ")]
    public void Past_the_limit_a_source_is_rejected(string unit)
    {
        var source = string.Concat(Enumerable.Repeat(unit, 1000));
        var needed = new CompileMeter();
        Assert.IsType<CompileResult.Compiled>(Compile(source, needed));
        Assert.IsType<CompileResult.Compiled>(Compile(source, new CompileMeter { Limit = needed.Held }));
        var rejected = Assert.IsType<CompileResult.Rejected>(Compile(source, new CompileMeter { Limit = needed.Held - 1 }));
        Assert.Equal("not enough memory", rejected.Error.Message);
        Assert.IsType<CompileResult.Rejected>(Compile("", new CompileMeter { Limit = 0 }));
    }

    [Fact]
    public void Pieces_with_no_tokens_are_counted()
    {
        var meter = new CompileMeter { Limit = 1 << 20 };
        var spaces = Encoding.UTF8.GetBytes(new string(' ', 4096));
        long read = 0;
        var result = LuaCompiler.CompilePieces(
            () =>
            {
                read += spaces.Length;
                return spaces;
            },
            "=x",
            meter);
        Assert.Equal("not enough memory", Assert.IsType<CompileResult.Rejected>(result).Error.Message);
        Assert.InRange(read, 1 << 18, 1 << 20);
    }
}
