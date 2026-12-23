namespace Looah;

/// <summary>The file methods: the handles' metatable, which is its own <c>__index</c> as in 5.1.</summary>
internal sealed partial class IoLibrary
{
    private static void InstallMethods(LuaEngine engine, IoState state)
    {
        var meta = state.Metatable;
        void Set(string name, LuaHostFunction body) => meta[engine.CreateString(name)] = engine.CreateFunction(name, body);
        Set("close", (ref LuaCallContext c) => Close(ref c, state));
        Set("flush", (ref LuaCallContext c) => Flush(ref c, CheckOpenFile(ref c, state, 0)));
        Set("lines", (ref LuaCallContext c) =>
        {
            CheckOpenFile(ref c, state, 0);
            return c.Return(LineIterator(state, c[0].AsUserdata(), close: false, c.Arguments[1..]));
        });
        Set("read", (ref LuaCallContext c) => Read(ref c, state, CheckOpenFile(ref c, state, 0), 1));
        Set("seek", (ref LuaCallContext c) => Seek(ref c, state));
        Set("setvbuf", (ref LuaCallContext c) => SetBuffering(ref c, state));
        Set("write", (ref LuaCallContext c) => Write(ref c, state, CheckOpenFile(ref c, state, 0), 1));
        Set("__gc", (ref LuaCallContext c) =>
        {
            // Nothing runs __gc yet (D-031); called by hand, it closes the file as 5.1's does, and returns nothing.
            state.CloseQuietly(CheckFile(ref c, state, 0));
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

    private static int Flush(ref LuaCallContext c, IoFile file)
    {
        try
        {
            file.Flush();
        }
        catch (Exception e) when (IoState.IsStreamFailure(e))
        {
            return Fail(ref c, IoState.StreamFailure(e));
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
            if (state.Options.MaxBytesWritten is { } quota)
            {
                // Compared without adding first: a seek near 2^63 would overflow the sum and slip under the quota. An
                // append writes at the end, so it leaves no hole, and the length (an fstat) isn't needed.
                var hole = at >= 0 && !file.Append ? Math.Max(0L, at - file.Length) : 0L;
                var left = quota - state.Written;
                if (bytes.Length > left || hole > left - bytes.Length)
                {
                    return LuaIoResult.Failure(LuaIoResult.NoSpace);
                }

                state.Written += bytes.Length + hole;
            }

            file.Write(bytes);
        }
        catch (Exception e) when (IoState.IsStreamFailure(e))
        {
            return IoState.StreamFailure(e);
        }

        return LuaIoResult.Success;
    }

    // file:seek([whence [, offset]]): the new position from the start, or nil, message and code.
    private static int Seek(ref LuaCallContext c, IoState state)
    {
        var file = CheckOpenFile(ref c, state, 0);
        var whence = CText.CheckOption(ref c, 1, "cur", "set", "cur", "end");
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
            // origin is never negative, so the target is before the start or past 2^63 exactly when these hold.
            if (offset < -origin || offset > long.MaxValue - origin)
            {
                return Fail(ref c, LuaIoResult.Failure(LuaIoResult.InvalidArgument));
            }

            var target = origin + offset;
            file.Seek(target);
            return c.Return(target);
        }
        catch (Exception e) when (IoState.IsStreamFailure(e))
        {
            return Fail(ref c, IoState.StreamFailure(e));
        }
    }

    // file:setvbuf(mode [, size]): the size is accepted and ignored, as glibc does when it isn't given the buffer too.
    private static int SetBuffering(ref LuaCallContext c, IoState state)
    {
        var file = CheckOpenFile(ref c, state, 0);
        var mode = CText.CheckOption(ref c, 1, null, "no", "full", "line");
        if (!c[2].IsNil)
        {
            c.CheckInteger(2);
        }

        try
        {
            file.SetBuffering(mode switch { 0 => IoBuffering.None, 1 => IoBuffering.Full, _ => IoBuffering.Line });
        }
        catch (Exception e) when (IoState.IsStreamFailure(e))
        {
            return Fail(ref c, IoState.StreamFailure(e));
        }

        return c.Return(true);
    }

    // The function file:lines and io.lines return. As in LuaJIT 2.1 (add-luajit-extensions D4) it reads as read does
    // with the formats given (a line without them), so at the end it returns nil, and a bad format is an error when it
    // is called, numbered from 1. A file io.lines opened by name is closed at its end instead, and nothing returned.
    private static LuaFunction LineIterator(IoState state, LuaUserdata handle, bool close, ReadOnlySpan<LuaValue> formats)
    {
        state.Engine.ChargeMemory(LineReader.Size(formats.Length));
#pragma warning disable RS0030 // charged on the line above, with the reader (engine R4)
        return state.Engine.CreateFunction("lines", new LineReader(state, handle, close, formats.ToArray()).Next);
#pragma warning restore RS0030
    }

    // A class, not a lambda's closure, so that a measurement of the engine's memory finds the formats and the handle.
    private sealed class LineReader(IoState state, LuaUserdata handle, bool close, LuaValue[] formats) : ILuaMemoryHolder
    {
        // The formats, and this object beyond what a host function's state is taken to be.
        public static long Size(int formats) => 16 + 24 + (16L * formats);

        public void MeasureMemory(LuaMemoryMeter meter)
        {
            meter.AddBytes(Size(formats.Length));
            meter.Add(handle);
            foreach (var format in formats)
            {
                meter.Add(format);
            }
        }

        public int Next(ref LuaCallContext c)
        {
            var file = (IoFile)handle.Value;
            if (file.Closed)
            {
                c.Error("file is already closed");
            }

            if (!file.Readable)
            {
                c.Error(LuaIoResult.Describe(LuaIoResult.BadFile));
            }

            var count = Read(ref c, state, file, formats, number: 0, raise: true);
            if (close && c.Pushed(count)[0].IsNil)
            {
                state.CloseQuietly(file); // 5.1's aux_close result is dropped here too
                return 0;
            }

            return count;
        }
    }
}
