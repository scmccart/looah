namespace Looah.Runtime.Tests;

/// <summary>
/// The engine's generator belongs to the engine, depends only on its seed, and saves and restores
/// (add-table-and-math-libraries D5, D7). Its sequence against LuaJIT's is <c>RandomSequenceTests</c>, in StdLib.
/// </summary>
public sealed class RandomTests
{
    private static double[] Draw(LuaRandom random, int count)
    {
        var values = new double[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = random.NextDouble();
        }

        return values;
    }

    [Fact]
    public void Two_engines_with_one_seed_agree()
    {
        var a = new LuaEngine(new LuaEngineOptions { RandomSeed = 42 });
        var b = new LuaEngine(new LuaEngineOptions { RandomSeed = 42 });
        Assert.Equal(Draw(a.Random, 100), Draw(b.Random, 100));
        Assert.NotEqual(Draw(new LuaEngine(new LuaEngineOptions { RandomSeed = 43 }).Random, 100), Draw(new LuaEngine(new LuaEngineOptions { RandomSeed = 42 }).Random, 100));
    }

    [Fact]
    public void Draws_in_one_engine_do_not_move_another()
    {
        var alone = Draw(new LuaEngine().Random, 20);
        var a = new LuaEngine();
        var b = new LuaEngine();
        var interleaved = new double[20];
        for (var i = 0; i < 20; i++)
        {
            interleaved[i] = a.Random.NextDouble();
            b.Random.NextDouble();
            b.Random.Seed(i);
        }

        Assert.Equal(alone, interleaved);
    }

    [Fact]
    public void Default_seed_is_zero_and_repeats()
    {
        Assert.Equal(Draw(new LuaRandom(0), 50), Draw(new LuaEngine().Random, 50));
        Assert.Equal(Draw(new LuaEngine().Random, 50), Draw(new LuaEngine().Random, 50));
    }

    [Fact]
    public void Reseeding_restarts_the_sequence()
    {
        var random = new LuaRandom();
        random.Seed(7);
        var first = Draw(random, 10);
        random.Seed(7);
        Assert.Equal(first, Draw(random, 10));
    }

    [Fact]
    public void Values_are_in_the_unit_interval()
    {
        var random = new LuaRandom(-1.5);
        for (var i = 0; i < 100_000; i++)
        {
            var d = random.NextDouble();
            Assert.InRange(d, 0.0, 1.0);
            Assert.NotEqual(1.0, d);
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-0.0)]
    [InlineData(double.Epsilon)]
    public void Any_double_is_a_seed(double seed)
    {
        var a = new LuaRandom(seed);
        var b = new LuaRandom(seed);
        var values = Draw(a, 100);
        Assert.Equal(values, Draw(b, 100));
        Assert.Contains(values, v => v != values[0]);
    }

    // 0/0 is 0xFFF8... on x86-64 and 0x7FF8... on ARM64; every NaN seeds as x86-64's, so the sequence is the same.
    [Fact]
    public void Every_nan_seeds_alike()
    {
        var x64 = new LuaRandom(BitConverter.UInt64BitsToDouble(0xFFF8_0000_0000_0000));
        var arm = new LuaRandom(BitConverter.UInt64BitsToDouble(0x7FF8_0000_0000_0000));
        var payload = new LuaRandom(BitConverter.UInt64BitsToDouble(0x7FF0_0000_0000_0001));
        var expected = Draw(x64, 100);
        Assert.Equal(expected, Draw(arm, 100));
        Assert.Equal(expected, Draw(payload, 100));
    }

    [Fact]
    public void Save_and_restore_repeat_a_sequence()
    {
        var engine = new LuaEngine(new LuaEngineOptions { RandomSeed = 3 });
        Draw(engine.Random, 5);
        Span<byte> state = stackalloc byte[LuaRandom.StateSize];
        engine.Random.SaveState(state);
        var first = Draw(engine.Random, 10);
        engine.Random.RestoreState(state);
        Assert.Equal(first, Draw(engine.Random, 10));

        // A state moves between engines, as a saved game does.
        var other = new LuaEngine();
        other.Random.RestoreState(state);
        Assert.Equal(first, Draw(other.Random, 10));
    }

    [Fact]
    public void State_layout_is_fixed()
    {
        Assert.Equal(32, LuaRandom.StateSize);
        var state = new byte[LuaRandom.StateSize];
        new LuaRandom(0).SaveState(state);

        // Little-endian on every platform, so a save from one machine restores on another.
        var copy = new LuaRandom(1);
        copy.RestoreState(state);
        Assert.Equal(Draw(new LuaRandom(0), 10), Draw(copy, 10));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Wrong_state_length_throws(int length)
    {
        var random = new LuaRandom();
        Assert.Throws<ArgumentException>(() => random.SaveState(new byte[length]));
        Assert.Throws<ArgumentException>(() => random.RestoreState(new byte[length]));
    }

    [Fact]
    public void Impossible_state_throws_and_changes_nothing()
    {
        var random = new LuaRandom(5);
        var expected = Draw(new LuaRandom(5), 10);
        Assert.Throws<ArgumentException>(() => random.RestoreState(new byte[LuaRandom.StateSize]));
        Assert.Equal(expected, Draw(random, 10));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Non_finite_option_seed_throws(double seed) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaEngine(new LuaEngineOptions { RandomSeed = seed }));

    [Fact]
    public void Drawing_allocates_nothing()
    {
        var random = new LuaRandom(1);
        Run(random);
        Run(random); // warm, as the other allocation tests are, so JIT work isn't counted
        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(random);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Run(LuaRandom random)
        {
            var sum = 0.0;
            for (var i = 0; i < 10_000; i++)
            {
                sum += random.NextDouble();
            }

            random.Seed(sum);
        }
    }
}
