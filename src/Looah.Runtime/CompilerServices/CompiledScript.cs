using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Looah.CompilerServices;

/// <summary>
/// A script that was compiled at build time (add-build-time-lua D2). The code that looah generates for a class marked
/// <see cref="LuaScriptsAttribute"/> derives from this; nothing else should.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CompiledScript
{
    /// <summary>The script's source text.</summary>
    public abstract ReadOnlySpan<byte> Source { get; }

    /// <summary>
    /// What the generated functions were made from (<see cref="Frontend.Ir.ProtoFingerprint"/>), or 0 if there are none.
    /// </summary>
    public virtual ulong Fingerprint => 0;

    /// <summary>Gives each generated function to <paramref name="functions"/>.</summary>
    public virtual void Bind(CompiledFunctions functions)
    {
    }
}

/// <summary>
/// The functions of a script that is being loaded, in the order in which they start in its source. For generated code only.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledFunctions
{
    // For each function its CompiledData, its delegate and its CompiledCode, with the headers of their arrays.
    private const int SizePerFunction = 240;

    private readonly List<LuaProto> _protos = [];
    private readonly List<(LuaProto Proto, CompiledFunction Code, bool[] Entries)> _bound = [];
    private long _size;

    internal CompiledFunctions(LuaProto main) => AddWithChildren(main);

    private void AddWithChildren(LuaProto proto)
    {
        _protos.Add(proto);
        foreach (var child in proto.Protos)
        {
            AddWithChildren(child);   // no deeper than the parser's nesting limit
        }
    }

    internal LuaValue[] ConstantsOf(int index) => _protos[index].Constants;

    /// <summary>Gives function <paramref name="index"/> its code.</summary>
    /// <param name="index">The function.</param>
    /// <param name="code">The code, a method of its <see cref="CompiledData"/>.</param>
    /// <param name="entries">For each instruction, from the low bit of the first byte on, whether the code can be entered there.</param>
    public void Add(int index, CompiledFunction code, ReadOnlySpan<byte> entries)
    {
        ArgumentNullException.ThrowIfNull(code);
        var proto = _protos[index];
        var pcs = new bool[proto.Code.Length];
        for (var pc = 0; pc < pcs.Length; pc++)
        {
            pcs[pc] = (entries[pc >> 3] & (1 << (pc & 7))) != 0;
        }

        _bound.Add((proto, code, pcs));
        _size += SizePerFunction + pcs.Length + ((code.Target as CompiledData)?.Sites.Length ?? 0) * Unsafe.SizeOf<FieldSite>();
    }

    /// <summary>
    /// Lets the functions run their code, if what was made for them fits in <paramref name="room"/>. It has it back when
    /// all of them are collected.
    /// </summary>
    internal bool TryBind(CompiledRoom room)
    {
        if (!room.TryTake(_size))
        {
            return false;
        }

        var lease = new CompiledLease(room, _size);
        foreach (var (proto, code, entries) in _bound)
        {
            proto.Compiled = new CompiledCode(code, entries, lease);
        }

        return true;
    }
}
