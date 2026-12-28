namespace Looah;

/// <summary>
/// Files held in memory: for tests, and for hosts that serve a mod's files from an archive.
/// It touches nothing outside the process.
/// </summary>
/// <remarks>
/// <para>
/// Directories are explicit, as on disk: a file can be created only in a directory that exists, and the root always
/// does. <see cref="AddFile"/> creates the directories above a file. Each open stream has its own position over the
/// file's shared bytes, as C's <c>FILE</c>s over one file do. Not thread-safe: use it from one thread at a time, as an
/// engine is used.
/// </para>
/// <para>
/// What the file system holds can't pass the capacity, so a script can't make the host allocate without bound: the
/// files' lengths, holes left by seeking past the end included, and for each file and directory
/// <see cref="EntrySize"/>, so empty files and long names cost something too. A write that would pass it is an
/// <see cref="IOException"/> whose <see cref="Exception.HResult"/> is <see cref="LuaIoResult.NoSpace"/>, as
/// <see cref="ILuaFileSystem.Open"/> describes; creating or renaming an entry that would fails with it. A write that
/// would make a file longer than an array holds is <see cref="LuaIoResult.FileTooLarge"/> instead. A removed file
/// still open keeps its bytes counted until its last stream is closed, as on disk.
/// </para>
/// </remarks>
// It touches nothing outside the process, so it lives outside Host/.
public sealed class LuaMemoryFileSystem : ILuaFileSystem
{
    /// <summary>What each file and directory takes from the capacity besides its name: <see cref="EntrySize"/>.</summary>
    public const int EntryOverhead = 256;

    private const string TemporaryFolder = ".tmp";

    private readonly Dictionary<string, Content> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _directories = new(StringComparer.Ordinal);
    private readonly long _capacity;
    private long _used;
    private long _temporaries;

    /// <summary>An empty file system holding at most <paramref name="capacity"/> bytes, 64 MiB unless given.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public LuaMemoryFileSystem(long capacity = 64 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _capacity = capacity;
    }

    /// <summary>
    /// How much of the capacity is in use: the bytes the files hold, holes and removed files still open included, and
    /// <see cref="EntrySize"/> for each file and directory.
    /// </summary>
    public long Used => _used;

    /// <summary>
    /// What a file or directory at <paramref name="path"/> (normalised) takes from the capacity besides its bytes:
    /// <see cref="EntryOverhead"/> plus two bytes for each character of the path, about what the entry and its name
    /// cost the host.
    /// </summary>
    public static long EntrySize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return EntryOverhead + (2L * path.Length);
    }

    /// <summary>Stores <paramref name="contents"/> (copied) at <paramref name="path"/>, creating the directories above it.</summary>
    /// <exception cref="ArgumentException">
    /// The path policy refuses <paramref name="path"/>, a directory is there, or the contents and the new entries don't
    /// fit in the capacity.
    /// </exception>
    public void AddFile(string path, ReadOnlySpan<byte> contents)
    {
        var normalized = Normalize(path);
        if (_directories.Contains(normalized))
        {
            throw new ArgumentException($"'{path}' is a directory.", nameof(path));
        }

        _files.TryGetValue(normalized, out var old);
        var freed = old is { OpenStreams: 0 } ? old.Length : 0;
        var entries = (old is null ? EntrySize(normalized) : 0) + MissingParentsSize(normalized);
        if (contents.Length + entries > _capacity - _used + freed)
        {
            throw new ArgumentException($"'{path}' doesn't fit in the file system's capacity.", nameof(contents));
        }

        AddParents(normalized);
        if (old is not null)
        {
            Unlink(old);
        }
        else
        {
            _used += EntrySize(normalized);
        }

#pragma warning disable RS0030 // the host's call, and within the capacity (engine R4)
        _files[normalized] = new Content(contents.ToArray());
#pragma warning restore RS0030
        _used += contents.Length;
    }

    /// <summary>Creates the directory <paramref name="path"/> and those above it.</summary>
    /// <exception cref="ArgumentException">
    /// The path policy refuses <paramref name="path"/>, a file is there, or the new directories don't fit in the capacity.
    /// </exception>
    public void AddDirectory(string path)
    {
        var normalized = Normalize(path);
        if (_files.ContainsKey(normalized))
        {
            throw new ArgumentException($"'{path}' is a file.", nameof(path));
        }

        var entries = (_directories.Contains(normalized) ? 0 : EntrySize(normalized)) + MissingParentsSize(normalized);
        if (entries > _capacity - _used)
        {
            throw new ArgumentException($"'{path}' doesn't fit in the file system's capacity.", nameof(path));
        }

        AddParents(normalized);
        if (_directories.Add(normalized))
        {
            _used += EntrySize(normalized);
        }
    }

    /// <summary>A copy of the file at <paramref name="path"/>, or <see langword="null"/> if there is none.</summary>
#pragma warning disable RS0030 // the host's call, not a script's (engine R4)
    public byte[]? GetFile(string path) =>
        LuaPath.TryNormalize(path, out var normalized) && _files.TryGetValue(normalized, out var content)
            ? content.Bytes.AsSpan(0, content.Length).ToArray()
            : null;
#pragma warning restore RS0030

    /// <inheritdoc/>
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        ArgumentNullException.ThrowIfNull(path);
        stream = null;
        if (_directories.Contains(path))
        {
            return LuaIoResult.Failure(LuaIoResult.IsADirectory);
        }

        if (!_files.TryGetValue(path, out var content))
        {
            var parent = ParentResult(path);
            if (!parent.Succeeded)
            {
                return parent;
            }

            if (!mode.Creates)
            {
                return LuaIoResult.Failure(LuaIoResult.NotFound);
            }

            if (!TryCharge(EntrySize(path)))
            {
                return LuaIoResult.Failure(LuaIoResult.NoSpace);
            }

            content = new Content([]);
            _files[path] = content;
        }

        if (mode.Truncates)
        {
            _used -= content.Length;
            content.Bytes = [];
            content.Length = 0;
        }

        stream = new ContentStream(this, content, mode.CanRead, mode.CanWrite, mode.Appends, startAtEnd: mode == LuaFileMode.Append);
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult Remove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_files.Remove(path, out var content))
        {
            Unlink(content);
            _used -= EntrySize(path);
            return LuaIoResult.Success;
        }

        if (!_directories.Contains(path))
        {
            var parent = ParentResult(path);
            return parent.Succeeded ? LuaIoResult.Failure(LuaIoResult.NotFound) : parent;
        }

        var prefix = path + "/";
        if (_files.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal)) || _directories.Any(d => d.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return LuaIoResult.Failure(LuaIoResult.NotEmpty);
        }

        _directories.Remove(path);
        _used -= EntrySize(path);
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult Rename(string from, string to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (!_files.TryGetValue(from, out var content))
        {
            if (_directories.Contains(from))
            {
                // Renaming directories isn't supported: a host that serves files rarely needs it.
                return LuaIoResult.Failure(LuaIoResult.AccessDenied);
            }

            var parent = ParentResult(from);
            return parent.Succeeded ? LuaIoResult.Failure(LuaIoResult.NotFound) : parent;
        }

        if (_directories.Contains(to))
        {
            return LuaIoResult.Failure(LuaIoResult.IsADirectory);
        }

        var target = ParentResult(to);
        if (!target.Succeeded)
        {
            return target;
        }

        if (from == to)
        {
            return LuaIoResult.Success;
        }

        // The entry's name changes length; a replaced file's entry goes, and its bytes once no stream has it open.
        var replacing = _files.TryGetValue(to, out var replaced);
        var growth = (replacing ? 0 : EntrySize(to)) - EntrySize(from);
        if (growth > _capacity - _used)
        {
            return LuaIoResult.Failure(LuaIoResult.NoSpace);
        }

        if (replacing)
        {
            _files.Remove(to);
            Unlink(replaced!);
        }

        _used += growth;
        _files.Remove(from);
        _files[to] = content;
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult CreateTemporary(out string path)
    {
        if (_files.ContainsKey(TemporaryFolder))
        {
            path = "";
            return LuaIoResult.Failure(LuaIoResult.NotADirectory);
        }

        do
        {
            path = $"{TemporaryFolder}/lua_{++_temporaries}";
        }
        while (_files.ContainsKey(path) || _directories.Contains(path));

        var folder = _directories.Contains(TemporaryFolder) ? 0 : EntrySize(TemporaryFolder);
        if (!TryCharge(folder + EntrySize(path)))
        {
            path = "";
            return LuaIoResult.Failure(LuaIoResult.NoSpace);
        }

        _directories.Add(TemporaryFolder);
        _files[path] = new Content([]);
        return LuaIoResult.Success;
    }

    private static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return LuaPath.TryNormalize(path, out var normalized)
            ? normalized
            : throw new ArgumentException($"The path policy refuses '{path}'.", nameof(path));
    }

    private static IOException NoSpace() => new(LuaIoResult.Describe(LuaIoResult.NoSpace), LuaIoResult.NoSpace);

    private static IOException TooLarge() => new(LuaIoResult.Describe(LuaIoResult.FileTooLarge), LuaIoResult.FileTooLarge);

    private void AddParents(string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var parent = path[..slash];
            if (_files.ContainsKey(parent))
            {
                throw new ArgumentException($"'{parent}' is a file.", nameof(path));
            }
        }

        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var parent = path[..slash];
            if (_directories.Add(parent))
            {
                _used += EntrySize(parent);
            }
        }
    }

    // What the directories above path that don't exist yet would take from the capacity.
    private long MissingParentsSize(string path)
    {
        long size = 0;
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            if (!_directories.Contains(path[..slash]))
            {
                size += EntryOverhead + (2L * slash);
            }
        }

        return size;
    }

    private bool TryCharge(long size)
    {
        if (size > _capacity - _used)
        {
            return false;
        }

        _used += size;
        return true;
    }

    // Whether path's directory exists: ENOENT if not, ENOTDIR if a file stands in the way.
    private LuaIoResult ParentResult(string path)
    {
        var slash = path.LastIndexOf('/');
        if (slash < 0)
        {
            return LuaIoResult.Success;
        }

        var parent = path[..slash];
        if (_directories.Contains(parent))
        {
            return LuaIoResult.Success;
        }

        for (var s = parent.IndexOf('/'); s >= 0; s = parent.IndexOf('/', s + 1))
        {
            if (_files.ContainsKey(parent[..s]))
            {
                return LuaIoResult.Failure(LuaIoResult.NotADirectory);
            }
        }

        return LuaIoResult.Failure(_files.ContainsKey(parent) ? LuaIoResult.NotADirectory : LuaIoResult.NotFound);
    }

    // The file is no longer reachable by name; its bytes stop counting once no stream has it open.
    private void Unlink(Content content)
    {
        content.Linked = false;
        if (content.OpenStreams == 0)
        {
            _used -= content.Length;
        }
    }

    private void Closed(Content content)
    {
        if (--content.OpenStreams == 0 && !content.Linked)
        {
            _used -= content.Length;
        }
    }

    // Makes room for content to reach length bytes: counts the growth against the capacity, then grows the buffer,
    // doubling while that stays within what the capacity still allows.
    private void Reserve(Content content, long length)
    {
        var growth = length - content.Length;
        if (growth <= 0)
        {
            return;
        }

        if (length > Array.MaxLength)
        {
            throw TooLarge();
        }

        if (growth > _capacity - _used)
        {
            throw NoSpace();
        }

        _used += growth;
        content.Length = (int)length;
        if (length > content.Bytes.Length)
        {
            var limit = Math.Min(Array.MaxLength, length + (_capacity - _used));
            var size = Math.Clamp(content.Bytes.Length * 2L, length, limit);
#pragma warning disable RS0030 // bounded by the file system's capacity, which the host sets (engine R4)
            Array.Resize(ref content.Bytes, (int)size);
#pragma warning restore RS0030
        }
    }

    private sealed class Content(byte[] bytes)
    {
        public byte[] Bytes = bytes;
        public int Length = bytes.Length;
        public int OpenStreams;
        public bool Linked = true;
    }

    // A view of one file with its own position. Writes grow the shared bytes; in an append mode every write goes to the
    // end first, as C's append modes do.
    private sealed class ContentStream : Stream
    {
        private readonly LuaMemoryFileSystem _owner;
        private readonly Content _content;
        private readonly bool _readable;
        private readonly bool _writable;
        private readonly bool _append;
        private long _position;
        private bool _closed;

        public ContentStream(LuaMemoryFileSystem owner, Content content, bool readable, bool writable, bool append, bool startAtEnd)
        {
            _owner = owner;
            _content = content;
            _readable = readable;
            _writable = writable;
            _append = append;
            _position = startAtEnd ? content.Length : 0;
            content.OpenStreams++;
        }

        public override bool CanRead => !_closed && _readable;

        public override bool CanSeek => !_closed;

        public override bool CanWrite => !_closed && _writable;

        public override long Length => _content.Length;

        public override long Position
        {
            get => _position;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (!_readable)
            {
                throw new NotSupportedException("The file isn't open for reading.");
            }

            if (_position >= _content.Length)
            {
                return 0;
            }

            var n = (int)Math.Min(buffer.Length, _content.Length - _position);
            _content.Bytes.AsSpan((int)_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (!_writable)
            {
                throw new NotSupportedException("The file isn't open for writing.");
            }

            if (_append)
            {
                _position = _content.Length;
            }

            // A file is one array, so it can't end past Array.MaxLength; checked before adding, which could overflow.
            if (_position > Array.MaxLength - buffer.Length)
            {
                throw TooLarge();
            }

            var oldLength = _content.Length;
            var end = _position + buffer.Length;
            _owner.Reserve(_content, end);
            if (_position > oldLength)
            {
                _content.Bytes.AsSpan(oldLength, (int)_position - oldLength).Clear(); // a hole reads as zeros
            }

            buffer.CopyTo(_content.Bytes.AsSpan((int)_position));
            _position = end;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => _content.Length + offset,
            };
            if (target < 0)
            {
                throw new IOException(LuaIoResult.Describe(LuaIoResult.InvalidArgument), LuaIoResult.InvalidArgument);
            }

            return _position = target;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                _owner.Closed(_content);
            }

            base.Dispose(disposing);
        }
    }
}
