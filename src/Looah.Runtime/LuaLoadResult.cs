namespace Looah;

/// <summary>What loading a chunk gives: a function to call, or why the source was rejected.</summary>
// types-and-errors R4.
public abstract class LuaLoadResult
{
    private protected LuaLoadResult()
    {
    }

    /// <summary>The chunk compiled.</summary>
    public sealed class Loaded : LuaLoadResult
    {
        internal Loaded(LuaFunction function) => Function = function;

        /// <summary>The chunk's main function. Calling it runs the chunk.</summary>
        public LuaFunction Function { get; }
    }

    /// <summary>The chunk was rejected: a syntax error, or precompiled code.</summary>
    public sealed class Rejected : LuaLoadResult
    {
        internal Rejected(string message, string chunkName, int line)
        {
            Message = message;
            ChunkName = chunkName;
            Line = line;
        }

        /// <summary>The message as PUC-Rio's <c>loadstring</c> returns it, such as <c>[string "x"]:1: '=' expected near 'y'</c>.</summary>
        public string Message { get; }

        /// <summary>The chunk name the source was loaded with.</summary>
        public string ChunkName { get; }

        /// <summary>The line of the error, or 0 if it has none.</summary>
        public int Line { get; }
    }
}
