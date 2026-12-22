namespace Looah;

/// <summary>The file methods: the handles' metatable, which is its own <c>__index</c> as in 5.1.</summary>
internal sealed partial class IoLibrary
{
    private static void InstallMethods(LuaEngine engine, IoState state)
    {
        var meta = state.Metatable;
        void Set(string name, LuaHostFunction body) => meta[engine.CreateString(name)] = engine.CreateFunction(name, body);
        Set("close", (ref LuaCallContext c) => Close(ref c, state));
        Set("flush", (ref LuaCallContext c) => Flush(ref c, state, CheckOpenFile(ref c, state, 0)));
        Set("lines", (ref LuaCallContext c) =>
        {
            CheckOpenFile(ref c, state, 0);
            return c.Return(LineIterator(state, c[0].AsUserdata(), close: false));
        });
        Set("read", (ref LuaCallContext c) => Read(ref c, state, CheckOpenFile(ref c, state, 0), 1));
        Set("seek", (ref LuaCallContext c) => Seek(ref c, state));
        Set("setvbuf", (ref LuaCallContext c) => SetBuffering(ref c, state));
        Set("write", (ref LuaCallContext c) => Write(ref c, state, CheckOpenFile(ref c, state, 0), 1));
        Set("__gc", (ref LuaCallContext c) =>
        {
            // Nothing runs __gc yet (D-031); called by hand, it closes the file as 5.1's does, and returns nothing.
            var file = CheckFile(ref c, state, 0);
            if (!file.Closed && !file.IsStandard)
            {
                try
                {
                    state.Close(file);
                }
                catch (IOException)
                {
                    // As 5.1's io_gc, which ignores fclose's result.
                }
            }

            return 0;
        });
        Set("__tostring", (ref LuaCallContext c) => ToText(ref c, state));
        meta[engine.CreateString("__index")] = meta;
    }

    // "file (closed)", or "file (0x0000002a)" with the id tostring would give the userdata (5.1 prints %p).
    private static int ToText(ref LuaCallContext c, IoState state)
    {
        var file = CheckFile(ref c, state, 0);
        if (file.Closed)
        {
            return c.Return(state.ClosedText);
        }

        var id = c.Engine.ToText(c[0]).AsSpan();
        id = id[(id.IndexOf((byte)' ') + 1)..]; // after "userdata: "
        Span<byte> text = stackalloc byte[64];
        "file ("u8.CopyTo(text);
        var length = 6 + Math.Min(id.Length, text.Length - 7);
        id[..(length - 6)].CopyTo(text[6..]);
        text[length++] = (byte)')';
        return c.Return(c.Engine.CreateString(text[..length]));
    }

    private static int Flush(ref LuaCallContext c, IoState state, IoFile file)
    {
        _ = state;
        try
        {
            file.Flush();
        }
        catch (IOException e)
        {
            return Fail(ref c, IoState.FromException(e));
        }

        return c.Return(true);
    }

    // 5.1's g_write: numbers as %.14g, strings as they are; true, or nil, message and code. After a failure the rest
    // aren't written, but are still checked.
    private static int Write(ref LuaCallContext c, IoState state, IoFile file, int first)
    {
        Span<byte> number = stackalloc byte[LuaEngine.MaxNumberLength];
        var failure = LuaIoResult.Success;
        for (var i = first; i < c.ArgumentCount; i++)
        {
            var value = c[i];
            ReadOnlySpan<byte> bytes = value.IsNumber
                ? number[..LuaEngine.FormatNumber(value.AsNumber(), number)]
                : c.CheckString(i).AsSpan();
            if (failure.Succeeded)
            {
                failure = WriteBytes(state, file, bytes);
            }
        }

        return failure.Succeeded ? c.Return(true) : Fail(ref c, failure);
    }

    // One value. Writes to the file system count against the quota, and so does the hole a write past the end makes;
    // a write that would pass it fails whole, so no more bytes reach the file system.
    private static LuaIoResult WriteBytes(IoState state, IoFile file, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return LuaIoResult.Success; // fwrite of nothing succeeds on any file
        }

        if (!file.Writable)
        {
            return LuaIoResult.Failure(LuaIoResult.BadFile);
        }

        if (file.IsStandard)
        {
            file.Write(bytes);
            return LuaIoResult.Success;
        }

        try
        {
            var at = file.PrepareWrite();
            if (state.Options.MaxBytesWritten is { } quota && bytes.Length > 0)
            {
                // Compared without adding first: a seek near 2^63 would overflow the sum and slip under the quota.
                var hole = at >= 0 ? Math.Max(0L, at - file.Length) : 0L;
                var left = quota - state.Written;
                if (bytes.Length > left || hole > left - bytes.Length)
                {
                    return LuaIoResult.Failure(LuaIoResult.NoSpace);
                }

                state.Written += bytes.Length + hole;
            }

            file.Write(bytes);
        }
        catch (IOException e)
        {
            return IoState.FromException(e);
        }

        return LuaIoResult.Success;
    }

    // file:seek([whence [, offset]]): the new position from the start, or nil, message and code.
    private static int Seek(ref LuaCallContext c, IoState state)
    {
        var file = CheckOpenFile(ref c, state, 0);
        var whence = Option(ref c, 1, "cur", "set", "cur", "end");
        var offset = c[2].IsNil ? 0 : c.CheckInteger(2);
        if (!file.CanSeek)
        {
            return Fail(ref c, LuaIoResult.Failure(LuaIoResult.IllegalSeek));
        }

        try
        {
            var origin = whence switch
            {
                0 => 0,
                1 => file.Position,
                _ => file.Length,
            };
            long target;
            try
            {
                target = checked(origin + offset);
            }
            catch (OverflowException)
            {
                target = -1;
            }

            if (target < 0)
            {
                return Fail(ref c, LuaIoResult.Failure(LuaIoResult.InvalidArgument));
            }

            file.Seek(target);
            return c.Return(target);
        }
        catch (IOException e)
        {
            return Fail(ref c, IoState.FromException(e));
        }
    }

    // file:setvbuf(mode [, size]): accepted; buffering is the stream's (D4).
    private static int SetBuffering(ref LuaCallContext c, IoState state)
    {
        CheckOpenFile(ref c, state, 0);
        Option(ref c, 1, null, "no", "full", "line");
        if (!c[2].IsNil)
        {
            c.CheckInteger(2);
        }

        return c.Return(true);
    }

    // luaL_checkoption: the index of the argument among the names, or "invalid option 'x'".
    private static int Option(ref LuaCallContext c, int index, string? @default, string first, string second, string third)
    {
        var text = @default is not null && c[index].IsNil ? @default : c.CheckString(index).ToString();
        return text == first ? 0
            : text == second ? 1
            : text == third ? 2
            : Invalid(ref c, index, text);

        static int Invalid(ref LuaCallContext c, int index, string text)
        {
            c.ArgumentError(index, $"invalid option '{text}'");
            return -1;
        }
    }

    // The function file:lines and io.lines return: a line per call, then nothing; a file io.lines opened by name is
    // closed at its end.
    private static LuaFunction LineIterator(IoState state, LuaUserdata handle, bool close)
    {
        var file = (IoFile)handle.Value;
        return state.Engine.CreateFunction("lines", (ref LuaCallContext c) =>
        {
            if (file.Closed)
            {
                c.Error("file is already closed");
            }

            if (!file.Readable)
            {
                c.Error(LuaIoResult.Describe(LuaIoResult.BadFile));
            }

            LuaString? line;
            try
            {
                line = ReadLine(state, file);
            }
            catch (IOException e)
            {
                c.Error(IoState.FromException(e).Message!);
                return 0;
            }

            if (line is not null)
            {
                return c.Return(line);
            }

            if (close && !file.IsStandard)
            {
                try
                {
                    state.Close(file);
                }
                catch (IOException)
                {
                    // 5.1's aux_close result is dropped here too.
                }
            }

            return 0;
        });
    }
}
