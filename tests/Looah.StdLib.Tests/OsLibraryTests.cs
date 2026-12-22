namespace Looah.StdLib.Tests;

/// <summary>
/// The os-library spec's scenarios that the conformance corpus can't show (add-host-libraries tasks 4.1, 4.2): a fake
/// clock that moves or doesn't, ports that answer, record or refuse, pieces opened apart, and containment.
/// </summary>
public sealed class OsLibraryTests
{
    private static readonly DateTimeOffset Y2K = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Lua With(params LuaLibrary[] libraries)
    {
        var lua = new Lua();
        lua.Engine.Open(libraries);
        return lua;
    }

    private static Lua WithClock(TestClock clock, LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.OsTime(clock));
        return lua;
    }

    [Fact]
    public void Fake_clock_gives_the_time()
    {
        var output = WithClock(new TestClock(Y2K)).Run("""print(os.time(), os.date("!%Y-%m-%d %H:%M:%S"))""");
        Assert.Equal("946684800\t2000-01-01 00:00:00\n", output);
    }

    [Fact]
    public void Time_rounds_down_to_whole_seconds()
    {
        var clock = new TestClock(Y2K.AddMilliseconds(1999));
        var lua = WithClock(clock);
        Assert.Equal("946684801\n", lua.Run("print(os.time())"));
        clock.Now = DateTimeOffset.UnixEpoch.AddMilliseconds(-500);
        Assert.Equal("-1\tWed Dec 31 23:59:59 1969\n", lua.Run("print(os.time(), os.date('!%c'))"));
    }

    [Fact]
    public void Clock_that_does_not_move()
    {
        var output = WithClock(new TestClock(Y2K)).Run("""
            local a = os.clock()
            local x = 0
            for i = 1, 100000 do x = x + i end
            print(a == os.clock(), a)
            """);
        Assert.Equal("true\t0\n", output);
    }

    [Fact]
    public void Clock_counts_from_the_piece_being_opened()
    {
        var clock = new TestClock(Y2K) { Timestamp = 5000 };
        var lua = WithClock(clock);
        clock.Timestamp += 1500;
        Assert.Equal("1.5\n", lua.Run("print(os.clock())"));
        clock.Now = Y2K.AddDays(1);
        Assert.Equal("1.5\t946771200\n", lua.Run("print(os.clock(), os.time())"));
    }

    [Fact]
    public void Each_engine_has_its_own_clock_start()
    {
        var clock = new TestClock(Y2K);
        var piece = LuaLibraries.OsTime(clock);
        var first = With(piece);
        clock.Timestamp = 2000;
        var second = With(piece);
        Assert.Equal("2\t0\n", first.Run("print(os.clock(), 0)"));
        Assert.Equal("0\n", second.Run("print(os.clock())"));
    }

    [Fact]
    public void Normalised_fields()
    {
        var output = WithClock(new TestClock(Y2K)).Run("""
            print(os.time{year = 2000, month = 13, day = 1, hour = 12} == os.time{year = 2001, month = 1, day = 1, hour = 12})
            """);
        Assert.Equal("true\n", output);
    }

    [Fact]
    public void Date_table()
    {
        var output = WithClock(new TestClock(Y2K)).Run("""
            local d = os.date("!*t", 0)
            print(d.year, d.month, d.day, d.hour, d.min, d.sec, d.wday, d.yday, d.isdst)
            """);
        Assert.Equal("1970\t1\t1\t0\t0\t0\t5\t1\tfalse\n", output);
    }

    [Fact]
    public void Time_zone_comes_from_the_clock()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var output = WithClock(new TestClock(new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.Zero), zone))
            .Run("""print(os.date("%H:%M %Z %z"), os.date("!%H:%M %Z"), os.date("*t").isdst)""");
        Assert.Equal("12:00 EDT -0400\t16:00 GMT\ttrue\n", output);
    }

    [Fact]
    public void Custom_zone_names_without_spaces_are_used_as_they_are()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test/Zone", TimeSpan.FromHours(1), "Test", "XST", "XDT", [rule]);
        var output = WithClock(new TestClock(Y2K, zone)).Run("""
            print(os.date("%Z %z", os.time{year = 2026, month = 1, day = 1}), os.date("%Z %z", os.time{year = 2026, month = 7, day = 1}))
            """);
        Assert.Equal("XST +0100\tXDT +0200\n", output);
    }

    [Theory]
    [InlineData(3, 0, "+03")]
    [InlineData(5, 30, "+0530")]
    [InlineData(-9, -30, "-0930")]
    public void Names_that_are_not_words_become_the_offset(int hours, int minutes, string expected)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test/Numeric", new TimeSpan(hours, minutes, 0), "Test", "GMT+(x) zone");
        var output = WithClock(new TestClock(Y2K, zone)).Run("print(os.date('%Z', 0))");
        Assert.Equal(expected + "\n", output);
    }

    [Fact]
    public void Zone_of_words_gives_initials_and_utc_gives_utc()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test/Words", TimeSpan.FromHours(2), "Test", "Middle Test Time");
        Assert.Equal("MTT\n", WithClock(new TestClock(Y2K, zone)).Run("print(os.date('%Z', 0))"));
        Assert.Equal("UTC\tGMT\n", WithClock(new TestClock(Y2K, TimeZoneInfo.Utc)).Run("print(os.date('%Z', 0), os.date('!%Z', 0))"));
    }

    [Fact]
    public void Repeated_hour_follows_the_last_call_per_engine()
    {
        // glibc's mktime remembers its last offset per process; looah's per engine, so engines don't disturb each other.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var clock = new TestClock(Y2K, zone);
        var piece = LuaLibraries.OsTime(clock);
        var a = With(piece);
        var b = With(piece);
        const string Ambiguous = "print(os.date('%Z', os.time{year = 2026, month = 11, day = 1, hour = 1, min = 30}))";
        b.Run("os.time{year = 2026, month = 1, day = 1}");
        Assert.Equal("EDT\n", a.Run(Ambiguous));
        Assert.Equal("EST\n", b.Run(Ambiguous));
    }

    [Fact]
    public void Far_dates_use_the_zone_s_rules_by_400_year_cycles()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var output = WithClock(new TestClock(Y2K, zone)).Run("""
            local t = os.time{year = 30000, month = 7, day = 4, hour = 12}
            print(os.date("%Y-%m-%d %H %Z", t), os.date("!%H", t))
            """);
        Assert.Equal("30000-07-04 12 EDT\t16\n", output);
    }

    [Fact]
    public void Unknown_locale()
    {
        var output = WithClock(new TestClock(Y2K)).Run("""print(os.setlocale("de_DE"), os.setlocale(""), os.setlocale(nil, "numeric"))""");
        Assert.Equal("nil\tC\tC\n", output);
    }

    [Fact]
    public void Date_results_respect_the_string_limit()
    {
        var lua = WithClock(new TestClock(Y2K), new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("true\t960\n", lua.Run("""print(pcall(function() return #os.date(("%c"):rep(40), 0) end))"""));
        Assert.Equal("false\tstring length overflow\n", lua.Run("""print(pcall(os.date, ("%c"):rep(42), 0))"""));
        Assert.Equal("true\t500\n", lua.Run("""print(pcall(function() return #os.date(("%n"):rep(500), 0) end))"""));
        Assert.Equal("false\tstring length overflow\n", lua.Run("""print(pcall(os.date, ("%c"):rep(41) .. ("x"):rep(17), 0))"""));
    }

    [Fact]
    public void Any_format_and_time_fails_only_as_lua_errors()
    {
        var lua = WithClock(new TestClock(Y2K, TimeZoneInfo.FindSystemTimeZoneById("America/New_York")));
        var output = lua.Run("""
            local n = 0
            math.randomseed(7)
            for _ = 1, 2000 do
              local f = {}
              for i = 1, math.random(0, 12) do f[i] = string.char(math.random(0, 255)) end
              local s = (math.random() - 0.5) * 2 ^ math.random(0, 70)
              local ok, r = pcall(os.date, table.concat(f), s)
              if ok then n = n + 1 end
              os.time{year = math.random(-2^31, 2^31), month = math.random(-2^31, 2^31), day = math.random(-2^31, 2^31),
                hour = math.random(-2^31, 2^31), isdst = math.random() < 0.5}
            end
            print(n)
            """);
        Assert.Equal("2000\n", output);
    }

    [Fact]
    public void Allow_list()
    {
        var output = With(LuaLibraries.OsEnvironment(new AllowList())).Run("""print(os.getenv("PATH"), os.getenv("GAME_LANG"))""");
        Assert.Equal("nil\tfr\n", output);
    }

    [Fact]
    public void Getenv_passes_the_name_as_a_c_string()
    {
        var environment = new AllowList();
        With(LuaLibraries.OsEnvironment(environment)).Run("""os.getenv("GAME_LANG\0junk") os.getenv(12)""");
        Assert.Equal(["GAME_LANG", "12"], environment.Asked);
    }

    [Fact]
    public void A_port_s_exception_is_a_lua_error()
    {
        var output = With(LuaLibraries.OsEnvironment(new Throwing())).Run("print((pcall(os.getenv, 'x')))");
        Assert.Equal("false\n", output);
    }

    [Fact]
    public void Host_keeps_running_after_exit()
    {
        var process = new RecordingProcess();
        var lua = With(LuaLibraries.OsProcess(process));
        var e = Assert.Throws<LuaExitException>(() => lua.Run("print(pcall(os.exit, 3)) print('after')"));
        Assert.Equal(3, e.Code);
        Assert.Equal([3], process.Exits);
        Assert.Equal("", lua.Output);

        // The engine stays usable, and the default code is EXIT_SUCCESS.
        Assert.Equal(0, Assert.Throws<LuaExitException>(() => lua.Run("os.exit()")).Code);
        Assert.Equal(-1, Assert.Throws<LuaExitException>(() => lua.Run("os.exit(2^32 - 1)")).Code);
        Assert.Equal("ok\n", lua.Run("print('ok')"));
    }

    [Fact]
    public void Exit_passes_coroutines_and_xpcall()
    {
        var lua = With(LuaLibraries.OsProcess(new RecordingProcess()));
        var e = Assert.Throws<LuaExitException>(() => lua.Run("""
            coroutine.wrap(function() xpcall(function() os.exit(7) end, function() print("handler") end) end)()
            """));
        Assert.Equal(7, e.Code);
        Assert.Equal("", lua.Output);
    }

    [Fact]
    public void Execute_returns_a_wait_status()
    {
        var process = new RecordingProcess { Answer = 3 };
        var lua = With(LuaLibraries.OsProcess(process));
        Assert.Equal("768\t3\n", lua.Run("print(os.execute('exit 3'), os.execute())"));
        Assert.Equal(["exit 3", null], process.Commands);
        process.Answer = -1;
        Assert.Equal("-1\n", lua.Run("print(os.execute('x'))"));
        process.Answer = 0;
        Assert.Equal("0\n", lua.Run("print(os.execute('x\\0y'))"));
        Assert.Equal("x", process.Commands[^1]);
        process.Answer = 257;
        Assert.Equal("256\n", lua.Run("print(os.execute('x'))"));
    }

    [Fact]
    public void Clock_only()
    {
        var output = With(LuaLibraries.OsTime(new TestClock(Y2K))).Run("""
            print(type(os.time), os.remove, os.rename, os.tmpname, os.getenv, os.execute, os.exit)
            """);
        Assert.Equal("function\tnil\tnil\tnil\tnil\tnil\tnil\n", output);
    }

    [Fact]
    public void Everything_but_the_process()
    {
        var files = new LuaMemoryFileSystem();
        var output = With(
            LuaLibraries.Io(files),
            LuaLibraries.OsTime(new TestClock(Y2K)),
            LuaLibraries.OsFiles(files),
            LuaLibraries.OsEnvironment(new AllowList())).Run("""
            print(type(os.time), type(os.remove), type(os.getenv), os.execute, os.exit)
            """);
        Assert.Equal("function\tfunction\tfunction\tnil\tnil\n", output);
    }

    [Fact]
    public void Pieces_share_one_table_in_any_order()
    {
        var output = With(LuaLibraries.OsProcess(new RecordingProcess()), LuaLibraries.OsEnvironment(new AllowList())).Run("""
            print(type(os.exit), type(os.getenv), os.time)
            """);
        Assert.Equal("function\tfunction\tnil\n", output);
    }

    [Fact]
    public void Null_ports_throw()
    {
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsTime(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsFiles(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsEnvironment(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsProcess(null!));
    }

    [Fact]
    public void Paths_pass_the_policy_first()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile("a.txt", "alpha"u8);
        var lua = With(LuaLibraries.OsFiles(files));
        var output = lua.Run("""
            print(os.remove("/etc/passwd"))
            print(os.remove("../a.txt"))
            print(os.remove("C:/x"))
            print(os.rename("a.txt", "../b.txt"))
            print(os.rename("CON", "b.txt"))
            print(os.remove("a\0b"))
            """);
        Assert.Equal(
            "nil\t/etc/passwd: path not allowed\t13\n" +
            "nil\t../a.txt: path not allowed\t13\n" +
            "nil\tC:/x: path not allowed\t13\n" +
            "nil\ta.txt: path not allowed\t13\n" +
            "nil\tCON: path not allowed\t13\n" +
            "nil\ta: path not allowed\t13\n", output);
        Assert.Equal("alpha"u8.ToArray(), files.GetFile("a.txt"));
    }

    [Fact]
    public void Rename_and_remove_reach_the_port_with_normalised_paths()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile("dir/a.txt", "alpha"u8);
        files.AddFile("b.txt", "beta"u8);
        var lua = With(LuaLibraries.OsFiles(files));
        Assert.Equal("true\n", lua.Run("""print(os.rename("dir/./x/../a.txt", "b.txt"))"""));
        Assert.Null(files.GetFile("dir/a.txt"));
        Assert.Equal("alpha"u8.ToArray(), files.GetFile("b.txt"));
        Assert.Equal("true\tnil\tdir\\a.txt: No such file or directory\t2\n", lua.Run("""print(os.remove("b.txt"), os.remove("dir\\a.txt"))"""));
        Assert.Equal("true\n", lua.Run("""print(os.remove("dir"))"""));
    }

    [Fact]
    public void Tmpname_is_the_port_s_relative_path()
    {
        var files = new LuaMemoryFileSystem();
        var lua = With(LuaLibraries.OsFiles(files));
        Assert.Equal(".tmp/lua_1\t.tmp/lua_2\n", lua.Run("print(os.tmpname(), os.tmpname())"));
        Assert.Empty(Assert.IsType<byte[]>(files.GetFile(".tmp/lua_1")));

        var refusing = With(LuaLibraries.OsFiles(LuaFileSystems.ReadOnly(files)));
        Assert.Equal("false\ttest:1: unable to generate a unique filename\n", refusing.Run("print(pcall(function() return os.tmpname() end))"));
    }

    private sealed class TestClock(DateTimeOffset now, TimeZoneInfo? zone = null) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public long Timestamp { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;

        public override long GetTimestamp() => Timestamp;

        public override long TimestampFrequency => 1000;

        public override TimeZoneInfo LocalTimeZone => zone ?? TimeZoneInfo.Utc;
    }

    private sealed class AllowList : ILuaEnvironment
    {
        public List<string> Asked { get; } = [];

        public string? Get(string name)
        {
            Asked.Add(name);
            return name == "GAME_LANG" ? "fr" : null;
        }
    }

    private sealed class Throwing : ILuaEnvironment
    {
        public string? Get(string name) => throw new InvalidOperationException("port failure");
    }

    private sealed class RecordingProcess : ILuaProcess
    {
        public int Answer { get; set; }

        public List<string?> Commands { get; } = [];

        public List<int> Exits { get; } = [];

        public int Execute(string? command)
        {
            Commands.Add(command);
            return Answer;
        }

        public void Exit(int code) => Exits.Add(code);
    }
}
