using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace IslandX.Core;

/// <summary>A phone that was paired: its id, its name, and the key the two keep (base64). Kept on the PC only.</summary>
public sealed record PairedPhone(string Id, string Name, string Key, DateTimeOffset Paired);

/// <summary>phones.json: this PC's id on the link, and the phones paired with it.</summary>
public sealed class PhonesFile
{
    public string PcId { get; set; } = "";
    public List<PairedPhone> Phones { get; set; } = [];

    /// <summary>"Send to phone" was put in the file manager's menu: made once, so it stays gone when the user deletes it.</summary>
    public bool SendScriptMade { get; set; }
}

/// <summary>A phone asks to pair: both screens show <see cref="Code"/>, and the user says whether they match.</summary>
public sealed class PairRequest(string phoneName, string code)
{
    readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string PhoneName { get; } = phoneName;

    /// <summary>Six digits, the same on the phone when nobody is in between.</summary>
    public string Code { get; } = code;

    public void Answer(bool pair) => _answer.TrySetResult(pair);

    internal Task<bool> Answered => _answer.Task;
}

/// <summary>
/// The PC's end of the link (see <see cref="PhoneLink"/>): listens on the local network, pairs phones while
/// <see cref="Pairing"/> is on, and keeps one sealed connection with a paired phone, which carries what is copied
/// both ways. Events come on the context <see cref="Start"/> was called on.
/// </summary>
/// <param name="pcId">This PC's id on the link, made once.</param>
/// <param name="pcName">The name phones show for it.</param>
/// <param name="pairedKey">The key kept with a phone's id; null for a phone that isn't paired.</param>
public sealed class PhoneLinkServer(string pcId, string pcName, Func<string, byte[]?> pairedKey) : IDisposable
{
    static readonly TimeSpan Step = TimeSpan.FromSeconds(15), Answer = TimeSpan.FromMinutes(2), Idle = TimeSpan.FromSeconds(90);

    /// <summary>A phone's connection, sealed: what is sent goes one at a time.</summary>
    sealed class Session(string phoneId, Stream stream, LinkCipher seal)
    {
        readonly SemaphoreSlim _sending = new(1, 1);

        public string PhoneId { get; } = phoneId;

        /// <summary>The phone asked for the notes and copies ("sync"): an older app doesn't.</summary>
        public volatile bool Syncs;

        public async Task SendAsync(LinkMessage message, CancellationToken cancel)
        {
            await _sending.WaitAsync(cancel);
            try
            {
                await PhoneLink.WriteFrameAsync(stream, seal.Seal(PhoneLink.Encode(message)), cancel);
            }
            finally
            {
                _sending.Release();
            }
        }

        public void Close() => stream.Dispose();
    }

    readonly CancellationTokenSource _stop = new();

    /// <summary>Files go to the phone one at a time, so one's parts never mix with another's.</summary>
    readonly SemaphoreSlim _files = new(1, 1);

    /// <summary>A file on its way to the phone, or sent.</summary>
    sealed class Outgoing(string name)
    {
        public string Name { get; } = name;

        /// <summary>Why the phone doesn't take it.</summary>
        public string? Refusal { get; set; }

        /// <summary>Everything went: a refusal after this is told by <see cref="FileRefused"/>.</summary>
        public bool Sent { get; set; }
    }

    /// <summary>The files sent on this connection, by id; each is locked while it is read or changed.</summary>
    readonly ConcurrentDictionary<string, Outgoing> _outgoing = new();

    /// <summary>Phones paired since the start: known at once, before whoever keeps them has saved them.</summary>
    readonly ConcurrentDictionary<string, byte[]> _justPaired = new();
    readonly Lock _gate = new();
    TcpListener? _listener;
    SynchronizationContext? _context;
    Session? _session;

    /// <summary>New phones may pair: only after the user asked for it on the PC.</summary>
    public bool Pairing { get; set; }

    /// <summary>The island's colours, sent to the phone so its island looks the same.</summary>
    public string[]? Colors { get; set; }

    /// <summary>
    /// The id of the PC's notes (<see cref="NotesFile.Id"/>) while notes and copies are kept the same on the phone;
    /// null while they aren't. A connected phone connects again, to hear of a change.
    /// </summary>
    public string? NotesId
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }
            field = value;
            lock (_gate)
            {
                _session?.Close();
            }
        }
    }

    /// <summary>The connected phone takes part in keeping notes and copies the same.</summary>
    public bool Syncs
    {
        get
        {
            lock (_gate)
            {
                return _session is { Syncs: true };
            }
        }
    }

    /// <summary>The port it listens on: <see cref="PhoneLink.Port"/>, or the one given.</summary>
    public int Port { get; private set; }

    /// <summary>Where files from the phone go (Downloads).</summary>
    public string Inbox { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>The name of the phone that is connected now; null for none.</summary>
    public string? Phone { get; private set; }

    public event Action<PairRequest>? PairRequested;

    /// <summary>Pairing ended: with the phone to keep, or null when either side said no, or the phone went.</summary>
    public event Action<PairRequest, PairedPhone?>? PairEnded;

    /// <summary>The phone sent what was copied on it: its name, and the text.</summary>
    public event Action<string, string>? ClipReceived;

    /// <summary>A notification on the phone: the app's name and its text.</summary>
    public event Action<string, string>? NoticeReceived;

    /// <summary>The phone's battery: 0 to 100, and whether it is charging.</summary>
    public event Action<int, bool>? BatteryChanged;

    /// <summary>The phone's part in keeping notes and copies the same: for <see cref="PhoneSync.Take"/>.</summary>
    public event Action<LinkMessage>? SyncReceived;

    /// <summary>A file started arriving from the phone: its name and size.</summary>
    public event Action<string, long>? FileStarted;

    /// <summary>A file from the phone arrived, or didn't.</summary>
    public event Action<FileArrival>? FileArrived;

    /// <summary>The phone didn't keep a file that was sent whole: its name, and why.</summary>
    public event Action<string, string>? FileRefused;

    /// <summary>A phone connected (its name) or the connected one went (null).</summary>
    public event Action<string?>? PhoneChanged;

    /// <summary>Starts listening. Throws a <see cref="SocketException"/> when the port is taken.</summary>
    /// <param name="address">One address of this PC; null for every network it is on.</param>
    public void Start(int port = PhoneLink.Port, IPAddress? address = null)
    {
        _context = SynchronizationContext.Current;
        _listener = new TcpListener(address ?? IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync(_listener, _stop.Token);
    }

    /// <summary>Sends what was copied on the PC to the connected phone. False when none is connected.</summary>
    public bool SendClip(string text)
    {
        Session? session;
        lock (_gate)
        {
            session = _session;
        }
        if (session is null || text.Length == 0)
        {
            return false;
        }
        _ = SendQuietlyAsync(session, new LinkMessage { Type = "clip", Text = Shorten(text) });
        return true;
    }

    /// <summary>Sends the phone a message about notes or copies, if it takes part in that.</summary>
    internal void Send(LinkMessage message)
    {
        Session? session;
        lock (_gate)
        {
            session = _session;
        }
        if (session is { Syncs: true })
        {
            _ = SendQuietlyAsync(session, message);
        }
    }

    /// <summary>
    /// Sends a file to the connected phone, after the ones already going. False when no phone is connected or the
    /// connection went on the way. Throws an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when the file can't be read, or the phone doesn't take it.
    /// </summary>
    public async Task<bool> SendFileAsync(string path, string? mime, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        await _files.WaitAsync(cancel);
        try
        {
            Session? session;
            lock (_gate)
            {
                session = _session;
            }
            if (session is null)
            {
                return false;
            }
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length > PhoneFiles.MaxSize)
            {
                throw new IOException("It is bigger than 8 GB.");
            }
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
            string id = Guid.NewGuid().ToString("N"), name = PhoneFiles.SafeName(Path.GetFileName(path));
            var outgoing = _outgoing[id] = new Outgoing(name);
            try
            {
                await foreach (var message in PhoneFiles.Messages(file, id, name, mime, both.Token))
                {
                    if (RefusalOf(outgoing) is { } why)
                    {
                        throw new IOException(why);
                    }
                    try
                    {
                        await session.SendAsync(message, both.Token);
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
                    {
                        return false; // The connection went, not the file.
                    }
                    progress?.Report(file.Length == 0 ? 1 : (double)file.Position / file.Length);
                }
                lock (outgoing)
                {
                    outgoing.Sent = true;
                    return outgoing.Refusal is { } why ? throw new IOException(why) : true;
                }
            }
            catch (OperationCanceledException)
            {
                await SendQuietlyAsync(session, new LinkMessage { Type = "file-stop", Id = id, Text = "Stopped on the PC." });
                return false;
            }
            catch (IOException) when (RefusalOf(outgoing) is null)
            {
                // It couldn't be read to its end: the phone drops what it has.
                await SendQuietlyAsync(session, new LinkMessage { Type = "file-stop", Id = id, Text = "It couldn't be read on the PC." });
                throw;
            }
        }
        finally
        {
            _files.Release();
        }
    }

    static string? RefusalOf(Outgoing file)
    {
        lock (file)
        {
            return file.Refusal;
        }
    }

    /// <summary>The phone doesn't take a file: sending it ends, or, when all of it went already, the user hears so.</summary>
    void Refuse(Outgoing file, string why)
    {
        lock (file)
        {
            file.Refusal = why;
            if (!file.Sent)
            {
                return;
            }
        }
        Raise(() => FileRefused?.Invoke(file.Name, why));
    }

    /// <summary>A phone was forgotten on the PC: its connection ends now.</summary>
    public void Drop(string phoneId)
    {
        _justPaired.TryRemove(phoneId, out _);
        lock (_gate)
        {
            if (_session?.PhoneId == phoneId)
            {
                _session.Close();
            }
        }
    }

    async Task AcceptAsync(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue; // That one connection failed.
            }
            _ = Task.Run(() => ServeAsync(client, stop), CancellationToken.None);
        }
    }

    async Task ServeAsync(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            try
            {
                var first = PhoneLink.Decode(await ReadAsync(stream, Step, stop) ?? []);
                switch (first?.Type)
                {
                    case "pair":
                        await PairAsync(stream, first, stop);
                        break;
                    case "hello":
                        await ConnectAsync(stream, first, stop);
                        break;
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or InvalidDataException
                or CryptographicException or FormatException or ObjectDisposedException or JsonException or TimeoutException)
            {
                // The phone went, waited too long or sent something else: this connection ends, nothing more.
            }
        }
    }

    async Task PairAsync(Stream stream, LinkMessage pair, CancellationToken stop)
    {
        if (!Pairing || pair is not { Id.Length: > 0, Commit: { } commit })
        {
            await SendAsync(stream, new LinkMessage { Type = "pair-no", Text = "Click Pair a phone in IslandX's settings on the PC first." }, stop);
            return;
        }
        using var key = PhoneLink.NewKey();
        byte[] pcKey = PhoneLink.PublicKey(key), pcNonce = PhoneLink.Nonce();
        await SendAsync(stream, new LinkMessage { Type = "pair-key", Id = pcId, Name = pcName, Key = Base64(pcKey), Nonce = Base64(pcNonce) }, stop);
        if (PhoneLink.Decode(await ReadAsync(stream, Step, stop) ?? []) is not { Type: "pair-open", Key: { } k, Nonce: { } n })
        {
            return;
        }
        byte[] phoneKey = Convert.FromBase64String(k), phoneNonce = Convert.FromBase64String(n);
        if (!PhoneLink.Opens(Convert.FromBase64String(commit), phoneKey, phoneNonce))
        {
            return; // Not the key it committed to: someone in between.
        }
        var (pairedKeyBytes, code) = PhoneLink.Pair(PhoneLink.Agree(key, phoneKey), phoneKey, pcKey, phoneNonce, pcNonce);
        var request = new PairRequest(NameOf(pair.Name), code);
        PairedPhone? kept = null;
        Raise(() => PairRequested?.Invoke(request));
        try
        {
            var phoneSays = ReadAsync(stream, Answer, stop); // The phone's user may answer first.
            bool yes;
            try
            {
                yes = await request.Answered.WaitAsync(Answer, stop);
            }
            catch (TimeoutException)
            {
                yes = false;
            }
            // The phone hears "pair-ok" only once both said yes and the phone is known here, so it can connect at once.
            if (yes && PhoneLink.Decode(await phoneSays ?? []) is { Type: "pair-ok" })
            {
                kept = new PairedPhone(pair.Id!, request.PhoneName, Base64(pairedKeyBytes), DateTimeOffset.Now);
                _justPaired[kept.Id] = pairedKeyBytes;
            }
            await SendAsync(stream, new LinkMessage { Type = kept is not null ? "pair-ok" : "pair-no" }, stop);
        }
        finally
        {
            Raise(() => PairEnded?.Invoke(request, kept));
        }
    }

    async Task ConnectAsync(Stream stream, LinkMessage hello, CancellationToken stop)
    {
        if (hello is not { Id: { } id, Key: { } k, Nonce: { } n } || (pairedKey(id) ?? _justPaired.GetValueOrDefault(id)) is not { } paired)
        {
            await SendAsync(stream, new LinkMessage { Type = "unknown" }, stop);
            return;
        }
        using var key = PhoneLink.NewKey();
        byte[] phoneKey = Convert.FromBase64String(k), phoneNonce = Convert.FromBase64String(n);
        byte[] pcKey = PhoneLink.PublicKey(key), pcNonce = PhoneLink.Nonce();
        await SendAsync(stream, new LinkMessage { Type = "hello", Id = pcId, Name = pcName, Key = Base64(pcKey), Nonce = Base64(pcNonce) }, stop);
        var (toPc, toPhone) = PhoneLink.SessionKeys(paired, PhoneLink.Agree(key, phoneKey), phoneKey, pcKey, phoneNonce, pcNonce);
        using var open = new LinkCipher(toPc);
        using var seal = new LinkCipher(toPhone);
        var session = new Session(id, stream, seal);
        await session.SendAsync(new LinkMessage { Type = "ready", Name = pcName, Colors = Colors, Notes = NotesId }, stop);
        // Only the paired phone can seal this: anything else ends here.
        if (Open(await ReadAsync(stream, Step, stop), open) is not { Type: "ready" } ready)
        {
            return;
        }
        string name = NameOf(ready.Name ?? hello.Name);
        Session? before;
        lock (_gate)
        {
            (before, _session) = (_session, session);
            Phone = name;
        }
        before?.Close(); // The same phone again (a new network), or another one: the newest wins.
        Raise(() => PhoneChanged?.Invoke(name));
        using var inbox = new FileInbox(Inbox);
        inbox.Started += (file, size) => Raise(() => FileStarted?.Invoke(file, size));
        try
        {
            while (Open(await ReadAsync(stream, Idle, stop, PhoneLink.MaxFrame), open) is { } message)
            {
                switch (message.Type)
                {
                    case "clip" when message.Text is { Length: > 0 } text:
                        Raise(() => ClipReceived?.Invoke(name, Shorten(text)));
                        break;
                    case "ping":
                        await session.SendAsync(new LinkMessage { Type = "pong" }, stop);
                        break;
                    case "notice" when message.Text is { Length: > 0 } text:
                        Raise(() => NoticeReceived?.Invoke(NameOf(message.Name), Shorten(text)));
                        break;
                    case "battery" when message.Level is int level:
                        Raise(() => BatteryChanged?.Invoke(Math.Clamp(level, 0, 100), message.Charging == true));
                        break;
                    case "sync" or "note-get" or "note-put" or "note-del" or "copy-get" or "copy-pin" or "copy-del" when NotesId is not null:
                        session.Syncs |= message.Type == "sync";
                        Raise(() => SyncReceived?.Invoke(message));
                        break;
                    case "file-stop" when message.Id is { } sent && _outgoing.TryRemove(sent, out var refused):
                        Refuse(refused, Shorten(message.Text ?? "The phone stopped it."));
                        break;
                    case "file" or "file-part" or "file-end" or "file-stop":
                        if (await inbox.TakeAsync(message, stop) is { } arrival)
                        {
                            if (arrival.Path is null && message.Type != "file-stop")
                            {
                                await session.SendAsync(new LinkMessage { Type = "file-stop", Id = message.Id, Text = $"Not saved on the PC: {arrival.Problem}." }, stop);
                            }
                            Raise(() => FileArrived?.Invoke(arrival));
                        }
                        break;
                }
            }
        }
        finally
        {
            bool gone;
            lock (_gate)
            {
                gone = _session == session;
                if (gone)
                {
                    (_session, Phone) = (null, null);
                    _outgoing.Clear();
                }
            }
            if (gone)
            {
                Raise(() => PhoneChanged?.Invoke(null));
            }
        }
    }

    static LinkMessage? Open(byte[]? frame, LinkCipher cipher) => frame is null || cipher.Open(frame) is not { } plain ? null : PhoneLink.Decode(plain);

    static async Task<byte[]?> ReadAsync(Stream stream, TimeSpan within, CancellationToken stop, int max = PhoneLink.MaxFirstFrame)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(within);
        return await PhoneLink.ReadFrameAsync(stream, timeout.Token, max);
    }

    static Task SendAsync(Stream stream, LinkMessage message, CancellationToken stop) => PhoneLink.WriteFrameAsync(stream, PhoneLink.Encode(message), stop);

    async Task SendQuietlyAsync(Session session, LinkMessage message)
    {
        try
        {
            await session.SendAsync(message, _stop.Token);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
        {
            // The connection just went; its reader notices too.
        }
    }

    void Raise(Action action)
    {
        if (_context is { } context)
        {
            context.Post(_ => action(), null);
        }
        else
        {
            action();
        }
    }

    static string NameOf(string? name) => name?.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 40)] : "Phone";

    static string Shorten(string text) => text.Length > PhoneLink.MaxText ? text[..PhoneLink.MaxText] : text;

    static string Base64(byte[] bytes) => Convert.ToBase64String(bytes);

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Stop();
        lock (_gate)
        {
            _session?.Close();
        }
    }
}
