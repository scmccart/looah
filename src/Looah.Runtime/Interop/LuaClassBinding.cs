namespace Looah;

/// <summary>
/// The class side of a binding: its static members, on the one userdata that is its class object (D-092). The userdata's
/// object is the binding itself, which no script can make another of, so a class object can't be forged.
/// </summary>
internal sealed class LuaClassBinding(LuaObjectBinding instances)
    : LuaObjectBinding<LuaObjectBinding>(instances.Engine, "class " + instances.TypeName, identity: false)
{
    protected override LuaValue GetProperty(LuaObjectBinding self, int id) => self.ReadStatic(id);

    protected override void SetProperty(LuaObjectBinding self, int id, LuaAssignment value) => self.AssignStatic(id, value);
}
