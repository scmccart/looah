using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// The path policy (add-host-libraries D2, host-ports R6, testing R11): every escape the file-access spec lists, and
/// the Windows oddities refused on every platform so a mod accepted on one is accepted on all.
/// </summary>
public sealed class PathPolicyTests
{
    public static TheoryData<string> Escapes =>
    [
        // The spec's escape attempts.
        "../x", "a/../../x", "/etc/passwd", @"\\server\share\x", @"\\?\C:\x", @"\\.\pipe\x", "C:x", @"C:\x", "a.txt:stream",
        "a\0b",
        // More of the same: absolute, parent, drive and stream forms, with either separator.
        "..", @"..\x", @"a\..\..\x", "a/b/../../../x", "./../x", "a/./../..", @"\x", "/", @"\", "//x", @"\\x", "C:", "c:/x",
        "x/C:", "a::$DATA", "a.txt::$DATA", @"\??\C:\x", "~:x",
        // Empty, or naming the root itself.
        "", ".", "./", "a/..", @"a\..", "a/b/../..", "//", "./.",
    ];

    public static TheoryData<string> Devices
    {
        get
        {
            var data = new TheoryData<string>();
            string[] names = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];
            var all = names.Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" }))
                .Concat(["COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3"]);
            foreach (var name in all)
            {
                foreach (var cased in new[] { name, name.ToLowerInvariant(), Mixed(name) })
                {
                    data.Add(cased);
                    data.Add(cased + ".txt");
                    data.Add(cased + ".tar.gz");
                    data.Add(cased + " .txt");
                    data.Add(cased + "  .log");
                    data.Add("sub/" + cased);
                    data.Add(@"sub\" + cased + ".log");
                    data.Add(cased + "/inside.txt");
                }
            }

            return data;
        }
    }

    public static TheoryData<string> Characters => ["a<b", "a>b", "a\"b", "a|b", "a?b", "a*b", "dir/*.txt", "<", "?"];

    public static TheoryData<string> TrailingDotsAndSpaces =>
        ["a.", "a..", "a ", "a  ", "a. ", "a .", "dir./x", "dir /x", @"dir.\x", "...", " ", "x/...", "a.txt."];

    public static TheoryData<string, string> Allowed => new()
    {
        { "a.txt", "a.txt" },
        { "a/./b/../c.txt", "a/c.txt" },
        { "a//c.txt", "a/c.txt" },
        { @"dir\file.txt", "dir/file.txt" },
        { @"a/b\c/d", "a/b/c/d" },
        { "a/b/", "a/b" },
        { @"a\", "a" },
        { "./a", "a" },
        { "a/../b", "b" },
        { "a/b/../../c", "c" },
        { "a/b/c/../../d/./e", "a/d/e" },
        { ".hidden", ".hidden" },
        { ".tmp/lua_1", ".tmp/lua_1" },
        { "a.b.c", "a.b.c" },
        { " leading", " leading" },
        { "..a", "..a" },
        { "a..b", "a..b" },
        { "...x", "...x" },
        { "CONX", "CONX" },
        { "CO", "CO" },
        { "COM", "COM" },
        { "COM10", "COM10" },
        { "LPT", "LPT" },
        { "NULL", "NULL" },
        { "xCON", "xCON" },
        { "CON_", "CON_" },
        { "COM\u2074", "COM\u2074" }, // superscript four isn't a device
        { "CONIN", "CONIN" },
        { "con$", "con$" },
        { "\u00E9t\u00E9.lua", "\u00E9t\u00E9.lua" },
        { "\U0001F600", "\U0001F600" },
        { "a\u007F", "a\u007F" }, // DEL isn't a control byte the policy refuses
        { "~/x", "~/x" },
        { "$HOME", "$HOME" },
    };

    [Theory, MemberData(nameof(Escapes))]
    public void Escapes_are_refused(string path) => Refused(path);

    [Theory, MemberData(nameof(Devices))]
    public void Device_names_are_refused_on_every_platform(string path) => Refused(path);

    [Theory, MemberData(nameof(Characters))]
    public void Characters_windows_refuses_are_refused_everywhere(string path) => Refused(path);

    [Theory, MemberData(nameof(TrailingDotsAndSpaces))]
    public void Segments_ending_in_a_dot_or_space_are_refused(string path) => Refused(path);

    [Fact]
    public void Every_control_byte_is_refused()
    {
        for (var b = 0; b < 32; b++)
        {
            Assert.False(LuaPath.TryNormalize([(byte)'a', (byte)b, (byte)'b'], out _), $"byte {b}");
            Assert.False(LuaPath.TryNormalize([(byte)b], out _), $"byte {b} alone");
        }
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { (byte)'a', 0x80 })]
    [InlineData(new byte[] { 0xC3 })] // truncated two-byte sequence
    [InlineData(new byte[] { 0xC0, 0xAF })] // overlong '/'
    [InlineData(new byte[] { 0xE0, 0x80, 0xAF })] // overlong '/'
    [InlineData(new byte[] { 0xC0, 0xAE, 0xC0, 0xAE, (byte)'/', (byte)'x' })] // overlong "../x"
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })] // a UTF-16 surrogate
    [InlineData(new byte[] { 0xF4, 0x90, 0x80, 0x80 })] // above U+10FFFF
    public void Invalid_utf8_is_refused(byte[] path) => Assert.False(LuaPath.TryNormalize(path, out _));

    [Theory, MemberData(nameof(Allowed))]
    public void Harmless_paths_normalise(string path, string expected)
    {
        Assert.True(LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized), path);
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void The_refusal_is_path_not_allowed_and_13()
    {
        Assert.False(LuaPath.Refused.Succeeded);
        Assert.Equal(13, LuaPath.Refused.Code);
        Assert.Equal("path not allowed", LuaPath.Refused.Message);
    }

    [Theory]
    [InlineData("/root", "/root", true)]
    [InlineData("/root", "/root/", true)]
    [InlineData("/root/", "/root", true)]
    [InlineData("/root/", "/root/a", true)]
    [InlineData("/root", "/root/a/b", true)]
    [InlineData("/root", "/rootx", false)]
    [InlineData("/root", "/rootx/a", false)]
    [InlineData("/root/", "/rootx", false)]
    [InlineData("/root", "/roo", false)]
    [InlineData("/root", "/", false)]
    [InlineData("/root", "/other/root", false)]
    [InlineData("/root", "/Root/a", false)]
    [InlineData("/root", "/root/../etc", false)]
    [InlineData("/root", "/root/a/../../etc", false)]
    [InlineData("/root", "/root/./a", false)]
    [InlineData("/root", "/root/..a", true)]
    [InlineData("/root", "/root/a..", true)]
    [InlineData("/", "/", true)]
    [InlineData("/", "/anything", true)]
    [InlineData("", "/x", false)]
    [InlineData("/a/b", "/a", false)]
    public void IsWithin_compares_whole_names(string root, string path, bool within) =>
        Assert.Equal(within, LuaPath.IsWithin(root, path));

    [Fact]
    public void IsWithin_compares_ordinally_unless_told()
    {
        Assert.False(LuaPath.IsWithin("/root", "/ROOT/a"));
        Assert.True(LuaPath.IsWithin("/root", "/ROOT/a", StringComparison.OrdinalIgnoreCase));
        Assert.False(LuaPath.IsWithin("/root", "/ROOTx/a", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsWithin_on_this_platform_uses_its_separators()
    {
        var root = Path.Join(Path.GetTempPath(), "looah-root");
        Assert.True(LuaPath.IsWithin(root, root + Path.DirectorySeparatorChar + "a"));
        Assert.False(LuaPath.IsWithin(root, root + "x" + Path.DirectorySeparatorChar + "a"));
        // On Linux a backslash is part of a name, so "root\a" is a sibling of "root".
        Assert.Equal(OperatingSystem.IsWindows(), LuaPath.IsWithin(root, root + @"\a"));
    }

    [Fact]
    public void IsWithin_rejects_nulls()
    {
        Assert.Throws<ArgumentNullException>(() => LuaPath.IsWithin(null!, "/x"));
        Assert.Throws<ArgumentNullException>(() => LuaPath.IsWithin("/x", null!));
    }

    private static void Refused(string path)
    {
        Assert.False(LuaPath.TryNormalize(Encoding.UTF8.GetBytes(path), out var normalized), $"'{path}' became '{normalized}'");
        Assert.Null(normalized);
    }

    private static string Mixed(string name) =>
        string.Concat(name.Select((c, i) => i % 2 == 0 ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)));
}
