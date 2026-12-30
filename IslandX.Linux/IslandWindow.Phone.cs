using System.Security.Cryptography;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// IslandX on the phone (opt-in, Settings > Phone): what is copied on the PC goes to the paired phone at once,
/// and what the phone sends lands on the PC's clipboard. The phone finds the PC by mDNS and pairs once, with a
/// code both screens show. phones.json keeps the pairing keys, readable by the user only.
/// </summary>
partial class IslandWindow
{
    static readonly string PhonesPath = Path.Combine(SettingsStore.DefaultDirectory, "phones.json");

    readonly PhonesFile _phones = SafeFile.Read<PhonesFile>(PhonesPath) ?? new();
    readonly DispatcherTimer _pairingEnds = new() { Interval = TimeSpan.FromMinutes(3) };
    PhoneLinkServer? _link;
    PhoneSync? _sync;
    Announcer? _announcer;
    PairWindow? _pairWindow;

    /// <summary>The phones' keys as the link's threads read them: replaced whole, never changed.</summary>
    volatile PairedPhone[] _paired = [];

    /// <summary>The text the phone sent last: when it comes back as a copy on the PC, it isn't sent back.</summary>
    string? _fromPhone;

    /// <summary>The PC's name on the link and on the phone.</summary>
    static string PcName => Environment.MachineName;

    /// <summary>At the start and after a settings change.</summary>
    void ApplyPhoneLink()
    {
        _paired = [.. _phones.Phones];
        if (_s.PhoneLinkEnabled && _link is null)
        {
            StartPhoneLink();
        }
        else if (!_s.PhoneLinkEnabled && _link is not null)
        {
            StopPhoneLink();
        }
        if (_link is not null)
        {
            _link.Colors = [_s.Theme.BackgroundColor, _s.Theme.TextColor, _s.Theme.AccentColor];
            _link.NotesId = _s.PhoneSyncEnabled ? _notes.File.Id : null;
        }
        _settingsWindow?.ShowPhones(_phones.Phones, _link is null ? [] : Addresses());
    }

    void StartPhoneLink()
    {
        if (_phones.PcId.Length == 0)
        {
            _phones.PcId = Guid.NewGuid().ToString("N");
            SavePhones();
        }
        var link = new PhoneLinkServer(_phones.PcId, PcName, id => _paired.FirstOrDefault(p => p.Id == id) is { } p ? Convert.FromBase64String(p.Key) : null);
        link.PairRequested += OnPairRequested;
        link.PairEnded += OnPairEnded;
        link.ClipReceived += OnPhoneClip;
        link.NoticeReceived += OnPhoneNotice;
        link.BatteryChanged += OnPhoneBattery;
        link.PhoneChanged += name =>
        {
            if (name is not null)
            {
                Say(Icons.Phone, $"{name} · Connected", seconds: 2.5);
            }
        };
        try
        {
            link.Start();
        }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"IslandX: the phone link can't listen ({e.Message}).");
            link.Dispose();
            return;
        }
        _link = link;
        _sync = SyncWithPhone(link);
        _notes.Saved += _sync.SendNotes;
        _notes.SaveSoon(); // Notes from before this got their ids just now: the phone has to find the same ones next time.
        _ = FileLinkAsync(link);
        _announcer = new Announcer();
        _ = PublishAsync(_announcer, link.Port);
        _pairingEnds.Tick += (_, _) => EndPairing();
    }

    async Task PublishAsync(Announcer announcer, int port)
    {
        string name = $"IslandX on {PcName}";
        if (await announcer.PublishAsync(name.Length > 60 ? name[..60] : name, PhoneLink.ServiceType, port, [$"id={_phones.PcId}"]) is { } error)
        {
            Console.Error.WriteLine($"IslandX: phones can't find this {Os.Computer} by itself ({error}); its address can be typed on the phone.");
        }
    }

    void StopPhoneLink()
    {
        EndPairing();
        _link?.Dispose();
        _announcer?.Dispose();
        if (_sync is not null)
        {
            _notes.Saved -= _sync.SendNotes;
        }
        (_link, _sync, _announcer) = (null, null, null);
    }

    /// <summary>The same notes and copied texts here and on the phone.</summary>
    PhoneSync SyncWithPhone(PhoneLinkServer link)
    {
        var sync = new PhoneSync(link, () => _notes.File, () => _s.ClipboardHistoryEnabled ? _clips : null);
        link.SyncReceived += sync.Take;
        void Changed(Note note)
        {
            _notes.ChangedOnPhone(note);
            _dash.NotesView.Refresh();
        }
        sync.NoteChanged += Changed;
        sync.NoteDeleted += Changed;
        sync.ClipsChanged += () =>
        {
            SavePins();
            _dash.ClipboardView.Show(true, _clips);
        };
        return sync;
    }

    /// <summary>Settings > Phone > Pair a phone: for three minutes, a phone may ask to pair.</summary>
    void StartPairing()
    {
        if (!_s.PhoneLinkEnabled)
        {
            ChangeSettings(s => s.PhoneLinkEnabled = true);
        }
        if (_link is null)
        {
            Say(Icons.Warning, "The phone link can't start: is another IslandX running?", seconds: 5);
            return;
        }
        _link.Pairing = true;
        Start(_pairingEnds, TimeSpan.FromMinutes(3).TotalMilliseconds);
        Say(Icons.Phone, $"Open IslandX on your phone and pick this {Os.Computer}", seconds: 8);
    }

    void EndPairing()
    {
        _pairingEnds.Stop();
        if (_link is not null)
        {
            _link.Pairing = false;
        }
    }

    void OnPairRequested(PairRequest request)
    {
        _pairWindow?.Close(); // Only one at a time; the older one is a no.
        _pairWindow = new PairWindow(request, _s.Theme.IsLight());
        _pairWindow.Closed += (_, _) => _pairWindow = null;
        GiveBackAfter(_pairWindow);
        _pairWindow.Show();
        _pairWindow.Activate();
    }

    void OnPairEnded(PairRequest request, PairedPhone? phone)
    {
        bool newer = _pairWindow is { } open && open.Request != request; // The phone tried again: that question stays.
        if (!newer)
        {
            _pairWindow?.Close();
        }
        if (phone is null)
        {
            if (!newer)
            {
                Say(Icons.Phone, $"Not paired with {request.PhoneName}", seconds: 3);
            }
            return;
        }
        EndPairing();
        _phones.Phones.RemoveAll(p => p.Id == phone.Id);
        _phones.Phones.Add(phone);
        SavePhones();
        _paired = [.. _phones.Phones];
        _settingsWindow?.ShowPhones(_phones.Phones, Addresses());
        Say(Icons.Phone, $"Paired with {phone.Name}", seconds: 3);
    }

    /// <summary>Settings > Phone > Forget: its key goes, and its connection ends.</summary>
    void ForgetPhone(string id)
    {
        _phones.Phones.RemoveAll(p => p.Id == id);
        SavePhones();
        _paired = [.. _phones.Phones];
        _link?.Drop(id);
        _settingsWindow?.ShowPhones(_phones.Phones, _link is null ? [] : Addresses());
    }

    async void OnPhoneClip(string phone, string text)
    {
        if (Clipboard is not { } clipboard)
        {
            return;
        }
        _fromPhone = text;
        await clipboard.SetTextAsync(text);
        // A link shared from the phone opens here with a click: the page read on the phone, on the big screen.
        if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
        {
            Say(Icons.Phone, $"Link from {phone} · Open", seconds: 8, click: () => Command.OpenDefault(link.AbsoluteUri));
            return;
        }
        Say(Icons.Phone, $"From {phone} · {ClipboardHistory.Preview(text, 60)}", seconds: 4,
            click: _s.ClipboardHistoryEnabled ? () => OpenPage(DashPage.Clipboard) : null);
    }

    /// <summary>
    /// A notification on the phone. A one-time code in it is copied here at once, ready to paste, also in quiet
    /// mode: the user is waiting for it.
    /// </summary>
    async void OnPhoneNotice(string app, string text)
    {
        if (OneTimeCode.Find(text) is { } code && Clipboard is { } clipboard)
        {
            _fromPhone = code;
            _secret = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)); // Not kept in the clipboard history.
            await clipboard.SetTextAsync(code);
            Say(Icons.Phone, $"Code {code} from {app} · Copied", seconds: 8);
            return;
        }
        if (IsQuietNow || NotificationHistory.IsMuted(_s.NotificationMutedApps, app))
        {
            return;
        }
        Say(Icons.Phone, $"{app} · {ClipboardHistory.Preview(text, 70)}", seconds: 4);
    }

    readonly PhoneBattery _phoneBattery = new();

    void OnPhoneBattery(int level, bool charging)
    {
        if (_phoneBattery.Report(level, charging) is { } news)
        {
            Say(Icons.Battery, $"{news} · {level}%", seconds: 5);
        }
    }

    /// <summary>A copy on the PC: to the phone, unless it is what the phone just sent.</summary>
    void SendToPhone(string text)
    {
        if (text == _fromPhone)
        {
            _fromPhone = null;
            return;
        }
        _link?.SendClip(text);
    }

    /// <summary>The keys in it are as good as the phones themselves: only the user can read the file.</summary>
    void SavePhones()
    {
        try
        {
            IslandJson.WriteFile(PhonesPath, _phones, onlyUser: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IslandX: phones.json not saved ({e.Message}).");
        }
    }

    /// <summary>This PC's addresses on its networks, to type on a phone that doesn't find it by itself.</summary>
    static IReadOnlyList<string> Addresses() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback && !n.Name.StartsWith("docker", StringComparison.Ordinal) && !n.Name.StartsWith("br-", StringComparison.Ordinal) && !n.Name.StartsWith("veth", StringComparison.Ordinal))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())];
}
