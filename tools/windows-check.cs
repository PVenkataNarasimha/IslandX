#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false

// Uses IslandX for Windows as a user does, with the real mouse and keyboard, and looks who has the keyboard after each
// step. For the CI workflow only: it types and clicks, so it does nothing on your own PC.
//
//   dotnet run tools/windows-check.cs <IslandX.exe> <folder for pictures>

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

if (Environment.GetEnvironmentVariable("CI") is null)
{
    Console.WriteLine("Only for CI: this types and clicks.");
    return 2;
}
string exe = Path.GetFullPath(args[0]), pictures = Path.GetFullPath(args[1]);
string data = Directory.CreateTempSubdirectory("islandx-check").FullName;
File.WriteAllText(Path.Combine(data, "settings.json"), "{}"); // Not the first start, which shows the welcome tour.
string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "check, this file.txt");
File.WriteAllText(file, "found");
int failed = 0, middle = Screen.PrimaryScreen!.Bounds.Width / 2;
Process? island = null;

// The app the user is in: a window with a text box.
TextBox box = null!;
Form app = null!;
var ready = new ManualResetEventSlim();
var ui = new Thread(() =>
{
    box = new TextBox { Multiline = true, Dock = DockStyle.Fill };
    app = new Form { Text = "The user's app", StartPosition = FormStartPosition.Manual, Bounds = new(250, 400, 500, 250), Controls = { box } };
    app.Shown += (_, _) => ready.Set();
    Application.Run(app);
}) { IsBackground = true };
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ready.Wait();
ClickApp();
Type("a");
Expect("keys arrive in the user's app", Text, "a");

// The first opening takes the longest, and the user doesn't wait for it.
island = Start();
Expect("starting IslandX leaves the keyboard there", Front, "app");
OpenIsland(Keys.I);
Type("6*7");
Press(Keys.Enter);
Expect("the shortcut, a sum and Enter: the keyboard is there again", Front, "app");
Press(Keys.V, Keys.ControlKey);
Expect("and Ctrl+V pastes the answer", Text, "a42");
Stop();
island = Start();
OpenIsland(Keys.N);
Type("call Ravi");
Press(Keys.Escape);
Expect("a quick note and Esc: the same", Front, "app");
string notes = Path.Combine(data, "notes.json");
Expect("and the note is saved", () => File.Exists(notes) && File.ReadAllText(notes).Contains("call Ravi") ? "yes" : "no", "yes");
// Text selected in the app starts the note. It is read without a copy: that is only for apps that don't show it otherwise.
ClickApp();
app.Invoke(box.SelectAll);
int copies = Win.GetClipboardSequenceNumber();
OpenIsland(Keys.N);
Press(Keys.Escape);
Expect("a quick note of what is selected", () => File.ReadAllText(notes).Contains("a42") ? "yes" : "no", "yes");
Expect("read without a copy", () => Win.GetClipboardSequenceNumber() == copies ? "yes" : "no", "yes");
app.Invoke(() => box.Select(box.TextLength, 0));

// Every page of the dock is drawn once: a file or a part of .NET missing in what is published shows only here.
OpenIsland(Keys.I);
for (var page = Keys.D1; page <= Keys.D9; page++)
{
    Press(page, Keys.ControlKey);
    Thread.Sleep(700);
}
using (Process.Start(new ProcessStartInfo(exe) { Environment = { ["ISLANDX_DATA_DIR"] = data } })) // Opens the settings.
{
    Expect("a second start opens the settings", Title, "IslandX Settings");
}
Press(Keys.F4, Keys.Menu);
string log = Path.Combine(data, "islandx-app.log");
Expect("every page opens without an error", () => island!.HasExited ? "closed" : File.Exists(log) && File.ReadAllText(log) is var text && text.Contains("Unhandled error") ? text : "", "");
ClickApp();

Click(middle, 12);
Win.SetCursorPos(200, 700); // Off the island, or it opens its preview when it closes.
Expect("a click opens the island, with the keyboard", Front, "island");
Type("15% of 240");
Press(Keys.Enter);
Expect("Enter gives it back", Front, "app");
Press(Keys.V, Keys.ControlKey);
Expect("and Ctrl+V pastes this answer, too", Text, "a4236");
Click(middle, 12, right: true);
Expect("a right click opens the island's menu", Front, "island");
Win.SetCursorPos(200, 700);
Press(Keys.Escape);
Expect("Esc gives the keyboard back", Front, "app");
for (int i = 0; i < 5; i++)
{
    Click(middle, 12, right: true); // The mouse leaves at once or after the preview's time, and the menu closes.
    Thread.Sleep(i * 200);
    Win.SetCursorPos(200, 700);
    Thread.Sleep(i * 100);
    Press(Keys.Escape);
    Expect($"no preview stays open behind the menu ({i + 1})", () => Island().Height < 80 ? "yes" : $"{Island()}", "yes");
}

// Dragged to where the user wants it: it stays there, and opens toward where there is room.
var free = Screen.PrimaryScreen.WorkingArea;
var home = Island();
Move("down, near the left", new(middle, 12), new(250, free.Bottom - 120));
Move("from there to the right edge", new(250, free.Bottom - 120), new(free.Right - 5, free.Height / 2 - 40));
var right = Island();
// Under the resting mouse its preview opens. That can be dragged, too.
var held = new Point(right.Left + right.Width / 2, right.Top + right.Height / 2);
Win.SetCursorPos(held.X, held.Y);
Expect("the preview opens", () => Island().Height > 2 * right.Height ? "yes" : "no", "yes");
Move("out of the preview, to the bottom", held, new(middle + 150, free.Bottom - 2));
Picture("at-the-bottom");
var lowest = Island();
Stop();
island = Start();
Expect("after a restart it is there again", () => Near(Island(), lowest) ? "yes" : $"{Island()}, not {lowest}", "yes");
Drag(new(lowest.Left + lowest.Width / 2, lowest.Top + lowest.Height / 2), new(middle + 9, 15));
Win.SetCursorPos(200, 700);
string settings = Path.Combine(data, "settings.json");
Expect("back near the top's middle, it is as if never moved", () => File.ReadAllText(settings).Contains("\"Place\": null") && Near(Island(), home) ? "yes" : $"{Island()}", "yes");

// What opens takes the keyboard. Closed again, it goes to the user's app, not to the closed island.
int explorers = Process.GetProcessesByName("explorer").Length;
Open("check, this", "check, this file");
Stop();
File.Delete(Path.Combine(data, "apps.json")); // As the first time: no list of the apps yet.
island = Start();
Open("notepad", "notepad");
Open("notepad", "notepad");
Expect("no Explorer more than before", () => Process.GetProcessesByName("explorer").Length <= explorers ? "yes" : "no", "yes");
Expect("nothing of all that was typed into the user's app", Text, "a4236");
Stop();

// The slimmest island: the mouse is off it at once. And back again with the menu, whose third line that is.
File.WriteAllText(settings, """{ "SettingsVersion": 6, "Shape": "Line", "Trigger": "Click" }""");
island = Start();
Expect("the line is there, without a message", () => Island().Height < 40 ? "yes" : $"{Island()}", "yes");
home = Island();
Drag(new(middle, 2), new(300, 500));
Win.SetCursorPos(200, 60);
Expect("a line dragged straight off: it is there", () => Island() is { Height: > 0 and < 80 } at && at.Contains(300, 500) ? "yes" : $"{Island()}", "yes");
Picture("line-dragged");
Click(300, 500, right: true);
Expect("its menu opens", Front, "island");
Press(Keys.Down);
Press(Keys.Down);
Press(Keys.Down);
Press(Keys.Enter);
Win.SetCursorPos(200, 60);
Expect("Reset position puts it back", () => Near(Island(), home) ? "yes" : $"{Island()}, not {home}", "yes");
Stop();
Console.WriteLine(failed == 0 ? "All fine." : $"{failed} checks failed.");
return failed;

// A closed island is dragged by its middle; then it is used there with a click.
void Move(string what, Point from, Point to)
{
    Drag(from, to);
    Win.SetCursorPos(200, 60); // Off the island, or it opens its preview.
    Expect($"dragged {what}: it is there", () => Island() is { Height: > 0 and < 80 } at && at.Contains(Math.Clamp(to.X, free.Left + 20, free.Right - 20), Math.Clamp(to.Y, 20, free.Bottom - 20)) ? "yes" : $"{Island()}", "yes");
    Expect("and the keyboard is the user's app's", Front, "app");
    var closed = Island();
    Click(closed.Left + closed.Width / 2, closed.Top + closed.Height / 2);
    Win.SetCursorPos(200, 60);
    Expect("a click opens it there, with the keyboard", Front, "island");
    // The mouse also finds its shadow, 12 wide.
    Expect("all of it on the screen", () => Island() is { Width: >= 700, Height: >= 440 } open && Rectangle.Inflate(free, 13, 13).Contains(open) ? "yes" : $"{Island()} in {free}", "yes");
    Picture("open-" + what.Replace(' ', '-').Replace(",", ""));
    Press(Keys.Escape);
    Expect("closed again, it is where it was", () => Near(Island(), closed) ? "yes" : $"{Island()}, not {closed}", "yes");
}

void Drag(Point from, Point to)
{
    Win.SetCursorPos(from.X, from.Y);
    Thread.Sleep(60);
    Win.Mouse(0x2);
    for (int i = 1; i <= 20; i++)
    {
        Thread.Sleep(15);
        Win.SetCursorPos(from.X + (to.X - from.X) * i / 20, from.Y + (to.Y - from.Y) * i / 20);
    }
    Thread.Sleep(100);
    Win.Mouse(0x4);
    Thread.Sleep(60);
}

// The part of the screen where the island takes the mouse: what is see-through lets it through.
Rectangle Island()
{
    var found = Rectangle.Empty;
    for (int y = 0; y < Screen.PrimaryScreen!.Bounds.Height; y += 3)
    {
        for (int x = 0; x < Screen.PrimaryScreen.Bounds.Width; x += 3)
        {
            Win.GetWindowThreadProcessId(Win.WindowFromPoint(new() { X = x, Y = y }), out int id);
            if (id == island!.Id)
            {
                found = found.IsEmpty ? new(x, y, 3, 3) : Rectangle.Union(found, new(x, y, 3, 3));
            }
        }
    }
    return found;
}

// Its width goes with what it shows.
static bool Near(Rectangle a, Rectangle b) => Math.Abs(a.Top - b.Top) <= 4 && Math.Abs(a.Height - b.Height) <= 4 && Math.Abs(a.Left + a.Right - b.Left - b.Right) <= 12;

void Open(string text, string name)
{
    OpenIsland(Keys.I);
    Type(text);
    Press(Keys.Enter); // Right after the last letter.
    if (Expect($"\"{text}\" and Enter: it opens in front", () => Front() is var front && front.Contains(name, StringComparison.OrdinalIgnoreCase) ? "yes" : front, "yes"))
    {
        Press(Keys.F4, Keys.Menu);
        Expect("closed again, the keyboard is the user's app's", Front, "app");
    }
}

// With its shortcut. The typing starts as soon as the island has the keyboard.
void OpenIsland(Keys key)
{
    ClickApp();
    Press(key, Keys.ControlKey, Keys.Menu);
    for (int i = 0; i < 500 && Front() != "island"; i++)
    {
        Thread.Sleep(10);
    }
}

// "app", "island", or the program and its title.
string Front()
{
    Win.GetWindowThreadProcessId(Win.GetForegroundWindow(), out int id);
    try
    {
        using var program = Process.GetProcessById(id);
        return id == Environment.ProcessId ? "app" : id == island?.Id ? "island" : $"{program.ProcessName}: {Title()}";
    }
    catch (ArgumentException)
    {
        return "nothing";
    }
}

string Title()
{
    var title = new StringBuilder(200);
    Win.GetWindowTextW(Win.GetForegroundWindow(), title, title.Capacity);
    return title.ToString();
}

// Waits for it, as a slow machine can be late. Then it must stay so.
bool Expect(string what, Func<string> look, string expected)
{
    var clock = Stopwatch.StartNew();
    while (look() != expected && clock.ElapsedMilliseconds < 20_000)
    {
        Thread.Sleep(20);
    }
    long after = clock.ElapsedMilliseconds;
    Thread.Sleep(700);
    string found = look();
    if (found == expected)
    {
        Console.WriteLine($"ok: {what} ({after} ms)");
        return true;
    }
    failed++;
    Console.WriteLine("TRACE\n" + (File.Exists(Path.Combine(data, "trace.txt")) ? string.Join("\n", File.ReadAllLines(Path.Combine(data, "trace.txt")).TakeLast(40)) : "none"));
    Console.WriteLine($"::error::Failed: {what}. It is \"{found}\", not \"{expected}\".");
    Picture($"failed-{failed}");
    return false;
}

void Picture(string name)
{
    var screen = Screen.PrimaryScreen!.Bounds;
    using var picture = new Bitmap(screen.Width, screen.Height);
    using (var on = Graphics.FromImage(picture))
    {
        on.CopyFromScreen(screen.Location, default, screen.Size);
    }
    Directory.CreateDirectory(pictures);
    picture.Save(Path.Combine(pictures, $"{name}.png"), ImageFormat.Png);
}

Process Start()
{
    var started = Process.Start(new ProcessStartInfo(exe) { Environment = { ["ISLANDX_DATA_DIR"] = data } })!;
    for (int i = 0; i < 300 && !Win.ShowsWindow(started.Id); i++)
    {
        Thread.Sleep(100);
    }
    Thread.Sleep(2500);
    return started;
}

void Stop()
{
    using var exit = Process.Start(exe, "--exit");
    Expect("IslandX closes when asked", () => island!.HasExited ? "yes" : "no", "yes");
}

string Text() => app.Invoke(() => box.Text);

// With a click, as a user does it: Windows lets no program put itself in front. A window of the system's own can lie over it.
void ClickApp()
{
    for (int i = 0; i < 10 && Front() != "app"; i++)
    {
        app.Invoke(() => app.TopMost = true);
        Click(500, 550);
        Thread.Sleep(300);
        app.Invoke(() => app.TopMost = false);
    }
}

void Type(string text)
{
    foreach (char c in text)
    {
        short key = Win.VkKeyScanW(c);
        Press((Keys)(key & 0xFF), (key & 0x100) != 0 ? [Keys.ShiftKey] : []);
    }
}

void Press(Keys key, params Keys[] held)
{
    foreach (var k in held)
    {
        Win.Key(k, up: false);
    }
    Win.Key(key, up: false);
    Thread.Sleep(40);
    Win.Key(key, up: true);
    foreach (var k in held.Reverse())
    {
        Win.Key(k, up: true);
    }
    Thread.Sleep(20);
}

void Click(int x, int y, bool right = false)
{
    Win.SetCursorPos(x, y);
    Thread.Sleep(60);
    Win.Mouse(right ? 0x8 : 0x2);
    Thread.Sleep(40);
    Win.Mouse(right ? 0x10 : 0x4);
    Thread.Sleep(60);
}

static class Win
{
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public int Kind; public Union Data; }

    [StructLayout(LayoutKind.Explicit)]
    struct Union { [FieldOffset(0)] public MouseData Mouse; [FieldOffset(0)] public KeyData Key; }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseData { public int X, Y, Wheel, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyData { public ushort Key, Scan; public int Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Place { public int X, Y; }

    delegate bool EachWindow(nint window, nint more);

    public static void Key(Keys key, bool up) =>
        Send(new() { Kind = 1, Data = new() { Key = new() { Key = (ushort)key, Scan = (ushort)MapVirtualKeyW((int)key, 0), Flags = up ? 2 : 0 } } });

    public static void Mouse(int flags) => Send(new() { Data = new() { Mouse = new() { Flags = flags } } });

    static void Send(Input input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1)
        {
            throw new InvalidOperationException("Windows doesn't take keys and clicks here.");
        }
    }

    public static bool ShowsWindow(int program)
    {
        bool found = false;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int id);
            found |= id == program && IsWindowVisible(window);
            return !found;
        }, 0);
        return found;
    }

    [DllImport("user32.dll")] static extern int SendInput(int count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern int MapVirtualKeyW(int key, int to);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, nint more);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(nint window, out int program);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint window, StringBuilder text, int most);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(Place at);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern short VkKeyScanW(char c);
}
