using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Looah.Frontend.Ir;

namespace Looah.Frontend.Tests;

/// <summary>
/// The same source and chunk name give the same result whatever the culture, earlier compilations and concurrent ones
/// (pure-core R1, the <c>lua-syntax</c> requirement "Compilation is deterministic and free of side effects").
/// </summary>
public class DeterminismTests
{
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly (string Name, byte[] Source)[] Scripts =
        Directory.GetFiles(Fixtures.Path("Listings"), "*.lua")
            .Concat(Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua"))
            .Order(StringComparer.Ordinal)
            .Select(path => ("@" + Path.GetFileName(path), File.ReadAllBytes(path)))
            .ToArray();

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    [InlineData("hi-IN")]
    public void Culture_does_not_change_the_result(string culture)
    {
        var expected = DescribeAll(CultureInfo.InvariantCulture);
        Assert.Equal(expected, DescribeAll(CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public void Concurrent_compilation_gives_the_single_threaded_result()
    {
        var expected = DescribeAll(CultureInfo.InvariantCulture);
        var results = new string[16][];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = results.Length }, i =>
        {
            // Each worker starts at a different script, so different compilations overlap.
            var listings = new string[Scripts.Length];
            for (var k = 0; k < Scripts.Length; k++)
            {
                var j = (k + i) % Scripts.Length;
                listings[j] = FrontendBuilds.Direct.Describe(Scripts[j].Source, Scripts[j].Name);
            }

            results[i] = listings;
        });
        Assert.All(results, r => Assert.Equal(expected, r));
    }

    [Fact]
    public void Earlier_compilations_do_not_change_the_result() =>
        Assert.Equal(DescribeAll(CultureInfo.InvariantCulture), DescribeAll(CultureInfo.InvariantCulture));

    [Fact]
    public void The_front_end_keeps_no_mutable_static_state()
    {
        // pure-core R1: every static field is readonly, and those of a mutable type are lookup tables written once.
        var lookupTables = new HashSet<string>(StringComparer.Ordinal)
        {
            "Looah.Frontend.Lexing.NameTable.Reserved",
            "Looah.Frontend.LuaNumber.PowersOfTen",
            "Looah.Frontend.Ir.ProtoListing.Names",

            // Shared instances that can't change: immutable constants, and an empty list (its arrays have length 0).
            "Looah.Frontend.Ir.LuaConstant.<NilValue>k__BackingField",
            "Looah.Frontend.Ir.LuaConstant.<True>k__BackingField",
            "Looah.Frontend.Ir.LuaConstant.<False>k__BackingField",
            "Looah.Frontend.Syntax.ExprList.<Empty>k__BackingField",
        };
        // Backing fields of static auto-properties count; the compiler's lambda caches (in <>c types) don't.
        var fields = typeof(LuaCompiler).Assembly.GetTypes()
            .Where(t => !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .SelectMany(t => t.GetFields(Statics))
            .Where(f => !f.IsLiteral)
            .ToArray();
        Assert.All(fields, f => Assert.True(f.IsInitOnly, $"{Name(f)} is not readonly"));
        Assert.All(
            fields.Where(f => f.FieldType.IsArray || !(f.FieldType.IsValueType || f.FieldType == typeof(string))),
            f => Assert.Contains(Name(f), lookupTables));
    }

    [Fact]
    public void The_IR_is_immutable()
    {
        // pure-core R3: nothing in the finished IR can be changed once built.
        var types = typeof(LuaCompiler).Assembly.GetTypes()
            .Where(t => new[] { typeof(Proto), typeof(LuaConstant), typeof(UpvalueDesc), typeof(LocalVarInfo) }.Any(b => b.IsAssignableFrom(t)));
        foreach (var t in types)
        {
            Assert.DoesNotContain(t.GetFields(Instance), f => !f.IsInitOnly);
            Assert.DoesNotContain(
                t.GetProperties(Instance),
                p => p.SetMethod is { } set && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)));
            Assert.DoesNotContain(
                t.GetProperties(BindingFlags.Instance | BindingFlags.Public),
                p => p.PropertyType.IsArray || (p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>)));
        }
    }

    private static string Name(FieldInfo f) => f.DeclaringType!.FullName + "." + f.Name;

    private static string[] DescribeAll(CultureInfo culture)
    {
        // On a thread of its own, so that changing the culture can't leak into other tests (testing R7).
        string[] result = [];
        var thread = new Thread(() =>
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            result = Scripts.Select(s => FrontendBuilds.Direct.Describe(s.Source, s.Name)).ToArray();
        });
        thread.Start();
        thread.Join();
        return result;
    }
}
