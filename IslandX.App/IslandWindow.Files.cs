using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Files with the paired phone, both ways: dropped on the island or picked in Settings > Phone they go to the
/// phone; what the phone sends lands in Downloads.
/// </summary>
public partial class IslandWindow
{
    /// <summary>The kind of the messages about a file from the phone; a click on one that arrived shows it in its folder.</summary>
    const string PhoneArrivalKind = "phone arrival";

    const string PhoneSendingKind = "phone sending";

    /// <summary>The file from the phone that arrived last.</summary>
    string? _phoneFile;

    void InitPhoneFiles()
    {
        var pill = View.Pill; // Takes drops only while the link is on, see ApplyPhoneLink.
        pill.DragOver += (_, e) =>
        {
            e.Effects = _link?.Phone is not null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        pill.Drop += (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                {
                    SendFilesToPhone(paths);
                }
            }
            catch (COMException ex)
            {
                LogMessage?.Invoke("The dropped files couldn't be read: " + ex.Message);
            }
        };
    }

    void AddPhoneFiles(PhoneLinkServer link)
    {
        if (KnownFolders.Path(KnownFolders.Downloads) is { } downloads)
        {
            link.Inbox = downloads;
        }
        link.FileStarted += (name, size) =>
        {
            _phoneFile = null; // Nothing to show with a click until it is here.
            SayFile($"Receiving {Short(name)}", PhoneFiles.SizeText(size), seconds: 30, kind: PhoneArrivalKind, underway: true);
        };
        link.FileArrived += arrival =>
        {
            if (arrival.Path is not { } path)
            {
                _phoneFile = null;
                SayFile($"{Short(arrival.Name)} didn't arrive", arrival.Problem ?? "", ActivityTone.Bad, seconds: 5, kind: PhoneArrivalKind);
                return;
            }
            _phoneFile = path;
            SayFile(Short(arrival.Name), "From your phone", ActivityTone.Good, seconds: 6, kind: PhoneArrivalKind);
        };
        link.FileRefused += (name, why) => SayFile($"{Short(name)} didn't go", why, ActivityTone.Bad, seconds: 5);
    }

    /// <summary>One after another, each with its progress on the island.</summary>
    public async void SendFilesToPhone(IReadOnlyList<string> paths)
    {
        if (_link is not { Phone: { } phone } link)
        {
            SayFile(_link is null ? "Turn on the phone link in Settings > Phone" : "Your phone isn't connected", seconds: 4);
            return;
        }
        var files = paths.Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            SayFile("Only files can go to the phone, not folders");
            return;
        }
        int sent = 0;
        for (int i = 0; i < files.Count; i++)
        {
            string name = Short(Path.GetFileName(files[i]));
            string title = $"To {phone} · {name}{(files.Count > 1 ? $" ({i + 1} of {files.Count})" : "")}";
            double shown = -1;
            // Not Progress<T>: it posts, so its last report could land after "Sent" and cover it.
            var progress = new InOrder(p =>
            {
                if (p - shown >= 0.02 || p >= 1)
                {
                    shown = p;
                    SayFile(title, $"{p:P0}", seconds: 30, level: p, underway: true);
                }
            });
            try
            {
                if (!await link.SendFileAsync(files[i], PhoneFiles.MimeOf(files[i]), progress))
                {
                    SayFile($"{name} didn't go", "The phone went", ActivityTone.Bad, seconds: 4);
                    return;
                }
                sent++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                SayFile($"{name} didn't go", e.Message, ActivityTone.Bad, seconds: 5);
            }
        }
        if (sent > 0)
        {
            SayFile($"Sent to {phone}", sent == 1 ? Short(Path.GetFileName(files[^1])) : $"{sent} files", ActivityTone.Good);
        }
    }

    static string Short(string name) => ClipboardHistory.Preview(name, 40);

    /// <param name="underway">Others go first: a long transfer must not hold back a one-time code. It comes back after them.</param>
    void SayFile(string title, string value = "", ActivityTone tone = ActivityTone.Normal, double seconds = 3, double level = -1, string kind = PhoneSendingKind, bool underway = false)
    {
        PushActivity(new IslandActivity
        {
            Kind = kind,
            Priority = underway ? 1 : 2,
            Title = title,
            Value = value,
            Glyph = PhoneGlyph,
            Tone = tone,
            Level = level,
            Duration = TimeSpan.FromSeconds(seconds),
            DismissOnOpen = true,
        });
    }

    /// <summary>Progress reported at once, in order, on the island's thread.</summary>
    sealed class InOrder(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => Application.Current.Dispatcher.Invoke(() => report(value));
    }
}
