using BenchmarkDotNet.Running;

if (args is ["check"])
{
    Looah.Benchmarks.ScriptBenchmarks.Check();
    Looah.Benchmarks.LibraryBenchmarks.Check();
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(Looah.Benchmarks.FrontEndBenchmarks).Assembly).Run(args);
