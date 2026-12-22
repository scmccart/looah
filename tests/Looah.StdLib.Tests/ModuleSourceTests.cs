using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>The module-source adapters (add-debug-and-package-libraries D1, task 1.1): hits, misses and the path policy.</summary>
public sealed class ModuleSourceTests
{
    private static string? Read(ILuaModuleSource source, string path) =>
        source.TryRead(path, int.MaxValue, out var text) ? Encoding.UTF8.GetString(text.Span) : null;

    [Fact]
    public void The_dictionary_answers_hits_and_misses()
    {
        var source = LuaModuleSources.FromDictionary(new Dictionary<string, string> { ["ui/button.lua"] = "return 1", ["init.lua"] = "" });
        Assert.Equal("return 1", Read(source, "ui/button.lua"));
        Assert.Equal("", Read(source, "init.lua"));
        Assert.Null(Read(source, "ui/missing.lua"));
        Assert.Null(Read(source, "UI/button.lua")); // ordinal, as the loader's candidates are
        Assert.False(source.TryRead("nope.lua", int.MaxValue, out var missing));
        Assert.True(missing.IsEmpty);
    }

    [Theory]
    [InlineData("./ui/button.lua")]
    [InlineData("ui\\button.lua")]
    [InlineData("ui//button.lua")]
    [InlineData("ui/x/../button.lua")]
    public void The_dictionary_normalises_its_paths_and_the_ones_asked_for(string spelling)
    {
        var source = LuaModuleSources.FromDictionary(new Dictionary<string, string> { [spelling] = "x" });
        Assert.Equal("x", Read(source, "ui/button.lua"));
        Assert.Equal("x", Read(source, spelling));
    }

    [Theory]
    [InlineData("../escape.lua")]
    [InlineData("/abs.lua")]
    [InlineData("C:/x.lua")]
    [InlineData("con.lua")]
    [InlineData("")]
    public void The_dictionary_refuses_paths_the_policy_refuses(string path)
    {
        Assert.Throws<ArgumentException>(() => LuaModuleSources.FromDictionary(new Dictionary<string, string> { [path] = "x" }));
        var source = LuaModuleSources.FromDictionary(new Dictionary<string, string> { ["escape.lua"] = "x" });
        Assert.Null(Read(source, path));
    }

    [Fact]
    public void Two_spellings_of_one_path_are_refused()
    {
        Assert.Throws<ArgumentException>(() => LuaModuleSources.FromDictionary(new Dictionary<string, string> { ["a/b.lua"] = "1", ["a\\b.lua"] = "2" }));
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => LuaModuleSources.FromFileSystem(null!));
        Assert.Throws<ArgumentNullException>(() => LuaModuleSources.FromDictionary((IEnumerable<KeyValuePair<string, string>>)null!));
        Assert.Throws<ArgumentNullException>(() => LuaModuleSources.FromDictionary((IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>>)null!));
        Assert.Throws<ArgumentNullException>(() => LuaModuleSources.FromDictionary(new Dictionary<string, string> { ["a.lua"] = null! }));
    }

    [Fact]
    public void The_file_system_source_answers_hits_and_misses()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile("mods/ui/button.lua", "return 'button'"u8);
        files.AddDirectory("mods/dir.lua");
        var source = LuaModuleSources.FromFileSystem(files);
        Assert.Equal("return 'button'", Read(source, "mods/ui/button.lua"));
        Assert.Null(Read(source, "mods/ui/none.lua"));
        Assert.Null(Read(source, "mods/dir.lua")); // a directory is a miss
    }

    [Theory]
    [InlineData("./a/b.lua", "a/b.lua")]
    [InlineData("a\\b.lua", "a/b.lua")]
    [InlineData("a/./c/../b.lua", "a/b.lua")]
    [InlineData("../a.lua", null)]
    [InlineData("/a.lua", null)]
    [InlineData("\\\\?\\C:\\a.lua", null)]
    [InlineData("a/nul.lua", null)]
    [InlineData("a:b.lua", null)]
    [InlineData("a/b.lua ", null)]
    public void The_file_system_source_passes_every_path_through_the_policy(string asked, string? opened)
    {
        var files = new OpenRecordingFileSystem(new LuaMemoryFileSystem());
        LuaModuleSources.FromFileSystem(files).TryRead(asked, int.MaxValue, out _);
        Assert.Equal(opened is null ? [] : [opened], files.Opened);
        Assert.All(files.Modes, mode => Assert.Equal(LuaFileMode.Read, mode));
    }

    // Security fix: the file-system source read the whole file before any limit applied.
    [Fact]
    public void The_file_system_source_stops_one_byte_past_the_limit()
    {
        var files = new HugeFiles(1L << 40);
        Assert.True(LuaModuleSources.FromFileSystem(files).TryRead("huge.lua", 1000, out var source));
        Assert.Equal(1001, source.Length);
        Assert.InRange(files.Stream!.Delivered, 1001, 1001);
    }
}

/// <summary>A file system whose every file is <c>length</c> bytes of <c>-</c>, made as they are read.</summary>
internal sealed class HugeFiles(long length) : ILuaFileSystem
{
    public HugeStream? Stream { get; private set; }

    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        stream = Stream = new HugeStream(length);
        return LuaIoResult.Success;
    }

    public LuaIoResult Remove(string path) => LuaIoResult.Failure(LuaIoResult.ReadOnly);

    public LuaIoResult Rename(string from, string to) => LuaIoResult.Failure(LuaIoResult.ReadOnly);

    public LuaIoResult CreateTemporary(out string path)
    {
        path = "";
        return LuaIoResult.Failure(LuaIoResult.ReadOnly);
    }
}

/// <summary>A read-only stream of <c>-</c> bytes that counts what it delivered.</summary>
internal sealed class HugeStream(long length) : Stream
{
    public long Delivered { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => length;

    public override long Position { get => Delivered; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var n = (int)Math.Min(buffer.Length, length - Delivered);
        buffer[..n].Fill((byte)'-');
        Delivered += n;
        return n;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// A file system that records the paths and modes it is asked to open, then passes them on. (IoLibraryTests has a
/// fuller recorder of its own, of every call and the streams handed out.)
/// </summary>
internal sealed class OpenRecordingFileSystem(ILuaFileSystem inner) : ILuaFileSystem
{
    public List<string> Opened { get; } = [];

    public List<LuaFileMode> Modes { get; } = [];

    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        Opened.Add(path);
        Modes.Add(mode);
        return inner.Open(path, mode, out stream);
    }

    public LuaIoResult Remove(string path) => inner.Remove(path);

    public LuaIoResult Rename(string from, string to) => inner.Rename(from, to);

    public LuaIoResult CreateTemporary(out string path) => inner.CreateTemporary(out path);
}

/// <summary>A module source that records what it is asked for.</summary>
internal sealed class RecordingSource(ILuaModuleSource? inner = null) : ILuaModuleSource
{
    public List<string> Asked { get; } = [];

    public bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source)
    {
        Asked.Add(path);
        source = default;
        return inner is not null && inner.TryRead(path, maxLength, out source);
    }
}
