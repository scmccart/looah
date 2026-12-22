namespace Looah.Frontend.Lexing;

/// <summary>
/// Interns names for one compilation, seeded with the reserved words, so each distinct name is decoded once and
/// keywords are found by the same lookup (D-037). Owned by a single <see cref="Lexer"/>.
/// </summary>
internal sealed class NameTable
{
    private static readonly (string Text, TokenKind Kind)[] Reserved =
    [
        ("and", TokenKind.And), ("break", TokenKind.Break), ("do", TokenKind.Do), ("else", TokenKind.Else),
        ("elseif", TokenKind.ElseIf), ("end", TokenKind.End), ("false", TokenKind.False), ("for", TokenKind.For),
        ("function", TokenKind.Function), ("if", TokenKind.If), ("in", TokenKind.In), ("local", TokenKind.Local),
        ("nil", TokenKind.Nil), ("not", TokenKind.Not), ("or", TokenKind.Or), ("repeat", TokenKind.Repeat),
        ("return", TokenKind.Return), ("then", TokenKind.Then), ("true", TokenKind.True), ("until", TokenKind.Until),
        ("while", TokenKind.While),
    ];

    private Entry[] _entries = new Entry[64];
    private int _count;

    public NameTable()
    {
        foreach (var (text, kind) in Reserved)
        {
            var bytes = ByteText.Utf8(text);
            Add(bytes, Hash(bytes), text, kind);
        }
    }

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

            if (e.Hash == hash && bytes.SequenceEqual(e.Bytes))
            {
                return (e.Name, e.Kind);
            }
        }

        // Names are ASCII letters, digits and underscores, so Latin-1 and UTF-8 agree.
        var chars = new char[bytes.Length];
        for (var j = 0; j < bytes.Length; j++)
        {
            chars[j] = (char)bytes[j];
        }

        var name = new string(chars);
        Add(bytes.ToArray(), hash, name, TokenKind.Name);
        return (name, TokenKind.Name);
    }

    private void Add(byte[] bytes, int hash, string name, TokenKind kind)
    {
        if ((_count + 1) * 2 > _entries.Length)
        {
            var old = _entries;
            _entries = new Entry[old.Length * 2];
            foreach (var e in old)
            {
                if (e.Name is not null)
                {
                    Insert(e);
                }
            }
        }

        Insert(new Entry(bytes, hash, name, kind));
        _count++;
    }

    private void Insert(Entry entry)
    {
        var mask = _entries.Length - 1;
        var i = entry.Hash & mask;
        while (_entries[i].Name is not null)
        {
            i = (i + 1) & mask;
        }

        _entries[i] = entry;
    }

    private static int Hash(ReadOnlySpan<byte> bytes)
    {
        var h = 2166136261u;
        foreach (var b in bytes)
        {
            h = (h ^ b) * 16777619u;
        }

        return (int)(h & 0x7FFFFFFF);
    }

    private readonly record struct Entry(byte[] Bytes, int Hash, string? Name, TokenKind Kind);
}
