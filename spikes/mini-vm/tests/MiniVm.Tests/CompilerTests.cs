using System.Runtime.CompilerServices;
using MiniVm.Frontend;

namespace MiniVm.Tests;

/// <summary>
/// IR snapshots for representative functions (task 2.2). Review a diff in Snapshots/ like code;
/// set MINIVM_BLESS=1 to rewrite missing snapshots.
/// </summary>
public class CompilerTests
{
    public static TheoryData<string, string> Programs() => new()
    {
        { "counter", "local function counter() local n = 0 return function() n = n + 1 return n end end return counter()()" },
        { "for_break", "local s = 0 for i = 1, 10, 2 do if i > 5 then break end s = s + i end return s" },
        { "logic_values", "local a, b = 1, nil local x = a and b or 'd' local y = a < 2 local z = not (a == b) return x, y, z" },
        { "table_ctor", "local t = {1, 2, x = 3, ['k'] = t, [10] = 4} t.y = t[1] + #t return t" },
        { "upvalue_chain", "local x = 1 local function f() local function g() x = x + 1 return x end return g() end return f()" },
        { "multi_assign", "local i, t = 1, {} i, t[i] = i + 1, 20 local a, b = (function() return 1, 2 end)() return a" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void Ir_matches_snapshot(string name, string source)
    {
        var p = LuaEngine.CompileProto(source);
        var actual = p.Dump() + "-- stack lowering (main) --\n" + string.Join("\n", p.StackCode.Select((s, i) => $"  {i:D3} {s}")) + "\n";
        var file = Path.Combine(AppContext.BaseDirectory, "Snapshots", name + ".txt");
        if (!File.Exists(file) && Environment.GetEnvironmentVariable("MINIVM_BLESS") == "1")
        {
            File.WriteAllText(Path.Combine(SourceDir(), name + ".txt"), actual);
            return;
        }

        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), actual);
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void Packed_encoding_round_trips(string name, string source)
    {
        _ = name;
        var p = LuaEngine.CompileProto(source);
        foreach (var proto in Flatten(p))
            for (var i = 0; i < proto.Code.Length; i++)
                Assert.Equal(proto.Code[i], Packed.Decode(proto.PackedCode[i]));
    }

    [Fact]
    public void Packed_encoding_rejects_out_of_range_operands() =>
        Assert.Throws<InvalidOperationException>(() => Packed.Encode(new Instr(OpCode.Move, 256, 0, 0)));

    private static IEnumerable<Proto> Flatten(Proto p) => new[] { p }.Concat(p.Protos.SelectMany(Flatten));

    private static string SourceDir([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Snapshots");
}
