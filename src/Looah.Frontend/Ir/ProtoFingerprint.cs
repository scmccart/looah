namespace Looah.Frontend.Ir;

/// <summary>
/// Tells whether code generated at build time belongs to what the runtime's front end makes of the same source
/// (add-build-time-lua D2). It covers all that generated code relies on, in a function and those inside it, but no names
/// and lines, which it never sees.
/// </summary>
internal static class ProtoFingerprint
{
    /// <summary>
    /// The version of what generated code may call and how. Raise it when a helper that generated code calls changes its
    /// meaning, or an instruction does: assemblies built before then run their scripts interpreted.
    /// </summary>
    private const uint Contract = 1;

    /// <summary>The fingerprint of a chunk.</summary>
    public static ulong Of(Proto main)
    {
        var hash = 14695981039346656037UL;
        Add(ref hash, Contract);
        Function(ref hash, main);
        return hash;
    }

    private static void Function(ref ulong hash, Proto proto)
    {
        Add(ref hash, (uint)proto.NumParams);
        Add(ref hash, (uint)proto.Varargs);
        Add(ref hash, (uint)proto.MaxStackSize);
        Add(ref hash, (uint)proto.Code.Length);
        foreach (var i in proto.Code)
        {
            Add(ref hash, i);
        }

        Add(ref hash, (uint)proto.Constants.Length);
        foreach (var constant in proto.Constants)
        {
            Constant(ref hash, constant);
        }

        Add(ref hash, (uint)proto.Upvalues.Length);
        foreach (var upvalue in proto.Upvalues)
        {
            Add(ref hash, ((uint)upvalue.Index << 1) | (upvalue.InStack ? 1u : 0));
        }

        Add(ref hash, (uint)proto.Protos.Length);
        foreach (var child in proto.Protos)
        {
            Function(ref hash, child);   // no deeper than the parser's nesting limit
        }
    }

    private static void Constant(ref ulong hash, LuaConstant constant)
    {
        switch (constant)
        {
            case LuaConstant.Nil:
                Add(ref hash, 0);
                break;
            case LuaConstant.Boolean b:
                Add(ref hash, b.Value ? 2u : 1);
                break;
            case LuaConstant.Number n:
                var bits = (ulong)BitConverter.DoubleToInt64Bits(n.Value);
                Add(ref hash, 3);
                Add(ref hash, (uint)bits);
                Add(ref hash, (uint)(bits >> 32));
                break;
            case LuaConstant.String s:
                Add(ref hash, 4);
                Add(ref hash, (uint)s.Bytes.Length);
                foreach (var b in s.Bytes)
                {
                    Add(ref hash, b);
                }

                break;
        }
    }

    // FNV-1a over words, and a shift so that high bits reach low ones too.
    private static void Add(ref ulong hash, uint word)
    {
        hash = (hash ^ word) * 1099511628211UL;
        hash ^= hash >> 32;
    }
}
