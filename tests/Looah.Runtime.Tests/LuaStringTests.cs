using System.Text;

namespace Looah.Runtime.Tests;

/// <summary>The lua-strings spec, except collection, with sharing on and off: sharing must never change a result.</summary>
public class LuaStringTests
{
    public static TheoryData<bool> Caches => [true, false];

    private static StringCache Cache(bool enabled) => enabled ? new StringCache() : StringCache.Disabled();

    [Theory, MemberData(nameof(Caches))]
    public void Length_is_in_bytes(bool shared)
    {
        var cache = Cache(shared);
        Assert.Equal(2, cache.Get("é").Length);
        Assert.Equal(3, cache.Get("a\0b"u8).Length);
        Assert.Equal(0, cache.Get(""u8).Length);
    }

    [Theory, MemberData(nameof(Caches))]
    public void Strings_from_different_sources_are_equal_and_find_the_same_entry(bool shared)
    {
        var cache = Cache(shared);
        var constant = cache.Pin("key1"u8, owner: new object());
        var concatenated = cache.Concat(cache.Get("ke"), cache.Get("y1"));
        var host = cache.Get("key1");
        var plain = LuaString.FromString("key1");

        var entries = new Dictionary<LuaValue, int> { [constant] = 1 };
        foreach (var s in new[] { concatenated, host, plain })
        {
            Assert.True(constant.Equals(s));
            Assert.True(constant == s);
            Assert.True((LuaValue)constant == s);
            Assert.Equal(constant.GetHashCode(), s.GetHashCode());
            Assert.Equal(1, entries[s]);
        }
    }

    [Theory, MemberData(nameof(Caches))]
    public void Long_strings_compare_by_content(bool shared)
    {
        var cache = Cache(shared);
        var text = new string('x', 100) + "y";
        var a = cache.Get(text);
        var b = cache.Concat(cache.Get(new string('x', 100)), cache.Get("y"));
        Assert.NotSame(a, b);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, cache.Get(new string('x', 101)));
    }

    [Theory, MemberData(nameof(Caches))]
    public void Strings_order_by_unsigned_bytes(bool shared)
    {
        var cache = Cache(shared);
        LuaString[] expected = [cache.Get("a"u8), cache.Get("a\0"u8), cache.Get("b"u8), cache.Get([0xFF])];
        var sorted = expected.Reverse().ToArray();
        Array.Sort(sorted);
        Assert.Equal(expected.Select(s => s.ToArray()), sorted.Select(s => s.ToArray()));
        Assert.True(cache.Get("abc").CompareTo(cache.Get("abd")) < 0);
        Assert.Equal(0, cache.Get("abc").CompareTo(LuaString.FromString("abc")));
    }

    [Theory, MemberData(nameof(Caches))]
    public void Dotnet_strings_round_trip_as_UTF8(bool shared)
    {
        var cache = Cache(shared);
        const string Text = "a\U0001F600b\u00e9\u4e2d\0z";
        var s = cache.Get(Text);
        Assert.Equal(Encoding.UTF8.GetBytes(Text), s.ToArray());
        Assert.Equal(Text, s.ToString());
        Assert.Equal(Text, LuaString.FromString(Text).ToString());
    }

    [Theory, MemberData(nameof(Caches))]
    public void Invalid_UTF8_reads_as_replacement_characters_and_the_bytes_survive(bool shared)
    {
        var cache = Cache(shared);
        var s = cache.Get([0x61, 0xFF, 0x62]);
        Assert.Equal("a\uFFFDb", s.ToString());
        Assert.Equal(0xFF, s[1]);
        Assert.Equal(new byte[] { 0x61, 0xFF, 0x62 }, s.AsSpan().ToArray());
    }

    [Fact]
    public void A_lone_surrogate_becomes_a_replacement_character() =>
        Assert.Equal("\uFFFD", LuaString.FromString("\uD800").ToString());

    [Theory, MemberData(nameof(Caches))]
    public void Doubling_past_the_limit_raises_a_catchable_error_and_the_cache_stays_usable(bool shared)
    {
        var cache = shared ? new StringCache(maxLength: 1 << 20) : new StringCache(recentSize: 0, maxLength: 1 << 20);
        var s = cache.Get("x");
        var error = Assert.Throws<LuaException>(Double);
        Assert.Equal("string length overflow", error.Message);
        Assert.Equal("string length overflow", error.Value.AsString().ToString());
        Assert.Equal(1 << 20, s.Length);
        Assert.Equal("ok", cache.Concat(cache.Get("o"), cache.Get("k")).ToString());
        Assert.Throws<LuaException>(() => cache.Get(new byte[(1 << 20) + 1]));

        void Double()
        {
            while (true)
            {
                s = cache.Concat(s, s);
            }
        }
    }

    [Fact]
    public void A_limit_below_the_short_length_still_applies()
    {
        var cache = new StringCache(maxLength: 3);
        Assert.Equal(3, cache.Get("abc"u8).Length);
        Assert.Throws<LuaException>(() => cache.Get("abcd"u8));
        Assert.Throws<LuaException>(() => cache.Pin("abcd"u8, null));
        Assert.Throws<LuaException>(() => cache.Get("abcd"));
    }

    // Recorded once; a change means table traversal order changes between versions, and must be deliberate. Recorded again
    // for the hash's last multiply (D-082).
    [Theory]
    [InlineData("", -1364593587)]
    [InlineData("a", 933693231)]
    [InlineData("print", -1884586596)]
    [InlineData("abcdefgh", 1023008298)]
    [InlineData("the quick brown fox jumps over the lazy dog", 2013414085)]
    public void Hashes_are_the_same_in_every_process(string text, int expected) =>
        Assert.Equal(expected, LuaString.FromString(text).GetHashCode());

    // The hash as defined, a byte at a time: the product reads the last bytes with overlapping loads (D-083), which
    // differ by length and must give the same word.
    [Fact]
    public void Hashes_match_the_definition_at_every_length()
    {
        var bytes = new byte[41];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(0xF1 - (i * 37));
        }

        for (var length = 0; length <= bytes.Length; length++)
        {
            var part = bytes.AsSpan(0, length);
            Assert.Equal((length, Defined(part)), (length, LuaString.Hash(part)));
        }

        static int Defined(ReadOnlySpan<byte> bytes)
        {
            var h = 0x243F_6A88_85A3_08D3UL ^ ((ulong)bytes.Length * LuaString.Multiplier);
            for (var at = 0; at < bytes.Length; at += 8)
            {
                var word = 0UL;
                for (var i = at; i < Math.Min(at + 8, bytes.Length); i++)
                {
                    word |= (ulong)bytes[i] << (8 * (i - at));
                }

                h = (h ^ word) * LuaString.Multiplier;
                h ^= h >> 29;
            }

            h ^= h >> 31;
            var result = (int)((ulong)((uint)h ^ (uint)(h >> 32)) * LuaString.Multiplier >> 32);
            return result == 0 ? 1 : result;
        }
    }

    [Fact]
    public void Hashing_covers_every_byte()
    {
        var a = new byte[200];
        var b = new byte[200];
        b[199] = 1;
        Assert.NotEqual(LuaString.Create(a).GetHashCode(), LuaString.Create(b).GetHashCode());
        b[199] = 0;
        b[100] = 1;
        Assert.NotEqual(LuaString.Create(a).GetHashCode(), LuaString.Create(b).GetHashCode());
    }
}
