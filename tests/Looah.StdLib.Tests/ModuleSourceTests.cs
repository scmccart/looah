using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>The module-source adapters (add-debug-and-package-libraries D1, task 1.1): hits, misses and the path policy.</summary>
public sealed class ModuleSourceTests
{
    private static string? Read(ILuaModuleSource source, string path) =>
        source.TryRead(path, out var text) ? Encoding.UTF8.GetString(text.Span) : null;

    [Fact]
    public void The_dictionary_answers_hits_and_misses()
    {
        var source = LuaModuleSources.FromDictionary(new Dictionary<string, string> { ["ui/button.lua"] = "return 1", ["init.lua"] = "" });
        Assert.Equal("return 1", Read(source, "ui/button.lua"));
        Assert.Equal("", Read(source, "init.lua"));
        Assert.Null(Read(source, "ui/missing.lua"));
        Assert.Null(Read(source, "UI/button.lua")); // ordinal, as the loader's candidates are
        Assert.False(source.TryRead("nope.lua", out var missing));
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
        var files = new RecordingFileSystem(new LuaMemoryFileSystem());
        LuaModuleSources.FromFileSystem(files).TryRead(asked, out _);
        Assert.Equal(opened is null ? [] : [opened], files.Opened);
        Assert.All(files.Modes, mode => Assert.Equal(LuaFileMode.Read, mode));
    }
}

/// <summary>A file system that records the paths and modes it is asked to open, then passes them on.</summary>
internal sealed class RecordingFileSystem(ILuaFileSystem inner) : ILuaFileSystem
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

    public bool TryRead(string path, out ReadOnlyMemory<byte> source)
    {
        Asked.Add(path);
        source = default;
        return inner is not null && inner.TryRead(path, out source);
    }
}
