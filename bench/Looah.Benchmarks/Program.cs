using BenchmarkDotNet.Running;

BenchmarkSwitcher.FromAssembly(typeof(Looah.Benchmarks.FrontEndBenchmarks).Assembly).Run(args);
