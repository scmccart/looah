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

/// <summary>Opens every file, as a stream whose every operation throws the given exception.</summary>
internal sealed class FailingFileSystem(Exception failure) : ILuaFileSystem
{
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream)
    {
        stream = new FailingStream(failure);
        return LuaIoResult.Success;
    }

    public LuaIoResult Remove(string path) => LuaIoResult.Success;

    public LuaIoResult Rename(string from, string to) => LuaIoResult.Success;

    public LuaIoResult CreateTemporary(out string path)
    {
        path = "t";
        return LuaIoResult.Success;
    }
}

/// <summary>A stream whose reads, writes and flushes throw the given exception.</summary>
internal sealed class FailingStream(Exception failure) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => true;

    public override long Length => 0;

    public override long Position { get => 0; set => throw failure; }

    public override void Flush() => throw failure;

    public override int Read(byte[] buffer, int offset, int count) => throw failure;

    public override long Seek(long offset, SeekOrigin origin) => 0;

    public override void SetLength(long value) => throw failure;

    public override void Write(byte[] buffer, int offset, int count) => throw failure;
}
