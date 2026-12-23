namespace Looah;

/// <summary>
/// Reports a table that only a library's functions refer to, where the engine can't see it: a script could fill it.
/// </summary>
internal sealed class HeldTable(LuaTable table) : ILuaMemoryHolder
{
    public void MeasureMemory(LuaMemoryMeter meter) => meter.Add(table);
}
