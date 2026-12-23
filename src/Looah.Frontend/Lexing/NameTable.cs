namespace Looah.Frontend.Lexing;

/// <summary>
/// Interns names for one compilation, seeded with the reserved words, so each distinct name is decoded once and
/// keywords are found by the same lookup (D-037). Owned by a single <see cref="Lexer"/>.
/// </summary>
internal sealed class NameTable
{
    private const int InitialSize = 64;
    private const int ReservedCount = 21;   // Lua 5.1's reserved words; BuildReserved checks the list's length

    /// <summary>The reserved words, hashed once; each table starts as a copy of this, which is never written.</summary>
    private static readonly Entry[] Reserved = BuildReserved();

    private Entry[] _entries = (Entry[])Reserved.Clone();
    private int _count = ReservedCount;

    /// <summary>Finds or adds a name.</summary>
    /// <returns>The interned name, and its keyword kind or <see cref="TokenKind.Name"/>.</returns>
    public (string Name, TokenKind Kind) Intern(ReadOnlySpan<byte> bytes)
    {
        var hash = Hash(bytes);
        var mask = _entries.Length - 1;
        for (var i = hash & mask; ; i = (i + 1) & mask)
        {
            ref var e = ref _entries[i];
            if (e.Name is null)
            {
                break;
            }

            if (e.Hash == hash && (e.Bytes is null ? Same(bytes, e.Name) : bytes.SequenceEqual(e.Bytes)))
            {
                return (e.Name, e.Kind);
            }
        }

        // Most names are ASCII letters, digits and underscores, where a byte is a char. A name with bytes 128-255
        // (LuaJIT's name characters) is decoded as ByteText.DecodeName says, and keeps its bytes for the comparison.
        var ascii = true;
        foreach (var b in bytes)
        {
            ascii &= b < 0x80;
        }

        var name = ByteText.DecodeName(bytes);
        Add(new Entry(hash, name, TokenKind.Name, ascii ? null : bytes.ToArray()));
        return (name, TokenKind.Name);
    }

    /// <summary>The most entries a lookup of a name can visit now (tests).</summary>
    internal int LongestProbe()
    {
        var mask = _entries.Length - 1;
        var longest = 0;
        for (var i = 0; i < _entries.Length; i++)
        {
            if (_entries[i].Name is not null)
            {
                longest = Math.Max(longest, ((i - _entries[i].Hash) & mask) + 1);
            }
        }

        return longest;
    }

    private void Add(Entry entry)
    {
        if ((_count + 1) * 2 > _entries.Length)
        {
            var old = _entries;
            _entries = new Entry[old.Length * 2];
            foreach (var e in old)
            {
                if (e.Name is not null)
                {
                    Insert(_entries, e);
                }
            }
        }

        Insert(_entries, entry);
        _count++;
    }

    private static Entry[] BuildReserved()
    {
        (string Text, TokenKind Kind)[] words =
        [
            ("and", TokenKind.And), ("break", TokenKind.Break), ("do", TokenKind.Do), ("else", TokenKind.Else),
            ("elseif", TokenKind.ElseIf), ("end", TokenKind.End), ("false", TokenKind.False), ("for", TokenKind.For),
            ("function", TokenKind.Function), ("if", TokenKind.If), ("in", TokenKind.In), ("local", TokenKind.Local),
            ("nil", TokenKind.Nil), ("not", TokenKind.Not), ("or", TokenKind.Or), ("repeat", TokenKind.Repeat),
            ("return", TokenKind.Return), ("then", TokenKind.Then), ("true", TokenKind.True), ("until", TokenKind.Until),
            ("while", TokenKind.While),
        ];
        if (words.Length != ReservedCount)
        {
            throw new InvalidOperationException("ReservedCount must equal the number of reserved words.");
        }

        var entries = new Entry[InitialSize];
        foreach (var (text, kind) in words)
        {
            Insert(entries, new Entry(Hash(ByteText.Utf8(text)), text, kind));
        }

        return entries;
    }

    private static void Insert(Entry[] entries, Entry entry)
    {
        var mask = entries.Length - 1;
        var i = entry.Hash & mask;
        while (entries[i].Name is not null)
        {
            i = (i + 1) & mask;
        }

        entries[i] = entry;
    }

    private static bool Same(ReadOnlySpan<byte> bytes, string name)
    {
        if (bytes.Length != name.Length)
        {
            return false;
        }

        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != name[i])
            {
                return false;
            }
        }

        return true;
    }

    private static int Hash(ReadOnlySpan<byte> bytes) => ByteText.Hash(bytes) & 0x7FFFFFFF;

    /// <param name="Bytes">A non-ASCII name's bytes; null for an ASCII name, whose chars are its bytes.</param>
    private readonly record struct Entry(int Hash, string? Name, TokenKind Kind, byte[]? Bytes = null);
}
