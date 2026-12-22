using System.ComponentModel;
using System.Diagnostics;

namespace Looah;

/// <summary>
/// The real process, for <c>os.execute</c> and <c>os.exit</c> (add-host-libraries D3, D7, host-ports R5): commands run
/// through the platform's shell, <c>/bin/sh -c</c> or <c>cmd.exe /c</c>, as C's <c>system</c> runs them, and
/// <see cref="Exit"/> ends the process. It decides nothing: any command runs, with the host's rights and its standard
/// streams. A host that wants an allow-list, or a script's exit to end only the script, wraps it.
/// </summary>
public sealed class SystemProcess : ILuaProcess
{
    /// <inheritdoc/>
    public int Execute(string? command)
    {
        var shell = Shell();
        if (command is null)
        {
            return File.Exists(shell) ? 1 : 0;
        }

        var start = new ProcessStartInfo(shell) { UseShellExecute = false };
        if (OperatingSystem.IsWindows())
        {
            start.Arguments = "/c " + command; // as the C runtime's system passes it: cmd parses it, not argv rules
        }
        else
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
        }

        try
        {
            using var process = Process.Start(start)!;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return -1; // the shell couldn't be started, as system's -1
        }
    }

    /// <inheritdoc/>
    public void Exit(int code) => Environment.Exit(code);

    private static string Shell() => OperatingSystem.IsWindows()
        ? Environment.GetEnvironmentVariable("ComSpec") ?? Path.Join(Environment.SystemDirectory, "cmd.exe")
        : "/bin/sh";
}
