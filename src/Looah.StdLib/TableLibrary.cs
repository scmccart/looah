namespace Looah;

/// <summary>
/// Lua 5.1's <c>table</c> table (§5.5), on the runtime's public API (host-ports R9), with 5.1.5's compiled-in extras
/// <c>foreach</c>, <c>foreachi</c>, <c>getn</c> and <c>setn</c>. Access is raw, as in PUC-Rio (add-table-and-math-libraries
/// D1).
/// </summary>
internal sealed class TableLibrary : LuaLibrary
{
    public override string Name => "table";

    public override void Install(LuaEngine engine)
    {
        var t = engine.CreateTable(0, 10);
        engine.Globals[engine.CreateString("table")] = t;
    }
}
