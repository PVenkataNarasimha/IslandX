using System.IO.Pipes;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>What keyboard shortcuts and "islandx [action]" can do.</summary>
static class IslandActions
{
    /// <summary>The shared actions, with the two that Windows keeps apart and pairing a phone; not those this app has nothing for.</summary>
    public static readonly IReadOnlyList<ShortcutAction> All =
    [
        new("open", "Open or close the island", "Island"),
        new("capture", "New note, with the selected text", "Island"),
        new("hide", "Hide or show the island", "Island"),
        new("phone.pair", "Pair a phone", "Island"),
        .. Shortcuts.All.Where(a => Os.ReadsNotifications || a.Id != "page.notifications")
            .Select(a => a.Id.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal) ? a with { Name = $"{a.Name} page" } : a),
    ];
}

/// <summary>"islandx [action]" tells the running IslandX what to do, through a pipe only this user can open.</summary>
static class Remote
{
    static string PipeName => $"islandx-{Environment.UserName}";

    /// <summary>False when the running one didn't listen.</summary>
    public static bool Send(string action)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.Write(action);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Runs <paramref name="act"/> with every action sent, until cancelled. On the thread it is called from.</summary>
    public static async Task ListenAsync(Action<string> act, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                var text = new byte[256 * 1024]; // No action is longer, files to send included.
                int length = await pipe.ReadAtLeastAsync(text, text.Length, throwOnEndOfStream: false, stop).AsTask().WaitAsync(TimeSpan.FromSeconds(2), stop);
                act(System.Text.Encoding.UTF8.GetString(text, 0, length));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"IslandX: a shortcut didn't arrive ({e.Message}).");
                await Task.Delay(1000, CancellationToken.None);
            }
        }
    }
}
