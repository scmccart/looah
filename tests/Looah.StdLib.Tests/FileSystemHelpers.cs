using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>Stream helpers the file-system tests share, over any <see cref="ILuaFileSystem"/>.</summary>
internal static class FileSystemHelpers
{
    public static Stream Opened(ILuaFileSystem files, string path, LuaFileMode mode)
    {
        var result = files.Open(path, mode, out var stream);
        Assert.True(result.Succeeded, result.Message);
        return stream!;
    }

    public static string ReadAll(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static string Read(ILuaFileSystem files, string path)
    {
        using var stream = Opened(files, path, LuaFileMode.Read);
        return ReadAll(stream);
    }

    public static void Write(Stream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));

    public static void Write(ILuaFileSystem files, string path, string text)
    {
        using var stream = Opened(files, path, LuaFileMode.Write);
        Write(stream, text);
    }
}
