namespace MiniVm.Tables.Tests;

/// <summary>Task 2.4: the mini-vm conformance corpus passes on the interpreter specialised for each layout, and unspecialised.</summary>
public class LayoutConformanceTests
{
    public static TheoryData<string, TableLayout, bool> Cases()
    {
        var d = new TheoryData<string, TableLayout, bool>();
        foreach (var f in Directory.GetFiles(Support.Dir("conformance"), "*.lua").Order())
        {
            foreach (var layout in Support.Layouts) d.Add(Path.GetFileNameWithoutExtension(f), layout, true);
            d.Add(Path.GetFileNameWithoutExtension(f), TableLayout.Node, false);
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Conformance_script_matches_expected(string name, TableLayout layout, bool specialize) =>
        Assert.Equal(Support.Expected("conformance", name), Support.Run(layout, Support.Read("conformance", name), specialize));

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Table_benchmarks_give_the_same_checksum_on_every_layout(TableLayout layout)
    {
        foreach (var f in Directory.GetFiles(Support.Dir("tables-bench"), "*.lua").Order())
        {
            var source = File.ReadAllText(f);
            var reference = Checksum(TableLayout.Node, source, true);
            Assert.Equal(reference, Checksum(layout, source, true));
            Assert.Equal(reference, Checksum(layout, source, false));
        }
    }

    [Fact]
    public void Table_benchmark_checksums_match_MoonSharp()
    {
        foreach (var f in Directory.GetFiles(Support.Dir("tables-bench"), "*.lua").Order())
        {
            var source = File.ReadAllText(f);
            var script = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
            script.DoString(source);
            var expected = script.Call(script.Globals.Get("bench")).Number;
            Assert.True(expected == Checksum(TableLayout.Node, source, true), Path.GetFileName(f));
        }
    }

    private static double Checksum(TableLayout layout, string source, bool specialize)
    {
        var e = new LuaEngine(Variant.SwitchPacked, layout: layout, specializeTables: specialize);
        e.Run(source);
        return e.Call((LuaFunction)e.Globals["bench"].Ref!).Number;
    }
}
