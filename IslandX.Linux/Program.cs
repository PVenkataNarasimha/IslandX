using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace IslandX.Linux;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "IslandX.Linux", out bool isFirst);
        if (!isFirst)
        {
            Console.WriteLine("IslandX is already running.");
            return 0;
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
