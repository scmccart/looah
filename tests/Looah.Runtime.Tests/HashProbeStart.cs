using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>Has this test program answer <see cref="HashProbe"/> instead of running tests, when a test started it for that.</summary>
internal static class HashProbeStart
{
    [ModuleInitializer]
    internal static void Run()
    {
        if (Environment.GetEnvironmentVariable(HashProbe.Variable) is null)
        {
            return;
        }

        foreach (var line in HashProbe.Lines())
        {
            Console.WriteLine(line);
        }

        Environment.Exit(0);
    }
}
