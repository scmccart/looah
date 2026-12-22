namespace Looah;

/// <summary>
/// The files a script may reach, for <c>io</c> and <c>os.remove</c>, <c>os.rename</c> and <c>os.tmpname</c>
/// (add-host-libraries D1, host-ports R3, R4). The host passes one when it opens those libraries; without it a script
/// reaches no file.
/// </summary>
/// <remarks>
/// Every path given to these methods has passed <see cref="LuaPath.TryNormalize"/>: relative, with <c>/</c> separators,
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
    /// The open file, positioned at its start (at its end for the append modes), readable and writable as the mode
    /// says, and seekable; <see langword="null"/> on failure.
    /// </param>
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

    /// <summary><c>a+</c>: created if missing, for reading anywhere and writing at its end.</summary>
    AppendUpdate,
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
    /// Runs <paramref name="command"/> through a shell and returns its exit status, as C's <c>system</c> does; for
    /// <see langword="null"/>, returns nonzero if there is a shell.
    /// </summary>
    int Execute(string? command);

    /// <summary>
    /// Ends the process with <paramref name="code"/>, or returns to let the host decide: <c>os.exit</c> then throws
    /// <see cref="LuaExitException"/>, which unwinds the script to the host.
    /// </summary>
    void Exit(int code);
}
