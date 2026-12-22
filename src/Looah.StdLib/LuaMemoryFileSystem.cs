namespace Looah;

/// <summary>
/// Files held in memory (add-host-libraries D3): for tests, and for hosts that serve a mod's files from an archive.
/// It touches nothing outside the process, so it lives outside <c>Host/</c>.
/// </summary>
/// <remarks>
/// <para>
/// Directories are explicit, as on disk: a file can be created only in a directory that exists, and the root always
/// does. <see cref="AddFile"/> creates the directories above a file. Each open stream has its own position over the
/// file's shared bytes, as C's <c>FILE</c>s over one file do. Not thread-safe: use it from one thread at a time, as an
/// engine is used.
/// </para>
/// <para>
/// The files' lengths together, holes left by seeking past the end included, can't pass the capacity, so a script
/// can't make the host allocate without bound. A write that would is an <see cref="IOException"/> whose
/// <see cref="Exception.HResult"/> is <see cref="LuaIoResult.NoSpace"/>, as <see cref="ILuaFileSystem.Open"/> describes.
/// A removed file still open counts until its last stream is closed, as on disk.
/// </para>
/// </remarks>
public sealed class LuaMemoryFileSystem : ILuaFileSystem
{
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

    /// <summary>The bytes the files hold, holes and removed files still open included.</summary>
    public long Used => _used;

    /// <summary>Stores <paramref name="contents"/> (copied) at <paramref name="path"/>, creating the directories above it.</summary>
    /// <exception cref="ArgumentException">
    /// The path policy refuses <paramref name="path"/>, a directory is there, or the contents don't fit in the capacity.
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
        if (contents.Length > _capacity - _used + freed)
        {
            throw new ArgumentException($"'{path}' doesn't fit in the file system's capacity.", nameof(contents));
        }

        AddParents(normalized);
        if (old is not null)
        {
            Unlink(old);
        }

        _files[normalized] = new Content(contents.ToArray());
        _used += contents.Length;
    }

    /// <summary>Creates the directory <paramref name="path"/> and those above it.</summary>
    /// <exception cref="ArgumentException">The path policy refuses <paramref name="path"/>, or a file is there.</exception>
    public void AddDirectory(string path)
    {
        var normalized = Normalize(path);
        if (_files.ContainsKey(normalized))
        {
            throw new ArgumentException($"'{path}' is a file.", nameof(path));
        }

        AddParents(normalized);
        _directories.Add(normalized);
    }

    /// <summary>A copy of the file at <paramref name="path"/>, or <see langword="null"/> if there is none.</summary>
    public byte[]? GetFile(string path) =>
        LuaPath.TryNormalize(System.Text.Encoding.UTF8.GetBytes(path), out var normalized) && _files.TryGetValue(normalized, out var content)
            ? content.Bytes.AsSpan(0, content.Length).ToArray()
            : null;

    /// <inheritdoc/>
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        ArgumentNullException.ThrowIfNull(path);
        stream = null;
        if (_directories.Contains(path))
        {
            return LuaIoResult.Failure(LuaIoResult.IsADirectory);
        }

        var exists = _files.TryGetValue(path, out var content);
        if (!exists && mode is LuaFileMode.Read or LuaFileMode.ReadUpdate)
        {
            var parent = ParentResult(path);
            return parent.Succeeded ? LuaIoResult.Failure(LuaIoResult.NotFound) : parent;
        }

        if (!exists)
        {
            var parent = ParentResult(path);
            if (!parent.Succeeded)
            {
                return parent;
            }

            content = new Content([]);
            _files[path] = content;
        }

        if (mode is LuaFileMode.Write or LuaFileMode.WriteUpdate)
        {
            _used -= content!.Length;
            content.Bytes = [];
            content.Length = 0;
        }

        var readable = mode is not (LuaFileMode.Write or LuaFileMode.Append);
        var writable = mode is not LuaFileMode.Read;
        var append = mode is LuaFileMode.Append or LuaFileMode.AppendUpdate;
        stream = new ContentStream(this, content!, readable, writable, append, startAtEnd: mode == LuaFileMode.Append);
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult Remove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_files.Remove(path, out var content))
        {
            Unlink(content);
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

        if (_files.Remove(to, out var replaced))
        {
            Unlink(replaced);
        }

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

        _directories.Add(TemporaryFolder);
        do
        {
            path = $"{TemporaryFolder}/lua_{++_temporaries}";
        }
        while (_files.ContainsKey(path) || _directories.Contains(path));

        _files[path] = new Content([]);
        return LuaIoResult.Success;
    }

    private static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return LuaPath.TryNormalize(System.Text.Encoding.UTF8.GetBytes(path), out var normalized)
            ? normalized
            : throw new ArgumentException($"The path policy refuses '{path}'.", nameof(path));
    }

    private static IOException NoSpace() => new(LuaIoResult.Describe(LuaIoResult.NoSpace), LuaIoResult.NoSpace);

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
            _directories.Add(path[..slash]);
        }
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

        if (growth > _capacity - _used || length > Array.MaxLength)
        {
            throw NoSpace();
        }

        _used += growth;
        content.Length = (int)length;
        if (length > content.Bytes.Length)
        {
            var limit = Math.Min(Array.MaxLength, length + (_capacity - _used));
            var size = Math.Clamp(content.Bytes.Length * 2L, length, limit);
            Array.Resize(ref content.Bytes, (int)size);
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
