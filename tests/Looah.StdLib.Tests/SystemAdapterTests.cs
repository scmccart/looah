namespace Looah.StdLib.Tests;

/// <summary>
/// The environment and process adapters (add-host-libraries D3): one-line translations to the system. Each test sets
/// a variable with a name of its own and restores it, so tests running together can't see each other's (testing R7).
/// </summary>
public sealed class SystemAdapterTests
{
    [Fact]
    public void The_environment_reads_the_process_variables()
    {
        var name = "LOOAH_TEST_" + Guid.NewGuid().ToString("N");
        var environment = new LuaSystemEnvironment();
        Assert.Null(environment.Get(name));
        Environment.SetEnvironmentVariable(name, "a value");
        try
        {
            Assert.Equal("a value", environment.Get(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        Assert.Null(environment.Get(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a=b")]
    [InlineData("a\0b")]
    public void Odd_names_are_simply_unset(string name) => Assert.Null(new LuaSystemEnvironment().Get(name));

    [Fact]
    public void There_is_a_shell() => Assert.NotEqual(0, new LuaSystemProcess().Execute(null));

    [Fact]
    public void Execute_runs_echo_through_the_shell() =>
        Assert.Equal(
            0, new LuaSystemProcess().Execute(OperatingSystem.IsWindows() ? "echo looah > NUL" : "echo looah > /dev/null"));

    [Fact]
    public void Execute_returns_the_exit_code()
    {
        var process = new LuaSystemProcess();
        Assert.Equal(3, process.Execute("exit 3"));
        Assert.Equal(0, process.Execute(OperatingSystem.IsWindows() ? "exit 0" : "true"));
    }

    [Fact]
    public void A_command_sees_the_variables_the_host_set()
    {
        var name = "LOOAH_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, "seen");
        try
        {
            var process = new LuaSystemProcess();
            var check = OperatingSystem.IsWindows()
                ? $"if \"%{name}%\"==\"seen\" (exit 0) else (exit 1)"
                : $"echo \"${name}\" | grep -qx seen";
            Assert.Equal(0, process.Execute(check));
            var wrong = OperatingSystem.IsWindows()
                ? $"if \"%{name}%\"==\"other\" (exit 0) else (exit 1)"
                : $"test \"${name}\" = other";
            Assert.Equal(1, process.Execute(wrong));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void The_command_is_passed_to_the_shell_whole()
    {
        // Quotes, pipes and separators are the shell's to parse, as C's system leaves them.
        var command = OperatingSystem.IsWindows() ? "echo a b | findstr /c:\"a b\" > NUL && exit 4" : "echo 'a  b' | grep -q 'a  b' && exit 4";
        Assert.Equal(4, new LuaSystemProcess().Execute(command));
    }
}
