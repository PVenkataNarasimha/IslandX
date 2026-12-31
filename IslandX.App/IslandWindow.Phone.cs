using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;
using static IslandX.App.NativeMethods;

namespace IslandX.App;

/// <summary>
/// IslandX on the phone (opt-in, Settings > Phone): what is copied on the PC goes to the paired phone at once,
/// and what the phone sends lands on the PC's clipboard. The phone finds the PC by mDNS and pairs once, with a
/// code both screens show. phones.json keeps the pairing keys, readable by the user only.
/// Files go both ways too (IslandWindow.Files.cs); the phone's notifications, one-time codes and battery come here.
/// </summary>
public partial class IslandWindow
{
    /// <summary>The kind of the message that tells what the phone sent.</summary>
    const string PhoneClipKind = "phone clip";

    /// <summary>The kind of the message about a link the phone sent: a click opens it.</summary>
    const string PhoneLinkKind = "phone link";

    readonly DispatcherTimer _pairingEnds = new() { Interval = TimeSpan.FromMinutes(3) };
    PhonesFile? _phones;
    PhoneLinkServer? _link;
    PhoneSync? _sync;
    Announcer? _announcer;
    PairWindow? _pairWindow;

    /// <summary>The phones' keys as the link's threads read them: replaced whole, never changed.</summary>
    volatile PairedPhone[] _paired = [];

    /// <summary>Counts copies, so that of several changes close together only the last goes to the phone.</summary>
    int _copies;

    /// <summary>The clipboard's sequence number once it held what the phone sent last.</summary>
    uint _phoneClip;

    /// <summary>The web page the phone sent last.</summary>
    string _phonePage = "";

    readonly PhoneBattery _phoneBattery = new();

    static string PhonesPath => Path.Combine(SettingsStore.DefaultDirectory, "phones.json");

    /// <summary>The PC's name on the link and on the phone.</summary>
    static string PcName => Dns.GetHostName();

    /// <summary>phones.json, read when it is first needed.</summary>
    PhonesFile Phones => _phones ??= Load<PhonesFile>(PhonesPath) ?? new();

    // For Settings > Phone

    public IReadOnlyList<PairedPhone> PairedPhones => Phones.Phones;

    /// <summary>Why the link is on but doesn't work, or null.</summary>
    public string? PhoneLinkProblem { get; private set; }

    /// <summary>The link started or stopped, or a phone was paired or forgotten.</summary>
    public event Action? PhonesChanged;

    /// <summary>
    /// This PC's addresses, to type on a phone that doesn't find it by itself; none while the link is off. Those of
    /// a network with a way out, or of Wi-Fi (also the PC's own hotspot): not of virtual machines or VPNs.
    /// </summary>
    public IReadOnlyList<string> PhoneAddresses() => _link is null ? [] :
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .Select(n => (IsWiFi: n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, Ip: n.GetIPProperties()))
            .Where(n => n.IsWiFi || n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(n => n.Ip.UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => $"{a.Address}:{PhoneLink.Port}")];

    void InitPhoneLink()
    {
        _pairingEnds.Tick += (_, _) => EndPairing();
        InitPhoneFiles();
    }

    /// <summary>From <see cref="Apply"/>: while the setting is off, nothing listens and nothing is announced.</summary>
    void ApplyPhoneLink()
    {
        if (_s.PhoneLinkEnabled && _link is null)
        {
            StartPhoneLink();
        }
        else if (!_s.PhoneLinkEnabled && (_link is not null || PhoneLinkProblem is not null))
        {
            StopPhoneLink();
        }
        if (_link is not null)
        {
            _link.Colors = [_s.Theme.BackgroundColor, _s.Theme.TextColor, _s.Theme.AccentColor];
            _link.NotesId = _s.PhoneSyncEnabled ? _notes.Id : null;
            _sync?.SendClips(); // The clipboard history may be on or off now.
        }
        View.Pill.AllowDrop = _link is not null;
    }

    void StartPhoneLink()
    {
        if (Phones.PcId.Length == 0)
        {
            Phones.PcId = Guid.NewGuid().ToString("N");
            SavePhones();
        }
        _paired = [.. Phones.Phones];
        var link = new PhoneLinkServer(Phones.PcId, PcName, id => _paired.FirstOrDefault(p => p.Id == id) is { } p ? Convert.FromBase64String(p.Key) : null);
        link.PairRequested += OnPairRequested;
        link.PairEnded += OnPairEnded;
        link.ClipReceived += OnPhoneClip;
        link.NoticeReceived += OnPhoneNotice;
        link.BatteryChanged += OnPhoneBattery;
        AddPhoneFiles(link);
        link.PhoneChanged += name =>
        {
            if (name is not null && !WakeQuiet)
            {
                SayPhone(name, "Connected", ActivityTone.Good, seconds: 2.5);
            }
        };
        try
        {
            link.Start();
        }
        catch (SocketException e)
        {
            link.Dispose();
            if (PhoneLinkProblem is null) // Tried again at every change of a setting.
            {
                LogMessage?.Invoke($"The phone link can't listen on port {PhoneLink.Port}: {e.Message}");
                PhoneLinkProblem = "The phone link can't start: is another IslandX running?";
                PhonesChanged?.Invoke();
            }
            return;
        }
        _link = link;
        _sync = SyncWithPhone(link);
        ScheduleNotesSave(); // Notes from before this got their ids just now: the phone has to find the same ones next time.
        _announcer = new Announcer();
        _ = AnnounceAsync(_announcer, link.Port);
        PhoneLinkProblem = null;
        PhonesChanged?.Invoke();
    }

    async Task AnnounceAsync(Announcer announcer, int port)
    {
        string name = $"IslandX on {PcName}";
        if (await announcer.PublishAsync(name.Length > 60 ? name[..60] : name, PhoneLink.ServiceType, port, [$"id={Phones.PcId}"]) is { } error)
        {
            LogMessage?.Invoke($"Phones can't find this PC by themselves ({error}); its address can be typed on the phone.");
        }
    }

    void StopPhoneLink()
    {
        EndPairing();
        _link?.Dispose();
        _announcer?.Dispose();
        (_link, _sync, _announcer, PhoneLinkProblem) = (null, null, null, null);
        PhonesChanged?.Invoke();
    }

    /// <summary>The same notes and copied texts here and on the phone.</summary>
    PhoneSync SyncWithPhone(PhoneLinkServer link)
    {
        var sync = new PhoneSync(link, () => _notes, () => _s.ClipboardHistoryEnabled ? _clips : null);
        link.SyncReceived += sync.Take;
        sync.NoteChanged += note =>
        {
            NoteReminder.Sync(note, DateTime.Now);
            ShowPhoneNotes();
        };
        sync.NoteDeleted += _ => ShowPhoneNotes();
        sync.ClipsChanged += () =>
        {
            SaveClipPins();
            if (_dashboard)
            {
                View.Dashboard.SetClipboard(_clips.Items, _clips.CanPin, true, DateTimeOffset.Now);
            }
        };
        return sync;
    }

    void ShowPhoneNotes()
    {
        UpdateNoteReminderTimer();
        ScheduleNotesSave();
        if (_dashboard)
        {
            View.Dashboard.SetNotes(SortedNotes(), null, DateTimeOffset.Now); // The open note stays open.
        }
    }

    /// <summary>"Pair a phone", in Settings > Phone, Search and the shortcuts: for three minutes, a phone may ask to pair.</summary>
    public void StartPairing()
    {
        if (_s.PhoneLinkEnabled)
        {
            ApplyPhoneLink(); // Another try, if it couldn't start before.
        }
        else
        {
            SettingsEdit?.Invoke(s => s.PhoneLinkEnabled = true); // Applied at once, so the link runs now.
        }
        if (_link is null)
        {
            SayPhone("The phone link can't start", "Is another IslandX running?", ActivityTone.Bad, seconds: 5);
            return;
        }
        _link.Pairing = true;
        _pairingEnds.Stop();
        _pairingEnds.Start();
        SayPhone("Open IslandX on your phone and pick this PC", seconds: 8, keep: true);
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
        _pairWindow = new PairWindow(request, _s.Theme);
        _pairWindow.Closed += (_, _) => Memory.GiveBackSoon();
        _pairWindow.Show();
        _pairWindow.Activate();
    }

    void OnPairEnded(PairRequest request, PairedPhone? phone)
    {
        bool newer = _pairWindow is { } open && open.Request != request; // The phone tried again: that question stays.
        if (!newer)
        {
            _pairWindow?.Close();
            _pairWindow = null;
        }
        if (phone is null)
        {
            if (!newer)
            {
                SayPhone(request.PhoneName, "Not paired");
            }
            return;
        }
        EndPairing();
        Phones.Phones.RemoveAll(p => p.Id == phone.Id); // Paired again: with a new key.
        Phones.Phones.Add(phone);
        KeepPhones();
        SayPhone(phone.Name, "Paired", ActivityTone.Good);
    }

    /// <summary>Settings > Phone > Forget: its key goes, and its connection ends.</summary>
    public void ForgetPhone(string id)
    {
        Phones.Phones.RemoveAll(p => p.Id == id);
        KeepPhones();
        _link?.Drop(id);
    }

    void KeepPhones()
    {
        SavePhones();
        _paired = [.. Phones.Phones];
        PhonesChanged?.Invoke();
    }

    /// <summary>The keys in it are as good as the phones themselves: only the user can read the file.</summary>
    void SavePhones() => Save(PhonesPath, Phones, onlyUser: true);

    // Copies, both ways. Phones end lines with \n, Windows with \r\n.

    async void OnPhoneClip(string phone, string text)
    {
        if (await CopyFromPhone(text) is not { } copied)
        {
            return;
        }
        // The page read on the phone, on the big screen. Only web pages: any other link could start something here.
        bool page = Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        if (page)
        {
            _phonePage = uri!.AbsoluteUri;
        }
        PushActivity(new IslandActivity
        {
            Kind = page ? PhoneLinkKind : PhoneClipKind,
            Priority = 2,
            Title = page ? $"Link from {phone}" : $"From {phone}",
            Value = page ? "Open" : copied ? ClipboardHistory.Preview(text, 60) : ClipboardInUse,
            Glyph = PhoneGlyph,
            Tone = copied || page ? ActivityTone.Normal : ActivityTone.Bad,
            Duration = TimeSpan.FromSeconds(page ? 8 : 4),
            DismissOnOpen = true,
        });
    }

    const string ClipboardInUse = "Not copied: the clipboard is in use";

    /// <summary>
    /// Puts what the phone sent on the clipboard. False when another app keeps holding it; null when something newer
    /// was copied meanwhile.
    /// </summary>
    /// <param name="secret">Kept out of every clipboard history, and off the user's other devices.</param>
    async Task<bool?> CopyFromPhone(string text, bool secret = false)
    {
        int copy = ++_copies; // A copy still on its way to the phone is older than this one.
        string lines = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        bool copied = ClipboardWatcher.WriteText(_hwnd, lines, secret);
        for (int tries = 0; !copied && tries < 10; tries++)
        {
            await Task.Delay(100); // Another app holds the clipboard.
            if (copy != _copies)
            {
                return null;
            }
            copied = ClipboardWatcher.WriteText(_hwnd, lines, secret);
        }
        if (copied)
        {
            _phoneClip = GetClipboardSequenceNumber();
        }
        return copied;
    }

    /// <summary>A click on the island while it shows a link from the phone opens the page in the browser.</summary>
    bool OpenPhoneLinkOnClick()
    {
        if (KindOnIsland != PhoneLinkKind)
        {
            return false;
        }
        if (!_isExpanded)
        {
            NextActivity(); // Done with.
        }
        OpenWindowsPage(_phonePage);
        return true;
    }

    /// <summary>
    /// A notification on the phone. A one-time code in it is copied here at once, ready to paste, also in quiet
    /// mode: the user is waiting for it.
    /// </summary>
    async void OnPhoneNotice(string app, string text)
    {
        if (OneTimeCode.Find(text) is { } code)
        {
            if (await CopyFromPhone(code, secret: true) is { } copied)
            {
                SayPhone($"Code {code} from {ClipboardHistory.Preview(app, 24)}", copied ? "Copied" : ClipboardInUse,
                    copied ? ActivityTone.Good : ActivityTone.Bad, seconds: 8);
            }
            return;
        }
        if (NotificationsQuietNow || NotificationHistory.IsMuted(_s.NotificationMutedApps, app) || !NotificationWatcher.WindowsAcceptsNotifications())
        {
            return;
        }
        PushActivity(new IslandActivity
        {
            Kind = "phone notice",
            Priority = 2,
            Title = ClipboardHistory.Preview(text, 120),
            Value = ClipboardHistory.Preview(app, 18),
            Glyph = PhoneGlyph,
            Duration = TimeSpan.FromSeconds(_s.NotificationSeconds),
        });
    }

    void OnPhoneBattery(int level, bool charging)
    {
        if (_phoneBattery.Report(level, charging) is { } news)
        {
            SayPhone(news, $"{level}%", charging ? ActivityTone.Good : ActivityTone.Bad, seconds: 5);
        }
    }

    /// <summary>What is on the clipboard came from the phone.</summary>
    bool IsFromPhone => _phoneClip != 0 && _phoneClip == GetClipboardSequenceNumber();

    /// <summary>
    /// A copy on the PC: to the phone in a moment. Many apps change the clipboard several times for one copy, and
    /// everyone who follows it wants to read it right then.
    /// </summary>
    async void SendToPhone()
    {
        int copy = ++_copies;
        for (int tries = 0; tries < 10 && _link is not null; tries++)
        {
            await Task.Delay(100);
            if (copy != _copies || _link?.Phone is null) // Asked only now: the phone may just be connecting.
            {
                return; // Something newer, or no phone to send it to.
            }
            string? text = ClipboardWatcher.ReadTextForPhone(_hwnd, out bool busy);
            if (!busy)
            {
                if (text is not null)
                {
                    _link?.SendClip(text.Replace("\r\n", "\n"));
                }
                return;
            }
        }
    }

    const string PhoneGlyph = "\uE8EA";

    /// <param name="keep">It comes back after the island was open, also when the pointer only passed over it.</param>
    void SayPhone(string title, string value = "", ActivityTone tone = ActivityTone.Normal, double seconds = 3, bool keep = false) => PushActivity(new IslandActivity
    {
        Kind = "phone",
        Priority = 2,
        Title = title,
        Value = value,
        Glyph = PhoneGlyph,
        Tone = tone,
        Duration = TimeSpan.FromSeconds(seconds),
        DismissOnOpen = !keep,
    });
}
