using System.Diagnostics;

namespace IslandX.Linux.Services;

/// <summary>Runs one of the system's own commands and reads what it prints, in English whatever the desktop speaks.</summary>
static class Command
{
    /// <summary>What it printed, and its complaint when it failed (null when it worked).</summary>
    public readonly record struct Result(string Output, string? Error);

    public static async Task<Result> RunAsync(string program, params string[] args)
    {
        try
        {
            using var p = Process.Start(Info(program, args))!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            return new(await output, p.ExitCode == 0 ? null : (await error).Trim() is { Length: > 0 } why ? why : $"{program} failed");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new("", $"{program} isn't installed");
        }
    }

    public static ProcessStartInfo Info(string program, params string[] args)
    {
        var info = new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["LC_ALL"] = "C.UTF-8"; // Plain C would print "?" for a name in another script.
        return info;
    }

    /// <summary>Opens a file, folder or page in the app the user has for it.</summary>
    public static void OpenDefault(string target) => Open(Os.Opener, target);

    /// <summary>Starts a program and doesn't wait for it.</summary>
    public static void Open(string program, params string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(program, args));
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Console.Error.WriteLine($"IslandX: {program} didn't start ({e.Message}).");
        }
    }
}
