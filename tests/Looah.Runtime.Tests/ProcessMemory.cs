namespace Looah.Runtime.Tests;

/// <summary>
/// Tests that measure the process's retained memory (<see cref="GC.GetTotalMemory(bool)"/>). The figure counts every
/// thread's objects, so these run alone, after the parallel tests (testing R7, R8).
/// </summary>
[CollectionDefinition(nameof(ProcessMemory), DisableParallelization = true)]
public sealed class ProcessMemory;
