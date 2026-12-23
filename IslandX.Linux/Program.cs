using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using IslandX.Linux.Services;

// Linux only: X11, D-Bus and Linux's files throughout.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace IslandX.Linux;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "IslandX.Linux", out bool isFirst);
        // "islandx mic.mute" and so on: what the keyboard shortcuts run. Without one, opening IslandX again opens the island.
        string action = args.FirstOrDefault("open");
        if (DesktopShortcuts.Actions.All(a => a.Id != action))
        {
            Console.Error.WriteLine($"IslandX doesn't know \"{action}\". It knows: {string.Join(", ", DesktopShortcuts.Actions.Select(a => a.Id))}");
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
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Console.Error.WriteLine("IslandX needs an X11 display. On a Wayland desktop, install the xwayland package.");
            return 1;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
    }

    /// <summary>
    /// Always X11, also on a Wayland desktop (through XWayland): Wayland itself doesn't let an app
    /// choose its place on the screen or stay above other windows.
    /// </summary>
    static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseX11()
        // A small window that rarely changes: drawing it with the processor costs little, and the graphics
        // driver's memory is never loaded. The Windows island does the same.
        .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
        .UseSkia()
        .UseHarfBuzz();
}

sealed class App : Application
{
    PosixSignalRegistration? _terminate;

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var island = new IslandWindow();
            desktop.MainWindow = island;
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
