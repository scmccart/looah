using System.Diagnostics;
using System.Text;
using static Looah.StdLib.Tests.FileSystemHelpers;

namespace Looah.StdLib.Tests;

/// <summary>
/// The disk adapter against links that lead out of its folder (add-host-libraries D3, host-ports R6, testing R11), and
/// its error numbers. Each test works in a temporary directory of its own: <c>root</c>, the folder served, holds
/// <c>real/a.txt</c>, and <c>outside</c>, its sibling, holds <c>secret.txt</c>.
/// </summary>
public sealed class FolderEscapeTests : IDisposable
{
    private readonly string _base;
    private readonly string _root;
    private readonly string _outside;

    public FolderEscapeTests()
    {
        _base = Directory.CreateTempSubdirectory("looah-folder-").FullName;
        _root = Path.Join(_base, "root");
        _outside = Path.Join(_base, "outside");
        Directory.CreateDirectory(Path.Join(_root, "real"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Join(_root, "real", "a.txt"), "inside");
        File.WriteAllText(Path.Join(_outside, "secret.txt"), "secret");
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    [Fact]
    public void A_directory_link_to_outside_is_refused_for_everything()
    {
        LinkDirectory("out", _outside);
        RefusesEverythingThrough("out");
    }

    [Fact]
    public void A_junction_to_outside_is_refused_for_everything()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions exist only on Windows.");
        var junction = Path.Join(_root, "out");
        var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{_outside}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;
        mklink.StandardOutput.ReadToEnd();
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
        try
        {
            RefusesEverythingThrough("out");
        }
        finally
        {
            // A recursive Directory.Delete treats a junction as a volume mount point and fails with "The parameter is
            // incorrect"; deleting the junction alone removes the link and leaves its target.
            Directory.Delete(junction);
        }
    }

    [Fact]
    public void A_relative_link_to_outside_is_refused()
    {
        LinkDirectory("rel", Path.Join("..", "outside"));
        RefusesEverythingThrough("rel");
    }

    [Fact]
    public void A_file_link_to_outside_is_refused()
    {
        LinkFile("secret.txt", Path.Join(_outside, "secret.txt"));
        var folder = Folder();
        foreach (var mode in Enum.GetValues<LuaFileMode>())
        {
            AssertRefused(folder.Open("secret.txt", mode, out var stream));
            Assert.Null(stream);
        }

        AssertRefused(folder.Remove("secret.txt"));
        AssertRefused(folder.Rename("secret.txt", "mine.txt"));
        AssertRefused(folder.Rename("real/a.txt", "secret.txt"));
        Assert.Equal("secret", File.ReadAllText(Path.Join(_outside, "secret.txt")));
        Assert.True(File.Exists(Path.Join(_root, "real", "a.txt")));
    }

    [Fact]
    public void A_dangling_link_to_outside_cannot_create_its_target()
    {
        LinkFile("dangling", Path.Join(_outside, "created.txt"));
        var folder = Folder();
        foreach (var mode in new[] { LuaFileMode.Write, LuaFileMode.Append, LuaFileMode.WriteUpdate, LuaFileMode.AppendUpdate })
        {
            AssertRefused(folder.Open("dangling", mode, out _));
        }

        Assert.False(File.Exists(Path.Join(_outside, "created.txt")));
    }

    [Fact]
    public void A_chain_of_links_that_ends_outside_is_refused()
    {
        LinkDirectory("second", _outside);
        LinkDirectory("first", Path.Join(_root, "second"));
        AssertRefused(Folder().Open("first/secret.txt", LuaFileMode.Read, out _));
    }

    [Fact]
    public void A_link_whose_parent_link_leads_out_is_refused()
    {
        // inner -> out/.. resolves physically: out's parent is the base directory, not root.
        LinkDirectory("out", _outside);
        LinkDirectory("inner", Path.Join("out", "..", "outside"));
        AssertRefused(Folder().Open("inner/secret.txt", LuaFileMode.Read, out _));
    }

    [Fact]
    public void A_link_that_stays_inside_works()
    {
        LinkDirectory("alias", Path.Join(_root, "real"));
        var folder = Folder();
        Assert.Equal("inside", Read(folder, "alias/a.txt"));

        Write(folder, "alias/b.txt", "new");
        Assert.Equal("new", File.ReadAllText(Path.Join(_root, "real", "b.txt")));
        Assert.True(folder.Rename("alias/b.txt", "alias/c.txt").Succeeded);
        Assert.True(File.Exists(Path.Join(_root, "real", "c.txt")));
        Assert.True(folder.Remove("alias/c.txt").Succeeded);
        Assert.False(File.Exists(Path.Join(_root, "real", "c.txt")));

        // Removing the link removes the link, as C's remove does, not what it points to.
        Assert.True(folder.Remove("alias").Succeeded);
        Assert.False(Directory.Exists(Path.Join(_root, "alias")));
        Assert.True(File.Exists(Path.Join(_root, "real", "a.txt")));
    }

    [Fact]
    public void Relative_links_inside_work()
    {
        Directory.CreateDirectory(Path.Join(_root, "sub"));
        LinkDirectory(Path.Join("sub", "up"), Path.Join("..", "real"));
        LinkDirectory("roundabout", Path.Join("..", "root", "real")); // out through the base and back in
        var folder = Folder();
        Assert.Equal("inside", Read(folder, "sub/up/a.txt"));
        Assert.Equal("inside", Read(folder, "roundabout/a.txt"));
    }

    [Fact]
    public void A_file_link_inside_can_be_renamed_as_itself()
    {
        LinkFile("link.txt", Path.Join(_root, "real", "a.txt"));
        var folder = Folder();
        Assert.Equal("inside", Read(folder, "link.txt"));
        Assert.True(folder.Rename("link.txt", "moved.txt").Succeeded);
        Assert.NotNull(new FileInfo(Path.Join(_root, "moved.txt")).LinkTarget);
        Assert.Equal("inside", File.ReadAllText(Path.Join(_root, "real", "a.txt")));
    }

    [Fact]
    public void A_root_reached_through_a_link_is_resolved_first()
    {
        var rootLink = Path.Join(_base, "root-link");
        try
        {
            Directory.CreateSymbolicLink(rootLink, _root);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"Creating symbolic links needs a privilege here: {e.Message}");
        }

        var folder = new LuaFolder(rootLink);
        Assert.Equal(Path.TrimEndingDirectorySeparator(new LuaFolder(_root).Root), folder.Root);
        Assert.Equal("inside", Read(folder, "real/a.txt"));
        LinkDirectory("out", _outside);
        AssertRefused(folder.Open("out/secret.txt", LuaFileMode.Read, out _));
    }

    [Fact]
    public void A_link_loop_is_too_many_links()
    {
        LinkFile("loop1", Path.Join(_root, "loop2"));
        LinkFile("loop2", Path.Join(_root, "loop1"));
        var result = Folder().Open("loop1", LuaFileMode.Read, out _);
        Assert.Equal(40, result.Code);
        Assert.Equal("Too many levels of symbolic links", result.Message);
    }

    [Fact]
    public void A_temporary_folder_linked_outside_is_refused()
    {
        LinkDirectory(".tmp", _outside);
        AssertRefused(Folder().CreateTemporary(out _));
        Assert.Equal(["secret.txt"], Directory.GetFiles(_outside).Select(Path.GetFileName));
    }

    [Fact]
    public void Paths_the_policy_refuses_are_refused_even_if_passed_directly()
    {
        var folder = Folder();
        AssertRefused(folder.Open("../outside/secret.txt", LuaFileMode.Read, out _));
        AssertRefused(folder.Open(_outside + "/secret.txt", LuaFileMode.Read, out _));
        AssertRefused(folder.Remove("../outside/secret.txt"));
        AssertRefused(folder.Rename("real/a.txt", "../a.txt"));
        Assert.True(File.Exists(Path.Join(_outside, "secret.txt")));
    }

    [Fact]
    public void Modes_on_disk()
    {
        var folder = Folder();
        File.WriteAllText(Path.Join(_root, "m.txt"), "hello");
        using (var append = Opened(folder, "m.txt", LuaFileMode.Append))
        {
            Assert.True(append.CanSeek);
            Assert.False(append.CanRead);
            Assert.Equal(5, append.Position);
            append.Write("!"u8);
        }

        using (var appendUpdate = Opened(folder, "m.txt", LuaFileMode.AppendUpdate))
        {
            Assert.Equal(0, appendUpdate.Position);
            Assert.Equal("hello!", ReadAll(appendUpdate));
        }

        using (var update = Opened(folder, "m.txt", LuaFileMode.ReadUpdate))
        {
            update.Write("J"u8);
        }

        Assert.Equal("Jello!", Read(folder, "m.txt"));
        using (var write = Opened(folder, "m.txt", LuaFileMode.WriteUpdate))
        {
            Assert.Equal(0, write.Length);
        }

        Assert.Equal(LuaIoResult.NotFound, folder.Open("missing", LuaFileMode.ReadUpdate, out _).Code);
    }

    [Fact]
    public void Two_streams_share_the_file()
    {
        var folder = Folder();
        using var writer = Opened(folder, "shared.txt", LuaFileMode.Write);
        using var reader = Opened(folder, "shared.txt", LuaFileMode.Read);
        writer.Write("abc"u8);
        writer.Flush();
        Assert.Equal("abc", ReadAll(reader));
        Assert.True(folder.Remove("shared.txt").Succeeded); // open files can be removed, as on POSIX
    }

    // The official suite's files.lua does both: line 59 renames a file still open for writing, and lines 89 and 125
    // remove files still open for reading, whose names lines 131 and 173 then write anew.
    [Fact]
    public void An_open_file_can_be_renamed_and_its_name_reused_after_removal()
    {
        var folder = Folder();
        using var writer = Opened(folder, "from.txt", LuaFileMode.Write);
        writer.Write("ab"u8);
        writer.Flush();
        Opened(folder, "to.txt", LuaFileMode.Write).Dispose();
        Assert.True(folder.Rename("from.txt", "to.txt").Succeeded);
        writer.Write("c"u8);
        writer.Flush();
        using var reader = Opened(folder, "to.txt", LuaFileMode.Read);
        Assert.True(folder.Remove("to.txt").Succeeded);
        Assert.Equal(LuaIoResult.NotFound, folder.Remove("to.txt").Code);
        using (var again = Opened(folder, "to.txt", LuaFileMode.Write))
        {
            again.Write("new"u8);
        }

        Assert.Equal("abc", ReadAll(reader)); // the removed file, until its last stream closes
        Assert.Equal("new", Read(folder, "to.txt"));
    }

    [Fact]
    public void CreateTemporary_makes_distinct_empty_files_under_tmp()
    {
        var folder = Folder();
        Assert.True(folder.CreateTemporary(out var first).Succeeded);
        Assert.True(folder.CreateTemporary(out var second).Succeeded);
        Assert.NotEqual(first, second);
        Assert.StartsWith(".tmp/", first);
        Assert.True(LuaPath.TryNormalize(Encoding.UTF8.GetBytes(first), out var normalized));
        Assert.Equal(first, normalized);
        Assert.Equal(0, new FileInfo(Path.Join(_root, first)).Length);
        Assert.True(folder.Remove(first).Succeeded);
    }

    [Fact]
    public void Missing_files_and_directories()
    {
        var folder = Folder();
        AssertFailure(folder.Open("missing.txt", LuaFileMode.Read, out _), 2, "No such file or directory");
        AssertFailure(folder.Open("missing/a.txt", LuaFileMode.Write, out _), 2, "No such file or directory");
        AssertFailure(folder.Remove("missing.txt"), 2, "No such file or directory");
        AssertFailure(folder.Rename("missing.txt", "x"), 2, "No such file or directory");
        AssertFailure(folder.Rename("real/a.txt", "missing/x"), 2, "No such file or directory");
    }

    [Fact]
    public void A_file_where_a_directory_should_be()
    {
        var folder = Folder();
        AssertFailure(folder.Open("real/a.txt/x", LuaFileMode.Read, out _), 20, "Not a directory");
        AssertFailure(folder.Open("real/a.txt/x", LuaFileMode.Write, out _), 20, "Not a directory");
        AssertFailure(folder.Remove("real/a.txt/x"), 20, "Not a directory");
        Directory.CreateDirectory(Path.Join(_root, "d"));
        AssertFailure(folder.Rename("d", "real/a.txt"), 20, "Not a directory");
    }

    [Fact]
    public void Directories()
    {
        var folder = Folder();
        foreach (var mode in Enum.GetValues<LuaFileMode>())
        {
            AssertFailure(folder.Open("real", mode, out _), 21, "Is a directory");
        }

        File.WriteAllText(Path.Join(_root, "f.txt"), "x");
        AssertFailure(folder.Rename("f.txt", "real"), 21, "Is a directory");
        AssertFailure(folder.Remove("real"), 39, "Directory not empty");
        Directory.CreateDirectory(Path.Join(_root, "empty"));
        Assert.True(folder.Rename("empty", "moved").Succeeded);
        Assert.True(folder.Remove("moved").Succeeded);
        Assert.False(Directory.Exists(Path.Join(_root, "moved")));
    }

    [Fact]
    public void Rename_of_a_directory_does_what_rename_2_does()
    {
        // lua5.1 in a temporary directory: os.rename("d1", "d2") with d2 empty is true and d2 is d1's; onto a directory
        // with entries, nil, "e: Directory not empty", 39; into itself, nil, "d6: Invalid argument", 22.
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.OsFiles(Folder()));
        foreach (var d in new[] { "d1", "d2", "e", "d3", "d5", "d6" })
        {
            Directory.CreateDirectory(Path.Join(_root, d));
        }

        File.WriteAllText(Path.Join(_root, "d1", "in.txt"), "q");
        File.WriteAllText(Path.Join(_root, "d3", "f"), "x");
        Assert.Equal(
            "true\nnil\te: Directory not empty\t39\nnil\td6: Invalid argument\t22\ntrue\n",
            lua.Run("""
                print(os.rename("d1", "d2"))
                print(os.rename("e", "d3"))
                print(os.rename("d6", "d6/sub"))
                print(os.rename("d5", "d5"))
                """));
        Assert.Equal("q", File.ReadAllText(Path.Join(_root, "d2", "in.txt")));
        Assert.False(Directory.Exists(Path.Join(_root, "d1")));
        Assert.True(Directory.Exists(Path.Join(_root, "e")));
        Assert.True(Directory.Exists(Path.Join(_root, "d5")));
    }

    [Fact]
    public void Rename_replaces_a_file()
    {
        var folder = Folder();
        File.WriteAllText(Path.Join(_root, "b.txt"), "old");
        Assert.True(folder.Rename("real/a.txt", "b.txt").Succeeded);
        Assert.Equal("inside", File.ReadAllText(Path.Join(_root, "b.txt")));
    }

    [Fact]
    public void A_file_without_permission_is_permission_denied()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes; Windows denies through ACLs.");
            return;
        }

        var path = Path.Join(_root, "locked.txt");
        File.WriteAllText(path, "x");
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            File.OpenRead(path).Dispose();
            Assert.Skip("Running as root, which reads any file.");
        }
        catch (UnauthorizedAccessException)
        {
        }

        AssertFailure(Folder().Open("locked.txt", LuaFileMode.Read, out _), 13, "Permission denied");
    }

    public static TheoryData<Exception, int> Exceptions => new()
    {
        { new FileNotFoundException(), 2 },
        { new DirectoryNotFoundException(), 2 },
        { new UnauthorizedAccessException(), 13 },
        { new PathTooLongException(), 36 },
        { new IOException(), 5 },
        { new EndOfStreamException(), 5 },
        // Unix: the errno.
        { new IOException("", 2), 2 },
        { new IOException("", 1), 13 },
        { new IOException("", 13), 13 },
        { new IOException("", 17), 17 },
        { new IOException("", 20), 20 },
        { new IOException("", 21), 21 },
        { new IOException("", 28), 28 },
        { new IOException("", 30), 30 },
        { new IOException("", 99), 5 },
        // Windows: 0x8007 and the Win32 error.
        { new IOException("", unchecked((int)0x80070002)), 2 },
        { new IOException("", unchecked((int)0x80070003)), 2 },
        { new IOException("", unchecked((int)0x80070005)), 13 },
        { new IOException("", unchecked((int)0x80070020)), 13 },
        { new IOException("", unchecked((int)0x80070050)), 17 },
        { new IOException("", unchecked((int)0x800700B7)), 17 },
        { new IOException("", unchecked((int)0x80070070)), 28 },
        { new IOException("", unchecked((int)0x80070027)), 28 },
        { new IOException("", unchecked((int)0x80070091)), 39 },
        { new IOException("", unchecked((int)0x8007010B)), 20 },
        { new IOException("", unchecked((int)0x80070013)), 30 },
        { new IOException("", unchecked((int)0x8007001F)), 5 },
        { new IOException("", unchecked((int)0x80131620)), 5 }, // COR_E_IO
    };

    [Theory, MemberData(nameof(Exceptions))]
    public void Each_exception_kind_maps_to_its_number_and_text(Exception exception, int code)
    {
        Assert.Equal(code, LuaFolder.ErrorNumber(exception));
        var text = LuaIoResult.Describe(code);
        Assert.DoesNotContain("Unknown", text);
    }

    [Fact]
    public void The_texts_are_glibcs()
    {
        Assert.Equal("No such file or directory", LuaIoResult.Describe(2));
        Assert.Equal("Input/output error", LuaIoResult.Describe(5));
        Assert.Equal("Permission denied", LuaIoResult.Describe(13));
        Assert.Equal("File exists", LuaIoResult.Describe(17));
        Assert.Equal("Not a directory", LuaIoResult.Describe(20));
        Assert.Equal("Is a directory", LuaIoResult.Describe(21));
        Assert.Equal("No space left on device", LuaIoResult.Describe(28));
        Assert.Equal("Read-only file system", LuaIoResult.Describe(30));
        Assert.Equal("File name too long", LuaIoResult.Describe(36));
        Assert.Equal("Directory not empty", LuaIoResult.Describe(39));
        Assert.Equal("Too many levels of symbolic links", LuaIoResult.Describe(40));
    }

    [Fact]
    public void A_missing_root_is_host_misuse()
    {
        Assert.Throws<DirectoryNotFoundException>(() => new LuaFolder(Path.Join(_base, "nowhere")));
        Assert.Throws<DirectoryNotFoundException>(() => new LuaFolder(Path.Join(_root, "real", "a.txt")));
        Assert.ThrowsAny<ArgumentException>(() => new LuaFolder(""));
        Assert.ThrowsAny<ArgumentException>(() => new LuaFolder(null!));
    }

    // Through the link at name: open in every mode, create, remove and rename either way, with nothing outside touched.
    private void RefusesEverythingThrough(string name)
    {
        var folder = Folder();
        foreach (var mode in Enum.GetValues<LuaFileMode>())
        {
            AssertRefused(folder.Open($"{name}/secret.txt", mode, out var stream));
            Assert.Null(stream);
            AssertRefused(folder.Open($"{name}/new.txt", mode, out _));
        }

        AssertRefused(folder.Remove($"{name}/secret.txt"));
        AssertRefused(folder.Remove(name));
        AssertRefused(folder.Rename($"{name}/secret.txt", "stolen.txt"));
        AssertRefused(folder.Rename("real/a.txt", $"{name}/planted.txt"));
        AssertRefused(folder.Rename(name, "renamed"));
        Assert.Equal(["secret.txt"], Directory.GetFiles(_outside).Select(Path.GetFileName));
        Assert.Equal("secret", File.ReadAllText(Path.Join(_outside, "secret.txt")));
        Assert.True(File.Exists(Path.Join(_root, "real", "a.txt")));
        Assert.False(File.Exists(Path.Join(_root, "stolen.txt")));
    }

    private LuaFolder Folder() => new(_root);

    private void LinkDirectory(string name, string target) => Link(() => Directory.CreateSymbolicLink(Path.Join(_root, name), target));

    private void LinkFile(string name, string target) => Link(() => File.CreateSymbolicLink(Path.Join(_root, name), target));

    private static void Link(Action create)
    {
        try
        {
            create();
        }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"Creating symbolic links on Windows needs Developer Mode or a privilege: {e.Message}");
        }
    }

    private static void AssertRefused(LuaIoResult result) => AssertFailure(result, 13, "path not allowed");

    private static void AssertFailure(LuaIoResult result, int code, string message)
    {
        Assert.False(result.Succeeded);
        Assert.Equal((code, message), (result.Code, result.Message));
    }
}
