namespace Looah.Conformance.Tests;

/// <summary>That the build-time tier of the corpus is what it says (add-build-time-lua): it would pass interpreted too.</summary>
public sealed class CorpusScriptTests
{
    // Main chunks too long for .NET to optimize (LUA017).
    private static readonly string[] _interpreted = ["math/functions.lua:0", "string/find.lua:0", "table/functions.lua:0"];

    [Fact]
    public void Every_script_is_compiled_and_every_function_has_its_code()
    {
        var tier = Tier.All.Single(t => t.Name == "build-time");
        var interpreted = new List<string>();
        var all = 0;
        foreach (var name in Conformance.Scripts())
        {
            var engine = tier.Create(new LuaEngineOptions());
            var source = File.ReadAllBytes(Path.Combine(Conformance.Root, name));
            var loaded = Assert.IsType<LuaLoadResult.Loaded>(tier.Load(engine, source, "@" + name));
            Visit(((LuaClosure)loaded.Function).Proto);

            void Visit(LuaProto proto)
            {
                all++;
                if (proto.Compiled is null)
                {
                    interpreted.Add($"{name}:{proto.LineDefined}");
                }

                foreach (var child in proto.Protos)
                {
                    Visit(child);
                }
            }
        }

        Assert.True(all > 1_000);
#if DEBUG
        Assert.Equal(all, interpreted.Count);   // a Debug build has only the sources
#else
        Assert.Equal(_interpreted, interpreted);
#endif
    }
}
