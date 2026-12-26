using System.Globalization;
using System.Text;

namespace Looah.Frontend.Diagnostics;

/// <summary>What went wrong in rejected source.</summary>
internal enum LuaDiagnosticKind
{
    /// <summary>A quoted string reaches a line break or the end of the source.</summary>
    UnfinishedString,

    /// <summary>A long string reaches the end of the source.</summary>
    UnfinishedLongString,

    /// <summary>A long comment reaches the end of the source.</summary>
    UnfinishedLongComment,

    /// <summary><c>[</c> followed by <c>=</c> signs is not followed by another <c>[</c>.</summary>
    InvalidLongStringDelimiter,

    /// <summary>A decimal escape is above 255.</summary>
    EscapeSequenceTooLarge,

    /// <summary>A number literal is not valid.</summary>
    MalformedNumber,

    /// <summary><c>[[</c> inside a <c>[[ ]]</c> long string or comment, which Lua 5.1 rejects.</summary>
    NestedLongString,

    /// <summary>The source has more lines than an <c>int</c> holds.</summary>
    TooManyLines,

    /// <summary>A token can't start an expression or statement here.</summary>
    UnexpectedSymbol,

    /// <summary>A specific token was expected (<see cref="LuaDiagnostic.Expected"/>).</summary>
    Expected,

    /// <summary>A token that closes an earlier construct was expected (<see cref="LuaDiagnostic.ExpectedToClose"/>).</summary>
    ExpectedToClose,

    /// <summary>A call's <c>(</c> is on a later line than the function expression.</summary>
    AmbiguousSyntax,

    /// <summary>A method name is not followed by arguments.</summary>
    FunctionArgumentsExpected,

    /// <summary><c>...</c> in a function that doesn't take variable arguments.</summary>
    VarargOutsideVarargFunction,

    /// <summary><c>break</c> outside a loop.</summary>
    NoLoopToBreak,

    /// <summary>The left side of an assignment is not a variable.</summary>
    InvalidAssignment,

    /// <summary>A <c>for</c> name is followed by neither <c>=</c> nor <c>in</c>.</summary>
    AssignOrInExpected,

    /// <summary>A parameter list holds something other than names and <c>...</c>.</summary>
    NameOrVarargExpected,

    /// <summary>Nesting is deeper than Lua 5.1 allows.</summary>
    TooManySyntaxLevels,

    /// <summary>A function exceeds a limit on locals, upvalues or assignment targets (<see cref="LuaDiagnostic.LimitExceeded"/>).</summary>
    LimitExceeded,

    /// <summary>A function needs more than 250 registers.</summary>
    FunctionTooComplex,

    /// <summary>A jump is too long for an instruction.</summary>
    ControlStructureTooLong,

    /// <summary>A function has more constants or child functions than an instruction can index.</summary>
    ConstantTableOverflow,

    /// <summary>A function declares more locals in total than Lua 5.1 allows.</summary>
    TooManyLocalVariables,

    /// <summary>A malformed <c>\x</c>, <c>\u{}</c> escape (LuaJIT's message).</summary>
    InvalidEscapeSequence,

    /// <summary>A <c>goto</c> names no visible label (<see cref="LuaDiagnostic.Named"/>).</summary>
    UndefinedLabel,

    /// <summary>A label repeats one of the same block (<see cref="LuaDiagnostic.Named"/>).</summary>
    DuplicateLabel,

    /// <summary>A <c>goto</c> jumps forward into the scope of a local (<see cref="LuaDiagnostic.Named"/>).</summary>
    JumpIntoScope,

    /// <summary><c>continue</c> in <c>repeat</c> jumps past a local that the condition can see (<see cref="LuaDiagnostic.Named"/>).</summary>
    ContinueIntoScope,

    /// <summary><c>continue</c> outside a loop.</summary>
    NoLoopToContinue,

    /// <summary>An assignment to a <c>const</c> (<see cref="LuaDiagnostic.Named"/>).</summary>
    ConstAssignment,

    /// <summary>A declaration of a name that is a <c>const</c> here (<see cref="LuaDiagnostic.Named"/>).</summary>
    ConstRedeclaration,

    /// <summary>A line <c># 12 "name"</c> that is not well formed, or whose number is too large.</summary>
    MalformedLineDirective,

    /// <summary>Compiling the source would pass the caller's memory limit (<see cref="CompileMeter"/>).</summary>
    NotEnoughMemory,
}

/// <summary>
/// Why source was rejected: the first error found, with its position and the token involved (types-and-errors R4).
/// <see cref="Render"/> gives PUC-Rio 5.1.5's text.
/// </summary>
internal abstract record LuaDiagnostic
{
    // PUC-Rio's lexer shortens chunk names to fit an 80-byte buffer (MAXSRC in llex.c).
    private const int ChunkIdSize = 80;

    private protected LuaDiagnostic(string chunkName, int line, int column, byte[]? near)
    {
        ChunkName = chunkName;
        Line = line;
        Column = column;
        Near = near;
    }

    /// <summary>What went wrong.</summary>
    public abstract LuaDiagnosticKind Kind { get; }

    /// <summary>The chunk name the message shows: the one the source was compiled with, or the one its last line directive gave.</summary>
    public string ChunkName { get; }

    /// <summary>The line the message shows, which PUC-Rio takes from where the offending token ends. Line directives change it.</summary>
    public int Line { get; }

    /// <summary>
    /// The same line counted in the source itself, whatever its line directives say; 0 if that isn't known, which it always
    /// is in a source without them.
    /// </summary>
    public int PhysicalLine { get; init; }

    /// <summary>The 1-based byte column where the offending token starts.</summary>
    public int Column { get; }

    /// <summary>The offending token as the message quotes it, or null when the message names no token.</summary>
    public byte[]? Near { get; }

    /// <summary>The message as a .NET string, decoding the bytes of <see cref="Render"/> as UTF-8.</summary>
    public string Message => ByteText.FromUtf8(Render());

    /// <summary>The message as PUC-Rio 5.1.5 writes it, <c>chunk:line: text near 'token'</c>, as bytes.</summary>
    public byte[] Render()
    {
        var text = TextBytes();
        if (!HasPosition)
        {
            return text;
        }

        var result = new List<byte>(text.Length + 64);
        result.AddRange(ChunkId(ChunkName, ChunkIdSize));
        result.AddRange(Encoding.ASCII.GetBytes(":" + Line.ToString(CultureInfo.InvariantCulture) + ": "));
        result.AddRange(text);
        if (Near is not null)
        {
            result.AddRange(Encoding.ASCII.GetBytes(" near '"));

            result.AddRange(ByteText.CString(Near).ToArray());   // PUC-Rio formats it with %s; Near keeps every byte
            result.Add((byte)'\'');
        }

        return [.. result];
    }

    /// <summary>
    /// Shortens a chunk name for display as PUC-Rio does: <c>=name</c> and <c>@file</c> lose their prefix, a long file name
    /// keeps its end after <c>...</c>, and anything else is shown as <c>[string "first line..."]</c>.
    /// </summary>
    /// <param name="chunkName">The chunk name.</param>
    /// <param name="size">The buffer size PUC-Rio uses: 80 in the lexer, 60 (LUA_IDSIZE) at run time.</param>
    public static byte[] ChunkId(string chunkName, int size)
    {
        // A chunk's name may be its whole source, so only the part that can show is copied. A character is at least a byte:
        // size of them from the end hold all that a file's name keeps, and size + 1 from the start one more byte than
        // any other name does, which is enough to see that it was cut.
        var zero = chunkName.IndexOf('\0');
        var length = zero < 0 ? chunkName.Length : zero;
        var shown = length <= size + 1 ? chunkName.Substring(0, length)
            : chunkName[0] == '@' ? "@" + chunkName.Substring(length - size, size)
            : chunkName.Substring(0, size + 1);
        var source = ByteText.Utf8(shown);

        if (source.Length > 0 && source[0] == '=')
        {
            var n = Math.Min(source.Length - 1, size - 1);
            return source.AsSpan(1, n).ToArray();
        }

        var result = new List<byte>(size);
        if (source.Length > 0 && source[0] == '@')
        {
            var available = size - " '...' ".Length - 1;
            var name = source.AsSpan(1);
            if (name.Length > available)
            {
                result.AddRange("..."u8.ToArray());
                name = name.Slice(name.Length - available);
            }

            result.AddRange(name.ToArray());
            return [.. result];
        }

        var firstLine = source.Length;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] is (byte)'\n' or (byte)'\r')
            {
                firstLine = i;
                break;
            }
        }

        var max = size - " [string \"...\"] ".Length - 1;
        var len = Math.Min(firstLine, max);
        result.AddRange("[string \""u8.ToArray());
        result.AddRange(source.AsSpan(0, len).ToArray());
        if (len < source.Length)
        {
            result.AddRange("..."u8.ToArray());
        }

        result.AddRange("\"]"u8.ToArray());
        return [.. result];
    }

    /// <summary>Whether the message starts with the chunk name and line. PUC-Rio raises some limits without them.</summary>
    private bool HasPosition => Kind is not (LuaDiagnosticKind.NotEnoughMemory or LuaDiagnosticKind.ConstantTableOverflow or LuaDiagnosticKind.TooManyLocalVariables);

    private protected abstract string Text();

    /// <summary>The message without position, as bytes; ASCII unless it names something from the source.</summary>
    private protected virtual byte[] TextBytes() => Encoding.ASCII.GetBytes(Text());

    private static bool HasName(LuaDiagnosticKind kind) =>
        kind is LuaDiagnosticKind.UndefinedLabel or LuaDiagnosticKind.DuplicateLabel or LuaDiagnosticKind.JumpIntoScope
            or LuaDiagnosticKind.ContinueIntoScope or LuaDiagnosticKind.ConstAssignment or LuaDiagnosticKind.ConstRedeclaration;

    /// <summary>An error that names a label or a local instead of quoting a token, with LuaJIT 2.1's text.</summary>
    public sealed record Named : LuaDiagnostic
    {
        public Named(LuaDiagnosticKind kind, string name, string? local, string chunkName, int line, int column)
            : base(chunkName, line, column, null)
        {
            if (!HasName(kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not an error that names something.");
            }

            Kind = kind;
            Name = name;
            Local = local;
        }

        /// <inheritdoc/>
        public override LuaDiagnosticKind Kind { get; }

        /// <summary>The name of the label, the constant or, for a jump, the <c>goto</c>'s label or <c>continue</c>, as the IR holds names (ByteText.DecodeName).</summary>
        public string Name { get; }

        /// <summary>For a jump into a scope, the local whose scope it enters.</summary>
        public string? Local { get; }

        private protected override string Text() => ByteText.FromUtf8(TextBytes());

        private protected override byte[] TextBytes()
        {
            var (before, after) = Kind switch
            {
                LuaDiagnosticKind.UndefinedLabel => ("undefined label '", "'"),
                LuaDiagnosticKind.DuplicateLabel => ("duplicate label '", "'"),
                LuaDiagnosticKind.JumpIntoScope => ("<goto ", "> jumps into the scope of local '"),
                LuaDiagnosticKind.ContinueIntoScope => ("<", "> jumps into the scope of local '"),
                LuaDiagnosticKind.ConstAssignment => ("attempt to assign to const variable '", "'"),
                LuaDiagnosticKind.ConstRedeclaration => ("attempt to re-declare const variable '", "'"),
                _ => throw new System.Diagnostics.UnreachableException(),
            };
            var result = new List<byte>(64);
            result.AddRange(Encoding.ASCII.GetBytes(before));
            result.AddRange(ByteText.NameBytes(Name));
            result.AddRange(Encoding.ASCII.GetBytes(after));
            if (Local is not null)
            {
                result.AddRange(ByteText.NameBytes(Local));
                result.Add((byte)'\'');
            }

            return [.. result];
        }
    }

    /// <summary>A diagnostic whose text depends only on its kind.</summary>
    public sealed record Fixed : LuaDiagnostic
    {
        public Fixed(LuaDiagnosticKind kind, string chunkName, int line, int column, byte[]? near)
            : base(chunkName, line, column, near)
        {
            if (kind is LuaDiagnosticKind.Expected or LuaDiagnosticKind.ExpectedToClose or LuaDiagnosticKind.LimitExceeded || HasName(kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind carries data; use its own record.");
            }

            Kind = kind;
        }

        /// <inheritdoc/>
        public override LuaDiagnosticKind Kind { get; }

        private protected override string Text() => Kind switch
        {
            LuaDiagnosticKind.UnfinishedString => "unfinished string",
            LuaDiagnosticKind.UnfinishedLongString => "unfinished long string",
            LuaDiagnosticKind.UnfinishedLongComment => "unfinished long comment",
            LuaDiagnosticKind.InvalidLongStringDelimiter => "invalid long string delimiter",
            LuaDiagnosticKind.EscapeSequenceTooLarge => "escape sequence too large",
            LuaDiagnosticKind.MalformedNumber => "malformed number",
            LuaDiagnosticKind.NestedLongString => "nesting of [[...]] is deprecated",
            LuaDiagnosticKind.TooManyLines => "chunk has too many lines",
            LuaDiagnosticKind.UnexpectedSymbol => "unexpected symbol",
            LuaDiagnosticKind.AmbiguousSyntax => "ambiguous syntax (function call x new statement)",
            LuaDiagnosticKind.FunctionArgumentsExpected => "function arguments expected",
            LuaDiagnosticKind.VarargOutsideVarargFunction => "cannot use '...' outside a vararg function",
            LuaDiagnosticKind.NoLoopToBreak => "no loop to break",
            LuaDiagnosticKind.InvalidAssignment => "syntax error",
            LuaDiagnosticKind.AssignOrInExpected => "'=' or 'in' expected",
            LuaDiagnosticKind.NameOrVarargExpected => "<name> or '...' expected",
            LuaDiagnosticKind.TooManySyntaxLevels => "chunk has too many syntax levels",
            LuaDiagnosticKind.FunctionTooComplex => "function or expression too complex",
            LuaDiagnosticKind.ControlStructureTooLong => "control structure too long",
            LuaDiagnosticKind.ConstantTableOverflow => "constant table overflow",
            LuaDiagnosticKind.TooManyLocalVariables => "too many local variables",
            LuaDiagnosticKind.InvalidEscapeSequence => "invalid escape sequence",
            LuaDiagnosticKind.NotEnoughMemory => "not enough memory",
            LuaDiagnosticKind.NoLoopToContinue => "no loop to continue",
            LuaDiagnosticKind.MalformedLineDirective => "malformed line number directive",
            _ => throw new System.Diagnostics.UnreachableException(),
        };
    }

    /// <summary>A token was expected: <c>'end' expected</c>.</summary>
    /// <param name="Token">The expected token as PUC-Rio names it, such as <c>end</c>, <c>=</c> or <c>&lt;name&gt;</c>.</param>
    public sealed record Expected(string Token, string ChunkName, int Line, int Column, byte[]? Near)
        : LuaDiagnostic(ChunkName, Line, Column, Near)
    {
        /// <inheritdoc/>
        public override LuaDiagnosticKind Kind => LuaDiagnosticKind.Expected;

        private protected override string Text() => "'" + Token + "' expected";
    }

    /// <summary>A token that closes a construct opened on an earlier line was expected.</summary>
    /// <param name="Token">The expected token, such as <c>end</c>.</param>
    /// <param name="Opener">The token that opened the construct, such as <c>if</c>.</param>
    /// <param name="OpenLine">The line of <paramref name="Opener"/>.</param>
    public sealed record ExpectedToClose(string Token, string Opener, int OpenLine, string ChunkName, int Line, int Column, byte[]? Near)
        : LuaDiagnostic(ChunkName, Line, Column, Near)
    {
        /// <inheritdoc/>
        public override LuaDiagnosticKind Kind => LuaDiagnosticKind.ExpectedToClose;

        private protected override string Text() =>
            "'" + Token + "' expected (to close '" + Opener + "' at line " + OpenLine.ToString(CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>A function exceeds one of Lua 5.1's limits.</summary>
    /// <param name="FunctionLine">The line the function is defined on; null for the main chunk.</param>
    /// <param name="Max">The limit.</param>
    /// <param name="What">What is limited, such as <c>local variables</c>.</param>
    public sealed record LimitExceeded(int? FunctionLine,int Max, string What, string ChunkName, int Line, int Column)
        : LuaDiagnostic(ChunkName, Line, Column, null)
    {
        /// <inheritdoc/>
        public override LuaDiagnosticKind Kind => LuaDiagnosticKind.LimitExceeded;

        private protected override string Text() =>
            (FunctionLine is { } line ? "function at line " + line.ToString(CultureInfo.InvariantCulture) : "main function")
            + " has more than " + Max.ToString(CultureInfo.InvariantCulture) + " " + What;
    }
}
