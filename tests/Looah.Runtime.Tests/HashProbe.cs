using System.Diagnostics;
using Looah.Tests;

namespace Looah.Runtime.Tests;

/// <summary>
/// What one process sees of the keyed hash and of traversal order (D-082), for comparing two processes. The runtime tests
/// and the NativeAOT harness start themselves again with <see cref="Variable"/> set, and <see cref="Answer"/>.
/// </summary>
/// <remarks>The harness compiles this file too, so it must not use xunit.</remarks>
internal static class HashProbe
{
    /// <summary>The environment variable that asks a process for the probe instead of its own work.</summary>
    private const string Variable = "LOOAH_HASH_PROBE";

    /// <summary>Prints <see cref="Lines"/> if this process was started for them. Returns whether it was.</summary>
    public static bool Answer()
    {
        if (Environment.GetEnvironmentVariable(Variable) is null)
        {
            return false;
        }

        foreach (var line in Lines())
        {
            Console.WriteLine(line);
        }

        return true;
    }

    /// <summary>The keyed hash of one string, then the entries of an ordinary table and of attacked ones, in order.</summary>
    public static IEnumerable<string> Lines()
    {
        yield return KeyedHash.Of("a secret"u8).ToString("x8");
        foreach (var weak in new[] { false, true })
        {
            var ordinary = New(weak);
            var attacked = New(weak);
            for (var i = 0; i < 300; i++)
            {
                ordinary[LuaString.FromString("name" + i)] = i;
                ordinary[i + 0.5] = i;
                ordinary[(i * 7) - 1000] = i;
            }

            var keys = CollidingKeys.Strings(1000);
            var fractions = CollidingKeys.Fractions(1000);
            for (var i = 0; i < keys.Length; i++)
            {
                attacked[LuaString.Create(keys[i])] = i;
                attacked[fractions[i]] = i;
                attacked[LuaString.FromString("name" + i)] = i;
                if (i % 3 == 0)
                {
                    attacked[LuaString.Create(keys[i / 2])] = LuaValue.Nil;
                    attacked[LuaString.FromString("name" + (i / 3))] = LuaValue.Nil;
                }
            }

            yield return $"keyed {(weak ? attacked.Weak!.IsKeyed : attacked.IsKeyed)}";
            foreach (var table in new[] { ordinary, attacked })
            {
                foreach (var (key, value) in table)
                {
                    yield return $"{Convert.ToHexString(key.IsString ? key.AsString().AsSpan() : BitConverter.GetBytes(key.AsNumber()))} {value}";
                }
            }
        }
    }

    /// <summary>The probe's lines from a new process of the program that is running, whose file is <paramref name="assembly"/>.</summary>
    public static string[] FromAnotherProcess(string assembly)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, Environment = { [Variable] = "1" } };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, assembly));
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0
            ? output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            : throw new InvalidOperationException($"exit code {process.ExitCode}: {output}");
    }

    private static LuaTable New(bool weak)
    {
        var table = new LuaTable();
        if (weak)
        {
            var mode = new LuaTable();
            mode[LuaString.FromString("__mode")] = LuaString.FromString("k");
            table.Metatable = mode;
        }

        return table;
    }
}
