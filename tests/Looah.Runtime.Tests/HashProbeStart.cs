using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>Has this test program answer <see cref="HashProbe"/> instead of running tests, when a test started it for that.</summary>
internal static class HashProbeStart
{
    [ModuleInitializer]
    internal static void Run()
    {
        if (HashProbe.Answer())
        {
            Environment.Exit(0);
        }
    }
}
