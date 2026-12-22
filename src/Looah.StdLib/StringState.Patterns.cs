namespace Looah;

/// <summary>
/// The pattern matcher's backtrack stack for one engine (add-string-library D1, D4). A match never calls out to Lua,
/// so calls that nest (a <c>gsub</c> replacement calling <c>find</c>) can share it: each match starts it empty and
/// leaves nothing in it that the caller needs afterwards.
/// </summary>
internal sealed partial class StringState
{
    private const int InitialChoices = 64;

    /// <summary>
    /// The most entries the stack may hold; one more is "pattern too complex" (D1). Each pattern item on the current
    /// path keeps at most one entry, so only a pattern with this many backtracking items reaches it.
    /// </summary>
    public const int MaxChoices = 1 << 18;

    // Past this many entries (about 1.25 MB), the stack goes back to its first size when a match ends (D4).
    private const int ShrinkChoicesAbove = 1 << 16;

    private LuaString? _indexKey;

    /// <summary>The backtrack stack. Index it afresh after <see cref="GrowChoices"/>, which replaces the array.</summary>
    public Choice[] Choices { get; private set; } = new Choice[InitialChoices];

    /// <summary>The key <c>__index</c>, for <c>gsub</c>'s table replacement.</summary>
    public LuaString IndexKey => _indexKey ??= Engine.CreateString("__index");

    /// <summary>Doubles the stack, keeping its first <paramref name="count"/> entries, or returns false at the cap.</summary>
    public bool GrowChoices(int count)
    {
        if (Choices.Length >= MaxChoices)
        {
            return false;
        }

        var grown = new Choice[Math.Min(Choices.Length * 2, MaxChoices)];
        Choices.AsSpan(0, count).CopyTo(grown);
        Choices = grown;
        return true;
    }

    /// <summary>Gives a large stack back once a match is over, so one huge pattern doesn't pin it (D4).</summary>
    public void ShrinkChoices()
    {
        if (Choices.Length > ShrinkChoicesAbove)
        {
            Choices = new Choice[InitialChoices];
        }
    }
}

/// <summary>What a backtrack entry does when matching fails above it.</summary>
internal enum ChoiceKind : byte
{
    /// <summary>A <c>?</c> that took its item: retry without it.</summary>
    Optional,

    /// <summary>A <c>*</c> or <c>+</c>: retry with one repetition fewer.</summary>
    Greedy,

    /// <summary>A <c>-</c>: retry with one repetition more.</summary>
    Lazy,

    /// <summary>Undo the opening of capture <see cref="Choice.Subject"/>.</summary>
    UndoOpen,

    /// <summary>Undo the closing of capture <see cref="Choice.Subject"/>.</summary>
    UndoClose,
}

/// <summary>One backtrack entry: a choice point, or the undoing of a capture change made after one.</summary>
internal struct Choice
{
    public ChoiceKind Kind;

    /// <summary>The subject position to resume at, or a capture index for the undo kinds.</summary>
    public int Subject;

    /// <summary>The pattern item's start.</summary>
    public int Item;

    /// <summary>The pattern item's end: its quantifier.</summary>
    public int ItemEnd;

    /// <summary>For <see cref="ChoiceKind.Greedy"/>, the repetitions now taken.</summary>
    public int Count;
}
