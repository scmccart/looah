using System.ComponentModel;

namespace Looah.CompilerServices;

/// <summary>
/// For looah's compilers only. Where one instruction of compiled code last found its string key (speed-up-compiled-code D1). It is only a hint, tested
/// at each use, and holds numbers rather than a <see cref="Looah.Shape"/>, so it keeps no layout from being collected.
/// </summary>
/// <remarks>A site belongs to one instruction with one constant key, in a function of one engine.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct FieldSite
{
    /// <summary>The <see cref="Looah.Shape.Id"/> of tables that have the key in slot <see cref="Index"/>, or 0.</summary>
    internal int Shape;

    /// <summary>The slot in a table of <see cref="Shape"/>. If that is 0, the node that had the key in a table with nodes.</summary>
    internal int Index;

    /// <summary>The <see cref="Looah.Shape.Id"/> of tables that don't have the key, or 0.</summary>
    internal int Absent;

    /// <summary>
    /// The one before <see cref="Absent"/>: a method inherited from a base class is looked for in the object and in its
    /// class first.
    /// </summary>
    internal int AbsentBefore;
}
