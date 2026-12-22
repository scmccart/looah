namespace Looah;

/// <summary>
/// What a port's file operation did: success, or a POSIX error number and its message, which a script sees as
/// <c>nil, "path: message", code</c> (add-host-libraries D1, D8, host-ports R7).
/// </summary>
public readonly struct LuaIoResult
{
    /// <summary>No such file or directory.</summary>
    public const int NotFound = 2;

    /// <summary>Input/output error.</summary>
    public const int IoError = 5;

    /// <summary>Bad file descriptor: reading a file not open for reading, or writing one not open for writing.</summary>
    public const int BadFile = 9;

    /// <summary>Permission denied; also a path the policy refused.</summary>
    public const int AccessDenied = 13;

    /// <summary>File exists.</summary>
    public const int Exists = 17;

    /// <summary>Not a directory.</summary>
    public const int NotADirectory = 20;

    /// <summary>Is a directory.</summary>
    public const int IsADirectory = 21;

    /// <summary>Invalid argument.</summary>
    public const int InvalidArgument = 22;

    /// <summary>Too many open files.</summary>
    public const int TooManyOpenFiles = 24;

    /// <summary>File too large: a write past the largest file the file system holds.</summary>
    public const int FileTooLarge = 27;

    /// <summary>No space left on device; also the write quota.</summary>
    public const int NoSpace = 28;

    /// <summary>Illegal seek: seeking a stream that can't, such as the standard output.</summary>
    public const int IllegalSeek = 29;

    /// <summary>Read-only file system.</summary>
    public const int ReadOnly = 30;

    /// <summary>Directory not empty.</summary>
    public const int NotEmpty = 39;

    /// <summary>File name too long.</summary>
    public const int NameTooLong = 36;

    /// <summary>Too many levels of symbolic links.</summary>
    public const int TooManyLinks = 40;

    private LuaIoResult(int code, string? message)
    {
        Code = code;
        Message = message;
    }

    /// <summary>Success.</summary>
    public static LuaIoResult Success => default;

    /// <summary>Whether the operation succeeded.</summary>
    public bool Succeeded => Code == 0;

    /// <summary>The POSIX error number, or 0 on success.</summary>
    public int Code { get; }

    /// <summary>The error's text, without the path, or <see langword="null"/> on success.</summary>
    public string? Message { get; }

    /// <summary>A failure with <paramref name="code"/> and glibc's <c>strerror</c> text for it.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> isn't positive.</exception>
    public static LuaIoResult Failure(int code) => Failure(code, Describe(code));

    /// <summary>A failure with <paramref name="code"/> and <paramref name="message"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> isn't positive.</exception>
    public static LuaIoResult Failure(int code, string message)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(code);
        ArgumentNullException.ThrowIfNull(message);
        return new LuaIoResult(code, message);
    }

    /// <summary>
    /// The failure an exception from a stream or from <c>System.IO</c> stands for: not found, a name too long or access
    /// denied by the exception's type; then a POSIX error number from 1 to 133 in its <see cref="Exception.HResult"/>, as
    /// a port's stream throws it (<see cref="ILuaFileSystem.Open"/>) and .NET sets it on Linux; then a Windows
    /// <c>0x8007xxxx</c> HRESULT, read as the C runtime maps its Win32 error to <c>errno</c>. Anything else is
    /// <see cref="IoError"/>.
    /// </summary>
    /// <remarks>Only the exception is inspected, so it means the same on every platform and file system.</remarks>
    public static LuaIoResult FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Failure(exception switch
        {
            FileNotFoundException or DirectoryNotFoundException => NotFound,
            PathTooLongException => NameTooLong,
            UnauthorizedAccessException => AccessDenied,
            IOException { HResult: >= 1 and <= 133 } e => e.HResult,
            IOException e when ((uint)e.HResult & 0xFFFF0000u) == 0x80070000u => FromWin32(e.HResult & 0xFFFF),
            _ => IoError,
        });
    }

    // The Win32 error in a Windows HRESULT, as the C runtime maps it to errno.
    private static int FromWin32(int error) => error switch
    {
        2 or 3 or 15 or 53 or 161 => NotFound, // file, path, drive, network path, bad path name
        5 or 32 or 33 => AccessDenied, // access denied, sharing and lock violations
        80 or 183 => Exists,
        19 => ReadOnly, // write-protected
        39 or 112 => NoSpace, // handle disk full, disk full
        4 => TooManyOpenFiles,
        87 or 123 => InvalidArgument, // invalid parameter, invalid name
        145 => NotEmpty,
        206 => NameTooLong,
        267 => NotADirectory, // the directory name is invalid
        1921 => TooManyLinks, // the name can't be resolved
        _ => IoError,
    };

    /// <summary>glibc's <c>strerror</c> text for <paramref name="code"/>, as Lua 5.1 shows it on Linux.</summary>
    public static string Describe(int code) => code switch
    {
        NotFound => "No such file or directory",
        IoError => "Input/output error",
        BadFile => "Bad file descriptor",
        AccessDenied => "Permission denied",
        Exists => "File exists",
        NotADirectory => "Not a directory",
        IsADirectory => "Is a directory",
        InvalidArgument => "Invalid argument",
        TooManyOpenFiles => "Too many open files",
        FileTooLarge => "File too large",
        NoSpace => "No space left on device",
        IllegalSeek => "Illegal seek",
        ReadOnly => "Read-only file system",
        NotEmpty => "Directory not empty",
        NameTooLong => "File name too long",
        TooManyLinks => "Too many levels of symbolic links",
        _ => $"Unknown error {code}",
    };
}
