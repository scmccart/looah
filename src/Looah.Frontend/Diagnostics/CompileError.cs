namespace Looah.Frontend.Diagnostics;

/// <summary>
/// Unwinds the lexer, parser or compiler to <see cref="LuaCompiler.Compile"/> at the first error, which returns its
/// diagnostic (types-and-errors R3). Never leaves the assembly.
/// </summary>
internal sealed class CompileError(LuaDiagnostic diagnostic) : Exception
{
    public LuaDiagnostic Diagnostic { get; } = diagnostic;

    /// <summary>Made only when asked for: the diagnostic makes its own, which may quote a token as long as the source.</summary>
    public override string Message => Diagnostic.Message;
}
