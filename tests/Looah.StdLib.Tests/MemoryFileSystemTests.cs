using System.Text;
using static Looah.StdLib.Tests.FileSystemHelpers;

namespace Looah.StdLib.Tests;

/// <summary>
/// The in-memory file system and the read-only wrapper (add-host-libraries D3): C's <c>fopen</c> modes, directories
/// as on disk, and a capacity a script can't get past (testing R11).
/// </summary>
public sealed class MemoryFileSystemTests
{
    [Fact]
    public void Read_needs_an_existing_file_and_starts_at_its_start()
    {
        var files = WithFile("a.txt", "hello");
        Assert.Equal(LuaIoResult.NotFound, files.Open("missing.txt", LuaFileMode.Read, out var none).Code);
        Assert.Null(none);
        using var stream = Opened(files, "a.txt", LuaFileMode.Read);
        Assert.True(stream.CanRead);
        Assert.False(stream.CanWrite);
        Assert.True(stream.CanSeek);
        Assert.Equal("hello", ReadAll(stream));
        Assert.Throws<NotSupportedException>(() => stream.WriteByte(1));
    }

    [Fact]
    public void Write_creates_or_empties()
    {
        var files = WithFile("a.txt", "hello");
        using (var stream = Opened(files, "a.txt", LuaFileMode.Write))
        {
            Assert.False(stream.CanRead);
            Assert.Equal(0, stream.Length);
            Write(stream, "hi");
        }

        Assert.Equal("hi", Contents(files, "a.txt"));
        using (var stream = Opened(files, "new.txt", LuaFileMode.Write))
        {
            Write(stream, "new");
        }

        Assert.Equal("new", Contents(files, "new.txt"));
    }

    [Fact]
    public void Append_starts_at_the_end_and_writes_there_even_after_a_seek()
    {
        var files = WithFile("a.txt", "hello");
        using (var stream = Opened(files, "a.txt", LuaFileMode.Append))
        {
            Assert.Equal(5, stream.Position);
            Assert.False(stream.CanRead);
            stream.Seek(0, SeekOrigin.Begin);
            Write(stream, "!");
        }

        Assert.Equal("hello!", Contents(files, "a.txt"));
        using (var stream = Opened(files, "created.txt", LuaFileMode.Append))
        {
            Write(stream, "x");
        }

        Assert.Equal("x", Contents(files, "created.txt"));
    }

    [Fact]
    public void Read_update_keeps_the_contents_and_writes_in_place()
    {
        var files = WithFile("a.txt", "hello");
        Assert.Equal(LuaIoResult.NotFound, files.Open("missing.txt", LuaFileMode.ReadUpdate, out _).Code);
        using (var stream = Opened(files, "a.txt", LuaFileMode.ReadUpdate))
        {
            Assert.True(stream.CanRead && stream.CanWrite);
            stream.Seek(1, SeekOrigin.Begin);
            Write(stream, "EL");
            Assert.Equal("lo", ReadAll(stream));
        }

        Assert.Equal("hELlo", Contents(files, "a.txt"));
    }

    [Fact]
    public void Write_update_empties_and_reads_back()
    {
        var files = WithFile("a.txt", "hello");
        using var stream = Opened(files, "a.txt", LuaFileMode.WriteUpdate);
        Assert.Equal(0, stream.Length);
        Write(stream, "abc");
        stream.Seek(0, SeekOrigin.Begin);
        Assert.Equal("abc", ReadAll(stream));
    }

    [Fact]
    public void Append_update_reads_from_the_start_and_writes_at_the_end()
    {
        // glibc: "a+" reads from the start; every write goes to the end (checked against PUC-Rio 5.1.5).
        var files = WithFile("a.txt", "hello");
        using var stream = Opened(files, "a.txt", LuaFileMode.AppendUpdate);
        Assert.Equal(0, stream.Position);
        Assert.Equal("hello", ReadAll(stream));
        stream.Seek(1, SeekOrigin.Begin);
        Write(stream, "X");
        Assert.Equal(6, stream.Position);
        stream.Seek(0, SeekOrigin.Begin);
        Assert.Equal("helloX", ReadAll(stream));
    }

    [Fact]
    public void Two_streams_on_one_file_keep_their_own_positions()
    {
        var files = WithFile("a.txt", "abcdef");
        using var first = Opened(files, "a.txt", LuaFileMode.ReadUpdate);
        using var second = Opened(files, "a.txt", LuaFileMode.Read);
        Assert.Equal('a', first.ReadByte());
        Assert.Equal('a', second.ReadByte());
        Assert.Equal('b', first.ReadByte());
        first.Seek(0, SeekOrigin.End);
        Write(first, "g");
        Assert.Equal("bcdefg", ReadAll(second));
        Assert.Equal(7, first.Position);
    }

    [Fact]
    public void Seeking_past_the_end_leaves_a_hole_of_zeros()
    {
        var files = new LuaMemoryFileSystem();
        using (var stream = Opened(files, "a.bin", LuaFileMode.Write))
        {
            stream.Seek(3, SeekOrigin.Begin);
            stream.WriteByte(7);
        }

        Assert.Equal([0, 0, 0, 7], files.GetFile("a.bin"));
        Assert.Equal(4 + LuaMemoryFileSystem.EntrySize("a.bin"), files.Used);
    }

    [Fact]
    public void Seeking_before_the_start_is_invalid()
    {
        using var stream = Opened(WithFile("a.txt", "x"), "a.txt", LuaFileMode.Read);
        var e = Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.Begin));
        Assert.Equal(LuaIoResult.InvalidArgument, e.HResult);
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = -1);
    }

    [Fact]
    public void A_closed_stream_refuses_everything()
    {
        var stream = Opened(WithFile("a.txt", "x"), "a.txt", LuaFileMode.ReadUpdate);
        stream.Dispose();
        stream.Dispose();
        Assert.False(stream.CanRead || stream.CanWrite || stream.CanSeek);
        Assert.Throws<ObjectDisposedException>(() => stream.ReadByte());
        Assert.Throws<ObjectDisposedException>(() => stream.WriteByte(1));
        Assert.Throws<ObjectDisposedException>(() => stream.Seek(0, SeekOrigin.Begin));
    }

    [Theory]
    [InlineData(LuaFileMode.Write)]
    [InlineData(LuaFileMode.Append)]
    [InlineData(LuaFileMode.WriteUpdate)]
    [InlineData(LuaFileMode.AppendUpdate)]
    public void Creating_needs_the_directory(LuaFileMode mode)
    {
        var files = WithFile("file", "x");
        files.AddDirectory("dir");
        Assert.Equal(LuaIoResult.NotFound, files.Open("missing/a.txt", mode, out _).Code);
        Assert.Equal(LuaIoResult.NotFound, files.Open("dir/missing/a.txt", mode, out _).Code);
        Assert.Equal(LuaIoResult.NotADirectory, files.Open("file/a.txt", mode, out _).Code);
        Assert.Equal(LuaIoResult.NotADirectory, files.Open("file/sub/a.txt", mode, out _).Code);
        Assert.True(files.Open("dir/a.txt", mode, out var stream).Succeeded);
        stream!.Dispose();
    }

    [Fact]
    public void Reading_below_a_file_is_not_a_directory()
    {
        var files = WithFile("file", "x");
        var result = files.Open("file/a.txt", LuaFileMode.Read, out _);
        Assert.Equal(LuaIoResult.NotADirectory, result.Code);
        Assert.Equal("Not a directory", result.Message);
    }

    [Theory]
    [InlineData(LuaFileMode.Read)]
    [InlineData(LuaFileMode.Write)]
    [InlineData(LuaFileMode.AppendUpdate)]
    public void A_directory_cannot_be_opened(LuaFileMode mode)
    {
        var files = new LuaMemoryFileSystem();
        files.AddDirectory("dir");
        var result = files.Open("dir", mode, out var stream);
        Assert.Null(stream);
        Assert.Equal(LuaIoResult.IsADirectory, result.Code);
        Assert.Equal("Is a directory", result.Message);
    }

    [Fact]
    public void Remove_takes_files_and_empty_directories()
    {
        var files = WithFile("dir/sub/a.txt", "x");
        Assert.Equal(LuaIoResult.NotEmpty, files.Remove("dir").Code);
        Assert.Equal(LuaIoResult.NotEmpty, files.Remove("dir/sub").Code);
        Assert.True(files.Remove("dir/sub/a.txt").Succeeded);
        Assert.Null(files.GetFile("dir/sub/a.txt"));
        Assert.Equal(LuaIoResult.NotEmpty, files.Remove("dir").Code);
        Assert.True(files.Remove("dir/sub").Succeeded);
        Assert.True(files.Remove("dir").Succeeded);
        var missing = files.Remove("dir");
        Assert.Equal(LuaIoResult.NotFound, missing.Code);
        Assert.Equal("No such file or directory", missing.Message);
    }

    [Fact]
    public void Remove_below_a_file_is_not_a_directory()
    {
        Assert.Equal(LuaIoResult.NotADirectory, WithFile("file", "x").Remove("file/a").Code);
    }

    [Fact]
    public void Rename_moves_and_replaces_files()
    {
        var files = WithFile("a.txt", "a");
        files.AddFile("b.txt", "b"u8);
        files.AddDirectory("dir");
        Assert.True(files.Rename("a.txt", "dir/c.txt").Succeeded);
        Assert.Null(files.GetFile("a.txt"));
        Assert.Equal("a", Contents(files, "dir/c.txt"));
        Assert.True(files.Rename("dir/c.txt", "b.txt").Succeeded);
        Assert.Equal("a", Contents(files, "b.txt"));
        Assert.Equal(1 + LuaMemoryFileSystem.EntrySize("b.txt") + LuaMemoryFileSystem.EntrySize("dir"), files.Used);
        Assert.True(files.Rename("b.txt", "b.txt").Succeeded);
        Assert.Equal("a", Contents(files, "b.txt"));
    }

    [Fact]
    public void Rename_failures()
    {
        var files = WithFile("a.txt", "a");
        files.AddDirectory("dir");
        Assert.Equal(LuaIoResult.NotFound, files.Rename("missing", "x").Code);
        Assert.Equal(LuaIoResult.NotFound, files.Rename("a.txt", "missing/x").Code);
        Assert.Equal(LuaIoResult.NotADirectory, files.Rename("a.txt", "a.txt/x").Code);
        Assert.Equal(LuaIoResult.IsADirectory, files.Rename("a.txt", "dir").Code);
        Assert.Equal(LuaIoResult.AccessDenied, files.Rename("dir", "other").Code);
        Assert.Equal("a", Contents(files, "a.txt"));
    }

    [Fact]
    public void An_open_stream_survives_rename_and_remove()
    {
        var files = WithFile("a.txt", "abc");
        using var stream = Opened(files, "a.txt", LuaFileMode.ReadUpdate);
        Assert.True(files.Rename("a.txt", "b.txt").Succeeded);
        Write(stream, "X");
        Assert.Equal("Xbc", Contents(files, "b.txt"));
        Assert.True(files.Remove("b.txt").Succeeded);
        Write(stream, "Y");
        Assert.Equal(3, files.Used); // still open, so still counted
        stream.Dispose();
        Assert.Equal(0, files.Used);
    }

    [Fact]
    public void CreateTemporary_makes_distinct_empty_files_under_tmp()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile(".tmp/lua_1", "taken"u8);
        Assert.True(files.CreateTemporary(out var first).Succeeded);
        Assert.True(files.CreateTemporary(out var second).Succeeded);
        Assert.NotEqual(first, second);
        Assert.NotEqual(".tmp/lua_1", first);
        Assert.StartsWith(".tmp/", first);
        Assert.Empty(files.GetFile(first)!);
        Assert.Equal("taken", Contents(files, ".tmp/lua_1"));
        Assert.True(LuaPath.TryNormalize(Encoding.UTF8.GetBytes(first), out var normalized));
        Assert.Equal(first, normalized);
    }

    [Fact]
    public void CreateTemporary_fails_when_a_file_is_where_its_folder_goes()
    {
        var files = WithFile(".tmp", "x");
        Assert.Equal(LuaIoResult.NotADirectory, files.CreateTemporary(out _).Code);
    }

    [Fact]
    public void Host_helpers_follow_the_policy()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile(@"a\b\c.txt", "x"u8);
        Assert.Equal("x", Contents(files, "a/b/c.txt"));
        Assert.Throws<ArgumentException>(() => files.AddFile("../x", "x"u8));
        Assert.Throws<ArgumentException>(() => files.AddFile("a/b", "x"u8)); // a directory
        Assert.Throws<ArgumentException>(() => files.AddDirectory("a/b/c.txt")); // a file
        Assert.Throws<ArgumentException>(() => files.AddFile("a/b/c.txt/d", "x"u8)); // below a file
        Assert.Null(files.GetFile("../x"));
        Assert.Null(files.GetFile("a/b"));
    }

    [Fact]
    public void Capacity_bounds_what_the_files_hold()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaMemoryFileSystem(-1));
        var entry = LuaMemoryFileSystem.EntrySize("a"); // "b" takes as much
        var files = new LuaMemoryFileSystem(10 + entry);
        files.AddFile("a", "12345"u8);
        Assert.Throws<ArgumentException>(() => files.AddFile("b", "1"u8));
        files.AddFile("a", "1234567890"u8); // replacing frees the old contents first
        Assert.Equal(10 + entry, files.Used);
        Assert.True(files.Remove("a").Succeeded);
        Assert.Equal(0, files.Used);

        using var stream = Opened(files, "b", LuaFileMode.Write);
        stream.Write("1234567890"u8);
        var full = Assert.Throws<IOException>(() => stream.WriteByte(1));
        Assert.Equal(LuaIoResult.NoSpace, full.HResult);
        Assert.Equal("No space left on device", full.Message);
        Assert.Equal(10, stream.Length);
        stream.Seek(0, SeekOrigin.Begin);
        stream.Write("overwrite!"u8); // within the length, so no growth
        Assert.Equal(10 + entry, files.Used);
    }

    [Fact]
    public void Emptying_a_file_frees_its_bytes()
    {
        var entry = LuaMemoryFileSystem.EntrySize("a");
        var files = new LuaMemoryFileSystem(4 + (2 * entry));
        files.AddFile("a", "1234"u8);
        Opened(files, "a", LuaFileMode.Write).Dispose();
        Assert.Equal(entry, files.Used);
        using var stream = Opened(files, "b", LuaFileMode.Write);
        stream.Write("1234"u8);
    }

    [Fact]
    public void A_capacity_of_one_entry_holds_one_empty_file()
    {
        Assert.Equal(LuaIoResult.NoSpace, new LuaMemoryFileSystem(0).Open("a", LuaFileMode.Write, out _).Code);
        var files = new LuaMemoryFileSystem(LuaMemoryFileSystem.EntrySize("a"));
        using var stream = Opened(files, "a", LuaFileMode.Write);
        stream.Write(ReadOnlySpan<byte>.Empty);
        Assert.Equal(LuaIoResult.NoSpace, Assert.Throws<IOException>(() => stream.WriteByte(1)).HResult);
    }

    [Fact]
    public void A_hole_past_the_capacity_fails_without_allocating_it()
    {
        // Seeking a gigabyte out and writing one byte would otherwise allocate the gigabyte (testing R11).
        var files = new LuaMemoryFileSystem();
        using var stream = Opened(files, "hole", LuaFileMode.Write);
        stream.Seek(1L << 30, SeekOrigin.Begin);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var full = Assert.Throws<IOException>(() => stream.WriteByte(1));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(LuaIoResult.NoSpace, full.HResult);
        Assert.True(allocated < 64 * 1024, $"allocated {allocated} bytes");
        Assert.Equal(0, stream.Length);
        Assert.Equal(LuaMemoryFileSystem.EntrySize("hole"), files.Used);
    }

    [Fact]
    public void Growth_stops_at_the_capacity_not_at_double()
    {
        // Byte-by-byte writes up to the capacity succeed: doubling never asks for more than the capacity allows.
        var files = new LuaMemoryFileSystem(1000 + LuaMemoryFileSystem.EntrySize("a"));
        using var stream = Opened(files, "a", LuaFileMode.Write);
        for (var i = 0; i < 1000; i++)
        {
            stream.WriteByte((byte)i);
        }

        Assert.Equal(1000 + LuaMemoryFileSystem.EntrySize("a"), files.Used);
        Assert.Throws<IOException>(() => stream.WriteByte(0));
    }

    [Fact]
    public void Every_entry_counts_against_the_capacity()
    {
        // Empty files, directories and long names cost the host memory too, so they come out of the capacity.
        var files = new LuaMemoryFileSystem(2 * LuaMemoryFileSystem.EntrySize("a") + LuaMemoryFileSystem.EntrySize("d"));
        files.AddDirectory("d");
        Assert.Equal(LuaMemoryFileSystem.EntrySize("d"), files.Used);
        Opened(files, "a", LuaFileMode.Write).Dispose();
        Opened(files, "b", LuaFileMode.Write).Dispose();
        var full = files.Open("c", LuaFileMode.Write, out var none);
        Assert.Null(none);
        Assert.Equal((LuaIoResult.NoSpace, "No space left on device"), (full.Code, full.Message));
        Assert.Null(files.GetFile("c"));
        Assert.Equal(LuaIoResult.NoSpace, files.CreateTemporary(out _).Code);
        Assert.Equal(LuaIoResult.NoSpace, files.Rename("a", "longer").Code); // a longer name takes more
        Assert.Throws<ArgumentException>(() => files.AddFile("c", []));
        Assert.Throws<ArgumentException>(() => files.AddDirectory("e"));

        Assert.True(files.Rename("a", "b").Succeeded); // replacing frees an entry
        Assert.Equal(LuaMemoryFileSystem.EntrySize("d") + LuaMemoryFileSystem.EntrySize("b"), files.Used);
        Assert.True(files.Remove("b").Succeeded);
        Assert.True(files.Remove("d").Succeeded);
        Assert.Equal(0, files.Used);
        Assert.Equal(LuaMemoryFileSystem.EntryOverhead + 8, LuaMemoryFileSystem.EntrySize("abcd"));
    }

    [Fact]
    public void Read_only_refuses_writing_and_passes_reads()
    {
        var inner = WithFile("a.txt", "hello");
        var files = LuaFileSystems.ReadOnly(inner);
        using (var stream = Opened(files, "a.txt", LuaFileMode.Read))
        {
            Assert.Equal("hello", ReadAll(stream));
        }

        Assert.Equal(LuaIoResult.NotFound, files.Open("missing", LuaFileMode.Read, out _).Code);
        foreach (var mode in new[] { LuaFileMode.Write, LuaFileMode.Append, LuaFileMode.ReadUpdate, LuaFileMode.WriteUpdate, LuaFileMode.AppendUpdate })
        {
            var result = files.Open("a.txt", mode, out var stream);
            Assert.Null(stream);
            Assert.Equal(30, result.Code);
            Assert.Equal("Read-only file system", result.Message);
        }

        Assert.Equal(30, files.Remove("a.txt").Code);
        Assert.Equal(30, files.Rename("a.txt", "b.txt").Code);
        Assert.Equal(30, files.CreateTemporary(out _).Code);
        Assert.Equal("hello", Contents(inner, "a.txt"));
        Assert.Null(inner.GetFile("b.txt"));
        Assert.Throws<ArgumentNullException>(() => LuaFileSystems.ReadOnly(null!));
    }

    private static LuaMemoryFileSystem WithFile(string path, string contents)
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile(path, Encoding.UTF8.GetBytes(contents));
        return files;
    }

    private static string Contents(LuaMemoryFileSystem files, string path) => Encoding.UTF8.GetString(files.GetFile(path)!);
}
