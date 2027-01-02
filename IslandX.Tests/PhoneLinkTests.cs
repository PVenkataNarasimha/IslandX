using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using IslandX.Core;

namespace IslandX.Tests;

public sealed class PhoneLinkTests
{
    static byte[] Run(int first, int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(first + i))];

    // The same inputs and results are in the phone's tests (IslandX.Android, LinkTest.kt), and were checked
    // against a separate HKDF and AES-GCM.
    static readonly byte[] Secret = Run(0x01, 32), PhoneKey = Run(0x40, 65), PcKey = Run(0x80, 65), PhoneNonce = Run(0xA0, 16), PcNonce = Run(0xB0, 16), Fresh = Run(0xC0, 32);

    [Fact]
    public void Keys_AsThePhoneWorksThemOut()
    {
        Assert.Equal("EB979064DF117DFD87ACC6EB41C73809834E8B7375169FB1C74A022186D309EC", Convert.ToHexString(PhoneLink.Commitment(PhoneKey, PhoneNonce)));
        var (key, code) = PhoneLink.Pair(Secret, PhoneKey, PcKey, PhoneNonce, PcNonce);
        Assert.Equal("6993965F9EC0A9E1460E35FE7F0C0C839E8BE218B0BC8A329D224648B672AD37", Convert.ToHexString(key));
        Assert.Equal("871005", code);
        var (toPc, toPhone) = PhoneLink.SessionKeys(key, Fresh, PhoneKey, PcKey, PhoneNonce, PcNonce);
        Assert.Equal("6DA342820C4ECF7769B08E1AD080A79A4267FDE966557F0D8CE355E26D299371", Convert.ToHexString(toPc));
        Assert.Equal("C3109A5C6489AF6C5931155B861C9683D6076BC9C6A057959359D748D2C772D3", Convert.ToHexString(toPhone));
        using var seal = new LinkCipher(toPc);
        byte[] message = "{\"t\":\"clip\",\"text\":\"Hello\"}"u8.ToArray();
        Assert.Equal("8B6019BA9689305B3AAE9E48698D9C3FAD736CF3216A0EA90B46C4887DB693E0DA36C5365C9CF13914D5D8", Convert.ToHexString(seal.Seal(message)));
        Assert.Equal("5761F93AB885EEA12A0932476943C7D41EF6A9CE331FA555C4F886557C78FC084EF3CCA008006703D0915F", Convert.ToHexString(seal.Seal(message)));
    }

    [Fact]
    public void Cipher_RefusesChangedReplayedAndReorderedFrames()
    {
        byte[] key = Run(7, 32);
        using var seal = new LinkCipher(key);
        byte[] first = seal.Seal("one"u8), second = seal.Seal("two"u8);

        using (var open = new LinkCipher(key))
        {
            Assert.Null(open.Open(second)); // Out of order.
            Assert.Equal("one"u8.ToArray(), open.Open(first));
            Assert.Null(open.Open(first)); // Again.
            Assert.Equal("two"u8.ToArray(), open.Open(second));
        }
        using (var open = new LinkCipher(key))
        {
            first[0] ^= 1;
            Assert.Null(open.Open(first));
            Assert.Null(open.Open([1, 2, 3]));
        }
    }

    [Fact]
    public void Agree_BothSidesGetTheSameSecret_AndOtherKeysAreRefused()
    {
        using var a = PhoneLink.NewKey();
        using var b = PhoneLink.NewKey();
        Assert.Equal(PhoneLink.Agree(a, PhoneLink.PublicKey(b)), PhoneLink.Agree(b, PhoneLink.PublicKey(a)));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => PhoneLink.Agree(a, Run(0x04, 65)));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => PhoneLink.Agree(a, [4, 1, 2]));
    }

    [Fact]
    public async Task Frames_RoundTrip_AndATooLongOneIsRefused()
    {
        using var stream = new MemoryStream();
        await PhoneLink.WriteFrameAsync(stream, PhoneLink.Encode(new LinkMessage { Type = "hello", Id = "a", Key = "b", Nonce = "c" }), default);
        Assert.Equal("{\"t\":\"hello\",\"id\":\"a\",\"key\":\"b\",\"nonce\":\"c\"}"u8.ToArray(), stream.ToArray()[4..]);
        stream.Position = 0;
        Assert.Equal(new LinkMessage { Type = "hello", Id = "a", Key = "b", Nonce = "c" }, PhoneLink.Decode((await PhoneLink.ReadFrameAsync(stream, default))!));
        Assert.Null(await PhoneLink.ReadFrameAsync(stream, default)); // The end, between frames.

        using var huge = new MemoryStream([0x7F, 0, 0, 0]);
        await Assert.ThrowsAsync<InvalidDataException>(() => PhoneLink.ReadFrameAsync(huge, default));
        Assert.Null(PhoneLink.Decode("not json"u8.ToArray()));
        Assert.Null(PhoneLink.Decode("{}"u8.ToArray()));
    }

    [Fact]
    public void PhoneBattery_IsToldOnTheWayDownAndWhenFull()
    {
        var battery = new PhoneBattery();
        Assert.Null(battery.Report(15, false)); // The first one is only the starting point.
        Assert.Equal("Phone battery low", battery.Report(10, false));
        Assert.Null(battery.Report(9, false));
        Assert.Null(battery.Report(50, true));
        Assert.Equal("Phone charged", battery.Report(100, true));
        Assert.Null(battery.Report(100, true));
        Assert.Null(battery.Report(21, false));
        Assert.Equal("Phone battery low", battery.Report(20, false));
    }

    /// <summary>phones.json has the pairing keys: nobody else on this computer may read it.</summary>
    [Fact]
    public void PhonesFile_IsForTheUserOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"islandx-phones-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}"); // These have the permissions of their folder; none of that may stay.
            File.WriteAllText(path + ".tmp", "left by a crash");
            IslandJson.WriteFile(path, new PhonesFile { PcId = "pc-1" }, onlyUser: true);

            Assert.Equal("pc-1", JsonSerializer.Deserialize<PhonesFile>(File.ReadAllText(path), IslandJson.Options)!.PcId);
            Assert.False(File.Exists(path + ".tmp"));
            if (OperatingSystem.IsWindows())
            {
                using var user = WindowsIdentity.GetCurrent();
                var rules = new FileInfo(path).GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
                var rule = Assert.IsType<FileSystemAccessRule>(Assert.Single(rules));
                Assert.Equal((user.User, AccessControlType.Allow), (rule.IdentityReference, rule.AccessControlType));
            }
            else
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The server, with a stand-in for the phone that does what the Android app does. It listens on this computer only:
    // a program that listens on the network makes Windows ask the user about its firewall.

    internal sealed class TestPhone(int port) : IDisposable
    {
        readonly TcpClient _client = new("127.0.0.1", port);
        LinkCipher? _seal, _open;

        Stream Stream => _client.GetStream();

        public async Task<LinkMessage?> ReadAsync() => PhoneLink.Decode(await PhoneLink.ReadFrameAsync(Stream, default) ?? []);

        public Task SendAsync(LinkMessage m) => PhoneLink.WriteFrameAsync(Stream, PhoneLink.Encode(m), default);

        public async Task<LinkMessage?> ReadSealedAsync() =>
            await PhoneLink.ReadFrameAsync(Stream, default) is { } frame && _open!.Open(frame) is { } plain ? PhoneLink.Decode(plain) : null;

        public Task SendSealedAsync(LinkMessage m) => PhoneLink.WriteFrameAsync(Stream, _seal!.Seal(PhoneLink.Encode(m)), default);

        /// <summary>Pairs as the phone does; the code it would show, and the key it keeps.</summary>
        public async Task<(string Code, byte[] Key, LinkMessage? Answer)> PairAsync(string id, bool yes)
        {
            using var key = PhoneLink.NewKey();
            byte[] phoneKey = PhoneLink.PublicKey(key), nonce = PhoneLink.Nonce();
            await SendAsync(new LinkMessage { Type = "pair", Id = id, Name = "Test phone", Commit = Convert.ToBase64String(PhoneLink.Commitment(phoneKey, nonce)) });
            var pcSays = await ReadAsync();
            Assert.Equal("pair-key", pcSays!.Type);
            await SendAsync(new LinkMessage { Type = "pair-open", Key = Convert.ToBase64String(phoneKey), Nonce = Convert.ToBase64String(nonce) });
            byte[] pcKey = Convert.FromBase64String(pcSays.Key!);
            var (paired, code) = PhoneLink.Pair(PhoneLink.Agree(key, pcKey), phoneKey, pcKey, nonce, Convert.FromBase64String(pcSays.Nonce!));
            await SendAsync(new LinkMessage { Type = yes ? "pair-ok" : "pair-no" });
            return (code, paired, await ReadAsync());
        }

        /// <summary>Connects as a paired phone; the PC's "ready", or null when it didn't take the phone.</summary>
        public async Task<LinkMessage?> ConnectAsync(string id, byte[] paired)
        {
            using var key = PhoneLink.NewKey();
            byte[] phoneKey = PhoneLink.PublicKey(key), nonce = PhoneLink.Nonce();
            await SendAsync(new LinkMessage { Type = "hello", Id = id, Name = "Test phone", Key = Convert.ToBase64String(phoneKey), Nonce = Convert.ToBase64String(nonce) });
            if (await ReadAsync() is not { Type: "hello" } hello)
            {
                return null;
            }
            byte[] pcKey = Convert.FromBase64String(hello.Key!);
            var (toPc, toPhone) = PhoneLink.SessionKeys(paired, PhoneLink.Agree(key, pcKey), phoneKey, pcKey, nonce, Convert.FromBase64String(hello.Nonce!));
            (_seal, _open) = (new LinkCipher(toPc), new LinkCipher(toPhone));
            var ready = await ReadSealedAsync();
            await SendSealedAsync(new LinkMessage { Type = "ready", Name = "Test phone" });
            return ready;
        }

        public void Dispose()
        {
            _client.Dispose();
            _seal?.Dispose();
            _open?.Dispose();
        }
    }

    static async Task<T> Within<T>(Task<T> task) => await task.WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task Server_PairsWhenBothSayYes_ThenCarriesCopiesBothWays()
    {
        var phones = new Dictionary<string, byte[]>();
        using var server = new PhoneLinkServer("pc-1", "Test PC", id => phones.GetValueOrDefault(id)) { Pairing = true, Colors = ["#000000", "#FFFFFF", "#7FE0C8"] };
        string? shownCode = null;
        var ended = new TaskCompletionSource<PairedPhone?>();
        server.PairRequested += r =>
        {
            shownCode = r.Code;
            r.Answer(true);
        };
        server.PairEnded += (_, p) => ended.TrySetResult(p);
        server.Start(0, IPAddress.Loopback);

        using (var phone = new TestPhone(server.Port))
        {
            var (code, key, answer) = await Within(phone.PairAsync("phone-1", yes: true));
            Assert.Equal("pair-ok", answer?.Type);
            var kept = await Within(ended.Task);
            Assert.NotNull(kept);
            Assert.Equal(code, shownCode); // Both screens showed the same code.
            Assert.Equal(("phone-1", "Test phone"), (kept.Id, kept.Name));
            Assert.Equal(key, Convert.FromBase64String(kept.Key));
            phones[kept.Id] = key;
        }

        var connected = new TaskCompletionSource<string?>();
        var copied = new TaskCompletionSource<string>();
        server.PhoneChanged += name => connected.TrySetResult(name);
        server.ClipReceived += (_, text) => copied.TrySetResult(text);
        using var again = new TestPhone(server.Port);
        var ready = await Within(again.ConnectAsync("phone-1", phones["phone-1"]));
        Assert.Equal(("ready", "Test PC"), (ready?.Type, ready?.Name));
        Assert.Equal(["#000000", "#FFFFFF", "#7FE0C8"], ready!.Colors!);
        Assert.Equal("Test phone", await Within(connected.Task));
        Assert.Equal("Test phone", server.Phone);

        await again.SendSealedAsync(new LinkMessage { Type = "clip", Text = "from the phone" });
        Assert.Equal("from the phone", await Within(copied.Task));
        Assert.True(server.SendClip("from the PC"));
        var clip = await Within(again.ReadSealedAsync());
        Assert.Equal(("clip", "from the PC"), (clip?.Type, clip?.Text));
        await again.SendSealedAsync(new LinkMessage { Type = "ping" });
        Assert.Equal("pong", (await Within(again.ReadSealedAsync()))?.Type);
    }

    [Fact]
    public async Task Server_DoesntPair_UnlessAskedOnThePc_OrWhenTheUserSaysNo()
    {
        using var server = new PhoneLinkServer("pc-1", "Test PC", _ => null);
        var ended = new TaskCompletionSource<PairedPhone?>();
        server.PairRequested += r => r.Answer(false);
        server.PairEnded += (_, p) => ended.TrySetResult(p);
        server.Start(0, IPAddress.Loopback);

        using (var phone = new TestPhone(server.Port))
        {
            await phone.SendAsync(new LinkMessage { Type = "pair", Id = "phone-1", Commit = "AAAA" });
            Assert.Equal("pair-no", (await Within(phone.ReadAsync()))?.Type);
        }

        server.Pairing = true;
        using (var phone = new TestPhone(server.Port))
        {
            var (_, _, answer) = await Within(phone.PairAsync("phone-1", yes: true));
            Assert.Equal("pair-no", answer?.Type);
            Assert.Null(await Within(ended.Task));
        }
    }

    [Fact]
    public async Task Server_RefusesPhonesItDoesntKnow_AndTheWrongKey()
    {
        byte[] paired = Run(9, 32);
        using var server = new PhoneLinkServer("pc-1", "Test PC", id => id == "phone-1" ? paired : null);
        bool connected = false;
        server.PhoneChanged += name => connected |= name is not null;
        server.Start(0, IPAddress.Loopback);

        using (var stranger = new TestPhone(server.Port))
        {
            Assert.Null(await Within(stranger.ConnectAsync("phone-2", paired)));
        }
        using (var impostor = new TestPhone(server.Port))
        {
            // It knows the id but not the key: it can't open the PC's "ready", and the PC doesn't take its own.
            Assert.Null(await Within(impostor.ConnectAsync("phone-1", Run(10, 32))));
            await Within(Task.Delay(200).ContinueWith(_ => true));
            Assert.False(connected);
            Assert.False(server.SendClip("secret"));
        }
    }

    [Fact]
    public async Task Server_CarriesFilesBothWays_AndDropsOneThatChangedOnTheWay()
    {
        byte[] paired = Run(9, 32);
        string inbox = Directory.CreateTempSubdirectory("islandx-inbox").FullName;
        try
        {
            using var server = new PhoneLinkServer("pc-1", "Test PC", id => id == "phone-1" ? paired : null) { Inbox = inbox };
            var arrived = new TaskCompletionSource<FileArrival>();
            server.FileArrived += a => arrived.TrySetResult(a);
            var connected = new TaskCompletionSource<string?>();
            server.PhoneChanged += name => connected.TrySetResult(name);
            server.Start(0, IPAddress.Loopback);
            using var phone = new TestPhone(server.Port);
            await Within(phone.ConnectAsync("phone-1", paired));
            await Within(connected.Task);

            // From the phone: more than one part, under a name with a folder in it.
            byte[] photo = [.. Enumerable.Range(0, PhoneFiles.PartSize * 2 + 100).Select(i => (byte)i)];
            await foreach (var m in PhoneFiles.Messages(new MemoryStream(photo), "f1", "../photo.jpg", "image/jpeg"))
            {
                await phone.SendSealedAsync(m);
            }
            var arrival = await Within(arrived.Task);
            Assert.Equal(Path.Combine(inbox, "photo.jpg"), arrival.Path);
            Assert.Equal(photo, await File.ReadAllBytesAsync(arrival.Path!));

            // A part changed on the way: nothing is kept, and the phone hears so.
            arrived = new TaskCompletionSource<FileArrival>();
            var messages = new List<LinkMessage>();
            await foreach (var m in PhoneFiles.Messages(new MemoryStream(photo), "f2", "photo.jpg", null))
            {
                messages.Add(m);
            }
            messages[1] = messages[1] with { Data = [.. messages[1].Data!.Reverse()] };
            foreach (var m in messages)
            {
                await phone.SendSealedAsync(m);
            }
            Assert.Null((await Within(arrived.Task)).Path);
            Assert.Equal("file-stop", (await Within(phone.ReadSealedAsync()))?.Type);
            Assert.Equal(["photo.jpg"], Directory.GetFiles(inbox).Select(Path.GetFileName));

            // To the phone.
            string video = Path.Combine(inbox, "video.mp4");
            await File.WriteAllBytesAsync(video, photo[..1000]);
            Assert.True(await Within(server.SendFileAsync(video, "video/mp4")));
            var file = await Within(phone.ReadSealedAsync());
            Assert.Equal(("file", "video.mp4", 1000L, "video/mp4"), (file?.Type, file?.Name, file?.Size, file?.Mime));
            Assert.Equal(photo[..1000], (await Within(phone.ReadSealedAsync()))?.Data);
            Assert.Equal("file-end", (await Within(phone.ReadSealedAsync()))?.Type);
        }
        finally
        {
            Directory.Delete(inbox, recursive: true);
        }
    }

    [Fact]
    public async Task Server_StopsSending_WhenThePhoneRefuses_AndTellsALateRefusal()
    {
        byte[] paired = Run(9, 32);
        string path = Path.GetTempFileName();
        try
        {
            using var server = new PhoneLinkServer("pc-1", "Test PC", id => paired);
            var connected = new TaskCompletionSource<string?>();
            server.PhoneChanged += name => connected.TrySetResult(name);
            var refused = new TaskCompletionSource<(string Name, string Why)>();
            server.FileRefused += (name, why) => refused.TrySetResult((name, why));
            server.Start(0, IPAddress.Loopback);
            using var phone = new TestPhone(server.Port);
            await Within(phone.ConnectAsync("phone-1", paired));
            await Within(connected.Task);

            // Too much for the connection's buffers, so the refusal comes while it is being sent.
            const int Parts = 400;
            await File.WriteAllBytesAsync(path, new byte[PhoneFiles.PartSize * Parts]);
            var sending = server.SendFileAsync(path, null);
            var file = await Within(phone.ReadSealedAsync());
            await phone.SendSealedAsync(new LinkMessage { Type = "file-stop", Id = file!.Id, Text = "no room" });
            await phone.SendSealedAsync(new LinkMessage { Type = "ping" });
            int came = 0;
            while (await Within(phone.ReadSealedAsync()) is { Type: "file-part" })
            {
                came++; // Until the pong: by then the server has read the refusal.
            }
            Assert.Equal("no room", (await Assert.ThrowsAsync<IOException>(() => Within(sending))).Message);
            Assert.True(came < Parts, "All of it was sent.");

            // The next one is small: all of it went before the phone answers.
            await File.WriteAllBytesAsync(path, new byte[10]);
            Assert.True(await Within(server.SendFileAsync(path, null)));
            LinkMessage? next;
            do
            {
                next = await Within(phone.ReadSealedAsync());
            }
            while (next is { Type: not "file" });
            await phone.SendSealedAsync(new LinkMessage { Type = "file-stop", Id = next!.Id, Text = "no room" });
            Assert.Equal((Path.GetFileName(path), "no room"), await Within(refused.Task));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Anything on the network can connect: it must not make the PC set a long frame's memory aside.</summary>
    [Fact]
    public async Task AStranger_CannotStartALongFrame()
    {
        using var server = new PhoneLinkServer("pc", "PC", _ => null);
        server.Start(0, IPAddress.Loopback);
        using var stranger = new TcpClient();
        await stranger.ConnectAsync(IPAddress.Loopback, server.Port);
        await stranger.GetStream().WriteAsync(new byte[] { 0, 0x10, 0, 0 }); // "1 MB follows."
        Assert.Equal(0, await Within(stranger.GetStream().ReadAsync(new byte[1]).AsTask())); // Closed at once, not after 15 s.
    }

    [Fact]
    public void SafeName_FitsAFileSystem_InAnyScript()
    {
        Assert.Equal(new string('క', 78) + ".jpg", PhoneFiles.SafeName(new string('క', 150) + ".jpg"));
        Assert.Equal(new string('a', 116) + ".jpg", PhoneFiles.SafeName(new string('a', 150) + ".jpg"));
    }

    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\a\\b.pdf", "b.pdf")]
    [InlineData(".bashrc", "bashrc")]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("NUL", "_NUL")]
    [InlineData("con.tar.gz", "_con.tar.gz")]
    [InlineData("aux .txt", "_aux .txt")]
    [InlineData("com1.jpg", "_com1.jpg")]
    [InlineData("LPT².jpg", "_LPT².jpg")]
    [InlineData("com10.jpg", "com10.jpg")]
    [InlineData("nullable.txt", "nullable.txt")]
    [InlineData("comb.txt", "comb.txt")]
    [InlineData("", "file")]
    [InlineData(null, "file")]
    public void SafeName_KeepsOnlyAName(string? name, string expected) => Assert.Equal(expected, PhoneFiles.SafeName(name));

    [Theory]
    [InlineData("482913 is your OTP for login. Do not share it.", "482913")]
    [InlineData("Your verification code is 123-456", "123456")]
    [InlineData("Use code 7781 to sign in", "7781")]
    [InlineData("G-552901 is your Google verification code.", "552901")]
    [InlineData("Your OTP is 482913.", "482913")]
    [InlineData("Your code:482913, valid for 10 minutes", "482913")]
    [InlineData("OTP for INR 2500 at Amazon is 482913", "482913")]
    [InlineData("OTP for Rs.2500.00 on card XX1234 is 482913", "482913")]
    [InlineData("482913 is the OTP for your card ending 1234", "482913")]
    [InlineData("OTP for the account ending with 1234: 482913.", "482913")]
    [InlineData("Login on 12/04/2026 at 15:30", null)]
    [InlineData("Your login code was used to pay Rs. 2500", null)]
    [InlineData("Paid ₹2500 to Ravi on 12/04", null)]
    [InlineData("Meeting at 1530 tomorrow", null)]
    [InlineData("Your OTP will arrive shortly", null)]
    [InlineData(null, null)]
    public void OneTimeCode_FindsTheCode_OnlyInAMessageAboutOne(string? text, string? code) => Assert.Equal(code, OneTimeCode.Find(text));
}
