namespace Looah.StdLib.Tests;

/// <summary>
/// What the libraries leave behind when the memory budget refuses them halfway (engine R4): nothing lost, nothing open,
/// and no text or list a script sized that wasn't charged.
/// </summary>
public sealed class RefusalTests
{
    // 2^16 keys below zero fill a node array exactly, so one key more needs 5 MB. With about 4 MB left, the lists the
    // functions make fit and that doesn't.
    private const string FullTable = """
        local t = {}
        for i = 1, 65536 do t[-i] = i end
        hold = {} for i = 1, 10 do hold[i] = ('x'):rep(1e6) end
        local function check(shift)
          local n = 0
          for k, v in pairs(t) do
            n = n + 1
            if t[-v - shift] ~= v then return 'wrong at ' .. k end
          end
          return n
        end
        """;

    [Fact]
    public void Insert_below_zero_loses_nothing_when_refused()
    {
        Assert.Equal("false\tnot enough memory\t65536\nnil\n65536\ttrue\n", MemoryAttacks.Lua().Run($$"""
            {{FullTable}}
            local ok, e = pcall(table.insert, t, -65536, 'new')
            print(ok, e, check(0))
            print(t[0])
            hold = nil
            table.insert(t, -65536, 'new')
            local first = t[-65536]
            t[-65536] = nil
            print(check(-1), first == 'new')
            """));
    }

    [Fact]
    public void Insert_at_zero_shifts_nothing_when_refused()
    {
        Assert.Equal("false\tnot enough memory\t1\t100\t100\nnew\tnil\t1\t101\n", MemoryAttacks.Lua().Run($$"""
            {{FullTable}}
            local t = require 'table.new'(128, 65536)
            for i = 1, 100 do t[i] = i end
            for i = 1, 65536 do t[-i] = i end
            local ok, e = pcall(table.insert, t, 0, 'new')
            print(ok, e, t[1], t[100], #t)
            hold = nil
            table.insert(t, 0, 'new')
            print(t[0], t[1], t[2], #t)
            """));
    }

    [Fact]
    public void Remove_shifts_nothing_when_refused()
    {
        // Key 3 is a hole below the border 7. The shift gives it a value, for which the full node array has no place.
        Assert.Equal("false\tnot enough memory\n1 2 nil 4 5 6 7 nil\n1\n2 nil 4 5 6 7 nil nil\n", MemoryAttacks.Lua().Run($$"""
            {{FullTable}}
            local t = require 'table.new'(0, 65536)
            for _, i in ipairs { 1, 2, 4, 5, 6, 7 } do t[i] = i end
            for i = 1, 65530 do t[-i] = i end
            local function show()
              local s = {}
              for i = 1, 8 do s[i] = tostring(t[i]) end
              print(table.concat(s, ' '))
            end
            print(pcall(table.remove, t, 1))
            show()
            hold = nil
            print(table.remove(t, 1))
            show()
            """));
    }

    [Fact]
    public void A_sparse_move_loses_nothing_when_refused()
    {
        // From below the entries, so that the plain loop gives up before it finds one.
        Assert.Equal("false\tnot enough memory\t65536\n65536\n", MemoryAttacks.Lua().Run($$"""
            {{FullTable}}
            local ok, e = pcall(table.move, t, -70000, -1, -70001)
            print(ok, e, check(0))
            hold = nil
            table.move(t, -70000, -1, -70001)
            t[-1] = nil
            print(check(1))
            """));
    }

    // Holes among the keys that shift, and values that need new keys: the results are those of moving one key at a time.
    [Fact]
    public void Insert_shifts_tables_with_holes_as_one_key_at_a_time_does()
    {
        Assert.Equal("true\n", new Lua().Run("""
            local function plain(t, pos, value)
              local last = #t + 1
              if pos > last then last = pos end
              for i = last, pos + 1, -1 do t[i] = t[i - 1] end
              t[pos] = value
            end
            local seed = 1
            local function random(n) seed = (seed * 1103515245 + 12345) % 2147483648 return math.floor(seed / 65536) % n end
            local function make(mode, bits)
              local t = setmetatable({}, { __mode = mode })
              for i = -4, 12 do if bits % 2 == 1 then t[i] = i * 10 end bits = math.floor(bits / 2) end
              t.x = 'x'
              return t
            end
            for round = 1, 3000 do
              local bits, pos = random(32768) * 4 + random(4), random(20) - 6
              for _, mode in ipairs { '', 'v' } do
                local a, b = make(mode, bits), make(mode, bits)
                table.insert(a, pos, 'new')
                plain(b, pos, 'new')
                for i = -10, 25 do if a[i] ~= b[i] then return print(bits, pos, mode, i, a[i], b[i]) end end
              end
            end
            print(true)
            """));
    }

    [Fact]
    public void Repeated_writes_of_a_move_are_charged()
    {
        // Every position from 2^31 on reads the one entry at the smallest key. The list of a million writes would take
        // 50 MB as it doubles.
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 8 << 20 });
        var f = lua.Compile("local t = { [-2^31] = 'x' } print(pcall(table.move, t, 2^31, 2^31 + 1e6, 1, {}))");
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(f);
        Assert.Equal("false\tnot enough memory\n", lua.Output);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20 << 20);
    }

    [Fact]
    public void Lines_closes_its_file_when_the_iterator_is_refused()
    {
        var files = new CountingFiles();
        files.Inner.AddFile("a", [1]);
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 4 << 20 });
        lua.Engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxOpenFiles = 1_000_000 }));
        lua.Run("""
            local formats = {}
            for i = 1, 5000 do formats[i] = 1 end
            kept = 0
            local lines, hold = io.lines, {}
            for i = 1, 200 do hold[i] = false end
            for i = 1, 200 do
              local ok, f = pcall(lines, 'a', unpack(formats))
              if ok then kept = kept + 1 hold[kept] = f end
            end
            """);
        var kept = (int)lua.Engine.Globals[lua.Engine.CreateString("kept")].AsNumber();
        Assert.InRange(kept, 1, files.Opened - 1);   // or no iterator was refused once its file was open
        Assert.Equal(kept, files.Open);
    }

    // Each builds a message several times the size of the name in it.
    [Theory]
    [InlineData("an option", "return pcall(collectgarbage, s)")]
    [InlineData("a path", "return pcall(io.lines, s)")]
    [InlineData("a chunk name", "return pcall(load, '\\27', '=' .. s, 'b')")]
    public void Text_a_script_chose_is_charged_before_a_message_repeats_it(string what, string source)
    {
        Assert.NotEmpty(what);
        var lua = MemoryAttacks.Lua();
        var f = lua.Compile("local s = ('x'):rep(3e6) hold = ('y'):rep(5e6) return function() " + source + " end");
        var call = lua.Engine.Call(f);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var results = new LuaValue[2];
        lua.Engine.Call(call, [], results);
        Assert.False(results[0].AsBoolean());
        Assert.Equal(MemoryAttacks.Refused, results[1].ToString());
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 14 << 20);
    }

    [Fact]
    public void Debug_traceback_cuts_long_names()
    {
        var lua = MemoryAttacks.Lua();
        Assert.Equal("true\ttrue\n", lua.Run("""
            local n = ('x'):rep(1e5)
            local text = assert(loadstring('function ' .. n .. '() local t = debug.traceback() return t end local t = ' .. n .. '() return t', '=c'))()
            print(#text < 1000, text:find("in function '" .. ('x'):rep(256) .. "...'", 1, true) ~= nil)
            """));
    }

    private sealed class CountingFiles : ILuaFileSystem
    {
        public LuaMemoryFileSystem Inner { get; } = new();

        public int Opened { get; private set; }

        public int Open { get; private set; }

        LuaIoResult ILuaFileSystem.Open(string path, LuaFileMode mode, out Stream? stream)
        {
            var result = Inner.Open(path, mode, out stream);
            if (stream is not null)
            {
                Opened++;
                Open++;
                stream = new CountingStream(this);
            }

            return result;
        }

        public LuaIoResult Remove(string path) => Inner.Remove(path);

        public LuaIoResult Rename(string from, string to) => Inner.Rename(from, to);

        public LuaIoResult CreateTemporary(out string path) => Inner.CreateTemporary(out path);

        private sealed class CountingStream(CountingFiles files) : MemoryStream([1])
        {
            private bool _disposed;

            protected override void Dispose(bool disposing)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    files.Open--;
                }

                base.Dispose(disposing);
            }
        }
    }
}
