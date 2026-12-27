using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Looah.Frontend;
using Looah.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Looah.Generators;

/// <summary>Reads marked classes and the scripts of their folders into models (add-build-time-lua D1, D7).</summary>
internal static class ScriptReader
{
    private const string Extension = ".lua";

    /// <summary>Reads a marked class.</summary>
    public static ScriptSetResult ReadSet(GeneratorAttributeSyntaxContext context, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var attribute = context.Attributes[0];
        var place = SourcePlace.Of(attribute.ApplicationSyntaxReference!.GetSyntax(cancel).GetLocation());
        if (Symbols.IsSecondMark(type, RuntimeNames.ScriptsAttribute, attribute)
            || attribute.ConstructorArguments.FirstOrDefault().Kind == TypedConstantKind.Error)
        {
            return new ScriptSetResult(null, null);   // the compiler has said so
        }

        if (attribute.ConstructorArguments[0].Value is not string folder)
        {
            return new ScriptSetResult(null, new Problem(Diagnostics.Scripts, place, "The folder is null. The project's own folder is \".\"."));
        }

        var problem = Symbols.WhyNotNest(type, type.Name, "scripts", "a set of scripts", cancel)
            ?? Symbols.WhyNotNamed(type, RuntimeNames.AllScripts);
        return problem is not null
            ? new ScriptSetResult(null, new Problem(Diagnostics.Scripts, place, problem))
            : new ScriptSetResult(
                new ScriptSetModel(
                    type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), Symbols.NamespaceOf(type), Symbols.ContainersOf(type),
                    Symbols.Declaration(type), folder, place),
                null);
    }

    /// <summary>
    /// An absolute path without <c>.</c> and <c>..</c>, with <c>/</c> between names and none at the end. Only the text
    /// counts: a generator doesn't touch the disk.
    /// </summary>
    public static string Normalize(string projectFolder, string path)
    {
        path = path.Replace('\\', '/');
        var isAbsolute = path.StartsWith("/", StringComparison.Ordinal) || (path.Length > 1 && path[1] == ':');
        var full = isAbsolute ? path : projectFolder.Replace('\\', '/').TrimEnd('/') + "/" + path;
        var names = new List<string>();
        foreach (var name in full.Split('/'))
        {
            if (name == ".." && names.Count > 0)
            {
                names.RemoveAt(names.Count - 1);
            }
            else if (name is not ("" or "." or ".."))
            {
                names.Add(name);
            }
        }

        return (full.StartsWith("//", StringComparison.Ordinal) ? "//" : full.StartsWith("/", StringComparison.Ordinal) ? "/" : "")
            + string.Join("/", names);
    }

    /// <summary>Whether a file can be a script of one of the folders.</summary>
    public static bool IsScript(string path, IEnumerable<string> folders) =>
        path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && folders.Any(f => PathWithin(Normalize("", path), f) is not null);

    // Without regard to case, as file systems differ in it.
    private static string? PathWithin(string path, string folder)
    {
        folder = folder.TrimEnd('/') + "/";
        return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? path.Substring(folder.Length) : null;
    }

    /// <summary>Compiles a script, and writes its functions if <paramref name="optimize"/>.</summary>
    public static ScriptModel ReadScript(AdditionalText file, bool optimize, CancellationToken cancel)
    {
        ScriptModel Unusable(Problem problem) => new(file.Path, "", 0, default, false, new[] { problem }.ToEquatable());

        var text = file.GetText(cancel);
        if (text is null)
        {
            return Unusable(new Problem(Diagnostics.ScriptText, StartOf(file.Path), "The file can't be read."));
        }

        // Roslyn has decoded the file. It says so if that wasn't as UTF-8, and then the bytes that Lua would see are lost.
        var content = text.ToString();
        if (text.Encoding is not (null or UTF8Encoding) || content.IndexOf('\uFFFD') >= 0)
        {
            return Unusable(new Problem(
                Diagnostics.ScriptText, StartOf(file.Path),
                "The script isn't UTF-8 text, which it must be to be part of an assembly. Save it as UTF-8, or leave it out of AdditionalFiles and load it at run time."));
        }

        content = WithoutHeader(content);
        var result = LuaCompiler.Compile(Encoding.UTF8.GetBytes(content), "@" + file.Path.Replace('\\', '/').Split('/').Last());
        if (result is CompileResult.Rejected { Error: var error })
        {
            return Unusable(new Problem(Diagnostics.ScriptSyntax, LineOf(file.Path, text, error.PhysicalLine > 0 ? error.PhysicalLine : error.Line), error.Message));
        }

        var main = ((CompileResult.Compiled)result).Main;
        var literal = CodeWriter.Literal(content) + "u8";
        if (!optimize)
        {
            return new ScriptModel(file.Path, literal, 0, default, true, default);
        }

        var (script, tooLong) = WriteFunctions(file.Path, literal, main, cancel);

        // After a line directive, a function's line isn't the file's.
        var mayHaveDirectives = content.StartsWith("#", StringComparison.Ordinal) || content.Contains("\n#") || content.Contains("\r#");
        return script with
        {
            Problems = tooLong.Select(proto => new Problem(
                Diagnostics.LongFunction, mayHaveDirectives ? StartOf(file.Path) : LineOf(file.Path, text, Math.Max(1, proto.LineDefined)),
                (proto.IsMain ? "The script's main chunk" : "The function") + " is too long for .NET to optimize, so it stays interpreted.")).ToEquatable(),
        };
    }

    /// <summary>Makes the model of a script with C# for its functions.</summary>
    /// <param name="path">The file.</param>
    /// <param name="source">The source text as a C# expression of bytes.</param>
    /// <param name="main">What the source compiled to.</param>
    /// <param name="cancel">Cancels.</param>
    /// <returns>The model, and the functions that get no C#.</returns>
    internal static (ScriptModel Script, List<Proto> TooLong) WriteFunctions(string path, string source, Proto main, CancellationToken cancel)
    {
        var functions = new List<GeneratedFunction>();
        var tooLong = new List<Proto>();
        var index = 0;
        Write(main);
        return (new ScriptModel(path, source, functions.Count > 0 ? ProtoFingerprint.Of(main) : 0, functions.ToEquatable(), true, default), tooLong);

        // In the order of the runtime's CompiledFunctions.
        void Write(Proto proto)
        {
            cancel.ThrowIfCancellationRequested();
            if (FunctionWriter.Write(proto, index++) is { } function)
            {
                functions.Add(function);
            }
            else
            {
                tooLong.Add(proto);
            }

            foreach (var child in proto.Protos)
            {
                Write(child);   // no deeper than the parser's nesting limit
            }
        }
    }

    // Without a first line that starts with '#', but with its newline, as Lua reads files. A line directive stays.
    private static string WithoutHeader(string content)
    {
        if (!content.StartsWith("#", StringComparison.Ordinal) || LuaCompiler.StartsWithLineDirective(Encoding.UTF8.GetBytes(content)))
        {
            return content;
        }

        var newline = content.IndexOf('\n');
        return newline < 0 ? "" : content.Substring(newline);
    }

    private static SourcePlace StartOf(string path) => new(path, default, default);

    private static SourcePlace LineOf(string path, SourceText text, int line)
    {
        var place = text.Lines[Math.Min(line, text.Lines.Count) - 1];
        return new SourcePlace(path, place.Span, text.Lines.GetLinePositionSpan(place.Span));
    }

    /// <summary>Finds the scripts of a set and names them.</summary>
    /// <param name="set">The set.</param>
    /// <param name="projectFolder">The project's folder, or null if the build doesn't tell.</param>
    /// <param name="scripts">Every script of the project's sets.</param>
    public static ScriptSet Resolve(ScriptSetModel set, string? projectFolder, IEnumerable<ScriptModel> scripts)
    {
        var problems = new List<Problem>();
        var place = set.Place;
        void Refuse(string message) => problems.Add(new Problem(Diagnostics.Scripts, place, message));
        set = set with { Place = SourcePlace.None };

        var entries = new List<ScriptEntry>();
        if (projectFolder is null)
        {
            Refuse("The build doesn't say where the project is: the property 'ProjectDir' must be visible to the compiler.");
            return new ScriptSet(set, entries.ToEquatable(), problems.ToEquatable());
        }

        var folder = Normalize(projectFolder, set.Folder);
        var modules = new Dictionary<string, string>(StringComparer.Ordinal);
        var classes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // they are file names too
        foreach (var (script, path) in scripts
            .Select(s => (Script: s, Path: PathWithin(Normalize("", s.Path), folder)))
            .Where(s => s.Path is not null)
            .OrderBy(s => s.Path, StringComparer.Ordinal))
        {
            var module = ModuleOf(path!);
            if (modules.TryGetValue(module, out var other))
            {
                Refuse($"'{other}' and '{path}' are both the module '{module}'.");
                continue;
            }

            modules.Add(module, path!);
            if (script.IsUsable)
            {
                entries.Add(new ScriptEntry(set, ClassFor(module, classes), module, "@" + path, script));
            }
        }

        if (modules.Count == 0)
        {
            var pattern = set.Folder.Length == 0 ? "" : set.Folder.Replace('\\', '/').TrimEnd('/') + "/";
            Refuse($"There is no .lua file in the folder '{set.Folder}' among the project's AdditionalFiles. "
                + $"Add <AdditionalFiles Include=\"{pattern}**/*.lua\" /> to the project.");
        }

        return new ScriptSet(set, entries.OrderBy(e => e.Module, StringComparer.Ordinal).ToEquatable(), problems.ToEquatable());
    }

    // The name for which require looks for the file, with package.path as ?.lua;?/init.lua.
    private static string ModuleOf(string path)
    {
        var name = path.Substring(0, path.Length - Extension.Length);
        return (name.EndsWith("/init", StringComparison.Ordinal) ? name.Substring(0, name.Length - "/init".Length) : name).Replace('/', '.');
    }

    // With underscores before it, so that it isn't a member that the marked class has.
    private static string ClassFor(string module, HashSet<string> taken)
    {
        var name = "__Script_" + new string(module.Select(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') ? c : '_').ToArray());
        var unique = name;
        for (var i = 2; !taken.Add(unique); i++)
        {
            unique = $"{name}_{CodeWriter.Number(i)}";
        }

        return unique;
    }
}
