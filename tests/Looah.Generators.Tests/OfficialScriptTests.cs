using Looah.Conformance.Tests;
using Looah.Generators.Tests;

namespace Looah.Conformance.Tests
{
    /// <summary>The conformance corpus isn't compiled here, but in Looah.Conformance.Tests.</summary>
    internal static class CorpusScripts
    {
        public static LuaScriptSet All => new([]);
    }
}

namespace Looah.Generators.Tests
{
    /// <summary>The official Lua 5.1 suite on C# generated from it (add-build-time-lua, testing R2).</summary>
    public sealed class OfficialScriptTests(OfficialScriptTests.Suite suite) : IClassFixture<OfficialScriptTests.Suite>
    {
        public static TheoryData<string> Files => [.. OfficialSuite.Files.Select(f => f.Name)];

        [Theory]
        [MemberData(nameof(Files))]
        public void Runs_to_its_end(string file)
        {
            switch (OfficialSuite.Run(suite.Tier, OfficialSuite.Files.Single(f => f.Name == file)))
            {
                case OfficialResult.Skipped skipped:
                    Assert.Skip($"{skipped.Skip.Category}: {skipped.Skip.Reason}");
                    break;
                case OfficialResult.Failed failed:
                    var known = OfficialSuite.KnownFailures.GetValueOrDefault(file);
                    Assert.SkipWhen(known is not null && failed.Line == known.Line, $"known failure at line {known?.Line}: {known?.Reason}");
                    Assert.Fail(failed.Error);
                    break;
            }
        }

        /// <summary>The suite's files without the lines that are skipped, compiled once.</summary>
        public sealed class Suite
        {
            public Tier Tier { get; } = Tier.BuildTime(BuiltScripts.Build(
                from file in OfficialSuite.Files
                let source = Read(file.Name)
                where source is not null
                select (file.Name, source)));

            private static byte[]? Read(string name) =>
                OfficialSkipList.Apply(OfficialSuite.Skips, name, File.ReadAllBytes(Path.Combine(OfficialSuite.Root, name)), out var source) is null
                    ? source
                    : null;
        }
    }
}
