namespace Looah.Generators.Tests;

/// <summary>Which members become views, and what scripts do with them (collection-views; D-088). Camp is in Samples.cs.</summary>
public sealed class GeneratedViewTests
{
    private readonly LuaEngine _engine = new();

    public GeneratedViewTests()
    {
        _engine.Globals[_engine.CreateString("camp")] = _engine.Binding<Camp.LuaBinding>().ToLua(Camp);
        _engine.Globals[_engine.CreateString("player")] = _engine.Binding<Player.LuaBinding>().ToLua(new Player());
    }

    private Camp Camp { get; } = new();

    private LuaFunction Load(string source) => ((LuaLoadResult.Loaded)_engine.Load(source, "=test")).Function;

    private T Run<T>(string source) => _engine.Invoke<T>(Load(source));

    private void Run(string source) => _engine.Call(Load(source));

    private string Error(string source) => Assert.Throws<LuaException>(() => Run(source)).Message;

    [Fact]
    public void Scripts_change_the_hosts_collections()
    {
        var notes = Camp.Notes;
        Run("camp.notes[1] = 'z' camp.notes[#camp.notes + 1] = 'c' camp.guests[1] = player camp.log[2] = nil camp.slots[3] = 9 camp.prices.lamp = 5 camp.prices.rope = nil");
        Assert.Same(notes, Camp.Notes);
        Assert.Equal(["z", "b", "c"], notes);
        Assert.Single(Camp.Guests);
        Assert.Equal(["x", null], Camp.Log!);
        Assert.Equal([1, 2, 9], Camp.Slots);
        Assert.Equal([new("lamp", 5)], Camp.Prices);
        Assert.Equal(3, Run<int>("return camp.grid[2][1]"));
        Run("camp.grid[2][2] = 4");
        Assert.Equal([3, 4], Camp.Grid[1]);
    }

    [Fact]
    public void Read_only_views_only_read()
    {
        Assert.Equal("no fire", Run<string>("return camp.rules[1]"));
        Assert.Equal("red", Run<string>("return camp.moods[1]"));
        Assert.Equal("test:1: [1] of read-only list can't be assigned: scripts can only read it", Error("camp.rules[1] = 'x'"));
        Assert.Equal("test:1: [1] of read-only dictionary can't be assigned: scripts can only read it", Error("camp.moods[1] = 'x'"));
        Assert.Equal("test:1: bad argument #1 to 'is_notes' (list expected, got userdata)", Error("camp:is_notes(camp.rules)"));
    }

    [Fact]
    public void Tables_and_views_are_accepted_for_each_other()
    {
        Assert.True(Run<bool>("return camp:is_notes(camp.notes)"));
        Assert.Equal(3, Run<int>("return camp:count_copy(camp.notes, camp.prices)"));
        Assert.Equal(1, Run<int>("return camp:count_copy(camp.rules, nil)"));
        Assert.Equal("end", Run<string>("return camp:split({ 'p' })[2]"));
        Assert.Equal(3, Run<int>("return #camp:split(camp.notes)"));
        Run("camp.notes = { 'new' } camp.slots = { 7 } camp.prices = { x = 1 } camp.log = nil");
        Assert.Equal(["new"], Camp.Notes);
        Assert.Equal([7], Camp.Slots);
        Assert.Equal([new("x", 1)], Camp.Prices);
        Assert.Null(Camp.Log);
        Assert.Equal("test:1: 'log' of Camp can't be a table: a view of a ObservableCollection`1 or nil was expected", Error("camp.log = { 'x' }"));
    }

    [Fact]
    public void A_table_can_have_views_in_it()
    {
        Run("local c = camp.current c.nights[1] = 5 c.extras:insert('towel')");
        Assert.Equal([5], Camp.Current.Nights);
        Assert.Equal(["towel"], Camp.Current.Extras);
        Run("camp.current = { nights = { 1, 2 } }");
        Assert.Equal([1, 2], Camp.Current.Nights);
    }
}
