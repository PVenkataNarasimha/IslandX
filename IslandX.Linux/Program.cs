using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using IslandX.Linux.Services;

namespace IslandX.Linux;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "IslandX.Linux", out bool isFirst);
        // "islandx mic.mute" and so on: what the keyboard shortcuts run. Without one, opening IslandX again opens the island.
        string action = args.FirstOrDefault("open");
        // "islandx send [files]": to the paired phone, through the running IslandX.
        if (action == "send")
        {
            var files = args.Skip(1).Select(Path.GetFullPath).ToList();
            // Straight to the pipe, not by the mutex: Files may run this from another session.
            if (files.Count > 0 && Remote.Send("send\n" + string.Join('\n', files)))
            {
                return 0;
            }
            Console.Error.WriteLine(files.Count == 0 ? "Which files? islandx send [files]" : "IslandX isn't running.");
            return 1;
        }
        if (IslandActions.All.All(a => a.Id != action))
        {
            Console.Error.WriteLine($"IslandX doesn't know \"{action}\". It knows: {string.Join(", ", IslandActions.All.Select(a => a.Id))}");
            return 2;
        }
        if (!isFirst)
        {
            Console.WriteLine("IslandX is already running.");
            return Remote.Send(action) ? 0 : 1;
        }
        if (args.Length > 0 && action != "open")
        {
            Console.Error.WriteLine("IslandX isn't running.");
            return 1;
        }
        if (Os.Missing() is { } missing)
        {
            Console.Error.WriteLine(missing);
            return 1;
        }
        return Os.Use(AppBuilder.Configure<App>()).UseSkia().UseHarfBuzz().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
    }
}

sealed class App : Application
{
    PosixSignalRegistration? _terminate;

    public override void Initialize()
    {
        Name = "IslandX"; // As macOS and screen readers call it.
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var island = new IslandWindow();
            desktop.MainWindow = island;
            if (this.TryGetFeature<IActivatableLifetime>() is { } mac)
            {
                // On a Mac, opening IslandX again reaches the one that runs already.
                mac.Activated += (_, e) =>
                {
                    if (e.Kind == ActivationKind.Reopen)
                    {
                        island.OpenDashboard();
                    }
                };
            }
            // Logging out or "kill": close properly, so the last note is saved.
            _terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c =>
            {
                c.Cancel = true;
                Dispatcher.UIThread.Post(island.Close);
            });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
