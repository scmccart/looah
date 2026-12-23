using System.Text;

namespace Looah;

/// <summary>Module sources built from what a host already has (add-debug-and-package-libraries D1).</summary>
public static class LuaModuleSources
{
    /// <summary>
    /// Modules read through a file port, such as a folder on disk or a <see cref="LuaMemoryFileSystem"/>: each
    /// path passes <see cref="LuaPath.TryNormalize(string, out string?)"/> again, so a path the policy refuses is a miss
    /// even when the source is called directly, and is opened for reading only.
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
    /// <remarks>Each path is normalised by <see cref="LuaPath.TryNormalize(string, out string?)"/>, as the loader's candidates are.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="modules"/> is null.</exception>
    /// <exception cref="ArgumentException">A path the policy refuses, or two that normalise to the same path.</exception>
    public static ILuaModuleSource FromDictionary(IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var map = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        foreach (var (path, source) in modules)
        {
            ArgumentNullException.ThrowIfNull(path, nameof(modules));
            if (!LuaPath.TryNormalize(path, out var normalized))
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
            if (LuaPath.TryNormalize(path, out var normalized) && modules.TryGetValue(normalized, out source))
            {
                return true;
            }

            source = default;
            return false;
        }
    }

    /// <summary>
    /// Reads from <paramref name="source"/> for a script on <paramref name="engine"/>, charging its memory budget: a file
    /// as it is read; what another source gives once it is there, as only its host knows whether it was allocated.
    /// </summary>
    internal static bool TryRead(ILuaModuleSource source, LuaEngine engine, string path, int maxLength, out ReadOnlyMemory<byte> module)
    {
        if (source is FileSystemSource files)
        {
            return files.TryRead(engine, path, maxLength, out module);
        }

        if (!source.TryRead(path, maxLength, out module))
        {
            return false;
        }

        engine.ChargeMemory(module.Length);
        return true;
    }

    private sealed class FileSystemSource(ILuaFileSystem files) : ILuaModuleSource
    {
        public bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source) => TryRead(null, path, maxLength, out source);

        public bool TryRead(LuaEngine? engine, string path, int maxLength, out ReadOnlyMemory<byte> source)
        {
            source = default;
            if (!LuaPath.TryNormalize(path, out var normalized)
                || !files.Open(normalized, LuaFileMode.Read, out var stream).Succeeded
                || stream is null)
            {
                return false;
            }

            using (stream)
            {
                source = ChunkFiles.ReadCapped(stream, maxLength, engine);
                return true;
            }
        }
    }
}
