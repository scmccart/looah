using Looah;

namespace Looah.Conformance.Tests
{
    /// <summary>The conformance corpus, compiled to C# with this project: the build-time tier (add-build-time-lua).</summary>
    [LuaScripts("../../tests/conformance")]
    internal static partial class CorpusScripts;
}

namespace Looah.AotHarness
{
    /// <summary>The bench scripts, compiled to C# with this project.</summary>
    [LuaScripts("../Looah.Benchmarks/Scripts")]
    internal static partial class BenchScripts;
}
