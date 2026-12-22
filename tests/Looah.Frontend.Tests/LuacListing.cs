using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Looah.Frontend.Tests;

/// <summary>
/// Turns a <c>luac5.1 -l -l</c> listing recorded from PUC-Rio into the form <c>ProtoListing</c> prints, so the IR can be
/// compared with the reference compiler's bytecode. Two things differ by design (design D3): Lua 5.1 follows each
/// CLOSURE with pseudo-instructions naming the upvalues' sources, which looah keeps on the child prototype instead, so
/// they are removed, the pcs after them renumbered and the sources moved to the child's upvalue list; and machine
/// addresses are dropped.
/// </summary>
public static partial class LuacListing
{
    public static string Normalize(string luac)
    {
        var lines = luac.ReplaceLineEndings("\n").Split('\n');
        var pos = 0;
        var root = ParseFunction(lines, ref pos);
        var sb = new StringBuilder();
        Print(sb, root, []);
        return sb.ToString();
    }

    private sealed class Function
    {
        public required string Header;
        public required string Counts;
        public List<Instr> Code { get; } = [];
        public List<string> Constants { get; } = [];
        public List<(string Name, int Start, int End)> Locals { get; } = [];
        public List<string> Upvalues { get; } = [];
        public List<Function> Children { get; } = [];
        public int ChildCount;
        public int UpvalueCount;
        public int Slots;
        public int Params;
        public bool Vararg;
    }

    private sealed record Instr(int Line, string Op, string Args, string Comment, bool Hidden = false);

    private static Function ParseFunction(string[] lines, ref int pos)
    {
        while (lines[pos].Length == 0)
        {
            pos++;
        }

        var header = HeaderPattern().Match(lines[pos++]);
        if (!header.Success)
        {
            throw new FormatException("expected a function header at line " + pos);
        }

        var counts = CountsPattern().Match(lines[pos++]);
        var f = new Function
        {
            Header = header.Groups[1].Value,
            Counts = counts.Value,
            Params = int.Parse(counts.Groups[1].Value, CultureInfo.InvariantCulture),
            Vararg = counts.Groups[2].Value == "+",
            Slots = int.Parse(counts.Groups[3].Value, CultureInfo.InvariantCulture),
            UpvalueCount = int.Parse(counts.Groups[4].Value, CultureInfo.InvariantCulture),
            ChildCount = int.Parse(counts.Groups[7].Value, CultureInfo.InvariantCulture),
        };

        while (lines[pos].StartsWith('\t'))
        {
            var parts = lines[pos++].Split('\t');   // "", pc, [line], op, args, comment?
            var line = int.Parse(parts[2].Trim('[', ']'), CultureInfo.InvariantCulture);

            // luac doesn't print the word after a SETLIST with C = 0, but counts it; keep its place, unprinted.
            for (var printed = int.Parse(parts[1], CultureInfo.InvariantCulture); f.Code.Count + 1 < printed;)
            {
                f.Code.Add(new Instr(line, "", "", "", Hidden: true));
            }

            var comment = parts.Length > 5 ? parts[5] : "";
            f.Code.Add(new Instr(line, parts[3].TrimEnd(), parts[4], comment));
        }

        pos = ReadSection(lines, pos, "constants", s => f.Constants.Add(s.Split('\t', 3)[2]));
        pos = ReadSection(lines, pos, "locals", s =>
        {
            var p = s.Split('\t');
            f.Locals.Add((p[2], int.Parse(p[3], CultureInfo.InvariantCulture), int.Parse(p[4], CultureInfo.InvariantCulture)));
        });
        pos = ReadSection(lines, pos, "upvalues", s => f.Upvalues.Add(s.Split('\t')[2]));
        for (var i = 0; i < f.ChildCount; i++)
        {
            f.Children.Add(ParseFunction(lines, ref pos));
        }

        return f;
    }

    private static int ReadSection(string[] lines, int pos, string name, Action<string> add)
    {
        if (!lines[pos].StartsWith(name + " (", StringComparison.Ordinal))
        {
            throw new FormatException("expected " + name + " at line " + (pos + 1));
        }

        pos++;
        while (pos < lines.Length && lines[pos].StartsWith('\t'))
        {
            add(lines[pos++]);
        }

        return pos;
    }

    private static void Print(StringBuilder sb, Function f, List<string> upvalueSources)
    {
        // Find the pseudo-instructions after each CLOSURE and where each child's upvalues come from.
        var removed = new bool[f.Code.Count];
        var childSources = new List<string>[f.Children.Count];
        for (var pc = 0; pc < f.Code.Count; pc++)
        {
            if (f.Code[pc].Op != "CLOSURE")
            {
                continue;
            }

            var index = int.Parse(f.Code[pc].Args.Split(' ')[1], CultureInfo.InvariantCulture);
            var sources = new List<string>();
            for (var k = 0; k < f.Children[index].UpvalueCount; k++)
            {
                var pseudo = f.Code[pc + 1 + k];
                removed[pc + 1 + k] = true;
                var b = pseudo.Args.Split(' ')[1];
                sources.Add((pseudo.Op == "MOVE" ? "local " : "upvalue ") + b);
            }

            childSources[index] = sources;
        }

        var map = new int[f.Code.Count + 1];   // old pc -> new pc
        for (int pc = 0, n = 0; pc <= f.Code.Count; pc++)
        {
            map[pc] = n;
            if (pc < f.Code.Count && !removed[pc])
            {
                n++;
            }
        }

        var kept = map[f.Code.Count];
        sb.Append(f.Header).Append(" (").Append(Count(kept, "instruction")).Append(")\n");
        sb.Append(f.Counts).Append('\n');
        for (var pc = 0; pc < f.Code.Count; pc++)
        {
            if (removed[pc] || f.Code[pc].Hidden)
            {
                continue;
            }

            var i = f.Code[pc];
            var args = i.Args;
            var comment = i.Comment;
            if (i.Op is "JMP" or "FORLOOP" or "FORPREP")
            {
                var target = int.Parse(comment.Substring("; to ".Length), CultureInfo.InvariantCulture) - 1;
                var newPc = map[pc];
                var newTarget = map[target];
                var sbx = newTarget - (newPc + 1);
                var a = args.Split(' ');
                args = i.Op == "JMP" ? I(sbx) : a[0] + " " + I(sbx);
                comment = "; to " + I(newTarget + 1);
            }
            else if (i.Op == "CLOSURE")
            {
                comment = "";
            }

            sb.Append('\t').Append(I(map[pc] + 1)).Append("\t[").Append(I(i.Line)).Append("]\t").Append(i.Op.PadRight(9))
                .Append('\t').Append(args);
            if (comment.Length > 0)
            {
                sb.Append('\t').Append(comment);
            }

            sb.Append('\n');
        }

        sb.Append("constants (").Append(I(f.Constants.Count)).Append("):\n");
        for (var k = 0; k < f.Constants.Count; k++)
        {
            sb.Append('\t').Append(I(k + 1)).Append('\t').Append(f.Constants[k]).Append('\n');
        }

        sb.Append("locals (").Append(I(f.Locals.Count)).Append("):\n");
        for (var k = 0; k < f.Locals.Count; k++)
        {
            var (name, start, end) = f.Locals[k];
            sb.Append('\t').Append(I(k)).Append('\t').Append(name).Append('\t').Append(I(map[start - 1] + 1)).Append('\t')
                .Append(I(map[end - 1] + 1)).Append('\n');
        }

        sb.Append("upvalues (").Append(I(f.Upvalues.Count)).Append("):\n");
        for (var k = 0; k < f.Upvalues.Count; k++)
        {
            sb.Append('\t').Append(I(k)).Append('\t').Append(f.Upvalues[k]).Append('\t').Append(upvalueSources[k]).Append('\n');
        }

        for (var c = 0; c < f.Children.Count; c++)
        {
            sb.Append('\n');
            Print(sb, f.Children[c], childSources[c] ?? []);
        }
    }

    private static string I(int x) => x.ToString(CultureInfo.InvariantCulture);

    private static string Count(int n, string what) => I(n) + " " + what + (n == 1 ? "" : "s");

    [GeneratedRegex(@"^((?:main|function) <[^>]*>) \(\d+ instructions?, \d+ bytes at 0x[0-9a-f]+\)$")]
    private static partial Regex HeaderPattern();

    [GeneratedRegex(@"^(\d+)(\+?) params?, (\d+) slots?, (\d+) upvalues?, (\d+) locals?, (\d+) constants?, (\d+) functions?$")]
    private static partial Regex CountsPattern();
}
