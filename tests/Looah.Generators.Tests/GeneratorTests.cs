using Microsoft.CodeAnalysis;

namespace Looah.Generators.Tests;

/// <summary>What the generator refuses, reuses and prints (generated-bindings; pure-core R5–R8, testing R6).</summary>
public sealed class GeneratorTests
{
    private const string Player = """
        using Looah;
        namespace Game;

        [LuaObject]
        public partial class Player
        {
            [LuaMember] public double Health { get; set; }
            [LuaMember] public string? Title { get; set; }
            [LuaMember] public Player? Friend { get; set; }
            [LuaMember] public Item? Held { get; set; }
            [LuaMember] public void Heal(double amount) => Health += amount;
            [LuaMetamethod(LuaMetamethod.ToString)] public static string Describe(Player player) => "Player";
        }

        """;

    private const string Item = """
        using Looah;
        namespace Game;

        public class Item { public int Weight { get; set; } }

        [LuaBinding(typeof(Item))]
        [LuaInclude("Weight")]
        public partial class ItemBinding { }

        """;

    private const string Level = """
        using System.Collections.Generic;
        using Looah;
        namespace Game;

        [LuaTable]
        public partial class Level
        {
            public required string Name { get; set; }
            public int Width { get; set; } = 10;
            public double? Gravity { get; init; }
            public List<Spawn> Spawns { get; set; } = new();
            public Dictionary<string, double[]>? Paths { get; set; }
            public Item? Prize;
            [LuaExtra] public LuaTable? Rest { get; set; }
        }

        [LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)]
        public readonly partial record struct Spawn(double X, double Y, string? Kind = "orc");

        """;

    private const string Bag = """
        using System.Collections.Generic;
        using System.Collections.ObjectModel;
        using Looah;
        namespace Game;

        [LuaObject]
        public partial class Bag
        {
            [LuaMember] public IList<Item> Items { get; set; } = new List<Item>();
            [LuaMember, LuaCollectionView] public ObservableCollection<string?>? Notes { get; set; }
            [LuaMember, LuaCollectionView(ReadOnly = true)] public string?[] Tags { get; set; } = new string?[0];
            [LuaMember] public IDictionary<string, IList<double>> Prices { get; } = new Dictionary<string, IList<double>>();
            [LuaMember] public IList<int> Pack([LuaCollectionView] IReadOnlyList<int> sizes, [LuaCollectionView] SortedDictionary<int, string?>? names) => new List<int>(sizes);
        }

        """;

    private const string Config = """
        using System.Collections.Generic;
        using Looah;
        namespace Game;

        [LuaTableView]
        public readonly partial struct Config
        {
            /// <summary>Documented here.</summary>
            public partial string Name { get; set; }
            public partial string? Title { get; internal set; }
            [LuaMember("lvl")] internal partial int? Level { get; }
            public partial Audio Audio { get; }
            public partial Item? Held { set; }
            public partial List<string?> Notes { get; set; }
        }

        [LuaTableView]
        public sealed partial class Audio
        {
            public partial double Volume { get; set; }
            public partial Config? Parent { get; set; }
        }

        """;

    private const string Tools = """
        using System;
        using Looah;
        namespace Game;

        [LuaObject]
        public partial class Tools
        {
            [LuaMember] public void Set(string key, double value) { }
            [LuaMember] public void Set(int index, Item? value, string? note = "none") { }
            [LuaMember] public void Set(int index, bool on) { }
            [LuaMember] public void Set(params string[] all) { }
            [LuaMember] public bool TryGet(string key, out int value, ref Item? last, in double by = 1.5) { value = 1; return true; }
            [LuaMember] public int Scale(Span<double> values, ReadOnlySpan<string?> names, ReadOnlySpan<char> text, ReadOnlySpan<byte> bytes) => 1;
            [LuaMember] public void Scale(ReadOnlySpan<double> values, double by, params ReadOnlySpan<int> more) { }
            [LuaMetamethod(LuaMetamethod.Mul)] public static double operator *(Tools a, double b) => b;
            [LuaMetamethod(LuaMetamethod.Mul)] public static double operator *(Tools a, Tools b) => 1;
        }

        """;

    private const string Roster = """
        using System.Collections.Generic;
        using Looah;
        namespace Game;

        [LuaEnum]
        public enum Rank { Low = -1, High, [LuaMember("top")] Highest }

        [LuaObject]
        public partial class Roster
        {
            [LuaMember] public const int MaxSize = 10;
            [LuaMember] public static Roster? Current { get; set; }
            [LuaMember] public Roster() { }
            [LuaMember] public Roster(string name, int size = 5) { }
            [LuaMember] public static double Cost(Rank rank) => 1;
            [LuaMember, LuaGeneric(typeof(Item)), LuaGeneric(typeof(int))] public T? Find<T>(string name) => default;
            [LuaMember, LuaGeneric(typeof(Roster), typeof(List<string>))] public static int Count<TOwner, TValue>(TOwner owner) => 1;
        }

        [LuaBinding(typeof(List<int>), "Numbers")]
        [LuaInclude("new", Parameters = new[] { typeof(int) })]
        public partial class Numbers
        {
            [LuaMember] private static int s_made;
            [LuaMember(Static = true)] private static List<int> Of(params int[] items) => new List<int>(items);
        }

        """;

    private const string Signals = """
        using System;
        using System.Collections.Generic;
        using Looah;
        namespace Game;

        public delegate Item? Picker(IReadOnlyList<Item> items, string? hint);

        [LuaObject]
        public partial class Signals
        {
            [LuaMember] public event Action<int>? Hit { add { } remove { } }
            [LuaMember] public static event Action? Reset { add { } remove { } }
            [LuaMember("moved")] public event EventHandler<Signals>? PositionChanged { add { } remove { } }
            [LuaMember] public event EventHandler? Closed { add { } remove { } }
            [LuaMember] public void Each(Action<int> action, Picker? pick = null) { }
            [LuaMember] public void When(Func<double, bool> test) { }
            [LuaMember] public void When(string name) { }
        }

        """;

    private const string World = """
        using System;
        using Looah;
        namespace Game;

        [LuaModule("world", Type = typeof(Math))]
        [LuaInclude("Clamp", Parameters = new[] { typeof(double), typeof(double), typeof(double) })]
        [LuaInclude("Tau")]
        public partial class World(string name)
        {
            [LuaMember] public const int Size = 10;
            [LuaMember] public readonly string Name2 = name;
            [LuaMember] public event EventHandler<Item>? Dropped { add { } remove { } }
            [LuaMember] public static event Action? Reset { add { } remove { } }
            [LuaMember] public Item? Find(string kind, int index = 0) => null;
            [LuaMember] public static void Say(string text) { }
            [LuaMember] public void Say(int number) { }
            [LuaMember] public int Raw(ref LuaCallContext c) => 0;
            partial void OnInstall(LuaEngine engine, LuaTable table) { }
        }

        [LuaModule(Global = true)]
        partial class Tools2
        {
            [LuaMember] internal static int One() => 1;
        }

        """;

    private const string Plugins = """
        using System;
        using System.Threading.Tasks;
        using Looah;
        namespace Game;

        public interface INamed
        {
            string? Name { get; }
            int Rank => 0;
        }

        [LuaContract]
        public interface IPlugin : INamed, IDisposable
        {
            int? Level { get; set; }
            void OnLoad();
            Item? Choose(Item[] among, in double by, string? @default = null);
            string Say(string text);
            string Say(int? number) => "";
            void OnTick(double delta) { }
            bool Active { get => true; set { } }
            [LuaIgnore] event Action? Closed { add { } remove { } }
            int INamed.Rank => 5;
        }

        partial class Outer
        {
            [LuaContract(PassSelf = false)]
            private interface IPlain
            {
                [LuaMember("fmt")] string Format(double x);
                IPlugin? Owner { set; }
            }
        }

        [LuaContract]
        public interface IQuest : IAsyncDisposable
        {
            Task<Item?> Find(string name);
            Task Rest(double seconds);
            ValueTask<int> Reward(int gold) => new(gold);
        }

        """;

    private const string Loading = """
        using System;
        using System.Threading.Tasks;
        using Looah;
        namespace Game;

        [LuaModule("loader")]
        public partial class Loader
        {
            [LuaMember] public async Task<Item?> LoadAsync(string name, Action<double>? progress = null) { await Task.Yield(); return null; }
            [LuaMember] public static ValueTask<int?> Count(ReadOnlySpan<char> kind) => default;
            [LuaMember] public Task Save() => Task.CompletedTask;
            [LuaMember] public ValueTask Save(string name) => default;
            [LuaMember] public string Save(int index) => "";
        }

        """;

    [Theory]
    [InlineData("Loading", Loading)]
    [InlineData("World", World)]
    [InlineData("Player", Player)]
    [InlineData("Signals", Signals)]
    [InlineData("Roster", Roster)]
    [InlineData("Tools", Tools)]
    [InlineData("Level", Level)]
    [InlineData("Bag", Bag)]
    [InlineData("Config", Config)]
    [InlineData("Plugins", Plugins)]
    public void Output_is_as_recorded(string name, string source) =>
        Generation.AssertRecorded(name, new Generation([source, Item]).Text);

    // Under the strictest settings a host may have: every warning is an error, and there are no implicit usings.
    [Theory]
    [InlineData(NullableContextOptions.Enable)]
    [InlineData(NullableContextOptions.Disable)]
    public void Output_compiles_under_the_hosts_settings(NullableContextOptions nullable)
    {
        string[] sources = [Player, Item, Level, Bag, Config, Tools, Roster, Signals, World, Plugins, Loading];
        var generation = new Generation(
            nullable == NullableContextOptions.Enable ? sources : [.. sources.Select(s => s.Replace("?", "", StringComparison.Ordinal))],
            nullable);
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
    }

    [Fact]
    public void Output_uses_no_banned_type_and_no_reflection()
    {
        var text = new Generation([Player, Item, Level, Config, Tools, Roster, Signals, World, Plugins, Loading]).Text;
        foreach (var banned in new[] { "ConditionalWeakTable", "DependentHandle", "System.Reflection", "typeof(", "dynamic", "static readonly" })
        {
            Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Output_is_the_same_each_time_and_in_any_file_order()
    {
        var first = new Generation([Player, Item]).Text;
        Assert.Equal(first, new Generation([Player, Item]).Text);
        Assert.Equal(
            first.Split("// <auto-generated/>").Order(StringComparer.Ordinal),
            new Generation([Item, Player]).Text.Split("// <auto-generated/>").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("another file", 2, "class Other { int x; }")]
    [InlineData("above the class", 0, "// a comment\n\n" + Player)]
    [InlineData("above the table", 3, "// a comment\n\n" + Level)]
    [InlineData("above the view", 4, "// a comment\n\n" + Config)]
    [InlineData("above the overloads", 5, "// a comment\n\n" + Tools)]
    [InlineData("above the enum", 6, "// a comment\n\n" + Roster)]
    [InlineData("above the events", 7, "// a comment\n\n" + Signals)]
    [InlineData("above the module", 8, "// a comment\n\n" + World)]
    [InlineData("above the contract", 9, "// a comment\n\n" + Plugins)]
    [InlineData("above the async methods", 10, "// a comment\n\n" + Loading)]
    public void An_unrelated_edit_prints_nothing_again(string what, int file, string source)
    {
        _ = what;
        var generation = new Generation([Player, Item, "class Other { }", Level, Config, Tools, Roster, Signals, World, Plugins, Loading]);
        var before = generation.Text;
        generation.Edit(file, source);
        Assert.NotEmpty(generation.ModelReasons);
        Assert.All(generation.ModelReasons, r => Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, r.ToString()));
        Assert.Equal(before, generation.Text);
    }

    // A pragma applies to what is located in a syntax tree. The compiler does that after the generator, so that it works is
    // seen in Samples.cs, which wouldn't build without its own.
    [Fact]
    public void A_warning_is_located_in_the_code_after_any_edit()
    {
        const string marked = "[Looah.LuaObject] public partial class A { [Looah.LuaMember] public int[]? B; }";
        var generation = new Generation([marked, "class Other { }"]);
        void AssertLocated()
        {
            Assert.StartsWith("LUA009 at B: ", Assert.Single(generation.Refused), StringComparison.Ordinal);
            Assert.True(Assert.Single(generation.Result.Diagnostics).Location.IsInSource);
        }

        AssertLocated();
        generation.Edit(1, "class Other { int x; }");
        AssertLocated();
        Assert.All(generation.ModelReasons, r => Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, r.ToString()));
        generation.Edit(0, "// a comment\n\n" + marked);
        AssertLocated();
    }

    [Fact]
    public void A_warning_of_a_pair_of_accessors_is_at_the_getter()
    {
        const string source = """
            [Looah.LuaBinding(typeof(System.Text.StringBuilder))] public partial class A
            {
                [Looah.LuaProperty("b")] public static void Set(System.Text.StringBuilder s, int[] value) { }
                [Looah.LuaProperty("b")] public static int[] Get(System.Text.StringBuilder s) => [];
            }
            """;
        Assert.StartsWith("LUA009 at Get: ", Assert.Single(new Generation([source]).Refused), StringComparison.Ordinal);
    }

    [Fact]
    public void A_binding_of_a_collection_replaces_a_view_nobody_asked_for()
    {
        const string binding = "[LuaBinding(typeof(System.Collections.Generic.IList<int>))] public partial class Own { } ";
        var generation = new Generation([Prelude + binding + "[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.IList<int> B = null!; }"]);
        Assert.Contains("Engine.Binding<global::Own>().ToLua(self.B)", generation.Text, StringComparison.Ordinal);
        generation = new Generation([Prelude + binding + "[LuaObject] public partial class A { [LuaMember, LuaCollectionView] public System.Collections.Generic.IList<int> B = null!; }"]);
        Assert.Contains("LuaListViewMarshaler<", generation.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_edit_to_one_class_prints_only_that_one_again()
    {
        var generation = new Generation([Player, Item]);
        generation.Edit(0, Player.Replace("Heal(", "Cure(", StringComparison.Ordinal));
        Assert.Equal(1, generation.ModelReasons.Count(r => r == IncrementalStepRunReason.Modified));
        Assert.Contains("\"cure\"", generation.Text, StringComparison.Ordinal);

        generation = new Generation([Level, Item]);
        generation.Edit(0, Level.Replace("Width", "Height", StringComparison.Ordinal));
        Assert.Equal(1, generation.ModelReasons.Count(r => r == IncrementalStepRunReason.Modified));
        Assert.Contains("\"height\"", generation.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_element_type_that_gains_a_conversion_in_another_file_is_noticed()
    {
        const string plain = "namespace Game; public partial class Item { }";
        const string bag = "[Looah.LuaTable] public partial class Bag { public System.Collections.Generic.List<Game.Item>? Items; }";
        var generation = new Generation([bag, plain]);
        Assert.Single(generation.Refused);

        generation.Edit(1, Item);
        Assert.Empty(generation.Refused);
        Assert.Contains("LuaListMarshaler<global::Game.Item, global::Looah.Interop.LuaBindingMarshaler<global::Game.Item, global::Game.ItemBinding>>", generation.Text, StringComparison.Ordinal);

        generation.Edit(1, "namespace Game; [Looah.LuaTable] public partial class Item { }");
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
        Assert.Contains("LuaListMarshaler<global::Game.Item, global::Game.Item.LuaShape>", generation.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_members_type_that_gains_a_binding_in_another_file_is_noticed()
    {
        const string plain = "namespace Game; public partial class Item { }";
        var generation = new Generation([Player, plain]);
        Assert.Equal(
            ["LUA001 at Held: 'Item' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler]."],
            generation.Refused);

        generation.Edit(1, "namespace Game; [Looah.LuaObject] public partial class Item { }");
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
        Assert.Contains("Engine.Binding<global::Game.Item.LuaBinding>().ToLua(self.Held)", generation.Text, StringComparison.Ordinal);

        generation.Edit(1, Item);
        Assert.Empty(generation.Refused);
        Assert.Contains("Engine.Binding<global::Game.ItemBinding>().ToLua(self.Held)", generation.Text, StringComparison.Ordinal);

        generation.Edit(1, plain);
        Assert.Single(generation.Refused);
    }

    [Fact]
    public void An_assembly_picks_the_naming_policy()
    {
        var generation = new Generation(
            ["[Looah.LuaObject] public partial class A { [Looah.LuaMember] public int MaxHealth; }", ""]);
        Assert.Contains("\"max_health\"", generation.Text, StringComparison.Ordinal);
        generation.Edit(1, "[assembly: Looah.LuaNaming(Looah.LuaNaming.CamelCase)]");
        Assert.Contains("\"maxHealth\"", generation.Text, StringComparison.Ordinal);
        generation.Edit(1, "[assembly: Looah.LuaNaming(Looah.LuaNaming.AsDeclared)]");
        Assert.Contains("\"MaxHealth\"", generation.Text, StringComparison.Ordinal);
    }

    private const string Prelude = """
        using Looah;
        public class Thing { public int Size; public int Weight { get; set; } public void Do() { } public void Do(int x) { } int _own => 0; }
        public abstract class Wrong : ILuaMarshaler<int>
        {
            public static string Expected => "";
            public static LuaValue ToLua(LuaEngine engine, int value) => default;
            public static bool TryFromLua(ref LuaReading reading, LuaValue value, out int result) { result = 0; return false; }
        }
        public struct Hiding : ILuaMarshaler<Thing>
        {
            static string ILuaMarshaler<Thing>.Expected => "";
            static LuaValue ILuaMarshaler<Thing>.ToLua(LuaEngine engine, Thing value) => default;
            static bool ILuaMarshaler<Thing>.TryFromLua(ref LuaReading reading, LuaValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Thing result) { result = null; return false; }
        }

        """;

    // Each pair in both orders of declaration.
    [Theory]
    [InlineData("int x", "double x", null)]
    [InlineData("int x", "uint x", 1)]
    [InlineData("int x", "System.DayOfWeek x", 1)]
    [InlineData("float x", "double x", 1)]
    [InlineData("string x", "LuaString x", 1)]
    [InlineData("string x", "System.ReadOnlySpan<char> x", 1)]
    [InlineData("string x", "char x", null)]
    [InlineData("string x", "int x", null)]
    [InlineData("string? x", "int x", null)]
    [InlineData("string? x", "int? x", 0)]
    [InlineData("string? x", "Thing? x", 0)]
    [InlineData("int? x", "double? x", null)]
    [InlineData("int x, string? y", "int x, bool? y", 1)]
    [InlineData("int x, string y = \"\"", "int x, bool y = true", 1)]
    [InlineData("int x", "int x, bool y = true", null)]
    [InlineData("string? x", "Thing? x, int? y", 0)]
    [InlineData("string? x, int y", "Thing? x, int y", 2)]
    [InlineData("string? x, int y", "Thing? x, bool y", null)]
    [InlineData("string? x, int y", "Thing? x, double y", 2)]
    [InlineData("int x, double y", "double x, int y", null)]
    [InlineData("params int[] x", "int x, int y", null)]
    [InlineData("params int[] x", "params string[] x", 0)]
    [InlineData("int x, params int[] y", "int x, params string[] y", 1)]
    [InlineData("params int[] x", "System.ReadOnlySpan<int> x", null)]
    [InlineData("int[] x", "System.Span<string> x", 1)]
    [InlineData("int[] x", "LuaTable x", null)]
    [InlineData("Thing x", "LuaUserdata x", null)]
    [InlineData("Thing x", "A x", null)]
    [InlineData("LuaValue x", "Thing? x", null)]
    [InlineData("LuaObject x", "LuaValue x", null)]
    [InlineData("int x, out int y", "int x, out string y", 1)]
    [InlineData("int x, out int y", "int x, int z, out int y", null)]
    [InlineData("V x", "LuaTable x", 1)]
    [InlineData("V x", "int[] x", null)]
    [InlineData("S x", "V x", null)]
    public void Overloads_are_refused_if_a_call_cant_tell_them_apart(string first, string second, int? arguments)
    {
        foreach (var (a, b) in new[] { (first, second), (second, first) })
        {
            var generation = new Generation([$$"""
                using Looah;
                public class Thing { }
                [LuaBinding(typeof(Thing))] public partial class ThingBinding { }
                [LuaTable] public partial class S { public int X { get; set; } }
                [LuaTableView] public readonly partial struct V { public partial int X { get; } }
                [LuaObject]
                public abstract partial class A
                {
                    [LuaMember] public abstract void B({{a}});
                    [LuaMember] public abstract void B({{b}});
                }
                """]);
            Assert.Empty(generation.CompilerDiagnostics);
            if (arguments is { } count)
            {
                Assert.Contains($"a call with {(count == 0 ? "no" : count)} argument", Assert.Single(generation.Refused), StringComparison.Ordinal);
            }
            else
            {
                Assert.Empty(generation.Refused);
            }
        }
    }

    [Theory]
    [InlineData("[LuaObject] public class A { }","LUA002 at A: 'A' must be partial, so that the binding of 'A' can be added to it.")]
    [InlineData("public class O { [LuaObject] public partial class A { } }", "LUA002 at A: 'O' must be partial, so that the binding of 'A' can be added to it.")]
    [InlineData("[LuaObject] public partial class A<T> { }", "LUA002 at A: 'A' can't be bound: 'A' is generic.")]
    [InlineData("[LuaObject] public static partial class A { }", "LUA002 at A: 'A' is static, so there are no objects of it to give to scripts.")]
    [InlineData("[LuaObject] file partial class A { }", "LUA002 at A: 'A' is local to its file, where generated code can't reach it.")]
    [InlineData("[LuaBinding(typeof(int))] public partial class A { }", "LUA002 at A: 'int' can't be bound: only classes and interfaces that aren't static or open generics can.")]
    [InlineData("[LuaBinding(typeof(int[]))] public partial class A { }", "LUA002 at A: 'A' must name the class it binds: [LuaBinding(typeof(...))].")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A : Thing { }", "LUA002 at A: 'A' can't have a base class: it becomes a LuaObjectBinding.")]
    [InlineData("[LuaBinding(typeof(Thing), Extends = typeof(Thing))] public partial class A { }", "LUA002 at A: 'A' can't extend 'Thing', which isn't the binding of a base of 'Thing'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public Thing B { get; set; } = new(); }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(object x) { } }", "LUA001 at B: 'object' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public int B; [LuaMember(\"b\")] public int C; }", "LUA003 at C: 'A.B' and 'A.C' are both 'b' to scripts. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public int B; [LuaMember(\"b\")] public void C() { } }", "LUA003 at C: 'A.B' and 'A.C()' are both 'b' to scripts. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(int x) { } [LuaMember] public void B(short x) { } }", "LUA003 at B: 'A.B(int)' and 'A.B(short)' are both 'b' to scripts, and a call with 1 argument can't tell which it means. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(int x) { } [LuaMember] public int B(ref LuaCallContext c) => 0; }", "LUA003 at B: 'A.B(int)' and 'A.B(ref LuaCallContext)' are both 'b' to scripts, and one that takes the call context can't have overloads. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember(Static = true)] public static int B() => 0; }", "LUA004 at B: 'A.B()': Static is for a method of a [LuaBinding] class. Without it, scripts reach a static member of a [LuaObject] on the class object.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] static A() { } }", "LUA004 at A: 'A.A()' can't be bound: it isn't an ordinary property, field, event or method.")]
    [InlineData("[LuaObject] public abstract partial class A { [LuaMember] protected A() { } }", "LUA004 at A: 'A.A()' can't be bound: 'A' is abstract.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public A() { } public required int B { get; set; } }", "LUA004 at A: 'A.A()' can't be bound: 'A.B' is required, and the constructor doesn't say that it sets it, with [SetsRequiredMembers]. Bind a static method that does.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public A() { } [LuaMember] public static A New() => new(); }", "LUA003 at New: 'A.A()' and 'A.New()' are both 'new' to scripts, and a call with no arguments can't tell which it means. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public static int B; [LuaMember(\"b\")] public static void C() { } }", "LUA003 at C: 'A.B' and 'A.C()' are both 'b' to scripts. Give one another name.")]
    [InlineData("public interface I { static abstract int B { get; } } public interface J : I { } [LuaBinding(typeof(J))] public partial class A { }", "LUA002 at A: 'J' can't be bound: 'I.B' is static and abstract, so C# doesn't let the interface be a type argument.")]
    [InlineData("public interface I { static virtual int B => 1; } [LuaBinding(typeof(I)), LuaInclude(\"B\")] public partial class A { }", "LUA004 at LuaInclude(\"B\"): 'I.B' can't be bound: it belongs to the types that implement 'I', and not to it.")]
    [InlineData("public class C { private C() { } } [LuaBinding(typeof(C)), LuaInclude(\"new\")] public partial class A { }", "LUA006 at LuaInclude(\"new\"): 'C' has no constructor 'C' that 'A' can use.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"new\", Parameters = new[] { typeof(int) })] public partial class A { }", "LUA006 at LuaInclude(\"new\", Parameters = new[] { typeof(int) }): 'Thing' has no constructor 'Thing(int)' that 'A' can use.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Do\", TypeArguments = new[] { typeof(int) })] public partial class A { }", "LUA006 at LuaInclude(\"Do\", TypeArguments = new[] { typeof(int) }): 'Thing' has no method 'Do<int>' that 'A' can use.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int))] public void B() { } }", "LUA004 at B: 'A.B()' has a [LuaGeneric], but isn't generic.")]
    [InlineData("[LuaObject] public partial class A { [LuaGeneric(typeof(int))] public void B<T>() { } }", "LUA004 at B: 'A.B<T>()' has a [LuaGeneric], but scripts can't reach it without a [LuaMember].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int), typeof(int))] public void B<T>() { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (int, int): it takes one type.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int)), LuaGeneric(typeof(int))] public void B<T>() { } }", "LUA003 at B: 'A.B<int>()' and 'A.B<int>()' are both 'b' to scripts, and a call with 1 argument can't tell which it means. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int))] public void B<T>() where T : class { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (int): 'int' doesn't meet the constraints of 'T'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int?))] public void B<T>() where T : struct { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (int?): 'int?' doesn't meet the constraints of 'T'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(string))] public void B<T>() where T : new() { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (string): 'string' doesn't meet the constraints of 'T'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(Thing))] public void B<T>() where T : System.IComparable<T> { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (Thing): 'Thing' doesn't meet the constraints of 'T'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(System.Span<int>))] public void B<T>() where T : allows ref struct { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (Span<int>): 'Span<int>' can't be a type argument.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(System.Collections.Generic.List<>))] public void B<T>() { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (List<>): 'List<>' can't be a type argument.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int))] public int B<T>(ref LuaCallContext c) => 0; }", "LUA004 at B: 'A.B<int>(ref LuaCallContext)' takes the call context, and reads all arguments itself, so it can't be generic.")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.Len)] public static int B<T>(A a) => 0; }", "LUA005 at B: 'A.B<T>(A)' is generic, and nothing in an operator could say for which type it is.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(Thing))] public T B<T>() => default!; }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(string))] public string B<T>(T x) => \"\"; public string B<T>(string x) => x; }", "LUA004 at B: 'A.B<string>(string)' can't be bound: C# would call 'A.B<T>(string)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(string))] public static string B<T>(T[] x, int y) => \"\"; public static string B<T>(in string[] x, int y) => \"\"; }", "LUA004 at B: 'A.B<string>(string[], int)' can't be bound: C# would call 'A.B<T>(in string[], int)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("public class P<T> { public void B(T x) { } public void B(string x) { } } public class Q : P<string> { } [LuaBinding(typeof(Q)), LuaInclude(\"B\")] public partial class A { }", "LUA004 at LuaInclude(\"B\"): 'P<string>.B(string)' can't be bound: C# would call 'P<string>.B(string)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("[LuaObject(\"Thing\")] public partial class C { } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(C)), LuaGeneric(typeof(Thing))] public void B<T>() { } }", "LUA003 at B: 'A.B<C>()' and 'A.B<Thing>()' are both 'b' to scripts, and a call with 1 argument can't tell which it means. Give one another name.")]
    [InlineData("public interface I { static abstract int X { get; } } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(I))] public void B<T>() { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (I): 'I' can't be a type argument, as 'I.X' is static and abstract.")]
    [InlineData("public struct S { public required int X; } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(S))] public void B<T>() where T : new() { } }", "LUA004 at B: 'A.B<T>()' can't be bound for (S): 'S' doesn't meet the constraints of 'T'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, System.Obsolete(\"\", true)] public A() { } [LuaMember, System.Obsolete(\"\", true)] public static int B => 0; }", "LUA004 at A: 'A.A()' can't be bound: using it is an error, as it is obsolete.", "LUA004 at B: 'A.B' can't be bound: using it is an error, as it is obsolete.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public A(ref LuaCallContext c) { } }", "LUA004 at A: 'A.A(ref LuaCallContext)' takes the call context, and a constructor can't return a number of results. Mark a static method named 'New' instead.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"new\", TypeArguments = new[] { typeof(int) })] public partial class A { }", "LUA006 at LuaInclude(\"new\", TypeArguments = new[] { typeof(int) }): 'Thing' has no constructor with type arguments that 'A' can use.")]
    [InlineData("[LuaEnum] public enum E : ulong { A = 1UL << 60, B = (1UL << 60) + 1, C = ulong.MaxValue, [LuaIgnore] D = ulong.MaxValue }", "LUA011 at B: 'E.B' can't be given to scripts: Lua's numbers don't hold its value exactly. Leave it out with [LuaIgnore].", "LUA011 at C: 'E.C' can't be given to scripts: Lua's numbers don't hold its value exactly. Leave it out with [LuaIgnore].")]
    [InlineData("[LuaEnum, System.Obsolete(\"\", true)] public enum E { }", "LUA011 at E: 'E' can't be given to scripts: using it is an error, as it is obsolete.")]
    [InlineData("namespace N { [Looah.LuaEnum] public enum E { } } namespace N.ELua { class Q { } }", "LUA011 at E: 'E' can't be given to scripts: there is a 'ELua' already, which is the name of the class generated for it.")]
    [InlineData("[LuaEnum] file enum E { }", "LUA011 at E: 'E' is local to its file, where generated code can't reach it.")]
    [InlineData("public class O { [LuaEnum] public enum E { } }", "LUA011 at E: 'O' must be partial, so that the class for scripts of 'E' can be added to it.")]
    [InlineData("public partial class O<T> { [LuaEnum] public enum E { } }", "LUA011 at E: 'E' can't be given to scripts: 'O' is generic.")]
    [InlineData("[LuaEnum] public enum E { } public class ELua { }", "LUA011 at E: 'E' can't be given to scripts: there is a 'ELua' already, which is the name of the class generated for it.")]
    [InlineData("[LuaEnum] public enum E { AB, Ab, [LuaMember(\"ab\")] C }", "LUA003 at Ab: 'E.AB' and 'E.Ab' are both 'ab' to scripts. Give one another name.", "LUA003 at C: 'E.AB' and 'E.C' are both 'ab' to scripts. Give one another name.")]
    [InlineData("public enum E { [LuaMember] B }", "LUA004 at B: 'E.B' is marked, but 'E' isn't, so scripts can't reach it. Mark the type [LuaEnum].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public int this[int i] => i; }", "LUA004 at this: 'A.this[int]' can't be bound: it isn't an ordinary property, field, event or method.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember(ReadOnly = true)] public int B { set { } } }", "LUA004 at B: 'A.B' has no accessor that scripts could use.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember(ReadOnly = true)] public void B() { } }", "LUA004 at B: 'A.B()': ReadOnly is for a property or a field. Leave it out.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember(ReadOnly = true)] public event System.Action? B; }", "LUA004 at B: 'A.B': ReadOnly is for a property or a field. Leave it out.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Do\", ReadOnly = true)] public partial class A { }", "LUA004 at LuaInclude(\"Do\", ReadOnly = true): 'Thing.Do()': ReadOnly is for a property or a field. Leave it out.")]
    [InlineData("[LuaContract] public interface I { [LuaMember(ReadOnly = true)] int B { get; } }", "LUA004 at B: 'I.B': ReadOnly is for what scripts use, and a contract is for the host. Leave it out.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B<T>() { } }", "LUA004 at B: 'A.B<T>()' is generic. Name the types to bind it for with [LuaGeneric(typeof(...))], or TypeArguments of [LuaInclude].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(out System.Span<int> x) => x = default; }", "LUA004 at B: 'A.B(out Span<int>)': parameter 'x' is a span by reference, which isn't supported.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(in System.ReadOnlySpan<int> x) { } public void B(System.ReadOnlySpan<int> x) { } }", "LUA004 at B: 'A.B(in ReadOnlySpan<int>)': parameter 'x' is a span by reference, which isn't supported.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Threading.Tasks.Task B(System.Span<int> x) => null!; }", "LUA004 at B: 'A.B(Span<int>)' returns a task, so its parameter 'x' can't be ref, out or a Span<T>: what it gives back is read before the task is done.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Threading.Tasks.ValueTask<int> B(out int x) { x = 0; return default; } }", "LUA004 at B: 'A.B(out int)' returns a task, so its parameter 'x' can't be ref, out or a Span<T>: what it gives back is read before the task is done.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Threading.Tasks.Task<Thing> B() => null!; }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(int x, __arglist) { } }", "LUA004 at B: 'A.B(int, __arglist)' takes __arglist, which isn't supported.")]
    [InlineData("[LuaTable] public partial class S { public int X { get; set; } } [LuaObject] public partial class A { [LuaMember] public void B(System.Span<S> x) { } }", "LUA004 at B: 'A.B(Span<S>)' takes a Span<T> of 'S', which is copied, so the script's own tables would be replaced. Take a ReadOnlySpan<T>, or tables or views of them.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(System.Span<int[]> x) { } }", "LUA004 at B: 'A.B(Span<int[]>)' takes a Span<T> of 'int[]', which is copied, so the script's own tables would be replaced. Take a ReadOnlySpan<T>, or tables or views of them.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(int x) { } [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] public void B(long x) { } }", "LUA004 at B: 'A.B(int)' can't be bound: C# would call 'A.B(long)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("public class R { } public class Q : R { } public class P { public virtual R B(int x) => new(); } [LuaObject] public partial class A : P { [LuaMember] public override Q B(int x) => new(); public Q B(object x) => new(); }", "LUA004 at B: 'A.B(int)' can't be bound: C# would call 'A.B(object)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("public class P { protected virtual void B(int x) { } } [LuaObject] public partial class A : P { [LuaMember] protected override void B(int x) { } public void B(object x) { } }", "LUA004 at B: 'A.B(int)' can't be bound: C# would call 'A.B(object)' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("#pragma warning disable CS0672, CS0809\npublic class P { [System.Obsolete(\"\", true)] public virtual void B(int x) { } } [LuaObject] public partial class A : P { [LuaMember] public override void B(int x) { } public void B(params object[] x) { } }", "LUA004 at B: 'A.B(int)' can't be bound: C# would call 'A.B(params object[])' for it. Rename one, or bind a method of another name that calls it.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(params System.Collections.Generic.List<int> x) { } }", "LUA004 at B: 'A.B(params List<int>)': parameter 'x' is params, which only an array or a ReadOnlySpan<T> can be.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(params System.Span<int> x) { } }", "LUA004 at B: 'A.B(params Span<int>)': parameter 'x' is params, which only an array or a ReadOnlySpan<T> can be.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Span<int> B() => default; }", "LUA001 at B: 'Span<int>' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.Add)] public static int B(A a, out int x) => x = 0; }", "LUA005 at B: 'A.B(A, out int)': parameter 'x' can't be ref, out or params, as __add gets its operands and gives one result.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(ref LuaCallContext c) { } }", "LUA004 at B: 'A.B(ref LuaCallContext)' takes the call context, so it must return its number of results, an int.")]
    [InlineData("[LuaObject] public partial class A { [LuaProperty(\"b\")] public static int B(A a) => 0; }", "LUA004 at B: 'A.B(A)': [LuaProperty] is for a [LuaBinding] class. Mark a property [LuaMember].")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaMember] public int B; }", "LUA004 at B: 'A.B' must be static, and if it is a method take the 'Thing' first.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaMember] public static void B(int x) { } }", "LUA004 at B: 'A.B(int)' must take the 'Thing' first, or be marked [LuaMember(Static = true)] to be on the class object.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaProperty(\"b\")] public static void B(Thing x) { } }", "LUA004 at B: 'A.B(Thing)' must be a static getter, T Get(Thing self), or setter, void Set(Thing self, T value).")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.Add)] public static System.Threading.Tasks.Task<int> operator +(A a, int b) => null!; [LuaMetamethod(LuaMetamethod.Call)] public static System.Threading.Tasks.Task C(A a) => null!; }", "LUA005 at +: 'A.operator +(A, int)' returns a task, and a script can't wait inside __add. Make it a [LuaMember] method.")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.Add)] public static int B(A a) => 0; }","LUA005 at B: 'A.B(A)' must be static, take two parameters, one of them a A and return a value to be __add.")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.Lt)] public static int B(A a, A b) => 0; }", "LUA005 at B: 'A.B(A, A)' must be static, take two parameters, one of them a A and return bool to be __lt.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Colour\")] public partial class A { }", "LUA006 at LuaInclude(\"Colour\"): 'Thing' has no property, field, event or method 'Colour' that 'A' can use.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"_own\")] public partial class A { }", "LUA006 at LuaInclude(\"_own\"): 'Thing' has no property, field, event or method '_own' that 'A' can use.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Do\", Parameters = new[] { typeof(string) })] public partial class A { }", "LUA006 at LuaInclude(\"Do\", Parameters = new[] { typeof(string) }): 'Thing' has no method 'Do(string)' that 'A' can use.")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Do\"), LuaInclude(\"Size\", \"do\")] public partial class A { }", "LUA003 at LuaInclude(\"Do\"): 'Thing.Size' and 'Thing.Do()' are both 'do' to scripts. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaMarshal(typeof(Wrong))] public string B = \"\"; }", "LUA007 at B: 'Wrong' isn't an ILuaMarshaler<string>, nor a binding of that class.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { } [LuaBinding(typeof(Thing))] public partial class B { } [LuaObject] public partial class C { [LuaMember] public Thing D = new(); }", "LUA001 at D: 'Thing' has several bindings in this assembly. Pick one with [LuaMarshal].")]
    [InlineData("file partial class O { [LuaObject] public partial class A { } }", "LUA002 at A: 'O' is local to its file, where generated code can't reach it.")]
    [InlineData("[LuaObject] public partial class A { public int LuaBinding; }", "LUA002 at A: 'A' can't use the name 'LuaBinding', which a generated member has.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaMember] public static void Create(Thing t) { } }", "LUA002 at A: 'A' can't use the name 'Create', which a generated member has.")]
    [InlineData("[LuaObject, LuaBinding(typeof(Thing))] public partial class A { }", "LUA002 at A: 'A' can't be both a [LuaObject] and a [LuaBinding].")]
    [InlineData("[LuaBinding(typeof(Thing))] public abstract partial class A { }", "LUA002 at A: 'A' can't be abstract or a record, or have a constructor: it becomes a LuaObjectBinding, which the engine makes.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial record A { }", "LUA002 at A: 'A' can't be abstract or a record, or have a constructor: it becomes a LuaObjectBinding, which the engine makes.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A(int x) { public int X => x; }", "LUA002 at A: 'A' can't be abstract or a record, or have a constructor: it becomes a LuaObjectBinding, which the engine makes.")]
    [InlineData("class T { } [LuaBinding(typeof(T))] public partial class A { }", "LUA002 at A: 'A' can't be more accessible than 'T', which it binds.")]
    [InlineData("class T { } [LuaBinding(typeof(System.Collections.Generic.List<T[]>))] public partial class A { }", "LUA002 at A: 'A' can't be more accessible than 'List<T[]>', which it binds.")]
    [InlineData("file class T { } [LuaBinding(typeof(T))] partial class A { }", "LUA002 at A: 'T' is local to its file, where generated code can't reach it.")]
    [InlineData("[LuaObject] public partial class P { } [LuaObject] public partial class M : P { } [LuaBinding(typeof(M), Extends = typeof(P))] public partial class A { }", "LUA002 at A: 'A' can't extend another binding: 'M' is a [LuaObject], and scripts could get what its own binding shows through the other.")]
    [InlineData("[LuaObject] public class P { } [LuaObject] public partial class A : P { [LuaMember] public P B; }", "LUA002 at P: 'P' must be partial, so that the binding of 'P' can be added to it.")]
    [InlineData("[LuaObject] public partial class P { [LuaMember] public virtual int B => 0; } public partial class Q : P { } [LuaObject] public partial class A : Q { [LuaMember] public override int B => 1; }", "LUA003 at B: 'A.B' can't replace 'P.B', which is 'b' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override.")]
    [InlineData("public class T : Thing { } [LuaBinding(typeof(Thing)), LuaInclude(\"Size\")] public partial class P { } [LuaBinding(typeof(T), Extends = typeof(P)), LuaInclude(\"Size\", ReadOnly = true)] public partial class A { }", "LUA003 at LuaInclude(\"Size\", ReadOnly = true): 'Thing.Size' can't replace 'P: Size', which is 'size' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override.")]
    [InlineData("public class T : Thing { } [LuaBinding(typeof(Thing))] public partial class P { [LuaProperty(\"x\")] public static int X(Thing t) => 0; } [LuaBinding(typeof(T), Extends = typeof(P))] public partial class A { [LuaMember] public static void X(T t) { } }", "LUA003 at X: 'A.X(T)' can't replace 'P.X(Thing)', which is 'x' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override.")]
    [InlineData("public class A { [LuaMember] public int B; }", "LUA004 at B: 'A.B' is marked, but 'A' isn't, so scripts can't reach it. Mark the type [LuaObject], [LuaModule] or [LuaTable].")]
    [InlineData("[LuaModule] public static partial class A { }", "LUA012 at A: 'A' is static, and a module is an object that the host opens. Remove 'static': its members can stay static.")]
    [InlineData("[LuaModule] public class A { }", "LUA012 at A: 'A' must be partial, so that the library of 'A' can be added to it.")]
    [InlineData("[LuaModule] public partial class A<T> { }", "LUA012 at A: 'A' can't be a module: 'A' is generic.")]
    [InlineData("[LuaModule, LuaObject] public partial class A { }", "LUA012 at A: 'A' can't be both a [LuaModule] and something else to scripts.")]
    [InlineData("[LuaModule] public partial class A : Thing { }", "LUA012 at A: 'A' can't be abstract or a record, or have a base class: it becomes a LuaLibrary.")]
    [InlineData("[LuaModule] public partial record A { }", "LUA012 at A: 'A' can't be abstract or a record, or have a base class: it becomes a LuaLibrary.")]
    [InlineData("[LuaModule] public partial class A { public string Name => \"\"; }", "LUA012 at A: 'A' can't use the name 'Name', which a generated member has.")]
    [InlineData("[LuaModule] public partial class A { void OnInstall(LuaEngine engine, LuaTable table) { } }", "LUA012 at A: 'A.OnInstall(LuaEngine, LuaTable)' must be 'partial void OnInstall(LuaEngine engine, LuaTable table) { ... }', with no other modifier or declaration, which the module calls, or have another name.")]
    [InlineData("[LuaModule] public partial class A { private partial void OnInstall(LuaEngine engine, LuaTable table) { } }", "LUA012 at A: 'A.OnInstall(LuaEngine, LuaTable)' must be 'partial void OnInstall(LuaEngine engine, LuaTable table) { ... }', with no other modifier or declaration, which the module calls, or have another name.")]
    [InlineData("[LuaModule] public partial class A { partial void OnInstall(LuaEngine engine, LuaTable table); partial void OnInstall(LuaEngine engine, LuaTable table) { } }", "LUA012 at A: 'A.OnInstall(LuaEngine, LuaTable)' must be 'partial void OnInstall(LuaEngine engine, LuaTable table) { ... }', with no other modifier or declaration, which the module calls, or have another name.")]
    [InlineData("[LuaModule] public partial class OnInstall { }", "LUA012 at OnInstall: 'OnInstall' can't use its name, which a generated member has.")]
    [InlineData("[LuaModule] public partial class A { public int LuaFunction0(ref LuaCallContext c) => 0; }", "LUA012 at A: 'A' can't use the name 'LuaFunction0', which a generated member can have.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class LuaMethod12 { }", "LUA002 at LuaMethod12: 'LuaMethod12' can't use the name 'LuaMethod12', which a generated member can have.")]
    [InlineData("file static class F { public static int X() => 1; } [LuaModule(Type = typeof(F)), LuaInclude(\"X\")] public partial class A { }", "LUA012 at A: 'F' is local to its file, where generated code can't reach it.")]
    [InlineData("public interface I { static abstract int B(); static virtual event System.Action C { add { } remove { } } } [LuaModule(Type = typeof(I)), LuaInclude(\"B\"), LuaInclude(\"C\")] public partial class A { }", "LUA004 at LuaInclude(\"B\"): 'I.B()' can't be bound: it belongs to the types that implement 'I', and not to it.", "LUA004 at LuaInclude(\"C\"): 'I.C' can't be bound: it belongs to the types that implement 'I', and not to it.")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public void B(System.Action<object, int> c) { } }", "LUA001 at B: 'object' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaModule(Type = typeof(System.Collections.Generic.List<>))] public partial class A { }", "LUA012 at A: 'A' can only include members of a class, struct or interface that isn't an open generic.")]
    [InlineData("[LuaModule(Type = typeof(int[]))] public partial class A { }", "LUA012 at A: 'A' can only include members of a class, struct or interface that isn't an open generic.")]
    [InlineData("[LuaModule, LuaInclude(\"X\")] public partial class A { }", "LUA006 at LuaInclude(\"X\"): 'A' names no class to include members of: [LuaModule(Type = typeof(...))]. Mark its own members [LuaMember].")]
    [InlineData("[LuaModule(Type = typeof(Thing)), LuaInclude(\"Do\"), LuaInclude(\"new\")] public partial class A { }", "LUA006 at LuaInclude(\"Do\"): 'Thing' has no static property, field, event or method 'Do' that 'A' can use.", "LUA006 at LuaInclude(\"new\"): 'Thing' has no static constructor 'Thing' that 'A' can use.")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public int B => 0; [LuaMember] public static int C; }", "LUA004 at B: 'A.B' can't be in a module: a module's table would only have the value it has when the module is opened. Mark a method that gives it, or give scripts an object of a [LuaObject] class.", "LUA004 at C: 'A.C' can't be in a module: a module's table would only have the value it has when the module is opened. Mark a method that gives it, or give scripts an object of a [LuaObject] class.")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public A() { } [LuaMember(Static = true)] public static void B() { } }", "LUA004 at A: 'A.A()' can't be in a module: a module makes no objects of itself. Constructors are for a [LuaObject] class, whose class object OnInstall can put in the module.", "LUA004 at B: 'A.B()': Static is for a method of a [LuaBinding] class.")]
    [InlineData("[LuaModule] public partial class A { [LuaProperty(\"b\")] public static int B(A a) => 0; [LuaMetamethod(LuaMetamethod.Len)] public static int C(A a) => 0; }", "LUA004 at B: 'A.B(A)': [LuaProperty] is for a [LuaBinding] class. A module's table has only functions and constants.", "LUA005 at C: 'A.C(A)' can't be __len: a module is a plain table.")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public void B() { } [LuaMember(\"b\")] public const int C = 1; }", "LUA003 at B: 'A.C' and 'A.B()' are both 'b' to scripts. Give one another name.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaProperty(\"b\")] public static string? B(Thing x) => null; [LuaProperty(\"b\")] public static void C(Thing x, int v) { } }", "LUA004 at C: 'A.B(Thing)' and 'A.C(Thing, int)' must have one type, and convert it alike, to be the property 'b'.")]
    [InlineData("[LuaObject] public partial class A { [LuaMetamethod(LuaMetamethod.ToString)] public static explicit operator string(A a) => \"\"; }", "LUA005 at string: 'A.explicit operator string(A)' must be an ordinary method, or an operator such as +, to be __tostring.")]
    [InlineData("file abstract class F : ILuaMarshaler<int> { public static string Expected => \"\"; public static LuaValue ToLua(LuaEngine e, int v) => default; public static bool TryFromLua(ref LuaReading g, LuaValue v, out int r) { r = 0; return false; } } [LuaObject] public partial class A { [LuaMember, LuaMarshal(typeof(F))] public int B; }", "LUA007 at B: 'F' is local to its file, where generated code can't reach it.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.List<Thing> B = new(); }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.ICollection<int> B = null!; }", "LUA001 at B: 'ICollection<int>' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.IList<Thing> B = null!; }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.IDictionary<int[], int> B = null!; }", "LUA001 at B: 'IDictionary<int[], int>' has no Lua conversion: its keys must be strings, numbers, enums, bool or char.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaCollectionView] public System.Collections.Generic.HashSet<int> B = null!; }", "LUA001 at B: 'HashSet<int>' can't be a view: that takes a class or interface that is one IList<T> or IDictionary<TKey, TValue>, or a read-only one.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaCollectionView] public System.Collections.Immutable.ImmutableArray<int> B; }", "LUA001 at B: 'ImmutableArray<int>' can't be a view: that takes a class or interface that is one IList<T> or IDictionary<TKey, TValue>, or a read-only one.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaCollectionView(ReadOnly = true)] public System.Collections.Generic.IList<int> B = null!; }", "LUA001 at B: 'IList<int>' can't be a read-only view: that takes a class or interface that is one IReadOnlyList<T> or IReadOnlyDictionary<TKey, TValue>.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public int[] B = null!; }", "LUA009 at B: 'A.B' is copied each time a script reads it, and changes to the copy are lost. Mark it [LuaCollectionView] to give scripts the collection itself, or make it a method.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.IList<int[]> B = null!; }", "LUA009 at B: 'A.B' is a view, but its elements are collections, which are copied each time a script reads one, and changes to the copy are lost. Make the elements IList<T> or IDictionary<TKey, TValue>, which scripts can change, or read them with a method.")]
    [InlineData("public class L : System.Collections.ObjectModel.Collection<L.E> { internal enum E { } } public class M : System.Collections.ObjectModel.Collection<M.E> { enum E { } } [LuaObject] public partial class A { [LuaMember, LuaCollectionView] public L? C; [LuaMember, LuaCollectionView] public M? B; }", "LUA001 at B: 'M' can't be a view: generated code can't reach 'M.E', the type of what is in it.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.Dictionary<int[], int> B = new(); }", "LUA001 at B: 'Dictionary<int[], int>' has no Lua conversion: its keys must be strings, numbers, enums, bool or char.")]
    [InlineData("[LuaTable] public class A { }", "LUA008 at A: 'A' must be partial, so that the conversion of 'A' can be added to it.")]
    [InlineData("[LuaTable] public partial class A<T> { }", "LUA008 at A: 'A' can't be converted: 'A' is generic.")]
    [InlineData("[LuaTable] public abstract class P { } [LuaTable] public partial class A { public P? B { get; set; } }", "LUA001 at B: 'P' is abstract, so no object of it can be made from a table. Convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaTable] public partial struct K { } [LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.Dictionary<K, int> B = new(); }", "LUA001 at B: 'Dictionary<K, int>' has no Lua conversion: its keys must be strings, numbers, enums, bool or char.")]
    [InlineData("#pragma warning disable CS8714\n[LuaObject] public partial class A { [LuaMember] public System.Collections.Generic.Dictionary<long?, int> B = new(); }", "LUA001 at B: 'Dictionary<long?, int>' has no Lua conversion: its keys must be strings, numbers, enums, bool or char.")]
    [InlineData("[LuaTable] partial class A { internal required int B { get; set; } }", "LUA008 at B: 'A' can't be made from a table: 'A.B' is required, but isn't read from it. Only a public member is, or one marked [LuaMember], whose accessors are as accessible as itself.")]
    [InlineData("[LuaTable] partial class A { public required int B { get; internal set; } }", "LUA008 at B: 'A' can't be made from a table: 'A.B' is required, but isn't read from it. Only a public member is, or one marked [LuaMember], whose accessors are as accessible as itself.")]
    [InlineData("[LuaTable] public partial class A { [LuaMember, System.Obsolete(\"\", true)] public int B { get; set; } }", "LUA004 at B: 'A.B' can't be in a table: using it is an error, as it is obsolete.")]
    [InlineData("[LuaTable] public ref partial struct A { }", "LUA008 at A: 'A' is a ref struct, which can't be converted.")]
    [InlineData("[LuaTable, LuaObject] public partial class A { }", "LUA008 at A: 'A' can't be both a [LuaTable], which is copied, and an object.")]
    [InlineData("[LuaTable] public partial class A { public int LuaShape; }", "LUA008 at A: 'A' can't use the name 'LuaShape', which the conversion has.")]
    [InlineData("[LuaTable] public partial class A { public Thing B { get; set; } = new(); }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler], or leave the member out with [LuaIgnore].")]
    [InlineData("[LuaTable] public partial class A { public int B; [LuaMember(\"b\")] public int C; }", "LUA003 at C: 'A.B' and 'A.C' are both 'b' in the table. Give one another name.")]
    [InlineData("[LuaTable] public partial class A { [LuaMember] public void B() { } }", "LUA004 at B: 'A.B()' can't be in a table: only an object's own properties and fields can.")]
    [InlineData("[LuaTable] public partial class A { [LuaMember] public int B { set { } } }", "LUA004 at B: 'A.B' can't be in a table: it can't be read.")]
    [InlineData("public class P<T> { public int B { get; init; } = 1; } [LuaTable] public partial class A : P<int> { }", "LUA004 at B: 'P<int>.B' would lose its initial value when a table lacks it, as 'init' can't be skipped in a generic class. Make it 'set' or 'required', or leave it out with [LuaIgnore].")]
    [InlineData("[LuaTable] public partial class A { public A(int b) { } }", "LUA008 at b: 'A' can't be made from a table: 'b' of its constructor has neither a public property or field of that name and type, nor a default.")]
    [InlineData("[LuaTable] public partial class A { public A(int b) { } public A(string b) { } }", "LUA008 at A: 'A' can't be made from a table: it needs a constructor without parameters, or only one constructor, which takes none by reference.")]
    [InlineData("[LuaTable] public partial class A { [LuaIgnore] public required int B { get; set; } }", "LUA008 at B: 'A' can't be made from a table: 'A.B' is required, but isn't read from it. Only a public member is, or one marked [LuaMember], whose accessors are as accessible as itself.")]
    [InlineData("[LuaTable] public partial class A { [LuaExtra] public int B { get; set; } }", "LUA004 at B: 'A.B' must be a LuaTable that can be read and set, to get the other keys.")]
    [InlineData("[LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)] public partial class A { [LuaExtra] public LuaTable? B { get; set; } }", "LUA004 at B: 'A.B' can't get the other keys: 'A' refuses them.")]
    [InlineData("[LuaTable] public partial class A { [LuaExtra] public LuaTable? B { get; set; } [LuaExtra] public LuaTable? C { get; set; } }", "LUA004 at C: 'A.B' gets the other keys already.")]
    [InlineData("public class P { [LuaMember] int b = 1; public int C => b; } [LuaTable] public partial class A : P { }", "LUA004 at b: 'P.b' is marked, but 'P' isn't, so scripts can't reach it. Mark the type [LuaObject], [LuaModule] or [LuaTable].")]
    [InlineData("[LuaTable] public partial class P { [LuaMember] int b = 1; } [LuaTable] public partial class A : P { }", "LUA004 at b: 'P.b' can't be in the table of 'A', which has no access to it. Make it protected.")]
    [InlineData("[LuaTable] public class T { } [LuaTable] public partial class A { public T B { get; set; } = new(); public System.Collections.Generic.List<T>? C; }", "LUA008 at T: 'T' must be partial, so that the conversion of 'T' can be added to it.")]
    [InlineData("[LuaTableView] public struct A { }", "LUA010 at A: 'A' must be partial, so that the view of 'A' can be added to it.")]
    [InlineData("[LuaTableView] public partial struct A<T> { }", "LUA010 at A: 'A' can't be a view: 'A' is generic.")]
    [InlineData("[LuaTableView] public ref partial struct A { }", "LUA010 at A: 'A' can't be a view: it is a ref struct.")]
    [InlineData("[LuaTableView] public abstract partial class A { }", "LUA010 at A: 'A' can't be a view: it is abstract.")]
    [InlineData("[LuaTableView] public partial class A : Thing { }", "LUA010 at A: 'A' can't be a view: it has a base class.")]
    [InlineData("[LuaTableView] public partial struct A(int b) { public int B => b; }", "LUA010 at A: 'A' can't be a view: it has a primary constructor, and the generated one takes the engine and the table.")]
    [InlineData("[LuaTableView, LuaTable] public partial class A { }", "LUA010 at A: 'A' can't be both a [LuaTableView] and a [LuaTable], [LuaObject] or [LuaBinding].")]
    [InlineData("[LuaTableView] public partial class A { public int LuaView; }", "LUA010 at A: 'A' can't use the name 'LuaView', which a generated member has.")]
    [InlineData("[LuaTableView] public partial struct A { public partial Thing B { get; set; } }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaTableView] public partial struct A { [LuaMarshal(typeof(Wrong))] public partial string B { get; set; } }", "LUA007 at B: 'Wrong' isn't an ILuaMarshaler<string>, nor a binding of that class.")]
    [InlineData("[LuaTableView] public partial struct A { public partial int B { get; } [LuaMember(\"b\")] public partial int C { get; } }", "LUA003 at C: 'A.B' and 'A.C' are both 'b' in the table. Give one another name.")]
    [InlineData("[LuaTableView] public partial struct A { public static partial int B { get; } }", "LUA004 at B: 'A.B' can't be an entry of the table: it is static.")]
    [InlineData("[LuaTableView] public partial struct A { public partial int B { get; init; } }", "LUA004 at B: 'A.B' can't be an entry of the table: 'init' can't change the table later. Make it 'set', or leave it out.")]
    [InlineData("[LuaTableView] public partial class A { public required int B; }", "LUA010 at A: 'A' can't be a view: 'B' is 'required', but a table is all it is made of.")]
    [InlineData("[LuaTableView] public partial struct A { public int B { get; set; } }", "LUA010 at A: 'A' can't be a view: it is a struct with a field, event or automatic property of its own. Make it a class.")]
    [InlineData("[LuaTableView] public partial struct A { public event System.Action? B; public void C() => B?.Invoke(); }", "LUA010 at A: 'A' can't be a view: it is a struct with a field, event or automatic property of its own. Make it a class.")]
    [InlineData("[LuaTableView] public partial record struct A { }", "LUA010 at A: 'A' can't be a view: it is a record, whose ToString reads every property. A script's table could make that fail, or never end.")]
    [InlineData("[LuaTableView] public partial class A { public A(LuaEngine e, LuaTable t) { } }", "LUA010 at A: 'A' can't be a view: it has a constructor that takes an engine and a table, which is the generated one. Give yours another parameter and call that with 'this(engine, table)'.")]
    [InlineData("[LuaTableView] public partial struct A { [LuaIgnore] public partial int B { get; } }", "LUA004 at B: 'A.B' can't be an entry of the table: [LuaIgnore] and [LuaExtra] are for the members of a [LuaTable] type.")]
    [InlineData("[LuaTableView] public partial struct A { [LuaMember(ReadOnly = true)] public partial int B { get; set; } }", "LUA004 at B: 'A.B' can't be an entry of the table: it is read-only, but has a setter. Leave that out.")]
    [InlineData("[LuaTableView] public partial struct A { [LuaMember] public int B => 1; }", "LUA004 at B: 'A.B' can't be an entry of the table: only a partial property without a body can.")]
    [InlineData("[LuaTableView] public struct T { } [LuaTableView] public partial struct A { public partial T B { get; } }", "LUA010 at T: 'T' must be partial, so that the view of 'T' can be added to it.")]
    [InlineData("public delegate void D(ref int x); [LuaObject] public partial class A { [LuaMember] public event D B { add { } remove { } } }", "LUA004 at B: 'A.B': parameter 'x' of 'D' is by reference, a span or a pointer, which a Lua function can't take.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(System.Func<int, System.IntPtr> a, System.Buffers.SpanAction<char, int> b) { } }", "LUA004 at B: 'A.B(Func<int, nint>, SpanAction<char, int>)': parameter 'span' of 'SpanAction<char, int>' is by reference, a span or a pointer, which a Lua function can't take.")]
    [InlineData("public delegate System.Span<int> D(); [LuaObject] public partial class A { [LuaMember] public event D? B { add { } remove { } } }", "LUA004 at B: 'A.B': the result of 'D' is by reference, a span or a pointer, which a Lua function can't return.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public event System.Action<Thing> B { add { } remove { } } }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(System.Func<Thing> b) { } }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Action? B { get; set; } }", "LUA001 at B: 'Action' has no Lua conversion here: only events and parameters passed by value can be delegates. Use a LuaFunction, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public System.Action B() => null!; }", "LUA001 at B: 'Action' has no Lua conversion here: only events and parameters passed by value can be delegates. Use a LuaFunction, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public event System.Action<System.Action> B { add { } remove { } } }", "LUA001 at B: 'Action' has no Lua conversion here: only events and parameters passed by value can be delegates. Use a LuaFunction, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public event System.Action B { add { } remove { } } [LuaMember] public void AddB(int x) { } }", "LUA003 at AddB: 'A.B' and 'A.AddB(int)' are both 'add_b' to scripts, and an event's can't have overloads. Give one another name.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public void B(System.Action x) { } [LuaMember] public void B(System.Func<int> x) { } }", "LUA003 at B: 'A.B(Action)' and 'A.B(Func<int>)' are both 'b' to scripts, and a call with 1 argument can't tell which it means. Give one another name.")]
    [InlineData("[LuaObject] public partial class P { [LuaMember] public event System.Action B { add { } remove { } } } [LuaObject] public partial class A : P { [LuaMember] public void RemoveB() { } }", "LUA003 at RemoveB: 'A.RemoveB()' can't replace 'P.B', which is 'remove_b' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override.")]
    [InlineData("public class T { public event System.Action B { add { } remove { } } } public class U : T { } [LuaBinding(typeof(T)), LuaInclude(\"B\")] public partial class P { } [LuaBinding(typeof(U), Extends = typeof(P))] public partial class A { [LuaMember] static void AddB(U u) { } }", "LUA003 at AddB: 'A.AddB(U)' can't replace 'P: B', which is 'add_b' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override.")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, System.Obsolete(\"\", true)] public event System.Action B { add { } remove { } } }", "LUA004 at B: 'A.B' can't be bound: using it is an error, as it is obsolete.")]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaMember] public event System.Action B { add { } remove { } } }", "LUA004 at B: 'A.B' must be static, and if it is a method take the 'Thing' first.")]
    [InlineData("[LuaContract] public interface I<T> { }", "LUA013 at I: 'I' can't be a contract: it is generic.")]
    [InlineData("[LuaContract] file interface I { }", "LUA013 at I: 'I' is local to its file, where generated code can't reach it.")]
    [InlineData("[LuaContract, System.Obsolete(\"\", true)] public interface I { }", "LUA013 at I: 'I' can't be a contract: using it is an error, as it is obsolete.")]
    public void What_cant_be_bound_is_an_error_at_its_place(string source, params string[] expected)
    {
        var generation = new Generation([Prelude + source]);
        Assert.Equal(expected, generation.Refused);

        // The rest is still generated, so that this is the only error the host sees.
        Assert.DoesNotContain(generation.CompilerDiagnostics, d => d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
    }

    // Each interface is also what a bound method takes, which gives no second error.
    [Theory]
    [InlineData("[LuaContract] public interface I { static abstract int B { get; } }", "LUA013 at I: 'I' can't be a contract: 'I.B' is static and abstract, and a table has nothing for it.")]
    [InlineData("[LuaContract] public interface I { } public class ILua { }", "LUA013 at I: 'I' can't be a contract: there is a 'ILua' already, which is the name of the class generated for it.")]
    [InlineData("[LuaContract] public interface I { protected void B(); }", "LUA013 at I: 'I' can't be a contract: generated code can't use 'I.B()', which has no body.")]
    [InlineData("[LuaContract] public interface I { [System.Obsolete(\"\", true)] void B(); }", "LUA013 at I: 'I' can't be a contract: generated code can't use 'I.B()', which has no body.")]
    [InlineData("[LuaContract] public interface I { event System.Action B; }", "LUA004 at B: 'I.B' can't be in a contract: it is an event, and a table has no way to raise one.")]
    [InlineData("[LuaContract] public interface I { event System.Action B { add { } remove { } } }", "LUA004 at B: 'I.B' can't be in a contract: it is an event, and a table has no way to raise one. Leave it to its body with [LuaIgnore].")]
    [InlineData("[LuaContract] public interface I { ref readonly int this[in int b] { get; } ref int C(); ref readonly int D { get; } }", "LUA004 at this: 'I.this[in int]' can't be in a contract: it is an indexer.", "LUA004 at C: 'I.C()' can't be in a contract: it returns a reference.", "LUA004 at D: 'I.D' can't be in a contract: it returns a reference.")]
    [InlineData("[LuaContract] public interface I { T? B<T, U, V>(T? b, U? c, V? d) where U : class where V : unmanaged; }", "LUA004 at B: 'I.B<T, U, V>(T?, U?, V?)' can't be in a contract: it is generic.")]
    [InlineData("[LuaContract] public interface I { void B(out int x); void C(ref readonly int y); }", "LUA004 at B: 'I.B(out int)' can't be in a contract: a function can't assign to its parameter 'x'.", "LUA004 at C: 'I.C(ref readonly int)' can't be in a contract: a function can't assign to its parameter 'y'.")]
    [InlineData("[LuaContract] public interface I { void B(params System.ReadOnlySpan<int> x); void C(scoped System.Span<int> x); }", "LUA004 at B: 'I.B(params ReadOnlySpan<int>)' can't be in a contract: it has a span or a pointer, which a function can't take or return.", "LUA004 at C: 'I.C(scoped Span<int>)' can't be in a contract: it has a span or a pointer, which a function can't take or return.")]
    [InlineData("[LuaContract] public interface I { int B { get; init; } int C { get; protected set; } }", "LUA004 at B: 'I.B' can't be in a contract: 'init' can't change the table later. Make it 'set', or leave it out.", "LUA004 at C: 'I.C' can't be in a contract: one of its accessors isn't for all who can use it.")]
    [InlineData("[LuaContract] public interface I { [LuaIgnore] void B(); }", "LUA004 at B: 'I.B()' can't be left out of the contract: it has no body in the interface to run instead.")]
    [InlineData("public interface P { void B() { } } [LuaContract] public interface I : P { abstract void P.B(); } public interface J : P { [LuaIgnore] void C(); } [LuaContract] public interface K : J { }", "LUA004 at C: 'J.C()' can't be left out of the contract: it has no body in the interface to run instead.")]
    [InlineData("[LuaContract] public interface I { int B(Thing b); void C() { } }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaContract] public interface I { Thing? B => null; }", "LUA001 at B: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler], or leave the member to its body with [LuaIgnore].")]
    [InlineData("[LuaContract] public interface I { System.Threading.Tasks.Task B { get; } System.Threading.Tasks.Task<Thing> D(); void C(System.Action x); }", "LUA001 at C: 'Action' has no Lua conversion here: only events and parameters passed by value can be delegates. Use a LuaFunction, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].", "LUA001 at B: 'Task' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].", "LUA001 at D: 'Thing' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].")]
    [InlineData("[LuaContract] public interface I { int B { get; } [LuaMember(\"b\")] int C(); [LuaMember(\"b\")] void D(); }", "LUA003 at C: 'I.B' and 'I.C()' are both 'b' in the table. Give one another name.", "LUA003 at D: 'I.B' and 'I.D()' are both 'b' in the table. Give one another name.")]
    [InlineData("[LuaTable] public class T { } [LuaContract] public interface I { T B(); int C { get; set; } }", "LUA008 at T: 'T' must be partial, so that the conversion of 'T' can be added to it.")]
    [InlineData("public interface P<T> { void M(T x); void M(int x); } [LuaContract] public interface I : P<int> { }", "LUA013 at I: 'I' can't be a contract: 'P<int>.M(int)' is more than one member, which generated code can't tell apart.")]
    [InlineData("[LuaContract] public interface I { void operator +=(int x); }", "LUA013 at I: 'I' can't be a contract: generated code can't use 'I.operator +=(int)', which has no body.")]
    [InlineData("[LuaContract] public interface I { void B(__arglist); }", "LUA013 at I: 'I' can't be a contract: generated code can't use 'I.B(__arglist)', which has no body.")]
    [InlineData("[LuaContract] public unsafe interface I { void B(int* x); }", "LUA004 at B: 'I.B(int*)' can't be in a contract: it has a span or a pointer, which a function can't take or return.")]
    [InlineData("[LuaContract] public interface I { [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] string B(LuaValue x) => \"\"; string B(double x) => \"\"; }", "LUA004 at B: 'I.B(double)' can't be in a contract: a call of it is one of 'I.B(LuaValue)' to C#, which has a higher [OverloadResolutionPriority]. Leave it to its body with [LuaIgnore].")]
    public void What_cant_be_a_contract_is_one_error(string source, params string[] expected)
    {
        var generation = new Generation([Prelude + source + " [LuaObject] public partial class User { [LuaMember] public void Use(I i, I?[] all) { } }"]);
        Assert.Equal(expected, generation.Refused);
        Assert.DoesNotContain(generation.CompilerDiagnostics, d => d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("[LuaContract] public interface I { }")]
    [InlineData("namespace N { partial class @class { [LuaContract] protected internal interface @event { int @is { get; set; } int Engine { get; } void Table(int @base, string @class); void Equals(); string ToString(); [LuaIgnore] bool Equals(object? x) => false; int Call(int found) => 1; } } }")]
    [InlineData("public interface P { int B { get; } void C(); } public interface Q { int B { get; } void C(); } [LuaContract] public interface I : P, Q { new int B { get; } int C(int x); }")]
    [InlineData("public interface P<T> { T B(T b); T? C { get; set; } } [LuaContract] public interface I : P<string>, P<int> { string P<string>.B(string b) => b; }")]
    [InlineData("public interface P { void B(); } public interface Q : P { void P.B() { } } public interface R : P { } [LuaContract] public interface I : R, Q { }")]
    [InlineData("public interface P { protected void B() { } private void C() { } sealed void D() { } static void E() { } static virtual int F => 1; } [LuaContract] public interface I : P { int G { get => 1; private set { } } }")]
    [InlineData("[LuaContract] public interface I { [System.Obsolete] int B { get; } [System.Obsolete] void C() { } [System.Obsolete(\"\", true)] void D() { } I? E(I? i, I[] all, System.Collections.Generic.Dictionary<string, I?> named); }")]
    [InlineData("[LuaContract] public interface I { [LuaMarshal(typeof(Hiding))] Thing B { get; set; } [return: LuaMarshal(typeof(Hiding))] Thing C([LuaMarshal(typeof(Hiding))] Thing? c); [LuaCollectionView] System.Collections.Generic.IReadOnlyList<int> D { get; } }")]
    [InlineData("[LuaContract] public interface I : System.IFormattable { string System.IFormattable.ToString(string? format, System.IFormatProvider? provider) => \"\"; }")]
    [InlineData("[LuaContract] public interface I { [LuaIgnore] int this[int i] => i; [LuaIgnore] System.Threading.Tasks.Task B() => System.Threading.Tasks.Task.CompletedTask; [LuaIgnore] T C<T>(T x) => x; }")]
    [InlineData("[LuaContract] public interface Item { } [LuaContract] public interface ITEM { }")]
    [InlineData("public partial class M { [LuaContract] public interface I { } } public partial class N : M { [LuaContract] public new interface I { } }")]
    [InlineData("[LuaContract] interface I { void B(); } [LuaObject] partial class U { [LuaMember] internal I? C; [LuaMember] internal event System.Action<I>? D { add { } remove { } } } [LuaTable] partial class T { public int E { get; set; } }")]
    [InlineData("[LuaContract] public interface I { int B { set { } } int C { get => 1; set { } } }")]
    [InlineData("public interface P<T> { void M(T x) { } }\n#nullable disable\npublic interface Q : P<string> { }\n#nullable enable\n[LuaContract] public interface I : Q, P<string> { }")]
    [InlineData("public interface P { [LuaMember(\"x\")] void B(); [LuaIgnore] void C() { } } [LuaContract] public interface I : P { }")]
    [InlineData("public interface P { event System.Action B; } [LuaContract] public interface I : P { [LuaIgnore] event System.Action P.B { add { } remove { } } }")]
    [InlineData("[LuaContract] public interface I { void operator +=(int x) { } [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] string B(LuaValue x); string B(double x); }")]
    public void Unusual_contracts_compile(string source)
    {
        var generation = new Generation([Prelude + source]);
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
    }

    // The host's contract extends this interface of another assembly.
    [Theory]
    [InlineData("void C() { } protected internal void B() { }", null)]
    [InlineData("void C() { } internal int B { get => 1; set { } }", null)]
    [InlineData("void C() { } int B { get => 1; protected internal set { } }", null)]
    [InlineData("[Looah.LuaMember(ReadOnly = true)] int B { get; }", null)] // the host couldn't take it out
    [InlineData("void C() { } protected internal void B();", "P.B()")]
    [InlineData("int B { get; internal set; }", "P.B")]
    public void Another_assemblys_members_are_used_if_the_host_can(string members, string? refused)
    {
        var generation = new Generation(
            ["[Looah.LuaContract] public interface I : P { void D() { } }"], library: "public interface P { " + members + " }");
        Assert.Equal(refused is null ? [] : [$"LUA013 at I: 'I' can't be a contract: generated code can't use '{refused}', which has no body."], generation.Refused);
        Assert.DoesNotContain(generation.CompilerDiagnostics, d => refused is null || d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("[LuaTableView] public partial struct A { public partial Missing B { get; } public partial int C { get; } }")]
    [InlineData("[LuaTableView] public partial struct A { public partial System.Collections.Generic.List<Missing[]> B { get; } public partial int C { get; } }")]
    [InlineData("[LuaContract] public interface A { Missing B(); int C { get; } } [LuaObject] public partial class D { [LuaMember] public void E(A a) { } }")]
    public void A_type_that_isnt_there_is_no_error_in_generated_code(string source)
    {
        var generation = new Generation([Prelude + source]);
        Assert.Empty(generation.Refused);
        Assert.NotEmpty(generation.CompilerDiagnostics);
        Assert.DoesNotContain(generation.CompilerDiagnostics, d => d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void A_member_can_pick_one_of_several_bindings()
    {
        var generation = new Generation([Prelude + """
            [LuaBinding(typeof(Thing))] public partial class A { }
            [LuaBinding(typeof(Thing))] public partial class B { }
            [LuaObject] public partial class C { [LuaMember, LuaMarshal(typeof(B))] public Thing D = new(); }
            """]);
        Assert.Empty(generation.Refused);
        Assert.Contains("Engine.Binding<global::B>().ToLua(self.D)", generation.Text, StringComparison.Ordinal);
    }

    // Members with the names of the runtime's, a private view, names that differ only in case, and an ambiguous interface.
    [Theory]
    [InlineData("[LuaBinding(typeof(Thing))] public partial class A { [LuaProperty(\"engine\")] static new string Engine(Thing t) => \"\"; [LuaProperty(\"self\")] static Thing Self(Thing t) => t; [LuaMember] static int Argument(Thing t, Thing u) => 0; }")]
    [InlineData("partial class Shop { [LuaBinding(typeof(Thing))] private partial class View { } } [LuaBinding(typeof(Thing))] public partial class All { } [LuaObject] public partial class A { [LuaMember] public Thing B = new(); }")]
    [InlineData("[LuaObject] public partial class Item { } [LuaObject] public partial class ITEM { }")]
    [InlineData("public interface I { int Count { get; } } public interface J { int Count { get; } } public interface K : I, J { } [LuaBinding(typeof(K)), LuaInclude(\"Count\")] public partial class A { }")]
    [InlineData("class T { } [LuaBinding(typeof(T))] partial class A { }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaMarshal(typeof(Hiding))] public Thing B = new(); [LuaMember] public Thing?[] C([LuaMarshal(typeof(Hiding))] Thing? t) => new[] { t }; } [LuaBinding(typeof(Thing))] public partial class B { }")]
    [InlineData("[LuaTable] public partial class A { } [LuaTable] public partial class B : A { public new int GetHashCode; public int @class; public int m0, keys, table, value, result, reading; }")]
    [InlineData("[LuaTable] partial struct A { public int B; int c; public A(int c) { B = 0; this.c = c; } public int C => c; } class O { }")]
    [InlineData("[LuaTable] public partial record A(string? B = \"x\\n\", double C = double.NaN, float D = -1.5f, decimal E = 1.1m, long F = long.MinValue, char G = '\\'', System.DayOfWeek H = System.DayOfWeek.Friday, int? I = 3, int? J = null, System.DayOfWeek K = (System.DayOfWeek)(-1), ulong L = ulong.MaxValue);")]
    [InlineData("[LuaTable] public partial class A { public required string B { get; init; } public string? C { get; init; } public int D { get; init; } public int? E { get; init; } [System.Obsolete] public int F { get; set; } }")]
    [InlineData("[LuaTable] public partial class A { public A(string name = \"x\") { Name = name; } public required string Name { get; set; } [System.Obsolete(\"\", true)] public int B { get; set; } }")]
    [InlineData("[LuaTable] partial class A { [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public A(string name) { Name = name; } public required string Name { get; init; } internal required int B { get; set; } }")]
    [InlineData("public class P { public int X { get; set; } public int Y { get; set; } } [LuaTable] public partial class A : P { private new string X = \"\"; public new void Y() { X = X + \"\"; } }")]
    [InlineData("[LuaTable] public abstract class P { [LuaMember(\"hp\")] public int Health { get; set; } } [LuaTable] public partial class A : P { }")]
    [InlineData("[LuaTableView] partial struct @class { public partial int @event { get; set; } public partial int engine { private get; set; } public partial int value { get; set; } public partial int table { get; } }")]
    [InlineData("[LuaTableView] public partial class A { public virtual partial int B { get; set; } public partial int C { get; } public partial int C => 1; int _d; public A(LuaEngine engine, LuaTable table, int d) : this(engine, table) { _d = d; } public int D => _d; }")]
    [InlineData("[LuaTableView] public partial struct A { public partial int B { get; } } public partial struct A { public partial int C { get; } public event System.Action D { add { } remove { } } }")]
    [InlineData("[LuaTableView] public partial struct V { } [LuaTable] public partial struct A { public V B; public V? C { get; init; } public V D { get; init; } }")]
    [InlineData("[LuaTableView] public partial struct A { static int _a; [System.Obsolete] public readonly partial int B { get; } public partial int C { readonly get; set; } public static int D => _a++; }")]
    [InlineData("partial class O { [LuaTableView] private partial struct A { public partial A? B { get; set; } public partial System.Collections.Generic.Dictionary<string, A?> C { get; set; } } }")]
    [InlineData("[LuaTableView] public partial struct A { public partial Thing B { get; set; } public partial System.Collections.Generic.IList<Thing?> C { get; set; } } [LuaBinding(typeof(Thing))] public partial class T { }")]
    [InlineData("[LuaObject] public partial class P { [LuaMember] public P() { } [LuaMember] public static int Count => 0; [LuaMember] public static void Do() { } } [LuaObject] public partial class A : P { [LuaMember] public A() { } [LuaMember] public int Count2 => 0; [LuaMember(\"count\")] public int Own => 0; [LuaMember] public new static void Do() { } }")]
    [InlineData("[LuaObject] [method: LuaMember] public partial class A(int b) { public int B => b; }")]
    [InlineData("public class T : Thing { public static int New; public int Count; } public class S : Thing { public static int Count; } [LuaBinding(typeof(S)), LuaInclude(\"Count\"), LuaInclude(\"new\")] public partial class P { } [LuaBinding(typeof(T)), LuaInclude(\"new\", \"make\"), LuaInclude(\"New\"), LuaInclude(\"Count\")] public partial class A { }")]
    [InlineData("[LuaObject] public partial class @new { [LuaMember] public @new(int @class) { } [LuaMember] public static int @event; [LuaMember, LuaGeneric(typeof(@new))] public static T @is<T>(T @as) => @as; }")]
    [InlineData("public class P { public virtual T? B<T>(int x) where T : class => null; } [LuaObject] public partial class A : P { [LuaMember, LuaGeneric(typeof(A))] public override T? B<T>(int x) where T : class => null; public void B(object x) { } public T? B<T>(object x) => default; }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int), typeof(int[]), typeof(string))] public void B<T, U, V>() where T : unmanaged, System.IComparable<T> where U : System.Collections.Generic.IEnumerable<T> where V : notnull { } }")]
    [InlineData("partial class O { [LuaEnum] protected internal enum E : long { A = long.MinValue, @class = -1 } static partial class I { [LuaEnum] private enum E { } } }")]
    [InlineData("[LuaEnum] public enum Item { } [LuaEnum] public enum ITEM { }")]
    [InlineData("public partial class M { [LuaEnum] public enum State { A } } public partial class N : M { [LuaEnum] public new enum State { B } }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(int))] public void B<T>(int x) { } public void B<T>(T x) { } [LuaMember] public void C(int x) { } public void C(in int x) { } [LuaMember] public void D(in int x) { } public void D(int x) { } }")]
    [InlineData("public interface I { static abstract int X { get; } static abstract I operator +(I a, I b); } public interface J : I { static int I.X => 1; static I I.operator +(I a, I b) => a; } public interface K : J { } [LuaBinding(typeof(K))] public partial class C { } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(J)), LuaGeneric(typeof(I[]))] public void B<T>() { } }")]
    [InlineData("public static class R { public interface IEntry<T> { } public class E : IEntry<E> { } } public static class R<T> { public interface IEntry { } } public class F : R<F>.IEntry { } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(R.E))] public void B<T>() where T : R.IEntry<T> { } [LuaMember, LuaGeneric(typeof(F))] public void C<T>() where T : R<T>.IEntry { } }")]
    [InlineData("public struct S { public required int X; } public enum G { } [LuaObject] public partial class A { [LuaMember, LuaGeneric(typeof(S))] public void B<T>() where T : struct { } [LuaMember, LuaGeneric(typeof(int)), LuaGeneric(typeof(int?)), LuaGeneric(typeof(G)), LuaGeneric(typeof(Thing))] public void C<T>() where T : new() { } }")]
    [InlineData("public class T { public string Do() => \"\"; public static string Do(int x) => \"\"; } public class U : T { } [LuaBinding(typeof(T)), LuaInclude(\"Do\", Parameters = new[] { typeof(int) })] public partial class A { } [LuaBinding(typeof(U), Extends = typeof(A)), LuaInclude(\"Do\", Parameters = new System.Type[0], TypeArguments = new System.Type[0])] public partial class B { }")]
    [InlineData("public interface I { static int B => 1; static void C() { } static virtual void D() { } } [LuaBinding(typeof(I)), LuaInclude(\"B\"), LuaInclude(\"C\")] public partial class A { }")]
    [InlineData("[LuaObject] public partial class A { private delegate string? D(A? engine, string[] self, params int[] c); [LuaMember] private event D? @event { add { } remove { } } [LuaMember] static event D? S { add { } remove { } } }")]
    [InlineData("public interface I { event System.Action? B; } public interface J { event System.Action? B; } public interface K : I, J { } [LuaBinding(typeof(K)), LuaInclude(\"B\")] public partial class A { }")]
    [InlineData("public class T { public event System.EventHandler? B { add { } remove { } } public static event System.EventHandler<int>? C { add { } remove { } } } public class U : T { public new event System.Action? B { add { } remove { } } } [LuaBinding(typeof(U)), LuaInclude(\"B\", \"hit\"), LuaInclude(\"C\")] public partial class A { [LuaMember] static event System.Action? D { add { } remove { } } }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public A(System.Action a) { } [LuaMember] public void B(System.Predicate<A?>? b, System.Comparison<System.DayOfWeek?> c, [LuaMarshal(typeof(M))] System.Action d) { } [LuaMember, LuaGeneric(typeof(int)), LuaGeneric(typeof(string))] public void C<T>(System.Func<T, T> c) { } [LuaMetamethod(LuaMetamethod.Call)] public static void D(A a, System.Action<LuaValue> d) { } } public struct M : ILuaMarshaler<System.Action> { public static string Expected => \"\"; public static LuaValue ToLua(LuaEngine engine, System.Action value) => default; public static bool TryFromLua(ref LuaReading reading, LuaValue value, out System.Action result) { result = () => { }; return true; } }")]
    [InlineData("partial class O { [LuaModule(\"\")] private partial class @class : LuaLibrary { public @class(int self) { _self = self; } readonly int _self; [LuaMember] readonly int @event = 1; [LuaMember] int @is(int self, ref LuaTable? table) => self + _self; [LuaMember] event System.Action? table { add { } remove { } } [LuaMember] string engine(params string[] c) => \"\"; void OnInstall() { } } }")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public const string? B = null; [LuaMember] public const System.DayOfWeek C = System.DayOfWeek.Friday; [LuaMember] public static readonly int[] D = [1]; [LuaMember, LuaMarshal(typeof(Hiding))] public readonly Thing E = new(); [LuaMember, System.Obsolete] public void F() { } }")]
    [InlineData("public interface I { static int B(int x) => x; static readonly int C = 1; } public struct S { public static void D() { } public void E() { } } [LuaModule(Type = typeof(I)), LuaInclude(\"B\"), LuaInclude(\"C\")] public partial class A { } [LuaModule(Type = typeof(S)), LuaInclude(\"D\")] public partial class M { } [LuaModule(Type = null)] public partial class N { }")]
    [InlineData("[LuaModule] public partial class A { [LuaMember] public A B(A? a) => this; } [LuaBinding(typeof(A))] public partial class C { }")]
    [InlineData("[LuaModule] public partial class Item { } [LuaModule] public partial class ITEM { }")]
    public void Unusual_code_is_bound(string source)
    {
        var generation = new Generation([Prelude + source]);
        Assert.Empty(generation.Refused);
        Assert.Empty(generation.CompilerDiagnostics);
    }

    // The compiler's errors, but the generator must go on and bind the other classes.
    [Theory]
    [InlineData("[LuaObject] public partial class B { [LuaProperty(\"x\")] public int X { get; set; } }")]
    [InlineData("[LuaObject] public partial class B { [LuaMetamethod(LuaMetamethod.Len)] public int X; }")]
    [InlineData("[LuaObject] public partial class B { } [LuaObject] public partial class B { }")]
    [InlineData("public class T : Thing { } [LuaBinding(typeof(Thing), Extends = typeof(D))] public partial class B { } [LuaBinding(typeof(T), Extends = typeof(B))] public partial class D { }")]
    [InlineData("[LuaObject] public partial class B { [field: LuaMember] public int X { get; set; } }")]
    [InlineData("[LuaTableView] public interface B { int X { get; } }")]
    [InlineData("[LuaTableView] public partial struct B { public partial int this[int i] { get; } public partial ref int X { get; } }")]
    [InlineData("[LuaTableView] public partial struct B { public partial int X { get; set; } public partial int }")]
    public void A_misplaced_attribute_leaves_the_other_classes_bound(string source) =>
        Assert.Contains("class A : ", new Generation([Prelude + "[LuaObject] public partial class A { } " + source]).Text, StringComparison.Ordinal);

    [Theory]
    [InlineData("[LuaObject] public partial class Player { [LuaMember] public virtual int B { get; set; } } [LuaBinding(typeof(C)), LuaInclude(\"B\")] public partial class A { } public class C : Player { public override int B { get => 1; } }", "canWrite: true")]
    [InlineData("[LuaBinding(typeof(C)), LuaInclude(\"B\")] public partial class A { } public class C { public int B { get; internal set; } }", "DefineProperty(\"b\", 0);")]
    public void A_setter_is_scripts_if_it_is_users(string source, string expected) =>
        Assert.Contains(expected, new Generation([Prelude + source]).Text.Split("partial class A :")[1], StringComparison.Ordinal);

    [Theory]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public Missing B; }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember( ] public int B; }")]
    [InlineData("[LuaBinding(typeof(Missing))] public partial class A { }")]
    [InlineData("[LuaBinding] public partial class A { }")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude] public partial class A { [LuaProperty] public static int B(Thing t) => 0; [LuaMetamethod] static void C() { } }")]
    [InlineData("[LuaObject] public partial class A { [LuaMember, LuaGeneric(null), LuaGeneric(typeof(Missing)), LuaGeneric(typeof(void)), LuaGeneric()] public void B<T>() { } [LuaMember, LuaGeneric((System.Type)null)] public void C<T>() { } }")]
    [InlineData("[LuaBinding(typeof(Thing)), LuaInclude(\"Do\", TypeArguments = new System.Type[] { null }), LuaInclude(\"new\", Parameters = new[] { typeof(Missing) })] public partial class A { }")]
    [InlineData("[LuaEnum] public class A { } [LuaObject] public enum E { B = Missing, B, } [LuaEnum] public enum F { B = Missing, B, }")]
    [InlineData("[LuaObject(1)] public partial class A { [LuaMember, LuaMarshal(null)] public int B; [LuaMember] public void (int")]
    [InlineData("[LuaObject] public partial class A { [LuaMember] public event int B; [LuaMember] public event Missing C; [LuaMember] public void D(System.Action<Missing> d) { } [LuaMember] public event System.Action; }")]
    [InlineData("[LuaModule(1, Type = typeof(Missing)), LuaInclude(\"X\")] public partial class A : Missing { [LuaMember] public Missing B() => null; partial void OnInstall(Missing x, LuaTable table) { } }")]
    [InlineData("[LuaModule] public partial class A { partial int OnInstall(LuaEngine x, LuaTable table); [LuaMember] public readonly Missing X; } [LuaModule] public struct B { }")]
    public void Code_that_doesnt_compile_gives_errors_and_no_crash(string source) =>
        Assert.NotEmpty(new Generation([Prelude + source]).CompilerDiagnostics);
}
