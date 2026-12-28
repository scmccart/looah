using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// The io library as a host opens it (add-host-libraries tasks 3.1–3.4): what the conformance scripts under
/// <c>tests/conformance/io</c> can't show, because PUC-Rio has no path policy, no quota, no limit of its own and no
/// engine to dispose.
/// </summary>
public sealed class IoLibraryTests
{
    private static (Lua Lua, LuaMemoryFileSystem Files) Open(LuaIoOptions? options = null, LuaEngineOptions? engine = null)
    {
        var files = new LuaMemoryFileSystem();
        var lua = new Lua(engine);
        lua.Engine.Open(LuaLibraries.Io(files, options));
        return (lua, files);
    }

    private static Lua Open(ILuaFileSystem files, LuaIoOptions? options = null)
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Io(files, options));
        return lua;
    }

    [Fact]
    public void Popen_is_absent()
    {
        var (lua, _) = Open();
        Assert.Equal("nil\ttable\n", lua.Run("print(io.popen, type(io))"));
    }

    [Fact]
    public void A_host_that_doesnt_open_io_has_none()
    {
        Assert.Equal("nil\n", new Lua().Run("print(io)"));
    }

    [Fact]
    public void Host_misuse_throws_when_the_library_is_made()
    {
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.Io(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => LuaLibraries.Io(new LuaMemoryFileSystem(), new LuaIoOptions { MaxOpenFiles = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => LuaLibraries.Io(new LuaMemoryFileSystem(), new LuaIoOptions { MaxBytesWritten = -1 }));
    }

    [Fact]
    public void A_script_reads_what_the_host_stored_in_memory()
    {
        var (lua, files) = Open();
        files.AddFile("data/a.txt", "stored\nbytes"u8);
        Assert.Equal("stored\nbytes\n", lua.Run("print(io.open('data/a.txt'):read('*a'))"));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("/etc/passwd")]
    [InlineData(@"\\server\share\x")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData("C:x")]
    [InlineData(@"C:\x")]
    [InlineData("a.txt:stream")]
    [InlineData("con")]
    [InlineData("NUL.txt")]
    [InlineData("sub/COM1.log")]
    [InlineData("lpt9")]
    [InlineData(".")]
    [InlineData("a.")]
    public void Escapes_are_refused_without_calling_the_port(string path)
    {
        var files = new RecordingFileSystem(new LuaMemoryFileSystem());
        var lua = Open(files);
        lua.Engine.Globals[lua.Engine.CreateString("path")] = lua.Engine.CreateString(path);
        Assert.Equal($"nil\t{path}: path not allowed\t13\n", lua.Run("print(io.open(path, 'w'))"));
        Assert.Equal($"false\ttest:1: bad argument #1 to 'lines' ({path}: path not allowed)\n", lua.Run("print(pcall(function() return io.lines(path) end))"));
        Assert.Equal($"false\ttest:1: bad argument #1 to 'output' ({path}: path not allowed)\n", lua.Run("print(pcall(function() return io.output(path) end))"));
        Assert.Empty(files.Calls);
    }

    [Fact]
    public void Zero_and_invalid_bytes_are_refused()
    {
        var files = new RecordingFileSystem(new LuaMemoryFileSystem());
        var lua = Open(files);
        Assert.Equal("nil\t13\tnil\t13\n", lua.Run("""
            local a, ma, ca = io.open('a\0b', 'w')
            local b, mb, cb = io.open('\255\254', 'w')
            print(a, ca, b, cb)
            """));
        Assert.Empty(files.Calls);
    }

    [Fact]
    public void The_message_names_the_path_up_to_its_zero_byte()
    {
        // As liolib's pushresult formats it with %s, and as os.remove does: PUC-Rio 5.1.5 prints
        // "nil	ab: No such file or directory	2" for io.open("ab\0cd"); here the policy refuses the path.
        var (lua, _) = Open();
        Assert.Equal("nil\tab: path not allowed\t13\n", lua.Run("""print(io.open("ab\0cd"))"""));
    }

    [Fact]
    public void Harmless_dots_and_backslashes_name_files_under_the_root()
    {
        var (lua, files) = Open();
        files.AddDirectory("a");
        files.AddDirectory("dir");
        lua.Run(@"io.open('a/./b/../c.txt', 'w'):write('1') io.open('a//d.txt', 'w'):write('2') io.open('dir\\file.txt', 'w'):write('3')");
        lua.Engine.Dispose();
        Assert.Equal("1"u8.ToArray(), files.GetFile("a/c.txt"));
        Assert.Equal("2"u8.ToArray(), files.GetFile("a/d.txt"));
        Assert.Equal("3"u8.ToArray(), files.GetFile("dir/file.txt"));
    }

    [Fact]
    public void A_disposed_engine_opens_nothing_more()
    {
        // The script that disposed it still runs to its end.
        var (lua, _) = Open();
        lua.Set("dispose", lua.Engine.CreateFunction("dispose", static (ref LuaCallContext c) =>
        {
            c.Engine.Dispose();
            return 0;
        }));
        Assert.Equal("nil\tx: Bad file descriptor\t9\nnil\n", lua.Run("dispose() print(io.open('x', 'w')) print((io.tmpfile()))"));
    }

    [Fact]
    public void A_missing_file_is_nil_a_message_and_2()
    {
        var (lua, _) = Open();
        Assert.Equal("nil\tmissing.txt: No such file or directory\t2\n", lua.Run("print(io.open('missing.txt'))"));
    }

    [Fact]
    public void A_directory_is_refused()
    {
        var (lua, files) = Open();
        files.AddDirectory("d");
        Assert.Equal("nil\td: Is a directory\t21\n", lua.Run("print(io.open('d'))"));
    }

    [Fact]
    public void A_read_only_file_system_refuses_writing()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile("a.txt", "x"u8);
        var lua = Open(LuaFileSystems.ReadOnly(files));
        Assert.Equal("nil\ta.txt: Read-only file system\t30\n", lua.Run("print(io.open('a.txt', 'w'))"));
        Assert.Equal("nil\tRead-only file system\t30\n", lua.Run("print(io.tmpfile())"));
        Assert.Equal("x\n", lua.Run("print(io.open('a.txt'):read('*a'))"));
    }

    [Fact]
    public void Too_many_open_files_is_refused_until_one_closes()
    {
        var (lua, _) = Open(new LuaIoOptions { MaxOpenFiles = 3 });
        Assert.Equal(
            "nil\td.txt: Too many open files\t24\n" +
            "nil\tToo many open files\t24\n" +
            "false\ttest:6: bad argument #1 to 'lines' (a.txt: Too many open files)\n" +
            "false\ttest:7: bad argument #1 to 'input' (a.txt: Too many open files)\n" +
            "file\n",
            lua.Run("""
                local a = io.open('a.txt', 'w')
                local b = io.open('b.txt', 'w')
                local c = io.tmpfile()
                print(io.open('d.txt', 'w'))
                print(io.tmpfile())
                print(pcall(function() return io.lines('a.txt') end))
                print(pcall(function() return io.input('a.txt') end))
                c:close()
                print(io.type(io.open('d.txt', 'w')))
                """));
    }

    [Fact]
    public void Closed_files_are_not_kept_or_counted()
    {
        var (lua, _) = Open(new LuaIoOptions { MaxOpenFiles = 2 });
        Assert.Equal("done\n", lua.Run("""
            for i = 1, 1000 do
              local f = assert(io.open('f' .. (i % 10) .. '.txt', 'w'))
              f:write(i)
              assert(f:close())
              for line in io.lines('f' .. (i % 10) .. '.txt') do end
              assert(io.tmpfile()):close()
            end
            print('done')
            """));
    }

    [Fact]
    public void Empty_files_and_temporary_names_fill_a_memory_file_system()
    {
        // Each entry costs the host memory, so a loop of empty files with long names stops at the capacity.
        var files = new LuaMemoryFileSystem(1 << 20);
        var lua = Open(files);
        lua.Engine.Open(LuaLibraries.OsFiles(files));
        Assert.Equal("nil\tNo space left on device\t28\t127\nunable to generate a unique filename\n", lua.Run("""
            local pad = string.rep("x", 4000)
            local i, f, message, code = 0, true
            repeat
              i = i + 1
              f, message, code = io.open(pad .. i, "w")
              if f then f:close() end
            until not f or i > 10000
            print(f, message:sub(-23), code, i)
            for j = 1, i - 1 do os.remove(pad .. j) end
            local ok, e = pcall(function() for j = 1, 100000 do os.tmpname() end end)
            print(e:match("unable.*"))
            """));
        Assert.InRange(files.Used, 0, 1 << 20);
    }

    [Fact]
    public void Disposing_the_engine_flushes_and_closes_every_open_file()
    {
        var files = new RecordingFileSystem(new LuaMemoryFileSystem());
        var lua = Open(files);
        lua.Run("""
            f = io.open('a.txt', 'w')
            for i = 1, 1000 do f:write(i, '\n') end
            g = io.open('b.txt', 'a+')
            g:write('appended')
            t = io.tmpfile()
            t:write('temporary')
            """);
        Assert.All(files.Streams, s => Assert.False(s.Disposed));
        lua.Engine.Dispose();
        Assert.Equal(3, files.Streams.Count);
        Assert.All(files.Streams, s => Assert.True(s.Disposed && s.Flushed));
        var expected = string.Concat(Enumerable.Range(1, 1000).Select(i => $"{i}\n"));
        Assert.Equal(expected, Encoding.UTF8.GetString(files.Inner.GetFile("a.txt")!));
        Assert.Equal("appended", Encoding.UTF8.GetString(files.Inner.GetFile("b.txt")!));
        Assert.Contains(files.Calls, call => call.StartsWith("Remove .tmp/", StringComparison.Ordinal));
        Assert.Null(files.Inner.GetFile(files.Calls.Single(c => c.StartsWith("Remove", StringComparison.Ordinal))[7..]));
    }

    [Fact]
    public void A_temporary_file_is_removed_when_closed()
    {
        var files = new RecordingFileSystem(new LuaMemoryFileSystem());
        var lua = Open(files);
        Assert.Equal("abc\ttrue\n", lua.Run("local t = io.tmpfile() t:write('abc') t:seek('set') print(t:read('*a'), t:close())"));
        var created = files.Calls.Single(c => c.StartsWith("CreateTemporary", StringComparison.Ordinal))["CreateTemporary ".Length..];
        Assert.Contains($"Remove {created}", files.Calls);
        Assert.Null(files.Inner.GetFile(created));
    }

    [Fact]
    public void Print_and_io_write_interleave()
    {
        var (lua, _) = Open();
        Assert.Equal("a\nbc\n", lua.Run("print('a') io.write('b') print('c')"));
    }

    [Fact]
    public void Closing_stdout_is_refused()
    {
        var (lua, _) = Open();
        Assert.Equal("nil\tcannot close standard file\nfile\n", lua.Run("print(io.stdout:close()) print(io.type(io.stdout))"));
    }

    [Fact]
    public void Stdin_reads_the_host_input_or_nothing()
    {
        var (lua, _) = Open(new LuaIoOptions { Input = new MemoryStream("first\n42 rest"u8.ToArray()) });
        Assert.Equal("first\t42\t rest\tnil\n", lua.Run("print(io.read(), io.read('*n'), io.stdin:read('*a'), io.read())"));
        Assert.Equal("first\n", lua.Run("io.stdin:seek('set') for l in io.lines() do print(l) break end"));

        var (empty, _) = Open();
        Assert.Equal("nil\t\tnil\nnil\tIllegal seek\t29\n", empty.Run("print(io.read(), io.read('*a'), io.read(1)) print(io.stdin:seek())"));
    }

    [Fact]
    public void Stderr_writes_the_error_output_or_nothing()
    {
        var error = new MemoryStream();
        var (lua, _) = Open(new LuaIoOptions { ErrorOutput = new LuaStreamOutput(error) });
        Assert.Equal("true\n", lua.Run("print(io.stderr:write('oops ', 1, '\\n'))"));
        Assert.Equal("oops 1\n", Encoding.UTF8.GetString(error.ToArray()));

        var (discarding, _) = Open();
        Assert.Equal("true\tnil\tIllegal seek\t29\n", discarding.Run("print(io.stderr:write('lost'), io.stderr:seek())"));
    }

    [Fact]
    public void Bytes_are_written_without_line_ending_translation()
    {
        var (lua, files) = Open();
        Assert.Equal("97\t10\t98\n", lua.Run("local f = io.open('t.txt', 'w') f:write('a\\nb') f:close() print(io.open('t.txt', 'rb'):read('*a'):byte(1, -1))"));
        Assert.Equal("a\nb"u8.ToArray(), files.GetFile("t.txt"));
    }

    [Fact]
    public void Using_a_closed_file_is_an_error()
    {
        var (lua, _) = Open();
        Assert.Equal("false\ttest:1: attempt to use a closed file\nclosed file\tfile (closed)\n", lua.Run(
            "local f = io.open('a.txt', 'w') f:close() print(pcall(function() return f:read() end)) print(io.type(f), tostring(f))"));
    }

    [Fact]
    public void The_quota_fails_the_write_that_would_pass_it()
    {
        var (lua, files) = Open(new LuaIoOptions { MaxBytesWritten = 1 << 20 });
        Assert.Equal("1048000\tnil\tNo space left on device\t28\n", lua.Run("""
            local f = io.open('big.txt', 'w')
            local chunk = string.rep('x', 1000)
            local written = 0
            while true do
              local ok, message, code = f:write(chunk)
              if not ok then print(written, ok, message, code) break end
              written = written + #chunk
            end
            f:close()
            """));
        Assert.Equal(1048000, files.GetFile("big.txt")!.Length);
        Assert.Equal("true\tnil\tNo space left on device\t28\n", lua.Run(
            "local f = io.open('more.txt', 'w') print(f:write(string.rep('y', 576)), f:write('z')) f:close()"));
        Assert.Equal(576, files.GetFile("more.txt")!.Length);
    }

    [Fact]
    public void The_quota_counts_the_hole_a_seek_past_the_end_makes()
    {
        var (lua, files) = Open(new LuaIoOptions { MaxBytesWritten = 1 << 20 });
        Assert.Equal("1073741824\tnil\tNo space left on device\t28\n", lua.Run(
            "local f = io.open('h.txt', 'w') print(f:seek('set', 2^30), f:write('x')) f:close()"));
        Assert.Empty(files.GetFile("h.txt")!);
        Assert.Equal("true\ttrue\n", lua.Run(
            "local f = io.open('h2.txt', 'w') print(f:write('a'), (f:seek('set', 1000) and f:write('b'))) f:close()"));
        Assert.Equal(1001, files.GetFile("h2.txt")!.Length);
    }

    // The hole plus the bytes would pass 2^63 and wrap negative if they were added before the check.
    [Fact]
    public void A_hole_near_the_largest_offset_cannot_wrap_the_quota()
    {
        var (lua, files) = Open(new LuaIoOptions { MaxBytesWritten = 1 << 20 });
        Assert.Equal("nil\tNo space left on device\t28\n", lua.Run("""
            local f = io.open('wrap.txt', 'w')
            f:seek('set', 2^63 - 1024)
            print(f:write(string.rep('x', 2048)))
            f:close()
            """));
        Assert.Equal("true\tnil\tNo space left on device\t28\n", lua.Run(
            "local f = io.open('after.txt', 'w') print(f:write(string.rep('y', 2^20)), f:write('z')) f:close()"));
        Assert.Equal(1 << 20, files.GetFile("after.txt")!.Length);
    }

    [Fact]
    public void Standard_output_does_not_count_against_the_quota()
    {
        var (lua, _) = Open(new LuaIoOptions { MaxBytesWritten = 1 });
        Assert.Equal("abctrue\n", lua.Run("print(io.write('abc'))"));
    }

    [Fact]
    public void A_stream_failure_is_nil_its_code_and_text()
    {
        var lua = Open(new FailingFileSystem(new IOException("disk full", 28)));
        Assert.Equal("nil\tNo space left on device\t28\n", lua.Run("print(io.open('a.txt', 'w'):write('x'))"));
        Assert.Equal("nil\tNo space left on device\t28\n", lua.Run("print(io.open('a.txt', 'w'):flush())"));
        Assert.Equal("nil\tNo space left on device\t28\n", lua.Run("print(io.open('a.txt', 'r'):read())"));
        Assert.Equal("nil\tNo space left on device\t28\nclosed file\n", lua.Run("local f = io.open('a.txt', 'w') print(f:close()) print(io.type(f))"));

        var other = Open(new FailingFileSystem(new IOException("odd")));
        Assert.Equal("nil\tInput/output error\t5\n", other.Run("print(io.open('a.txt', 'w'):write('x'))"));

        // A FileStream on Windows throws the HRESULT: a full disk is ENOSPC there too.
        var windows = Open(new FailingFileSystem(new IOException("disk full", unchecked((int)0x80070070))));
        Assert.Equal("nil\tNo space left on device\t28\n", windows.Run("print(io.open('a.txt', 'w'):write('x'))"));
    }

    [Theory]
    [InlineData(28, 28)] // a port's POSIX number, as is
    [InlineData(133, 133)]
    [InlineData(134, 5)]
    [InlineData(0, 5)]
    [InlineData(unchecked((int)0x80070070), 28)] // ERROR_DISK_FULL
    [InlineData(unchecked((int)0x80070027), 28)] // ERROR_HANDLE_DISK_FULL
    [InlineData(unchecked((int)0x80070020), 13)] // ERROR_SHARING_VIOLATION
    [InlineData(unchecked((int)0x80131620), 5)] // COR_E_IO
    public void An_exception_maps_to_one_POSIX_number(int hresult, int code)
    {
        var result = LuaIoResult.FromException(new IOException("", hresult));
        Assert.Equal(code, result.Code);
        Assert.Equal(LuaIoResult.Describe(code), result.Message);
        Assert.Equal(2, LuaIoResult.FromException(new FileNotFoundException()).Code);
        Assert.Equal(13, LuaIoResult.FromException(new UnauthorizedAccessException()).Code);
        Assert.Equal(36, LuaIoResult.FromException(new PathTooLongException()).Code);
        Assert.Equal(5, LuaIoResult.FromException(new InvalidOperationException()).Code);
    }

    [Fact]
    public void A_port_bug_while_opening_leaks_neither_file_nor_stream()
    {
        var inner = new LuaMemoryFileSystem();
        var files = new BuggyFileSystem(inner);
        var lua = Open(files);
        Assert.Throws<LuaException>(() => lua.Run("io.open('a.txt', 'a+')")); // the a+ seek to the start throws
        Assert.True(Assert.Single(files.Streams).Disposed);

        files.OpenThrows = true;
        Assert.Throws<LuaException>(() => lua.Run("io.tmpfile()"));
        Assert.Null(inner.GetFile(".tmp/lua_1")); // the temporary file the port made is removed
    }

    [Fact]
    public void A_long_path_in_a_failure_does_not_pin_its_scratch_buffer()
    {
        // The message is built in the engine's scratch space, which shrinks back once a result past 1 MiB is done.
        var engine = new LuaEngine(new LuaEngineOptions { MaxStringLength = 8 << 20 });
        var text = new StringState(engine);
        var path = new byte[4 << 20];
        path.AsSpan().Fill((byte)'a');
        var fail = engine.CreateFunction("fail", (ref LuaCallContext c) =>
            IoResults.PushFailure(ref c, text, path, LuaIoResult.Failure(LuaIoResult.NotFound)));
        var message = engine.Call(fail);
        Assert.True(message.IsNil);
        Assert.Equal(4096, text.Scratch.Length);
        Assert.Equal(0, text.Used);
    }

    [Fact]
    public void Exclusive_creation_refuses_a_file_it_cannot_read()
    {
        // lua5.1 on a mode 0200 file: nil, "wo: File exists", 17, and the file keeps its bytes.
        var inner = new LuaMemoryFileSystem();
        inner.AddFile("wo", "8 bytes!"u8);
        inner.AddFile("file", "x"u8);
        var lua = Open(new WriteOnlyFileSystem(inner));
        Assert.Equal("nil\two: File exists\t17\nnil\tmissing/x: No such file or directory\t2\nnil\tfile/x: Not a directory\t20\nfile\n", lua.Run("""
            print(io.open("wo", "wx"))
            print(io.open("missing/x", "wx"))
            print(io.open("file/x", "wx"))
            print(io.type(io.open("new", "wx")))
            """));
        Assert.Equal("8 bytes!"u8.ToArray(), inner.GetFile("wo"));
    }

    [Fact]
    public void A_file_too_large_is_a_result_and_disposing_drops_it()
    {
        // .NET's FileStream reports Linux's EFBIG (a write past the largest file, say after seek("set", 2^45)) as
        // ArgumentOutOfRangeException, at the write or at the flush when the file closes.
        var lua = Open(new FailingFileSystem(new ArgumentOutOfRangeException("value", "Specified file length was too large for the file system.")));
        Assert.Equal("nil\tFile too large\t27\n", lua.Run("print(io.open('a.txt', 'w'):write('x'))"));
        Assert.Equal("nil\tFile too large\t27\n", lua.Run("print(io.open('a.txt', 'w'):flush())"));
        Assert.Equal("nil\tFile too large\t27\nclosed file\n", lua.Run("local f = io.open('a.txt', 'w') print(f:close()) print(io.type(f))"));
        lua.Run("left = io.open('a.txt', 'w')");
        lua.Engine.Dispose(); // as 5.1's io_gc, a file's close failure is dropped, so the host's dispose doesn't throw
    }

    [Fact]
    public void Disposing_drops_a_failure_to_flush()
    {
        var lua = Open(new FailingFileSystem(new IOException("disk full", 28)));
        lua.Run("left = io.open('a.txt', 'w')");
        lua.Engine.Dispose();
    }

    [Fact]
    public void A_memory_file_written_past_what_an_array_holds_is_too_large()
    {
        var (lua, files) = Open();
        Assert.Equal("9.2233720368548e+18\nnil\tFile too large\t27\ntrue\n", lua.Run("""
            local f = io.open('big', 'w')
            print(f:seek('set', 9223372036854774784))
            print(f:write(('y'):rep(2000)))
            print(f:close())
            """));
        Assert.Empty(files.GetFile("big")!);
    }

    [Fact]
    public void A_port_exception_that_is_not_IO_is_a_Lua_error()
    {
        var lua = Open(new FailingFileSystem(new InvalidOperationException("port bug")));
        Assert.Equal("false\tuserdata\n", lua.Run(
            "local ok, e = pcall(function() return io.open('a.txt', 'w'):write('x') end) print(ok, type(e))"));
        var error = Assert.Throws<LuaException>(() => lua.Run("io.open('a.txt', 'w'):write('x')"));
        Assert.Equal("port bug", error.Message);
    }

    [Fact]
    public void A_huge_count_reads_only_what_the_file_has()
    {
        var (lua, files) = Open();
        files.AddFile("a.txt", new byte[10_000]);
        lua.Run("f = io.open('a.txt') read = function() f:seek('set') return #f:read(2^40) end");
        var read = lua.Engine.Globals[lua.Engine.CreateString("read")];
        lua.Engine.Call(read);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(10_000, lua.Engine.Call(read).AsNumber());
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 * 1024);
    }

    [Fact]
    public void A_read_longer_than_the_string_limit_is_an_error()
    {
        var (lua, files) = Open(engine: new LuaEngineOptions { MaxStringLength = 5000 });
        files.AddFile("a.txt", new byte[6000]);
        Assert.Equal("false\tstring length overflow\nfalse\tstring length overflow\ntrue\t4000\n", lua.Run("""
            local f = io.open('a.txt')
            print(pcall(f.read, f, '*a'))
            f:seek('set')
            print(pcall(f.read, f, '*l'))
            f:seek('set')
            print(pcall(function() return #f:read(4000) end))
            """));
    }

    // What waits in a file on disk; tests/conformance/io/setvbuf.lua records what must be seen.
    [Fact]
    public void Setvbuf_decides_when_a_write_reaches_the_file()
    {
        var root = Directory.CreateTempSubdirectory("looah-setvbuf-").FullName;
        try
        {
            var lua = Open(new LuaFolder(root));
            Assert.Equal("[]\n[a]\n[ab]\n[ab]\n[abc|]\n[abc|d|]\n[abc|d|]\n[abc|d|e|]\n[abc|d|e|f|]\n[abc|d|e|f|gh]\n", lua.Run("""
                local function see()
                  local f = io.open('b.txt', 'rb')
                  print('[' .. f:read('*a'):gsub('\n', '|') .. ']')
                  f:close()
                end
                local f = io.open('b.txt', 'w')
                f:write('a') see()          -- full, as a file starts
                f:setvbuf('no') see()       -- flushes what waits
                f:write('b') see()
                f:setvbuf('line')
                f:write('c') see()          -- no line's end yet
                f:write('\n') see()
                f:write('d\ne') see()       -- only up to the line's end
                f:setvbuf('full')
                f:write('\n') see()         -- full again
                f:close() see()
                f = io.open('b.txt', 'a')
                f:setvbuf('line')
                f:write('f\ng') see()
                f:write('h') f:close() see()
                """));
            lua.Engine.Dispose();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_flush_that_setvbuf_asks_for_fails_the_write()
    {
        var files = new FlushFailingFileSystem();
        var lua = Open(files);
        const string Full = "nil\tNo space left on device\t28\n";
        Assert.Equal("true\n" + Full + Full, lua.Run(
            "f = io.open('a.txt', 'w') print(f:write('a\\n')) print(f:setvbuf('no')) print(f:write('b'))"));
        // The mode was set although the flush failed; a line that hasn't ended isn't flushed, so it can't fail yet.
        Assert.Equal("true\ntrue\n" + Full + "true\n", lua.Run(
            "f = io.open('b.txt', 'w') print(f:setvbuf('line')) print(f:write('a')) print(f:write('b\\n', 'c')) print(f:write('d'))"));
        // Nothing to flush: a file only read, and the standard output.
        Assert.Equal("true\ttrue\n", lua.Run("print(io.open('a.txt'):setvbuf('no'), io.stdout:setvbuf('no'))"));
    }

    [Fact]
    public void Each_engine_has_its_own_handles()
    {
        var (first, _) = Open();
        var (second, _) = Open();
        var stdout = first.Engine.Call(first.Compile("return io.stdout"));
        var type = second.Engine.Call(second.Compile("return io.type"));
        Assert.True(second.Engine.Call(type, stdout).IsNil);
    }

    // Streams that take every write and fail every flush, as a full disk does under a buffer.
    private sealed class FlushFailingFileSystem : ILuaFileSystem
    {
        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            stream = new FlushFailingStream();
            return LuaIoResult.Success;
        }

        public LuaIoResult Remove(string path) => LuaIoResult.Failure(LuaIoResult.NotFound);

        public LuaIoResult Rename(string from, string to) => LuaIoResult.Failure(LuaIoResult.NotFound);

        public LuaIoResult CreateTemporary(out string path)
        {
            path = "";
            return LuaIoResult.Failure(LuaIoResult.AccessDenied);
        }

        private sealed class FlushFailingStream : MemoryStream
        {
            public override void Flush() => throw new IOException("", LuaIoResult.NoSpace);
        }
    }

    // Records the calls a port receives, and the streams it hands out.
    private sealed class RecordingFileSystem(LuaMemoryFileSystem inner) : ILuaFileSystem
    {
        public LuaMemoryFileSystem Inner => inner;

        public List<string> Calls { get; } = [];

        public List<TrackingStream> Streams { get; } = [];

        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            Calls.Add($"Open {path} {mode}");
            var result = inner.Open(path, mode, out var opened);
            stream = opened is null ? null : Track(opened);
            return result;
        }

        public LuaIoResult Remove(string path)
        {
            Calls.Add($"Remove {path}");
            return inner.Remove(path);
        }

        public LuaIoResult Rename(string from, string to)
        {
            Calls.Add($"Rename {from} {to}");
            return inner.Rename(from, to);
        }

        public LuaIoResult CreateTemporary(out string path)
        {
            var result = inner.CreateTemporary(out path);
            Calls.Add($"CreateTemporary {path}");
            return result;
        }

        private TrackingStream Track(Stream stream)
        {
            var tracked = new TrackingStream(stream);
            Streams.Add(tracked);
            return tracked;
        }
    }

    private sealed class TrackingStream(Stream inner) : DelegatingStream(inner)
    {
        public bool Disposed { get; private set; }

        public bool Flushed { get; private set; }

        public override void Flush()
        {
            Flushed = true;
            base.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    // A port with bugs: Open throws once opening is broken, and its streams throw when seeking.
    private sealed class BuggyFileSystem(LuaMemoryFileSystem inner) : ILuaFileSystem
    {
        public bool OpenThrows { get; set; }

        public List<SeekThrowingStream> Streams { get; } = [];

        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            if (OpenThrows)
            {
                throw new InvalidOperationException("port bug");
            }

            var result = inner.Open(path, mode, out var opened);
            var tracked = new SeekThrowingStream(opened!);
            Streams.Add(tracked);
            stream = tracked;
            return result;
        }

        public LuaIoResult Remove(string path) => inner.Remove(path);

        public LuaIoResult Rename(string from, string to) => inner.Rename(from, to);

        public LuaIoResult CreateTemporary(out string path) => inner.CreateTemporary(out path);
    }

    private sealed class SeekThrowingStream(Stream inner) : DelegatingStream(inner)
    {
        public bool Disposed { get; private set; }

        public override long Seek(long offset, SeekOrigin origin) => throw new InvalidOperationException("port bug");

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    // Every existing file is write-only: opening one to read is "Permission denied", as for a mode 0200 file.
    private sealed class WriteOnlyFileSystem(LuaMemoryFileSystem inner) : ILuaFileSystem
    {
        public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
        {
            if (mode.CanRead && inner.GetFile(path) is not null)
            {
                stream = null;
                return LuaIoResult.Failure(LuaIoResult.AccessDenied);
            }

            return inner.Open(path, mode, out stream);
        }

        public LuaIoResult Remove(string path) => inner.Remove(path);

        public LuaIoResult Rename(string from, string to) => inner.Rename(from, to);

        public LuaIoResult CreateTemporary(out string path) => inner.CreateTemporary(out path);
    }

    private class DelegatingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
