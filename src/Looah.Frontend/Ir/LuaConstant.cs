namespace Looah.Frontend.Ir;

/// <summary>
/// A constant in a prototype: nil, a boolean, a number or a byte string (design D4). The runtime turns each into its
/// own value when it loads a prototype (pure-core R2).
/// </summary>
internal abstract record LuaConstant
{
    private protected LuaConstant()
    {
    }

    /// <summary>The nil constant.</summary>
    public static Nil NilValue { get; } = new();

    /// <summary>The true constant.</summary>
    public static Boolean True { get; } = new(true);

    /// <summary>The false constant.</summary>
    public static Boolean False { get; } = new(false);

    /// <summary>nil.</summary>
    public sealed record Nil : LuaConstant
    {
        internal Nil()
        {
        }

        /// <inheritdoc/>
        public override string ToString() => "nil";
    }

    /// <summary>A boolean.</summary>
    public sealed record Boolean(bool Value) : LuaConstant
    {
        /// <inheritdoc/>
        public override string ToString() => Value ? "true" : "false";
    }

    /// <summary>A number.</summary>
    public sealed record Number(double Value) : LuaConstant
    {
        /// <summary>Compares the bits, so -0 and 0 differ and NaN equals itself.</summary>
        public bool Equals(Number? other) =>
            other is not null && BitConverter.DoubleToInt64Bits(Value) == BitConverter.DoubleToInt64Bits(other.Value);

        /// <inheritdoc/>
        public override int GetHashCode() => BitConverter.DoubleToInt64Bits(Value).GetHashCode();

        /// <inheritdoc/>
        public override string ToString() => LuaNumber.FormatForListing(Value);
    }

    /// <summary>A byte string, compared by content.</summary>
    public sealed record String : LuaConstant
    {
        private readonly byte[] _bytes;

        /// <summary>
        /// Wraps bytes without copying them. The compiler passes a literal's bytes, which the syntax tree also holds
        /// until compilation ends; nothing writes to them after the lexer made them.
        /// </summary>
        internal String(byte[] bytes) => _bytes = bytes;

        /// <summary>The bytes.</summary>
        public ReadOnlySpan<byte> Bytes => _bytes;

        /// <summary>Compares the bytes.</summary>
        public bool Equals(String? other) => other is not null && Bytes.SequenceEqual(other.Bytes);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var h = (uint)_bytes.Length;
            foreach (var b in _bytes)
            {
                h = (h ^ b) * 16777619u;
            }

            return (int)h;
        }

        /// <inheritdoc/>
        public override string ToString() => "\"" + ByteText.Escape(_bytes) + "\"";
    }
}
