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
        NoSpace => "No space left on device",
        IllegalSeek => "Illegal seek",
        ReadOnly => "Read-only file system",
        NotEmpty => "Directory not empty",
        NameTooLong => "File name too long",
        TooManyLinks => "Too many levels of symbolic links",
        _ => $"Unknown error {code}",
    };
}
