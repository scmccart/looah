using System.Text;

namespace Looah;

/// <summary>Module sources built from what a host already has (add-debug-and-package-libraries D1).</summary>
public static class LuaModuleSources
{
    /// <summary>
    /// Modules read through a file port, such as a folder on disk or a <see cref="LuaMemoryFileSystem"/>: each
    /// path passes <see cref="LuaPath.TryNormalize"/> again, so a path the policy refuses is a miss even when the source
    /// is called directly, and is opened for reading only.
    /// </summary>
    /// <remarks>
    /// It reads in chunks and stops one byte past the loader's limit, so an over-long file is refused without being read
    /// whole. A missing file, a directory or any other failure to open is a miss. A failure while reading the opened file
    /// throws, and becomes a Lua error (D-061).
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is null.</exception>
    public static ILuaModuleSource FromFileSystem(ILuaFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new FileSystemSource(files);
    }

    /// <summary>Modules served from memory, by path, such as <c>ui/button.lua</c>.</summary>
    /// <remarks>Each path is normalised by <see cref="LuaPath.TryNormalize"/>, as the loader's candidates are.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="modules"/> is null.</exception>
    /// <exception cref="ArgumentException">A path the policy refuses, or two that normalise to the same path.</exception>
    public static ILuaModuleSource FromDictionary(IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var map = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        foreach (var (path, source) in modules)
        {
            ArgumentNullException.ThrowIfNull(path, nameof(modules));
            if (!LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized))
            {
                throw new ArgumentException($"The path '{path}' is refused by the path policy.", nameof(modules));
            }

            if (!map.TryAdd(normalized, source))
            {
                throw new ArgumentException($"The path '{path}' names the same module as another.", nameof(modules));
            }
        }

        return new DictionarySource(map);
    }

    /// <summary>Modules served from memory as text, encoded as UTF-8.</summary>
    /// <inheritdoc cref="FromDictionary(IEnumerable{KeyValuePair{string, ReadOnlyMemory{byte}}})"/>
    public static ILuaModuleSource FromDictionary(IEnumerable<KeyValuePair<string, string>> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        return FromDictionary(modules.Select(m => KeyValuePair.Create(m.Key, (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(m.Value ?? throw new ArgumentNullException(nameof(modules))))));
    }

    private sealed class DictionarySource(Dictionary<string, ReadOnlyMemory<byte>> modules) : ILuaModuleSource
    {
        public bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized) && modules.TryGetValue(normalized, out source))
            {
                return true;
            }

            source = default;
            return false;
        }
    }

    private sealed class FileSystemSource(ILuaFileSystem files) : ILuaModuleSource
    {
        public bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source)
        {
            ArgumentNullException.ThrowIfNull(path);
            source = default;
            if (!LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized)
                || !files.Open(normalized, LuaFileMode.Read, out var stream).Succeeded
                || stream is null)
            {
                return false;
            }

            // In chunks, stopping one byte past maxLength: enough for the loader to refuse it, never the whole file.
            var stop = Math.Min((long)Math.Max(maxLength, 0) + 1, Array.MaxLength);
            using (stream)
            {
                var buffer = new MemoryStream();
                var chunk = new byte[(int)Math.Min(16 * 1024, stop)];
                int read;
                while (buffer.Length < stop && (read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, stop - buffer.Length))) > 0)
                {
                    buffer.Write(chunk, 0, read);
                }

                source = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
                return true;
            }
        }
    }
}
