namespace Looah.Frontend.Diagnostics;

/// <summary>
/// Unwinds the lexer, parser or compiler to <see cref="LuaCompiler.Compile"/> at the first error, which returns its
/// diagnostic (types-and-errors R3). Never leaves the assembly.
/// </summary>
internal sealed class CompileError(LuaDiagnostic diagnostic) : Exception(diagnostic.Message)
{
    public LuaDiagnostic Diagnostic { get; } = diagnostic;
}
