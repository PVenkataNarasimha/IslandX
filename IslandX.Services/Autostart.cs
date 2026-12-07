using Microsoft.Win32;
using Windows.ApplicationModel;

namespace IslandX.Services;

/// <summary>
/// "Start with Windows". Installed (MSIX): the package's StartupTask, which
/// Windows lists in Task Manager and Settings > Apps > Startup. From a plain
/// folder: the current user's Run key (no administrator rights). The C++
/// version used the same value name, so enabling it here replaces that entry.
/// </summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "IslandX";
    const string TaskId = "IslandXStartup"; // Must match the StartupTask in packaging/AppxManifest.xml.

    static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>True only when the entry starts this copy of IslandX.</summary>
    public static bool IsEnabled()
    {
        if (AppPackage.IsPackaged)
        {
            return Task().State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns a message when Windows keeps the startup task off (the user
    /// turned it off in Task Manager or Settings, or a policy did): only they
    /// can turn it back on there.
    /// </summary>
    public static string? SetEnabled(bool enable)
    {
        if (AppPackage.IsPackaged)
        {
            var task = Task();
            if (!enable)
            {
                task.Disable();
                return null;
            }
            var state = task.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
            return state switch
            {
                StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => null,
                StartupTaskState.DisabledByPolicy => "A policy keeps IslandX from starting with Windows.",
                _ => "Windows has startup for IslandX turned off. Turn it on in Settings > Apps > Startup.",
            };
        }
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable)
        {
            key.SetValue(ValueName, Command);
        }
        else if (IsEnabled())
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        return null;
    }

    static StartupTask Task() => StartupTask.GetAsync(TaskId).AsTask().GetAwaiter().GetResult();
}
