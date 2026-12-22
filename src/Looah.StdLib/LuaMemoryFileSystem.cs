namespace Looah;

/// <summary>
/// Files held in memory (add-host-libraries D3): for tests, and for hosts that serve a mod's files from an archive.
/// It touches nothing outside the process, so it lives outside <c>Host/</c>.
/// </summary>
/// <remarks>
/// Directories are explicit, as on disk: a file can be created only in a directory that exists, and the root always
/// does. <see cref="AddFile"/> creates the directories above a file. Each open stream has its own position over the
/// file's shared bytes, as C's <c>FILE</c>s over one file do. Not thread-safe: use it from one thread at a time, as an
/// engine is used.
/// </remarks>
public sealed class LuaMemoryFileSystem : ILuaFileSystem
{
    private const string TemporaryFolder = ".tmp";

    private readonly Dictionary<string, Content> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _directories = new(StringComparer.Ordinal);
    private long _temporaries;

    /// <summary>Stores <paramref name="contents"/> (copied) at <paramref name="path"/>, creating the directories above it.</summary>
    /// <exception cref="ArgumentException">The path policy refuses <paramref name="path"/>, or a directory is there.</exception>
    public void AddFile(string path, ReadOnlySpan<byte> contents)
    {
        var normalized = Normalize(path);
        if (_directories.Contains(normalized))
        {
            throw new ArgumentException($"'{path}' is a directory.", nameof(path));
        }

        AddParents(normalized);
        _files[normalized] = new Content(contents.ToArray());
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
            return LuaIoResult.Failure(LuaIoResult.NotFound);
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
            content!.Length = 0;
        }

        var readable = mode is not (LuaFileMode.Write or LuaFileMode.Append);
        var writable = mode is not LuaFileMode.Read;
        var append = mode is LuaFileMode.Append or LuaFileMode.AppendUpdate;
        stream = new ContentStream(content!, readable, writable, append);
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult Remove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_files.Remove(path))
        {
            return LuaIoResult.Success;
        }

        if (!_directories.Contains(path))
        {
            return LuaIoResult.Failure(LuaIoResult.NotFound);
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
            // Renaming directories isn't supported: a host that serves files rarely needs it.
            return LuaIoResult.Failure(_directories.Contains(from) ? LuaIoResult.AccessDenied : LuaIoResult.NotFound);
        }

        if (_directories.Contains(to))
        {
            return LuaIoResult.Failure(LuaIoResult.IsADirectory);
        }

        var parent = ParentResult(to);
        if (!parent.Succeeded)
        {
            return parent;
        }

        _files.Remove(from);
        _files[to] = content;
        return LuaIoResult.Success;
    }

    /// <inheritdoc/>
    public LuaIoResult CreateTemporary(out string path)
    {
        _directories.Add(TemporaryFolder);
        do
        {
            path = $"{TemporaryFolder}/lua_{++_temporaries}";
        }
        while (_files.ContainsKey(path));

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

    private void AddParents(string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var parent = path[..slash];
            if (_files.ContainsKey(parent))
            {
                throw new ArgumentException($"'{parent}' is a file.", nameof(path));
            }

            _directories.Add(parent);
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

    private sealed class Content(byte[] bytes)
    {
        public byte[] Bytes = bytes;
        public int Length = bytes.Length;
    }

    // A view of one file with its own position. Writes grow the shared bytes; in an append mode every write goes to the
    // end first, as C's append modes do.
    private sealed class ContentStream(Content content, bool readable, bool writable, bool append) : Stream
    {
        private long _position = append ? content.Length : 0;
        private bool _closed;

        public override bool CanRead => !_closed && readable;

        public override bool CanSeek => !_closed;

        public override bool CanWrite => !_closed && writable;

        public override long Length => content.Length;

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
            if (!readable)
            {
                throw new NotSupportedException("The file isn't open for reading.");
            }

            if (_position >= content.Length)
            {
                return 0;
            }

            var n = (int)Math.Min(buffer.Length, content.Length - _position);
            content.Bytes.AsSpan((int)_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (!writable)
            {
                throw new NotSupportedException("The file isn't open for writing.");
            }

            if (append)
            {
                _position = content.Length;
            }

            var end = _position + buffer.Length;
            if (end > Array.MaxLength)
            {
                throw new IOException("The file is too large.");
            }

            if (end > content.Bytes.Length)
            {
                Array.Resize(ref content.Bytes, (int)Math.Min(Array.MaxLength, Math.Max(end, content.Bytes.Length * 2L)));
            }

            if (_position > content.Length)
            {
                content.Bytes.AsSpan(content.Length, (int)_position - content.Length).Clear(); // a hole reads as zeros
            }

            buffer.CopyTo(content.Bytes.AsSpan((int)_position));
            _position = end;
            content.Length = Math.Max(content.Length, (int)end);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => content.Length + offset,
            };
            if (target < 0)
            {
                throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            }

            return _position = target;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        protected override void Dispose(bool disposing)
        {
            _closed = true;
            base.Dispose(disposing);
        }
    }
}
