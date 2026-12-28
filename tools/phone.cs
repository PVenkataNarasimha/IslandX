#:project ../IslandX.Core/IslandX.Core.csproj
#:property PublishAot=false

// A stand-in for IslandX on the phone, for the checks: pairs with the IslandX that runs on this computer, sends it a
// text, and prints each text copied here until IslandX closes. It does what the Android app does (PcLink.kt).
//
//   islandx phone.pair     (or Settings > Phone > Pair a phone, as on Windows)
//   dotnet run tools/phone.cs "from the phone"

using System.Net.Sockets;
using IslandX.Core;

var me = new LinkMessage { Id = "stand-in", Name = "Test phone" };
byte[] paired;
using (var pc = Open())
{
    using var key = PhoneLink.NewKey();
    byte[] mine = PhoneLink.PublicKey(key), nonce = PhoneLink.Nonce();
    var answer = await Ask(pc, me with { Type = "pair", Commit = Text(PhoneLink.Commitment(mine, nonce)) });
    if (answer.Type != "pair-key")
    {
        Console.WriteLine($"{answer.Type}: {answer.Text}");
        return 1;
    }
    byte[] theirs = Bytes(answer.Key);
    await Write(pc, new() { Type = "pair-open", Key = Text(mine), Nonce = Text(nonce) });
    (paired, string code) = PhoneLink.Pair(PhoneLink.Agree(key, theirs), mine, theirs, nonce, Bytes(answer.Nonce));
    Console.WriteLine($"code: {code}");
    Console.WriteLine($"paired: {(await Ask(pc, new() { Type = "pair-ok" })).Type}");
}

using var link = Open();
using var fresh = PhoneLink.NewKey();
byte[] phoneKey = PhoneLink.PublicKey(fresh), phoneNonce = PhoneLink.Nonce();
var hello = await Ask(link, me with { Type = "hello", Key = Text(phoneKey), Nonce = Text(phoneNonce) });
byte[] pcKey = Bytes(hello.Key);
var (toPc, toPhone) = PhoneLink.SessionKeys(paired, PhoneLink.Agree(fresh, pcKey), phoneKey, pcKey, phoneNonce, Bytes(hello.Nonce));
using var seal = new LinkCipher(toPc);
using var open = new LinkCipher(toPhone);
while (await PhoneLink.ReadFrameAsync(link.GetStream(), default) is { } frame)
{
    var message = PhoneLink.Decode(open.Open(frame) ?? [])!;
    Console.WriteLine($"{message.Type}: {message.Text}");
    if (message.Type == "ready")
    {
        await WriteSealed(new() { Type = "ready", Name = me.Name });
        await WriteSealed(new() { Type = "clip", Text = args[0] });
    }
}
return 0;

static TcpClient Open() => new("127.0.0.1", PhoneLink.Port);

static Task Write(TcpClient pc, LinkMessage message) => PhoneLink.WriteFrameAsync(pc.GetStream(), PhoneLink.Encode(message), default);

Task WriteSealed(LinkMessage message) => PhoneLink.WriteFrameAsync(link.GetStream(), seal.Seal(PhoneLink.Encode(message)), default);

static async Task<LinkMessage> Ask(TcpClient pc, LinkMessage message)
{
    await Write(pc, message);
    return PhoneLink.Decode(await PhoneLink.ReadFrameAsync(pc.GetStream(), default) ?? []) ?? throw new IOException("IslandX closed the connection.");
}

static string Text(byte[] bytes) => Convert.ToBase64String(bytes);

static byte[] Bytes(string? text) => Convert.FromBase64String(text!);
