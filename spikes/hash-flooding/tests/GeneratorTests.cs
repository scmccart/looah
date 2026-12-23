extern alias baseline;
using System.Text;
using Base = baseline::Looah.Harness;

namespace HashFlooding.Tests;

public class GeneratorTests
{
    [Fact]
    public void Known_seed_keys_are_distinct_and_share_the_products_hash()
    {
        var keys = CollidingKeys.KnownSeed(10_000, 12345);
        Assert.Equal(10_000, keys.Select(Convert.ToHexString).Distinct().Count());
        Assert.All(keys, k => Assert.Equal(12345, Base.HashOf(k)));
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(0x243F_6A88_85A3_08D3UL)]
    [InlineData(0xDEAD_BEEF_0BAD_F00DUL)]
    public void Any_seed_keys_share_a_hash_under_every_seed(ulong seed)
    {
        var keys = CollidingKeys.AnySeed(10);
        Assert.Equal(1024, keys.Select(Convert.ToHexString).Distinct().Count());
        Assert.Single(keys.Select(k => CollidingKeys.Hash(k, seed)).Distinct());
        Assert.Single(keys.Select(k => Base.HashOf(k)).Distinct());
    }

    [Fact]
    public void Numbers_share_the_products_hash()
    {
        Assert.Single(CollidingKeys.Doubles(10_000).Select(d => Base.HashOf(d)).Distinct());
        Assert.Single(CollidingKeys.Integers(10_000).Select(d => Base.HashOf(d)).Distinct());
        Assert.Equal(10_000, CollidingKeys.Integers(10_000).Distinct().Count(d => d == Math.Floor(d)));
    }

    [Fact]
    public void Names_share_FNV()
    {
        static uint Fnv(string s) => Encoding.ASCII.GetBytes(s).Aggregate(2166136261u, (h, b) => (h ^ b) * 16777619u);
        var names = CollidingKeys.Names(5000);
        Assert.Equal(5000, names.Distinct().Count());
        Assert.Single(names.Select(Fnv).Distinct());
    }

    // SipHash-2-4's published vectors, for the key 00..0f and the messages (empty) and 00..0e.
    [Fact]
    public void SipHash_matches_its_vectors()
    {
        var sip = new SipHash(0x0706050403020100, 0x0f0e0d0c0b0a0908, 2, 4);
        Assert.Equal(0x726fdb47dd0e0e31UL, sip.Hash([]));
        Assert.Equal(0xa129ca6149be45e5UL, sip.Hash([.. Enumerable.Range(0, 15).Select(i => (byte)i)]));
    }

    [Theory]
    [InlineData(Fallback.Tree)]
    [InlineData(Fallback.InsertionOrder)]
    [InlineData(Fallback.ReseedSip)]
    public void Every_fallback_finds_its_keys(Fallback fallback)
    {
        var t = new CandidateTable(fallback);
        var keys = Studies.Keys([.. CollidingKeys.AnySeed(11), .. Studies.Random(3000)], b => CollidingKeys.Hash(b));
        for (var i = 0; i < keys.Length; i++)
        {
            t.Set(keys[i], i);
        }

        Assert.True(t.HasFallen);
        Assert.All(keys, k => Assert.Equal(Array.IndexOf(keys, k), t.Get(k)));
        Assert.Equal(double.NaN, t.Get(new Key([1, 2, 3], 7)));
    }
}
