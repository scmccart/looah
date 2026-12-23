using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// <see cref="LuaCompiler.CompilePieces"/>: a source read in pieces gives what <see cref="LuaCompiler.Compile"/> gives for
/// it whole, however it is cut, and no piece is asked for after the first syntax error. How many pieces each error takes
/// is recorded from PUC-Rio in <c>tests/conformance/base/load-pieces.lua</c>.
/// </summary>
public class PieceTests
{
    private static readonly byte[][] Corpus =
        Directory.GetFiles(Fixtures.Path("Listings"), "*.lua")
            .Concat(Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua"))
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllBytes)
            .ToArray();

    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void However_a_source_is_cut_the_result_is_the_same(string build)
    {
        var frontEnd = FrontendBuilds.Get(build);
        var random = new Random(24);
        foreach (var source in Corpus)
        {
            var whole = frontEnd.Describe(source, "=cut");
            foreach (var longest in (int[])[1, 2, 40, 5000])
            {
                Assert.Equal(whole, frontEnd.DescribePieces(new Pieces(source, () => random.Next(1, longest + 1)).Next, "=cut"));
            }
        }
    }

    [Fact]
    public void Nothing_is_read_after_the_first_error()
    {
        var reads = 0;
        var result = LuaCompiler.CompilePieces(
            () => ++reads switch
            {
                1 => "x = 1\n"u8,
                2 => "x = = "u8,
                _ => throw new InvalidOperationException("read too far"),
            },
            "=stop");
        Assert.Equal("stop:2: unexpected symbol near '='", Assert.IsType<CompileResult.Rejected>(result).Error.Message);
    }

    [Theory]
    [InlineData]
    [InlineData("")]
    [InlineData("return 1")]
    [InlineData("return ", "1")]
    [InlineData("x = 'unfinished")]
    [InlineData("--")]
    [InlineData("\u00ef\u00bb\u00bf")]
    public void The_end_is_reported_once(params string[] pieces)
    {
        var read = 0;
        var ended = false;
        LuaCompiler.CompilePieces(
            () =>
            {
                Assert.False(ended, "read again after the end");
                ended = read == pieces.Length || pieces[read].Length == 0;
                return ended ? default : Encoding.Latin1.GetBytes(pieces[read++]);
            },
            "=end");
        Assert.True(ended);
    }

    [Fact]
    public void A_reader_may_reuse_its_buffer()
    {
        var source = Encoding.ASCII.GetBytes("local first = 12345 return first, 'a string', 0x10");
        var buffer = new byte[3];
        var at = 0;
        var result = LuaCompiler.CompilePieces(
            () =>
            {
                buffer.AsSpan().Fill((byte)'?');
                var n = Math.Min(buffer.Length, source.Length - at);
                source.AsSpan(at, n).CopyTo(buffer);
                at += n;
                return buffer.AsSpan(0, n);
            },
            "=reuse");
        Assert.Equal(
            FrontendBuilds.Direct.Describe(source, "=reuse"),
            Ir.ProtoListing.Format(Assert.IsType<CompileResult.Compiled>(result).Main));
    }

    [Fact]
    public void What_the_reader_throws_passes_through()
    {
        var thrown = new InvalidOperationException("from the reader");
        var reads = 0;
        Assert.Same(thrown, Assert.Throws<InvalidOperationException>(
            () => LuaCompiler.CompilePieces(() => ++reads == 1 ? "x = {{("u8 : throw thrown, "=throw")));
    }

    /// <summary>Gives a source in pieces of the lengths asked for; the first holds any byte-order mark whole.</summary>
    private sealed class Pieces(byte[] source, Func<int> length)
    {
        private int _at;

        public ReadOnlySpan<byte> Next()
        {
            var start = _at;
            var least = start == 0 && source.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 1;
            _at = Math.Min(source.Length, start + Math.Max(least, length()));
            return source.AsSpan(start, _at - start);
        }
    }
}
