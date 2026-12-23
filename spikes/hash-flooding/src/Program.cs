// Probes, one per process; run through run.sh, which bounds each one.
//   attack <base|keyed|finished> <script> <n> [colliding|random]   a pure-Lua attack from scripts/
//   compile <base|keyed|finished> <names|strings|numbers> <n> [colliding|random]   the front end's tables
//   collateral <base|keyed|finished> <n>       another script's work after n colliding constants were loaded
//   order                             the orders of attacked tables, for the test that two processes agree
//   candidates <n>                    keys compared by each defence, for each attack
//   brute <bits> <count>              keys colliding in SipHash's low bits when its seed is known
//   pins                              constants the cap on probes leaves unshared, and the size of a string
//   identity                          whether identity hashes can be foreseen
//   chains                            the longest chains of honest keys
//   bench ...                         BenchmarkDotNet
extern alias baseline;
extern alias finished;
extern alias keyed;
using System.Diagnostics;
using System.Text;
using BenchmarkDotNet.Running;
using HashFlooding;
using Base = baseline::Looah.Harness;
using Finished = finished::Looah.Harness;
using Keyed = keyed::Looah.Harness;

switch (args[0])
{
    case "attack":
        {
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "attacks", args[2] + ".lua"));
            var n = int.Parse(args[3]);
            var mode = args.Length > 4 ? args[4] : "colliding";
            var (result, ms) = args[1] == "base" ? Base.Attack(source, n, mode) : args[1] == "keyed" ? Keyed.Attack(source, n, mode) : Finished.Attack(source, n, mode);
            Console.WriteLine($"{args[2],-13} {args[1],-5} {mode,-9} n={n,-7} {ms,9:F1} ms  ({result})");
            break;
        }

    case "compile":
        {
            var n = int.Parse(args[3]);
            var mode = args.Length > 4 ? args[4] : "colliding";
            var source = Sources.Make(args[2], n, mode == "colliding");
            var ms = args[1] == "base" ? Base.Compile(source) : args[1] == "keyed" ? Keyed.Compile(source) : Finished.Compile(source);
            Console.WriteLine($"compile {args[2],-8} {args[1],-5} {mode,-9} n={n,-7} {ms,9:F1} ms  ({source.Length:N0} chars)");
            break;
        }

    case "collateral":
        {
            var n = int.Parse(args[2]);
            var attack = n == 0 ? null : Sources.Make("near", n, true);
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "attacks", "collateral.lua"));
            var (result, ms) = args[1] == "base" ? Base.Attack(source, n, "", attack) : args[1] == "keyed" ? Keyed.Attack(source, n, "", attack) : Finished.Attack(source, n, "", attack);
            Console.WriteLine($"collateral    {args[1],-5} n={n,-7} {ms,9:F1} ms  ({result})");
            break;
        }

    case "order":
        {
            // For the test that two processes agree: the hash's value here, then the orders of attacked tables.
            Console.WriteLine(CandidateTable.Keyed("same input"u8));
            var strings = CollidingKeys.KnownSeed(3000, 1);
            var numbers = CollidingKeys.Doubles(3000);
            var random = new Random(5);
            var writes = Enumerable.Range(0, 10_000).Select(_ => (
                random.Next(3) == 0 ? (object)numbers[random.Next(3000)] : strings[random.Next(3000)],
                random.Next(5) < 2 ? (double?)null : random.Next(100))).ToList();
            foreach (var weak in new[] { false, true })
            {
                foreach (var entry in Keyed.Order(writes, weak))
                {
                    Console.WriteLine(Convert.ToHexString(Encoding.UTF8.GetBytes(entry)));
                }
            }

            break;
        }

    case "candidates":
        Studies.Candidates(int.Parse(args[1]));
        break;
    case "brute":
        Studies.Brute(int.Parse(args[1]), int.Parse(args[2]));
        break;
    case "pins":
        foreach (var n in new[] { 200, 2000, 20_000, 100_000 })
        {
            foreach (var prefix in new[] { "key", "player_", "entity_name_" })
            {
                Console.WriteLine($"{n} constants {prefix}i: pinned {Keyed.Pinned(Enumerable.Range(0, n).Select(i => prefix + i))}, finished {Finished.Pinned(Enumerable.Range(0, n).Select(i => prefix + i))}");
            }
        }

        Console.WriteLine($"a 16-byte string allocates {Base.StringSize(16)} bytes now, {Keyed.StringSize(16)} in the prototype");
        break;
    case "identity":
        Identity.Report();
        break;
    case "chains":
        Studies.Chains();
        break;
    case "bench":
        BenchmarkSwitcher.FromAssembly(typeof(Studies).Assembly).Run(args[1..]);
        break;
    default:
        throw new ArgumentException(args[0]);
}

internal static class Sources
{
    /// <summary>A chunk whose names, string constants or number constants collide in the front end, or whose constants lie near each other in the string cache.</summary>
    public static string Make(string what, int n, bool colliding)
    {
        var text = new StringBuilder("local t = {}\n");
        switch (what)
        {
            case "names":
                var names = colliding ? CollidingKeys.Names(n) : [.. Enumerable.Range(0, n).Select(i => "name_" + i.ToString().PadLeft(80, 'x'))];
                Chunked(text, n, i => names[i] + "=1");
                break;
            case "strings":
                var strings = colliding ? CollidingKeys.Names(n) : [.. Enumerable.Range(0, n).Select(i => "name_" + i.ToString().PadLeft(80, 'x'))];
                Array(text, n, i => "'" + strings[i] + "'");
                break;
            case "numbers":
                Array(text, n, i => (colliding ? 1 + (i * 4294967297.0 / 4503599627370496.0) : i / 7.0).ToString("R"));
                break;
            case "near":
                var near = CollidingKeys.KnownSeed(n, 1);
                Array(text, n, i => "'" + string.Concat(near[i].Select(b => $"\\{b:D3}")) + "'");
                break;
            default:
                throw new ArgumentException(what);
        }

        return text.ToString();
    }

    // One function, so one set of constants.
    private static void Chunked(StringBuilder text, int n, Func<int, string> statement)
    {
        for (var i = 0; i < n; i++)
        {
            text.Append(statement(i)).Append('\n');
        }
    }

    private static void Array(StringBuilder text, int n, Func<int, string> item)
    {
        text.Append("t = {");
        for (var i = 0; i < n; i++)
        {
            text.Append(item(i)).Append(",\n");
        }

        text.Append("}\n");
    }
}
