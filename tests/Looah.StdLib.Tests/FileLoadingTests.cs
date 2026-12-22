using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// <c>loadfile</c> and <c>dofile</c> over a host's file port (add-debug-and-package-libraries D4, task 3.3, the
/// base-library scenarios): the port and its policy, bytecode refused, standard input with and without <c>io</c>'s
/// input, and the size cap. The rest is in the recorded <c>tests/conformance/files/loadfile.lua</c>.
/// </summary>
public sealed class FileLoadingTests
{
    private static Lua WithFiles(ILuaFileSystem files, LuaIoOptions? io = null, LuaEngineOptions? engine = null)
    {
        var lua = new Lua(engine);
        lua.Engine.Open(LuaLibraries.FileLoading(files, io));
        return lua;
    }

    private static LuaMemoryFileSystem Files(params (string Path, string Text)[] files)
    {
        var fs = new LuaMemoryFileSystem();
        foreach (var (path, text) in files)
        {
            fs.AddFile(path, Encoding.Latin1.GetBytes(text));
        }

        return fs;
    }

    [Fact]
    public void Without_the_library_there_are_no_file_loaders()
    {
        Assert.Equal("nil\tnil\n", new Lua().Run("print(dofile, loadfile)"));
    }

    [Fact]
    public void A_granted_file_runs()
    {
        var lua = WithFiles(Files(("a.lua", "return 7")));
        Assert.Equal("7\n", lua.Run("print(dofile('a.lua'))"));
    }

    [Fact]
    public void A_missing_file_is_a_message()
    {
        var lua = WithFiles(Files());
        Assert.Equal("nil\tcannot open nope.lua: No such file or directory\n", lua.Run("print(loadfile('nope.lua'))"));
        Assert.Equal("false\tcannot open nope.lua: No such file or directory\n", lua.Run("print(pcall(dofile, 'nope.lua'))"));
    }

    [Theory]
    [InlineData("\x1bLua")]
    [InlineData("#!/bin/lua\n\x1bLua")]
    public void A_precompiled_file_is_refused(string contents)
    {
        var lua = WithFiles(Files(("bin.lua", contents)));
        Assert.Equal("nil\tbin.lua: attempt to load a binary chunk\n", lua.Run("print(loadfile('bin.lua'))"));
        Assert.Equal("false\tbin.lua: attempt to load a binary chunk\n", lua.Run("print(pcall(dofile, 'bin.lua'))"));
    }

    [Theory]
    [InlineData("../x.lua")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\x.lua")]
    [InlineData("a/../../x.lua")]
    [InlineData("nul")]
    public void A_path_the_policy_refuses_never_reaches_the_port(string path)
    {
        var files = new RecordingFileSystem(Files(("x.lua", "return 1")));
        var lua = WithFiles(files);
        Assert.Equal($"nil\tcannot open {path}: path not allowed\n", lua.Run($"print(loadfile([[{path}]]))"));
        Assert.Empty(files.Opened);
    }

    [Fact]
    public void The_port_is_asked_for_the_normalised_path_to_read()
    {
        var files = new RecordingFileSystem(Files(("mods/a.lua", "return 1")));
        var lua = WithFiles(files);
        Assert.Equal("1\n", lua.Run("print(dofile('./mods\\\\x/../a.lua'))"));
        Assert.Equal(["mods/a.lua"], files.Opened);
        Assert.Equal([LuaFileMode.Read], files.Modes);
    }

    [Fact]
    public void Standard_input_is_read_from_io_s_input()
    {
        var input = new MemoryStream("local a = ... return 'stdin', a"u8.ToArray());
        var io = new LuaIoOptions { Input = input };
        var lua = WithFiles(Files(), io);
        Assert.Equal("stdin\tx\n", lua.Run("print(loadfile()('x'))"));
        Assert.Equal("0\n", lua.Run("print(select('#', dofile()))")); // read once, as a stream is
        Assert.Equal("false\tstdin:1: here\n", WithFiles(Files(), new LuaIoOptions { Input = new MemoryStream("error('here')"u8.ToArray()) }).Run("print(pcall(dofile))"));
    }

    [Fact]
    public void Without_io_s_input_standard_input_is_a_missing_file()
    {
        const string expected = "nil\tcannot open stdin: No such file or directory\n";
        Assert.Equal(expected, WithFiles(Files()).Run("print(loadfile())"));
        Assert.Equal(expected, WithFiles(Files(), new LuaIoOptions()).Run("print(loadfile(nil))"));
    }

    [Fact]
    public void A_file_longer_than_the_string_limit_is_refused()
    {
        var lua = WithFiles(Files(("big.lua", "return '" + new string('x', 200) + "'")), engine: new LuaEngineOptions { MaxStringLength = 100 });
        Assert.Equal("nil\tmemory allocation error: block too big\n", lua.Run("print(loadfile('big.lua'))"));
    }

    [Fact]
    public void A_read_failure_is_a_message()
    {
        var lua = WithFiles(new FailingReads());
        Assert.Equal("nil\tcannot read x.lua: Input/output error\n", lua.Run("print(loadfile('x.lua'))"));
    }

    [Fact]
    public void A_file_run_by_dofile_may_yield()
    {
        var lua = WithFiles(Files(("y.lua", "return 'after ' .. coroutine.yield('paused')")));
        Assert.Equal("paused\tafter go\n", lua.Run("local co = coroutine.wrap(function() return dofile('y.lua') end) print(co(), co('go'))"));
    }

    [Fact]
    public void A_null_port_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.FileLoading(null!));
    }

    // A file system whose files open but fail on the first read.
    private sealed class FailingReads : ILuaFileSystem
    {
        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            stream = new FailingStream();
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

    private sealed class FailingStream : MemoryStream
    {
        public override int Read(Span<byte> buffer) => throw new IOException("bad sector", LuaIoResult.IoError);

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("bad sector", LuaIoResult.IoError);
    }
}
