using System.Text;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Lexing;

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
    public void The_first_piece_is_counted_before_it_is_copied()
    {
        var piece = Encoding.UTF8.GetBytes(new string(' ', 100_000));
        var meter = new CompileMeter();
        Assert.IsType<CompileResult.Compiled>(LuaCompiler.CompilePieces(Once(piece), "=x", meter));
        Assert.InRange(meter.Held, piece.Length, piece.Length + 1024);

        var read = 0;
        var result = LuaCompiler.CompilePieces(
            () =>
            {
                read++;
                return piece;
            },
            "=x",
            new CompileMeter { Limit = piece.Length - 1 });
        Assert.Equal("not enough memory", Assert.IsType<CompileResult.Rejected>(result).Error.Message);
        Assert.Equal(1, read);
    }

    private static SourceReader Once(byte[] piece)
    {
        var read = false;
        return () =>
        {
            var given = read ? default : (ReadOnlySpan<byte>)piece;
            read = true;
            return given;
        };
    }

    // The message quotes the token whole, as PUC-Rio's does, and is built in several copies.
    [Theory]
    [InlineData("x = 1 'NAME'")]
    [InlineData("x = 1 y NAME")]
    [InlineData("x = 'NAME\n")]
    [InlineData("x = 1NAME")]
    [InlineData("goto NAME")]
    public void A_message_that_quotes_a_long_token_is_counted(string source)
    {
        const int Length = 100_000;
        source = source.Replace("NAME", new string('x', Length), StringComparison.Ordinal);
        var meter = new CompileMeter();
        var bytes = Encoding.UTF8.GetBytes(source);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile(bytes, "=x", meter));
        var message = rejected.Error.Message;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Contains(new string('x', Length), message, StringComparison.Ordinal);
        Assert.InRange(allocated, Length, meter.Held + 65_536);

        meter = new CompileMeter { Limit = meter.Held - 1 };
        rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile(bytes, "=x", meter));
        Assert.Equal("not enough memory", rejected.Error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("@")]
    public void Shortening_a_long_chunk_name_copies_little_of_it(string prefix)
    {
        var name = prefix + new string('x', 1_000_000);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var id = LuaDiagnostic.ChunkId(name, 60);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8192);
        Assert.InRange(id.Length, 50, 60);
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
