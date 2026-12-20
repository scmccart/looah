namespace Looah.Spikes.Values.Tests;

/// <summary>The accuracy gate every string representation must pass, plus behaviour checks.</summary>
public abstract class LuaStringTests<TStr>
    where TStr : ILuaStringRep<TStr>
{
    protected virtual bool IsAccurate => true;

    private static byte[] AllBytes()
    {
        var b = new byte[256];
        for (var i = 0; i < 256; i++) b[i] = (byte)i;
        return b;
    }

    private bool AllBytesRoundTrip()
    {
        var all = AllBytes();
        var s = TStr.FromBytes(all);
        if (TStr.Length(s) != 256) return false;
        for (var i = 0; i < 256; i++)
            if (TStr.ByteAt(s, i) != i) return false;
        return TStr.ToBytes(s).AsSpan().SequenceEqual(all);
    }

    [Fact]
    public void All_256_byte_values_round_trip()
    {
        Assert.Equal(IsAccurate, AllBytesRoundTrip());
    }

    [Fact]
    public void Length_counts_UTF8_bytes()
    {
        // "é" is two bytes in UTF-8; Lua's #"é" is 2.
        Assert.Equal(IsAccurate, TStr.Length(TStr.FromDotNet("é")) == 2);
    }

    [Fact]
    public void Embedded_NUL_is_preserved()
    {
        var s = TStr.FromBytes([(byte)'a', 0, (byte)'b']);
        Assert.Equal(3, TStr.Length(s));
        Assert.Equal(0, TStr.ByteAt(s, 1));
    }

    [Fact]
    public void DotNet_text_round_trips()
    {
        const string text = "héllo wörld ✓ 𝄞";
        Assert.Equal(text, TStr.ToDotNet(TStr.FromDotNet(text)));
    }

    [Fact]
    public void Concat_equality_and_hashing()
    {
        var ab = TStr.Concat(TStr.FromDotNet("ab"), TStr.FromDotNet("cd"));
        var abcd = TStr.FromDotNet("abcd");
        Assert.True(ab.Equals(abcd));
        Assert.Equal(ab.GetHashCode(), abcd.GetHashCode());
        Assert.False(ab.Equals(TStr.FromDotNet("abce")));
        var table = new Dictionary<TStr, int> { [abcd] = 7 };
        Assert.Equal(7, table[ab]);
    }

    [Fact]
    public void Workload_matches_reference_when_accurate()
    {
        if (!IsAccurate) return;
        Assert.Equal(StringOps<ByteString>.Workload(5_000, 9), StringOps<TStr>.Workload(5_000, 9));
    }
}

public sealed class Latin1StringTests : LuaStringTests<Latin1String>;

public sealed class Utf16StringTests : LuaStringTests<Utf16String>
{
    // Documents the failure: plain UTF-16 strings can't represent Lua strings.
    protected override bool IsAccurate => false;
}

public sealed class ByteStringTests : LuaStringTests<ByteString>;

public sealed class InternedStringTests : LuaStringTests<InternedString>
{
    [Fact]
    public void Equal_content_is_the_same_instance()
    {
        var a = InternedString.Concat(InternedString.FromDotNet("x"), InternedString.FromDotNet("y"));
        Assert.Same(a, InternedString.FromDotNet("xy"));
    }
}

public sealed class HybridStringTests : LuaStringTests<HybridString>;
