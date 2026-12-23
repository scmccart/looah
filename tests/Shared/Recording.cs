using System.Text;

namespace Looah.Tests;

/// <summary>A stand-alone interpreter that expected output is recorded from.</summary>
/// <param name="Name">How it names itself in an uncaught error's line.</param>
/// <param name="Extension">The extension of the files recorded from it, beside their scripts.</param>
/// <param name="ConvertsErrorObjects">Whether it reports an uncaught error object by its <c>__tostring</c>.</param>
public sealed record ReferenceInterpreter(string Name, string Extension, bool ConvertsErrorObjects)
{
    /// <summary>PUC-Rio Lua 5.1.5, recorded by <c>tools/record-conformance.sh</c>.</summary>
    public static ReferenceInterpreter PucRio { get; } = new("lua5.1", ".puc", ConvertsErrorObjects: false);

    /// <summary>LuaJIT at <see cref="Recording.LuaJitVersion"/>, recorded by <c>tools/record-luajit.sh</c>.</summary>
    public static ReferenceInterpreter LuaJit { get; } = new("luajit", ".luajit", ConvertsErrorObjects: true);
}

/// <summary>
/// The output recorded for a script (add-luajit-extensions D1), or the <paramref name="Problem"/> that makes the
/// recording unusable, with the output then empty.
/// </summary>
public sealed record Recording(byte[] Output, ReferenceInterpreter Interpreter, string? Problem = null)
{
    /// <summary>The version string <c>tools/record-luajit.sh</c> pins and writes as the first line of every .luajit file.</summary>
    public const string LuaJitVersion = "LuaJIT 2.1.1795877850";

    /// <summary>The interpreter <paramref name="script"/> is checked against: LuaJIT if it has a .luajit, else PUC-Rio.</summary>
    public static ReferenceInterpreter InterpreterOf(string script) =>
        File.Exists(Path.ChangeExtension(script, ReferenceInterpreter.LuaJit.Extension))
            ? ReferenceInterpreter.LuaJit
            : ReferenceInterpreter.PucRio;

    /// <summary>
    /// Reads what <paramref name="script"/> is checked against, a .luajit without its header line. One that doesn't start
    /// with the pinned version's header is a <see cref="Problem"/>.
    /// </summary>
    public static Recording Read(string script)
    {
        var interpreter = InterpreterOf(script);
        var bytes = File.ReadAllBytes(Path.ChangeExtension(script, interpreter.Extension));
        if (interpreter != ReferenceInterpreter.LuaJit)
        {
            return new Recording(bytes, interpreter);
        }

        var header = Encoding.ASCII.GetBytes("-- " + LuaJitVersion + "\n");
        if (bytes.AsSpan().StartsWith(header))
        {
            return new Recording(bytes[header.Length..], interpreter);
        }

        var end = bytes.AsSpan().IndexOf((byte)'\n');
        var first = Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
        return new Recording(
            [], interpreter, $"{script}: .luajit starts with \"{first}\", not \"-- {LuaJitVersion}\"; re-record it with tools/record-luajit.sh");
    }
}
