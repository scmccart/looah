namespace Looah;

/// <summary>
/// Lua 5.1's <c>math</c> table (§5.6), with 5.1.5's <c>math.mod</c>. <c>random</c> and <c>randomseed</c> draw from
/// the engine's generator, <c>LuaEngine.Random</c>, so a seed fixes every draw (add-table-and-math-libraries D5).
/// </summary>
internal sealed class MathLibrary : LuaLibrary
{
    public override string Name => "math";

    public override void Install(LuaEngine engine)
    {
        var m = engine.CreateTable(0, 32);
        engine.Globals[engine.CreateString("math")] = m;
    }
}
