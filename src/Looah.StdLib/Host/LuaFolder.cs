using System.Text;

namespace Looah;

/// <summary>
/// A folder on disk as a script's file system (add-host-libraries D3, host-ports R5, R6): every path the policy approves
/// is mapped under the folder, and refused if links lead it out.
/// </summary>
/// <remarks>
/// <para>
/// Each operation resolves the path the way the operating system will: one component at a time from the folder's
/// real path, following every symbolic link or junction it meets (and the links in their targets, and <c>..</c> after
/// a link, physically), whether or not the last component exists yet. If the result isn't the folder or inside it
/// (<see cref="LuaPath.IsWithin"/>, comparing names ordinally) the operation is refused with "path not allowed" and
/// <see cref="LuaIoResult.AccessDenied"/>; links that stay inside work. <c>Remove</c> and <c>Rename</c> act on a final
/// link itself, as C's <c>remove</c> and <c>rename</c> do, but both its parent and its target must be inside.
/// </para>
/// <para>
/// The check and the operation are separate calls, so a program other than the script that swaps a component for a
/// link in between can win that race; scripts can't create links. Hard links, bind mounts and mount points inside the
/// folder aren't links and are the host's to avoid. Failures become POSIX error numbers with glibc's texts, the same on
/// every platform. Safe to use from several engines at once: it holds nothing but the folder's path.
/// </para>
/// </remarks>
public sealed class LuaFolder : ILuaFileSystem
{
    private const string TemporaryFolder = ".tmp";

    // Linux's limit on links followed while resolving one path (MAXSYMLINKS).
    private const int MaxLinks = 40;

    private readonly string _root;

    /// <summary>Serves the files under <paramref name="root"/>, which must exist.</summary>
    /// <exception cref="ArgumentException"><paramref name="root"/> is null or empty.</exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> isn't a directory.</exception>
    /// <exception cref="IOException">The links in <paramref name="root"/> can't be resolved.</exception>
    public LuaFolder(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var full = Path.GetFullPath(root);
        var start = Path.GetPathRoot(full)!;
        var resolved = Resolve(start, full[start.Length..], out var real);
        if (!resolved.Succeeded)
        {
            throw new IOException($"The folder '{root}' can't be resolved: {resolved.Message}.", resolved.Code);
        }

        if (!Directory.Exists(real))
        {
            throw new DirectoryNotFoundException($"The folder '{root}' doesn't exist.");
        }

        _root = Path.TrimEndingDirectorySeparator(real);
    }

    /// <summary>The folder's real path, with its links resolved: the bound every path is checked against.</summary>
    public string Root => _root;

    /// <inheritdoc/>
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        stream = null;
        var located = Locate(path, out var real, out _);
        if (!located.Succeeded)
        {
            return located;
        }

        if (Directory.Exists(real))
        {
            return LuaIoResult.Failure(LuaIoResult.IsADirectory);
        }

        var (fileMode, access) = mode switch
        {
            LuaFileMode.Read => (FileMode.Open, FileAccess.Read),
            LuaFileMode.Write => (FileMode.Create, FileAccess.Write),
            LuaFileMode.Append => (FileMode.OpenOrCreate, FileAccess.Write),
            LuaFileMode.ReadUpdate => (FileMode.Open, FileAccess.ReadWrite),
            LuaFileMode.WriteUpdate => (FileMode.Create, FileAccess.ReadWrite),
            LuaFileMode.AppendUpdate => (FileMode.OpenOrCreate, FileAccess.ReadWrite),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

        try
        {
            var file = new FileStream(real, fileMode, access, FileShare.ReadWrite | FileShare.Delete);
            if (mode == LuaFileMode.Append)
            {
                file.Seek(0, SeekOrigin.End);
            }

            stream = file;
            return LuaIoResult.Success;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Explain(e, real);
        }
    }

    /// <inheritdoc/>
    public LuaIoResult Remove(string path)
    {
        var located = Locate(path, out _, out var entry);
        if (!located.Succeeded)
        {
            return located;
        }

        try
        {
            if (IsLink(entry))
            {
                RemoveLink(entry);
            }
            else if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: false);
            }
            else if (File.Exists(entry))
            {
                File.Delete(entry);
            }
            else
            {
                return Missing(entry);
            }

            return LuaIoResult.Success;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Explain(e, entry);
        }
    }

    /// <inheritdoc/>
    public LuaIoResult Rename(string from, string to)
    {
        var located = Locate(from, out var fromReal, out var fromEntry);
        if (!located.Succeeded)
        {
            return located;
        }

        located = Locate(to, out _, out var toEntry);
        if (!located.Succeeded)
        {
            return located;
        }

        if (fromReal == _root)
        {
            return LuaPath.Refused;
        }

        try
        {
            if (IsLink(fromEntry))
            {
                MoveLink(fromEntry, toEntry);
            }
            else if (Directory.Exists(fromEntry))
            {
                if (File.Exists(toEntry))
                {
                    return LuaIoResult.Failure(LuaIoResult.NotADirectory);
                }

                Directory.Move(fromEntry, toEntry);
            }
            else if (File.Exists(fromEntry))
            {
                if (Directory.Exists(toEntry))
                {
                    return LuaIoResult.Failure(LuaIoResult.IsADirectory);
                }

                File.Move(fromEntry, toEntry, overwrite: true);
            }
            else
            {
                return Missing(fromEntry);
            }

            return LuaIoResult.Success;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Explain(e, toEntry);
        }
    }

    /// <inheritdoc/>
    public LuaIoResult CreateTemporary(out string path)
    {
        path = "";
        var located = Locate(TemporaryFolder, out var folder, out _);
        if (!located.Succeeded)
        {
            return located;
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Explain(e, folder);
        }

        while (true)
        {
            var name = "lua_" + Path.GetRandomFileName().Replace(".", "", StringComparison.Ordinal);
            try
            {
                new FileStream(Path.Join(folder, name), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
                path = TemporaryFolder + "/" + name;
                return LuaIoResult.Success;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                var result = Explain(e, folder);
                if (result.Code != LuaIoResult.Exists)
                {
                    return result;
                }
            }
        }
    }

    /// <summary>The POSIX error number for an exception from <c>System.IO</c>, on this platform.</summary>
    /// <remarks>
    /// The exception's type first; then its <see cref="Exception.HResult"/>, which .NET sets to the <c>errno</c> on
    /// Unix and to <c>0x8007xxxx</c> with the Win32 error on Windows. Anything else is <see cref="LuaIoResult.IoError"/>.
    /// </remarks>
    internal static int ErrorNumber(Exception exception) => exception switch
    {
        FileNotFoundException or DirectoryNotFoundException => LuaIoResult.NotFound,
        PathTooLongException => LuaIoResult.NameTooLong,
        UnauthorizedAccessException => LuaIoResult.AccessDenied,
        IOException { HResult: > 0 and < 0x1000 } e => FromErrno(e.HResult),
        IOException e when ((uint)e.HResult & 0xFFFF0000u) == 0x80070000u => FromWin32(e.HResult & 0xFFFF),
        _ => LuaIoResult.IoError,
    };

    // The errno .NET reports on Unix, as Linux numbers it. macOS and the BSDs number the codes above 34 differently.
    internal static int FromErrno(int errno)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsFreeBSD())
        {
            errno = errno switch
            {
                62 => LuaIoResult.TooManyLinks,
                63 => LuaIoResult.NameTooLong,
                66 => LuaIoResult.NotEmpty,
                36 or 39 or 40 => 0,
                _ => errno,
            };
        }

        return errno switch
        {
            1 => LuaIoResult.AccessDenied, // EPERM
            LuaIoResult.NotFound or LuaIoResult.IoError or LuaIoResult.AccessDenied or LuaIoResult.Exists
                or LuaIoResult.NotADirectory or LuaIoResult.IsADirectory or LuaIoResult.InvalidArgument
                or LuaIoResult.TooManyOpenFiles or LuaIoResult.NoSpace or LuaIoResult.ReadOnly
                or LuaIoResult.NameTooLong or LuaIoResult.NotEmpty or LuaIoResult.TooManyLinks => errno,
            _ => LuaIoResult.IoError,
        };
    }

    // The Win32 error in a Windows HRESULT, as the C runtime maps it to errno.
    internal static int FromWin32(int error) => error switch
    {
        2 or 3 or 15 or 53 or 161 => LuaIoResult.NotFound, // file, path, drive, network path, bad path name
        5 or 32 or 33 => LuaIoResult.AccessDenied, // access denied, sharing and lock violations
        80 or 183 => LuaIoResult.Exists,
        19 => LuaIoResult.ReadOnly, // write-protected
        39 or 112 => LuaIoResult.NoSpace, // handle disk full, disk full
        4 => LuaIoResult.TooManyOpenFiles,
        87 or 123 => LuaIoResult.InvalidArgument, // invalid parameter, invalid name
        145 => LuaIoResult.NotEmpty,
        206 => LuaIoResult.NameTooLong,
        267 => LuaIoResult.NotADirectory, // the directory name is invalid
        1921 => LuaIoResult.TooManyLinks, // the name can't be resolved
        _ => LuaIoResult.IoError,
    };

    private static bool IsLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    // A link to a directory is a directory entry on Windows and a file on Unix.
    private static void RemoveLink(string link)
    {
        if (OperatingSystem.IsWindows() && new FileInfo(link).Attributes.HasFlag(FileAttributes.Directory))
        {
            Directory.Delete(link);
        }
        else
        {
            File.Delete(link);
        }
    }

    private static void MoveLink(string from, string to)
    {
        if (OperatingSystem.IsWindows() && new FileInfo(from).Attributes.HasFlag(FileAttributes.Directory))
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to, overwrite: true);
        }
    }

    // Resolves path (relative, with '/' separators) from start, a real directory path, as the operating system would:
    // component by component, following every link, with '..' taken physically.
    private static LuaIoResult Resolve(string start, string path, out string real)
    {
        var pending = new Stack<string>();
        Push(pending, path);
        var current = start;
        var links = 0;
        while (pending.TryPop(out var name))
        {
            if (name.Length == 0 || name == ".")
            {
                continue;
            }

            if (name == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Join(current, name);
            string? target;
            try
            {
                target = new FileInfo(next).LinkTarget;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                target = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                real = next;
                return LuaIoResult.Failure(ErrorNumber(e));
            }

            if (target is null)
            {
                current = next;
                continue;
            }

            if (++links > MaxLinks)
            {
                real = next;
                return LuaIoResult.Failure(LuaIoResult.TooManyLinks);
            }

            if (target.StartsWith(@"\??\", StringComparison.Ordinal))
            {
                // A junction's NT path: only a drive (\??\C:\…) or a UNC share (\??\UNC\server\share\…) has a Win32
                // form. Anything else in the NT namespace (volumes by GUID, GLOBALROOT, devices) is refused, rather
                // than read as a relative path.
                var nt = target[4..];
                if (nt.Length >= 3 && char.IsAsciiLetter(nt[0]) && nt[1] == ':' && nt[2] == '\\')
                {
                    target = nt;
                }
                else if (nt.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase))
                {
                    target = @"\\" + nt[4..]; // fully qualified, so the final IsWithin check refuses it
                }
                else
                {
                    real = next;
                    return LuaPath.Refused;
                }
            }

            if (Path.IsPathRooted(target))
            {
                var full = Path.IsPathFullyQualified(target) ? target : Path.GetFullPath(target, current);
                var root = Path.GetPathRoot(full)!;
                current = root;
                Push(pending, full[root.Length..]);
            }
            else
            {
                Push(pending, target); // relative to the link's directory, which is current
            }
        }

        real = current;
        return LuaIoResult.Success;
    }

    private static void Push(Stack<string> pending, string path)
    {
        var names = path.Split(['/', Path.DirectorySeparatorChar]);
        for (var i = names.Length - 1; i >= 0; i--)
        {
            pending.Push(names[i]);
        }
    }

    // real: the path with every link followed, for opening. entry: its parent resolved and its last name as given, for
    // removing or renaming the entry itself. Both must be inside the root.
    private LuaIoResult Locate(string path, out string real, out string entry)
    {
        ArgumentNullException.ThrowIfNull(path);
        real = entry = "";
        if (!LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized))
        {
            return LuaPath.Refused;
        }

        var slash = normalized.LastIndexOf('/');
        var resolved = Resolve(_root, slash < 0 ? "" : normalized[..slash], out var parent);
        if (!resolved.Succeeded)
        {
            return resolved;
        }

        if (!LuaPath.IsWithin(_root, parent))
        {
            return LuaPath.Refused;
        }

        entry = Path.Join(parent, normalized[(slash + 1)..]);
        resolved = Resolve(parent, normalized[(slash + 1)..], out real);
        if (!resolved.Succeeded)
        {
            return resolved;
        }

        return LuaPath.IsWithin(_root, real) ? LuaIoResult.Success : LuaPath.Refused;
    }

    // ENOTDIR when a file stands where a directory should, which Unix reports as a missing directory; otherwise the
    // exception's own number.
    private LuaIoResult Explain(Exception e, string path) =>
        e is FileNotFoundException or DirectoryNotFoundException ? Missing(path) : LuaIoResult.Failure(ErrorNumber(e));

    private LuaIoResult Missing(string path)
    {
        for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Length > _root.Length; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(dir))
            {
                return LuaIoResult.Failure(LuaIoResult.NotADirectory);
            }
        }

        return LuaIoResult.Failure(LuaIoResult.NotFound);
    }
}
