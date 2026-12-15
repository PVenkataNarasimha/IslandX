using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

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
    static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseX11().UseSkia().UseHarfBuzz();
}

sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new IslandWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
