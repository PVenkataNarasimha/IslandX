using System.Security.Cryptography;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>What other apps leave with the user: copies, and notifications. Both are opt-in and kept in memory only.</summary>
partial class IslandWindow
{
    // Clipboard history

    static readonly string PinsPath = Path.Combine(SettingsStore.DefaultDirectory, "clipboard-pins.json");

    readonly ClipboardHistory _clips = new();
    bool _clipsOn, _watchingCopies;
    int _copy;

    /// <summary>The fingerprint of the last copy marked as a password, never its text.</summary>
    byte[]? _secret;

    void ApplyClipboard()
    {
        if ((_s.ClipboardHistoryEnabled || _s.CopiedActivity || _s.PhoneLinkEnabled) && !_watchingCopies)
        {
            _watchingCopies = true;
            ClipboardWatch.Start(OnCopied);
        }
        if (_s.ClipboardHistoryEnabled && !_clipsOn)
        {
            _clips.RestorePins(SafeFile.Read<ClipPinsFile>(PinsPath));
        }
        else if (!_s.ClipboardHistoryEnabled && _clipsOn)
        {
            _clips.Clear(); // Off forgets everything, the pins too.
            SavePins();
        }
        _clipsOn = _s.ClipboardHistoryEnabled;
        ShowClips();
    }

    void ShowClips()
    {
        _dash.ClipboardView.Show(_s.ClipboardHistoryEnabled, _clips);
        _sync?.SendClips();
    }

    async void OnCopied()
    {
        int copy = ++_copy;
        await Task.Delay(150); // Some apps say it several times for one copy.
        if (copy != _copy || !(_s.ClipboardHistoryEnabled || _s.CopiedActivity || _s.PhoneLinkEnabled) || Clipboard is not { } clipboard)
        {
            return;
        }
        try
        {
            using var data = await clipboard.TryGetDataAsync();
            if (data is null || data.Formats.Count == 0)
            {
                return;
            }
            string? text = data.Contains(DataFormat.Text) ? await data.TryGetTextAsync() : null;
            byte[]? print = text is null ? null : SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
            // Password managers mark what nobody should keep. Once they close, GNOME offers the same text without the mark.
            if (data.Formats.Any(f => f.Identifier == "x-kde-passwordManagerHint"))
            {
                _secret = print;
                return;
            }
            if (print is not null && _secret is not null && print.AsSpan().SequenceEqual(_secret))
            {
                return;
            }
            if (text is not null && _s.PhoneLinkEnabled)
            {
                SendToPhone(text); // Not what a password manager marked: that returned above.
            }
            if (_s.CopiedActivity)
            {
                Say(Icons.Clipboard, "Copied", seconds: 1.2);
            }
            if (_s.ClipboardHistoryEnabled && await KeepAsync(data, text))
            {
                ShowClips();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: a copy wasn't kept ({e.GetType().Name})."); // The app that has it can be gone, or send anything.
        }
    }

    /// <summary>Files before text before a picture: apps offer the same thing in several ways.</summary>
    async Task<bool> KeepAsync(IAsyncDataTransfer data, string? text)
    {
        var now = DateTimeOffset.Now;
        if (data.Contains(DataFormat.File) && await data.TryGetFilesAsync() is { Length: > 0 } files
            && files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() is { Count: > 0 } paths)
        {
            return _clips.AddFiles(paths, now);
        }
        if (text is not null)
        {
            return _clips.Add(text, now);
        }
        if (data.Contains(DataFormat.Bitmap) && await data.TryGetBitmapAsync() is { } picture)
        {
            return _clips.AddPicture(await Task.Run(() => Pack(picture)), now) && _s.ClipboardHistoryEnabled;
        }
        return false;
    }

    static ClipPicture Pack(Bitmap picture)
    {
        using (picture)
        {
            var size = picture.PixelSize;
            double scale = Math.Min(1, (double)ClipboardHistory.MaxPictureSide / Math.Max(size.Width, size.Height));
            using var smaller = scale < 1 ? picture.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)))) : null;
            using var png = new MemoryStream();
            (smaller ?? picture).Save(png, PngBitmapEncoderOptions.Default);
            var data = png.ToArray();
            return new(data, size.Width, size.Height, Convert.ToHexString(SHA256.HashData(data)));
        }
    }

    /// <summary>Puts it on the clipboard and closes, ready to paste. It comes back as a copy and moves to the top.</summary>
    async void CopyAgain(ClipboardItem item)
    {
        Show(Face.Compact);
        if (Clipboard is not { } clipboard)
        {
            return;
        }
        switch (item.Kind)
        {
            case ClipKind.Text:
                await clipboard.SetTextAsync(item.Text);
                break;
            case ClipKind.Picture:
                using (var data = new MemoryStream(item.Picture!.Data))
                {
                    await clipboard.SetBitmapAsync(new Bitmap(data));
                }
                break;
            case ClipKind.Files:
                var files = new List<IStorageItem>();
                foreach (string path in item.Files)
                {
                    if (await StorageProvider.TryGetFileFromPathAsync(path) is { } file)
                    {
                        files.Add(file);
                    }
                    else if (await StorageProvider.TryGetFolderFromPathAsync(path) is { } folder)
                    {
                        files.Add(folder);
                    }
                }
                if (files.Count == 0)
                {
                    Say(Icons.Warning, "That file isn't there any more");
                    return;
                }
                await clipboard.SetFilesAsync(files);
                break;
        }
        Say(Icons.Clipboard, "Copied", seconds: 1.2);
    }

    void ChangeClips(Action change)
    {
        change();
        SavePins();
        ShowClips();
    }

    void SavePins()
    {
        var pins = _clips.SavePins();
        if (pins.Pins.Count > 0)
        {
            SafeFile.Write(PinsPath, pins);
        }
        else
        {
            File.Delete(PinsPath);
        }
    }

    // Notifications

    readonly NotificationHistory _history = new();
    NotificationListener? _listener;
    string? _listenerProblem;
    bool _startingListener;

    /// <summary>No notification shows on the island now: the Quiet button, or a round of focus.</summary>
    bool IsQuietNow => _s.NotificationsQuiet
        || (_s.NotificationsQuietDuringFocus && _focus is { Mode: FocusMode.Pomodoro, OnBreak: false, IsRunning: true });

    async void ApplyNotifications()
    {
        if (_s.NotificationsEnabled && _s.NotificationsOnIsland)
        {
            DesktopSettings.TakeBanners();
        }
        else
        {
            DesktopSettings.GiveBannersBack(); // Also after a crash.
        }
        foreach (string app in _s.NotificationMutedApps)
        {
            _history.RemoveApp(app);
        }
        if (!_s.NotificationsEnabled)
        {
            _listener?.Dispose();
            _listener = null;
            _history.Clear();
        }
        ShowNotifications();
        if (!_s.NotificationsEnabled || _listener is not null || _startingListener)
        {
            return;
        }
        _startingListener = true;
        (_listener, _listenerProblem) = await NotificationListener.StartAsync();
        _startingListener = false;
        if (_listener is not null)
        {
            _listener.Arrived += OnNotification;
        }
        if (!_s.NotificationsEnabled)
        {
            _listener?.Dispose(); // Switched off meanwhile.
            _listener = null;
        }
        ShowNotifications();
    }

    void ShowNotifications()
    {
        if (IsOpen(DashPage.Notifications))
        {
            _history.MarkRead();
        }
        _compact.SetUnread(_history.Unread > 0);
        _dash.NotificationsView.Show(_s.NotificationsEnabled, _history, _s.NotificationsOnIsland, _s.NotificationsQuiet, _listenerProblem);
    }

    async void OnNotification(NotificationListener.Arrival arrival)
    {
        var n = arrival.Record;
        if (n.App == "IslandX" || NotificationHistory.IsMuted(_s.NotificationMutedApps, n.App))
        {
            return; // Its own reminders show on the island already.
        }
        // Where it pops up: here, in Ubuntu's own way, or nowhere when the user doesn't want to be disturbed.
        bool here = _s.NotificationsOnIsland && await Task.Run(DesktopSettings.TakeBanners);
        bool there = !here && await Task.Run(DesktopSettings.BannersOn);
        bool locked = await _machine.Desktop.IsLockedAsync();
        if (!_s.NotificationsEnabled)
        {
            return; // Switched off just now.
        }
        bool shown = here && arrival.PopsUp && !locked && !IsQuietNow && !_isReminder && _face is Face.Compact or Face.Message;
        _history.Add(n, unread: !shown && !there);
        ShowNotifications();
        if (shown)
        {
            string app = n.App.Length > 0 ? ClipboardHistory.Preview(n.App, 20) + " · " : "";
            Say(Icons.Bell, app + ClipboardHistory.Preview(n.Body.Length > 0 ? $"{n.Title}: {n.Body}" : n.Title, 90), _s.NotificationSeconds, click: () => OpenPage(DashPage.Notifications));
        }
    }

    void StopCopies()
    {
        _stopListening.Cancel();
        _listener?.Dispose();
        DesktopSettings.GiveBannersBack();
    }
}
