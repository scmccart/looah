using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Looah.Benchmarks;

/// <summary>
/// D-009's M1 follow-up (add-values-and-strings design D1): does keeping a reference's kind in the value's bits beat
/// type tests on the object? <c>Tagged</c> is <see cref="LuaValue"/> itself. <c>TypeTest</c> is the same layout with one
/// reference tag, so the kind comes from <c>is</c> on the sealed classes.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class ValueBenchmarks
{
    private const int Count = 4096;
    private LuaValue[] _tagged = [];
    private TypeTestValue[] _typed = [];

    private sealed class Function : LuaFunction;

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        _tagged = new LuaValue[Count];
        _typed = new TypeTestValue[Count];
        var strings = Enumerable.Range(0, 16).Select(i => LuaString.FromString("s" + i)).ToArray();
        for (var i = 0; i < Count; i++)
        {
            LuaObject? obj = random.Next(6) switch
            {
                0 => new LuaTable(),
                1 => strings[random.Next(strings.Length)],
                2 => new Function(),
                3 => new LuaUserdata(i),
                _ => null,
            };
            var number = random.NextDouble();
            _tagged[i] = obj is null ? new LuaValue(number) : new LuaValue(obj);
            _typed[i] = obj is null ? new TypeTestValue(number) : new TypeTestValue(obj);
        }
    }

    // A field access as the interpreter does it: check for a table or a string, then use the object.
    [Benchmark(Baseline = true), BenchmarkCategory("field")]
    public double TaggedField()
    {
        double sum = 0;
        foreach (var v in _tagged)
        {
            if (v.IsTable)
            {
                sum += RuntimeHelpers.GetHashCode(v.AsTable()) & 1;
            }
            else if (v.IsString)
            {
                sum += v.AsString().Length;
            }
            else if (v.IsNumber)
            {
                sum += v.AsNumber();
            }
        }

        return sum;
    }

    [Benchmark, BenchmarkCategory("field")]
    public double TypeTestField()
    {
        double sum = 0;
        foreach (var v in _typed)
        {
            if (v.Ref is LuaTable t)
            {
                sum += RuntimeHelpers.GetHashCode(t) & 1;
            }
            else if (v.Ref is LuaString s)
            {
                sum += s.Length;
            }
            else if (v.IsNumber)
            {
                sum += v.Number;
            }
        }

        return sum;
    }

    // A dispatch on the type, as type(), tostring() and the metamethod lookup do.
    [Benchmark(Baseline = true), BenchmarkCategory("dispatch")]
    public int TaggedDispatch()
    {
        var sum = 0;
        foreach (var v in _tagged)
        {
            sum += v.Type switch
            {
                LuaType.Number => 1,
                LuaType.String => 2,
                LuaType.Table => 3,
                LuaType.Function => 4,
                LuaType.Userdata => 5,
                _ => 0,
            };
        }

        return sum;
    }

    [Benchmark, BenchmarkCategory("dispatch")]
    public int TypeTestDispatch()
    {
        var sum = 0;
        foreach (var v in _typed)
        {
            sum += v.Type switch
            {
                LuaType.Number => 1,
                LuaType.String => 2,
                LuaType.Table => 3,
                LuaType.Function => 4,
                LuaType.Userdata => 5,
                _ => 0,
            };
        }

        return sum;
    }

    /// <summary>The alternative: <see cref="LuaValue"/>'s layout with a single reference tag.</summary>
    private readonly struct TypeTestValue
    {
        private const ulong TagBase = 0xFFF8_0000_0000_0000UL;
        private const ulong Key = TagBase | 1;
        private const ulong StoredRef = (TagBase | 3) ^ Key;

        public readonly LuaObject? Ref;
        private readonly ulong _bits;

        public TypeTestValue(double d)
        {
            Ref = null;
            _bits = (double.IsNaN(d) ? 0x7FF8_0000_0000_0000UL : BitConverter.DoubleToUInt64Bits(d)) ^ Key;
        }

        public TypeTestValue(LuaObject o)
        {
            Ref = o;
            _bits = StoredRef;
        }

        public bool IsNumber => (_bits ^ Key) < TagBase;

        public double Number => BitConverter.UInt64BitsToDouble(_bits ^ Key);

        public LuaType Type
        {
            get
            {
                if (IsNumber)
                {
                    return LuaType.Number;
                }

                return Ref switch
                {
                    null => _bits == 0 ? LuaType.Nil : LuaType.Boolean,
                    LuaString => LuaType.String,
                    LuaTable => LuaType.Table,
                    LuaUserdata => LuaType.Userdata,
                    LuaThread => LuaType.Thread,
                    _ => LuaType.Function,
                };
            }
        }
    }
}
