using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Files with the paired phone, both ways: dropped on the island, picked in Settings > Phone, "islandx send
/// [files]", or Files' Scripts > Send to phone go to the phone; what the phone sends lands in Downloads.
/// </summary>
partial class IslandWindow
{
    const string SendPrefix = "send\n";

    /// <summary>Downloads, as xdg-user-dir says, when the link starts.</summary>
    async Task FileLinkAsync(PhoneLinkServer link)
    {
        link.FileStarted += (name, size) => Say(Icons.Phone, $"Receiving {name} · {Size(size)}", seconds: 4);
        link.FileArrived += a => Say(Icons.Phone, a.Path is { } path ? $"From phone · {a.Name} · Open" : $"{a.Name} didn't arrive: {a.Problem}",
            seconds: 6, click: a.Path is { } p ? () => Command.OpenDefault(p) : null);
        link.FileRefused += (name, why) => Say(Icons.Warning, $"{name} didn't go: {why}", seconds: 6);
        if (await UserFolders.DownloadsAsync() is { } downloads)
        {
            link.Inbox = downloads;
        }
        InstallSendScript();
    }

    /// <summary>Files dropped on the island go to the phone.</summary>
    void AddFileDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
            e.DragEffects = _link?.Phone is not null && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is { } items)
            {
                SendFilesToPhone([.. items.Select(i => i.TryGetLocalPath()).OfType<string>()]);
            }
        });
    }

    /// <summary>Settings > Phone > Send files: the file chooser, then the phone.</summary>
    async void PickFilesForPhone()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Send to your phone", AllowMultiple = true });
        SendFilesToPhone([.. files.Select(f => f.TryGetLocalPath()).OfType<string>()]);
    }

    /// <summary>One after another, each with its progress on the island.</summary>
    async void SendFilesToPhone(IReadOnlyList<string> paths)
    {
        if (_link is not { Phone: { } phone } link)
        {
            Say(Icons.Phone, _link is null ? "Turn on the phone link in Settings > Phone" : "Your phone isn't connected", seconds: 4,
                click: () => OpenSettings());
            return;
        }
        var files = paths.Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            Say(Icons.Phone, "Only files can go to the phone, not folders", seconds: 3);
            return;
        }
        int sent = 0;
        for (int i = 0; i < files.Count; i++)
        {
            string name = Path.GetFileName(files[i]);
            string count = files.Count > 1 ? $" ({i + 1} of {files.Count})" : "";
            double shown = -1;
            // Not Progress<T>: it posts, so its last report could land after "Sent" and cover it.
            var progress = new InOrder(p =>
            {
                if (p - shown >= 0.02 || p >= 1)
                {
                    shown = p;
                    Say(Icons.Phone, $"To {phone} · {name}{count}", seconds: 30, level: p);
                }
            });
            try
            {
                if (!await link.SendFileAsync(files[i], MimeOf(files[i]), progress))
                {
                    Say(Icons.Phone, $"{name} didn't go: the phone went", seconds: 4);
                    return;
                }
                sent++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say(Icons.Warning, $"{name} didn't go: {e.Message}", seconds: 4);
            }
        }
        if (sent > 0)
        {
            Say(Icons.Phone, sent == 1 ? $"Sent to {phone} · {Path.GetFileName(files[^1])}" : $"Sent {sent} files to {phone}", seconds: 3);
        }
    }

    /// <summary>Files' right-click Scripts menu: "Send to phone", for this user, once: deleted, it stays gone.</summary>
    void InstallSendScript()
    {
        if (!Os.HasFilesScripts || _phones.SendScriptMade)
        {
            return;
        }
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nautilus", "scripts");
        string script = Path.Combine(folder, "Send to phone");
        try
        {
            Directory.CreateDirectory(folder);
            // Files gives the chosen files one per line; "islandx send" takes them as arguments. "set -f": a "*" in a name is only that.
            File.WriteAllText(script, """
                #!/bin/sh
                # Made by IslandX: sends the chosen files to the paired phone. Delete it to have it gone.
                set -f
                IFS='
                '
                exec islandx send $NAUTILUS_SCRIPT_SELECTED_FILE_PATHS

                """);
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            _phones.SendScriptMade = true;
            SavePhones();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IslandX: Files' Send to phone not made ({e.Message}).");
        }
    }

    /// <summary>Photos and videos go where the phone's gallery finds them; the rest to its Downloads.</summary>
    static string? MimeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".m4a" => "audio/mp4",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".zip" => "application/zip",
        ".apk" => "application/vnd.android.package-archive",
        _ => null,
    };

    static string Size(long bytes) => bytes switch
    {
        < 1 << 20 => $"{Math.Max(1, bytes >> 10)} KB",
        < 1 << 30 => $"{bytes / (double)(1 << 20):0.#} MB",
        _ => $"{bytes / (double)(1 << 30):0.##} GB",
    };

    /// <summary>Progress reported on the UI thread at once, in order.</summary>
    sealed class InOrder(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => Dispatcher.UIThread.Invoke(() => report(value));
    }
}
