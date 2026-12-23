namespace Looah;

/// <summary>
/// The files a script may reach, for <c>io</c> and <c>os.remove</c>, <c>os.rename</c> and <c>os.tmpname</c>
/// (add-host-libraries D1, host-ports R3, R4). The host passes one when it opens those libraries; without it a script
/// reaches no file.
/// </summary>
/// <remarks>
/// Every path given to these methods has passed <see cref="LuaPath.TryNormalize(ReadOnlySpan{byte}, out string?)"/>: relative, with <c>/</c> separators,
/// no <c>.</c>, <c>..</c> or empty segments, and nothing a Windows or POSIX system would read as a drive, device or
/// stream. An implementation maps it under its root. Expected failures are results, not exceptions (host-ports R7);
/// any exception that escapes becomes a Lua error (D-061).
/// </remarks>
public interface ILuaFileSystem
{
    /// <summary>Opens <paramref name="path"/> as <paramref name="mode"/> says; the caller owns the stream.</summary>
    /// <param name="path">The policy-approved path.</param>
    /// <param name="mode">What C's <c>fopen</c> mode asks for.</param>
    /// <param name="stream">
    /// The open file, readable and writable as the mode says, and seekable; <see langword="null"/> on failure. It starts
    /// at the file's start, except for <see cref="LuaFileMode.Append"/>, which starts at its end, as glibc's
    /// <c>fopen</c> does (<c>a+</c> reads from the start). The stream need not append by itself: in the append modes the
    /// io library seeks to the end before each write, as C does. It may keep writes in a buffer until
    /// <see cref="Stream.Flush()"/>, which must make them visible to the file's other streams: <c>file:flush</c> and
    /// <c>file:setvbuf</c>'s <c>"no"</c> and <c>"line"</c> modes call it.
    /// </param>
    /// <remarks>
    /// A directory at <paramref name="path"/> is <see cref="LuaIoResult.IsADirectory"/> in every mode. Once open, a
    /// failure the script should see as a result (a full disk, a quota) is an <see cref="IOException"/> from the stream
    /// whose <see cref="Exception.HResult"/> is the POSIX error number, such as
    /// <c>new IOException(LuaIoResult.Describe(LuaIoResult.NoSpace), LuaIoResult.NoSpace)</c>; the io library reads any
    /// other <see cref="IOException"/> as <see cref="LuaIoResult.FromException"/> does, so a Windows HRESULT keeps its
    /// meaning, and anything it doesn't recognise is <see cref="LuaIoResult.IoError"/>.
    /// </remarks>
    LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream);

    /// <summary>Removes the file, or the empty directory, at <paramref name="path"/>.</summary>
    LuaIoResult Remove(string path);

    /// <summary>Renames <paramref name="from"/> to <paramref name="to"/>, replacing a file there, as C's <c>rename</c> does.</summary>
    LuaIoResult Rename(string from, string to);

    /// <summary>Creates an empty file with a name no other has, and returns its policy-approved path.</summary>
    LuaIoResult CreateTemporary(out string path);
}

/// <summary>C's <c>fopen</c> modes, without <c>b</c>: files are bytes, with no line-ending translation (add-host-libraries D4).</summary>
public enum LuaFileMode
{
    /// <summary><c>r</c>: an existing file, for reading.</summary>
    Read,

    /// <summary><c>w</c>: created or emptied, for writing.</summary>
    Write,

    /// <summary><c>a</c>: created if missing, for writing at its end.</summary>
    Append,

    /// <summary><c>r+</c>: an existing file, for reading and writing.</summary>
    ReadUpdate,

    /// <summary><c>w+</c>: created or emptied, for reading and writing.</summary>
    WriteUpdate,

    /// <summary><c>a+</c>: created if missing, for reading anywhere, from its start, and writing at its end.</summary>
    AppendUpdate,
}

/// <summary>What each <see cref="LuaFileMode"/> allows, as C's <c>fopen</c> reads its mode, for the io library and ports alike.</summary>
public static class LuaFileModes
{
    extension(LuaFileMode mode)
    {
        /// <summary>Whether the mode allows reading: all but <c>w</c> and <c>a</c>.</summary>
        public bool CanRead => mode is not (LuaFileMode.Write or LuaFileMode.Append);

        /// <summary>Whether the mode allows writing: all but <c>r</c>.</summary>
        public bool CanWrite => mode is not LuaFileMode.Read;

        /// <summary>Whether every write goes to the end: <c>a</c> and <c>a+</c>.</summary>
        public bool Appends => mode is LuaFileMode.Append or LuaFileMode.AppendUpdate;

        /// <summary>Whether a missing file is created: all but <c>r</c> and <c>r+</c>.</summary>
        public bool Creates => mode is not (LuaFileMode.Read or LuaFileMode.ReadUpdate);

        /// <summary>Whether an existing file is emptied: <c>w</c> and <c>w+</c>.</summary>
        public bool Truncates => mode is LuaFileMode.Write or LuaFileMode.WriteUpdate;
    }
}

/// <summary>The environment variables a script may read with <c>os.getenv</c> (add-host-libraries D1).</summary>
public interface ILuaEnvironment
{
    /// <summary>The variable's value, or <see langword="null"/> if it isn't set or the script may not see it.</summary>
    string? Get(string name);
}

/// <summary>The process, for <c>os.execute</c> and <c>os.exit</c> (add-host-libraries D1, D7).</summary>
public interface ILuaProcess
{
    /// <summary>
    /// Runs <paramref name="command"/> through a shell and returns the shell's exit code (0–255 on POSIX systems), or −1
    /// if it couldn't be started; for <see langword="null"/>, returns nonzero if there is a shell, as C's <c>system</c>
    /// does.
    /// </summary>
    /// <remarks>
    /// The exit code, not C's wait status: on Linux, PUC-Rio's <c>os.execute("exit 3")</c> returns <c>system</c>'s raw
    /// status, 768, and converting is the os library's business, the same on every platform.
    /// </remarks>
    int Execute(string? command);

    /// <summary>
    /// Ends the process with <paramref name="code"/>, or returns to let the host decide: <c>os.exit</c> then throws
    /// <see cref="LuaExitException"/>, which unwinds the script to the host.
    /// </summary>
    void Exit(int code);
}
