namespace Looah;

/// <summary>File systems built from others (add-host-libraries D3).</summary>
public static class LuaFileSystems
{
    /// <summary>
    /// <paramref name="inner"/> without writing: write modes, <c>Remove</c>, <c>Rename</c> and <c>CreateTemporary</c>
    /// fail with "Read-only file system" (30), and reading passes through.
    /// </summary>
    public static ILuaFileSystem ReadOnly(ILuaFileSystem inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return new ReadOnlyFileSystem(inner);
    }

    private sealed class ReadOnlyFileSystem(ILuaFileSystem inner) : ILuaFileSystem
    {
        private static LuaIoResult Refused => LuaIoResult.Failure(LuaIoResult.ReadOnly);

        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            if (mode != LuaFileMode.Read)
            {
                stream = null;
                return Refused;
            }

            return inner.Open(path, mode, out stream);
        }

        public LuaIoResult Remove(string path) => Refused;

        public LuaIoResult Rename(string from, string to) => Refused;

        public LuaIoResult CreateTemporary(out string path)
        {
            path = "";
            return Refused;
        }
    }
}
