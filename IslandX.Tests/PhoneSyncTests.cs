using System.Net;
using IslandX.Core;

namespace IslandX.Tests;

/// <summary>The PC's part in keeping notes and copies the same on the phone, over a real connection.</summary>
public class PhoneSyncTests
{
    /// <summary>The phone's own tests (NotesTest.kt) have the same values.</summary>
    [Fact]
    public void Hash_AsThePhoneWorksItOut()
    {
        Assert.Equal("LZ3kYkYC7kFbBCBuVzT1W3LRtfIBmlBVUYS374wRDeE=", PhoneSync.Hash("Milk ✓ ünï 😀\r\neggs"));
        Assert.Equal(PhoneSync.Hash("a\nb"), PhoneSync.Hash("a\r\nb"));
        Assert.NotEqual(PhoneSync.Hash("a"), PhoneSync.Hash("a", pinned: true));
    }

    [Fact]
    public void Notes_GetIdsOnce_AndNoTwoTheSame()
    {
        var file = new NotesFile { Id = "", Notes = [new() { Id = null! }, new() { Id = "a" }, new() { Id = "a" }, new() { Id = new string('x', 65) }] }.Normalize();
        Assert.Equal("a", file.Notes[1].Id);
        Assert.Equal(4, file.Notes.Select(n => n.Id).Distinct().Count());
        Assert.All(file.Notes, n => Assert.InRange(n.Id.Length, 1, 64));
        Assert.NotEqual("", file.Id);
        Assert.Equal(file.Notes.Select(n => n.Id), IslandJson.Clone(file).Normalize().Notes.Select(n => n.Id));
    }

    /// <summary>A PC with notes and copies, and a phone that is connected to it and has asked for them.</summary>
    sealed class Linked : IDisposable
    {
        static readonly byte[] Key = new byte[32];

        public NotesFile Notes { get; } = new();
        public ClipboardHistory? Clips { get; set; } = new();
        public PhoneLinkServer Server { get; }
        public PhoneSync Sync { get; }
        public PhoneLinkTests.TestPhone Phone { get; private set; } = null!;
        public LinkMessage? Ready { get; private set; }
        public List<string> Told { get; } = [];

        public Linked(bool syncs = true)
        {
            Server = new("pc-1", "Test PC", _ => Key) { NotesId = syncs ? Notes.Id : null };
            Sync = new(Server, () => Notes, () => Clips);
            Server.SyncReceived += Sync.Take;
            Sync.NoteChanged += n => Told.Add($"changed {n.Id}");
            Sync.NoteDeleted += n => Told.Add($"deleted {n.Id}");
            Sync.ClipsChanged += () => Told.Add("copies");
            Server.Start(0, IPAddress.Loopback);
        }

        public async Task ConnectAsync()
        {
            Phone = new(Server.Port);
            Ready = await Phone.ConnectAsync("phone-1", Key).WaitAsync(TimeSpan.FromSeconds(10));
        }

        public Task SendAsync(LinkMessage m) => Phone.SendSealedAsync(m);

        public async Task<LinkMessage> ReadAsync(string type)
        {
            var m = await Phone.ReadSealedAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(type, m?.Type);
            return m!;
        }

        public async Task<LinkMessage> AskAsync(LinkMessage m, string type)
        {
            await SendAsync(m);
            return await ReadAsync(type);
        }

        public void Dispose()
        {
            Phone?.Dispose();
            Server.Dispose();
        }
    }

    static async Task<Linked> LinkAsync(Action<Linked> before)
    {
        var pc = new Linked();
        before(pc);
        await pc.ConnectAsync();
        await pc.SendAsync(new() { Type = "sync" });
        return pc;
    }

    [Fact]
    public async Task Notes_AreListedAndSent_AndAgainOnlyWhenTheyChanged()
    {
        var note = new Note { Text = "milk\r\neggs", Pinned = true, Updated = DateTimeOffset.FromUnixTimeMilliseconds(1000) };
        using var pc = await LinkAsync(p => p.Notes.Notes.Add(note));
        Assert.Equal(pc.Notes.Id, pc.Ready!.Notes);
        var list = await pc.ReadAsync("notes");
        Assert.Equal([new SyncItem(note.Id, PhoneSync.Hash("milk\neggs", pinned: true))], list.Items!);
        await pc.ReadAsync("copies");

        var got = await pc.AskAsync(new() { Type = "note-get", Ids = [note.Id, "other"] }, "note");
        Assert.Equal((note.Id, "milk\neggs", true, 1000L), (got.Id, got.Text, got.Pinned, got.At));

        pc.Sync.SendNotes(); // The same: nothing goes.
        note.Text = "milk";
        pc.Sync.SendNotes();
        Assert.Equal(PhoneSync.Hash("milk", pinned: true), (await pc.ReadAsync("notes")).Items![0].Hash);
    }

    [Fact]
    public async Task ANoteFromThePhone_IsTaken_UnlessItWasChangedHereToo()
    {
        using var pc = await LinkAsync(_ => { });
        await pc.ReadAsync("notes");
        await pc.ReadAsync("copies");

        // A new one. Its clock is a day ahead: nothing is from the future.
        long later = DateTimeOffset.Now.AddDays(1).ToUnixTimeMilliseconds();
        var answer = await pc.AskAsync(new() { Type = "note-put", Id = "n1", Text = "one", At = later, Ids = [PhoneSync.Hash("one")] }, "notes");
        Assert.Equal(("n1", "n1"), (answer.Id, answer.Items!.Single().Id));
        var note = pc.Notes.Notes.Single();
        Assert.Equal("one", note.Text);
        Assert.True(note.Updated <= DateTimeOffset.Now);

        // Changed on the phone, which knew it as it is.
        await pc.AskAsync(new() { Type = "note-put", Id = "n1", Text = "two", Ids = [PhoneSync.Hash("one"), PhoneSync.Hash("two")] }, "notes");
        Assert.Equal("two", note.Text);

        // Sent again, as after a lost answer: nothing happens. Then changed here as well: it stays.
        await pc.AskAsync(new() { Type = "note-put", Id = "n1", Text = "two", Ids = [PhoneSync.Hash("one")] }, "notes");
        note.Text = "here";
        answer = await pc.AskAsync(new() { Type = "note-put", Id = "n1", Text = "there", Ids = [PhoneSync.Hash("two")] }, "notes");
        Assert.Equal("here", note.Text);
        Assert.Equal(PhoneSync.Hash("here"), answer.Items!.Single().Hash);
        Assert.Equal(["changed n1", "changed n1"], pc.Told);
    }

    [Fact]
    public async Task ANoteDeletedOnThePhone_Goes_UnlessItWasChangedHere()
    {
        using var pc = await LinkAsync(p => p.Notes.Notes.AddRange([new() { Id = "a", Text = "a" }, new() { Id = "b", Text = "b" }]));
        await pc.ReadAsync("notes");
        await pc.ReadAsync("copies");
        pc.Notes.Notes[1].Text = "b, and more";
        await pc.AskAsync(new() { Type = "note-del", Id = "a", Ids = [PhoneSync.Hash("a")] }, "notes");
        var answer = await pc.AskAsync(new() { Type = "note-del", Id = "b", Ids = [PhoneSync.Hash("b")] }, "notes");
        Assert.Equal(("b", "b"), (answer.Id, answer.Items!.Single().Id));
        Assert.Equal(["deleted a"], pc.Told);
    }

    [Fact]
    public async Task TooManyNotes_OrTooLongOnes_AreNotTaken()
    {
        using var pc = await LinkAsync(p => p.Notes.Notes.AddRange(Enumerable.Range(0, NotesFile.MaxNotes - 1).Select(i => new Note { Text = $"{i}" })));
        await pc.ReadAsync("notes");
        await pc.ReadAsync("copies");
        await pc.AskAsync(new() { Type = "note-put", Id = "long", Text = new string('x', NotesFile.MaxLength + 1) }, "notes");
        Assert.Equal(NotesFile.MaxNotes, (await pc.AskAsync(new() { Type = "note-put", Id = "last", Text = new string('ü', NotesFile.MaxLength) }, "notes")).Items!.Count);
        Assert.Equal(NotesFile.MaxNotes, (await pc.AskAsync(new() { Type = "note-put", Id = "more", Text = "more" }, "notes")).Items!.Count);
        // The longest note there can be fits in one message.
        Assert.Equal(NotesFile.MaxLength, (await pc.AskAsync(new() { Type = "note-get", Ids = ["last"] }, "note")).Text!.Length);
    }

    [Fact]
    public async Task CopiedTexts_AreTheSame_WithoutPrivateOnes()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(5000);
        using var pc = await LinkAsync(p =>
        {
            p.Clips!.Add("one", now);
            p.Clips.Add("only here", now, onlyHere: true);
            p.Clips.AddFiles([@"C:\a.txt"], now);
            p.Clips.Add("two\r\nlines", now);
        });
        await pc.ReadAsync("notes");
        string one = PhoneSync.Hash("one"), two = PhoneSync.Hash("two\nlines");
        Assert.Equal([new SyncItem(two, Pinned: false, At: 5000), new SyncItem(one, Pinned: false, At: 5000)], (await pc.ReadAsync("copies")).Items!);

        Assert.Equal("two\nlines", (await pc.AskAsync(new() { Type = "copy-get", Ids = [two, PhoneSync.Hash("only here")] }, "copy")).Text);
        Assert.Equal([one, two], (await pc.AskAsync(new() { Type = "copy-pin", Id = one, Pinned = true }, "copies")).Items!.Select(i => i.Id));
        Assert.Equal([one], (await pc.AskAsync(new() { Type = "copy-del", Id = two }, "copies")).Items!.Select(i => i.Id));
        // What isn't for the phone can't be deleted from it either.
        await pc.AskAsync(new() { Type = "copy-del", Id = PhoneSync.Hash("only here") }, "copies");
        Assert.Equal(3, pc.Clips!.Items.Count);
        Assert.Equal(["copies", "copies"], pc.Told);

        pc.Clips = null; // Turned off.
        pc.Sync.SendClips();
        Assert.Null((await pc.ReadAsync("copies")).Items);
    }

    [Fact]
    public async Task TurnedOff_OrWithAnOlderApp_NothingOfItIsSent()
    {
        using var pc = new Linked(syncs: false);
        pc.Notes.Notes.Add(new() { Id = "a", Text = "a" });
        await pc.ConnectAsync();
        Assert.Null(pc.Ready!.Notes);
        await pc.SendAsync(new() { Type = "sync" });
        await pc.SendAsync(new() { Type = "note-del", Id = "a", Ids = [PhoneSync.Hash("a")] });
        pc.Sync.SendNotes();
        pc.Sync.SendClips();
        await pc.AskAsync(new() { Type = "ping" }, "pong"); // Nothing came before it.
        Assert.Single(pc.Notes.Notes);

        pc.Server.NotesId = pc.Notes.Id; // Turned on: the phone connects again, to hear of it.
        await Assert.ThrowsAnyAsync<Exception>(async () => _ = await pc.Phone.ReadSealedAsync().WaitAsync(TimeSpan.FromSeconds(10)) ?? throw new IOException());
        pc.Phone.Dispose();
        await pc.ConnectAsync();
        Assert.Equal(pc.Notes.Id, pc.Ready!.Notes);
        pc.Sync.SendNotes(); // An older app doesn't ask, and isn't told.
        await pc.AskAsync(new() { Type = "ping" }, "pong");
    }

    [Fact]
    public void PinsKeepThatACopyStaysHere()
    {
        var clips = new ClipboardHistory();
        clips.Add("secret-ish", DateTimeOffset.Now, onlyHere: true);
        clips.Pin(clips.Items[0]);
        var again = new ClipboardHistory();
        again.RestorePins(IslandJson.Clone(clips.SavePins()));
        Assert.True(again.Items.Single().OnlyHere);
    }
}
