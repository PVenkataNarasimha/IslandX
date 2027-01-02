// What reading a selection does on this Windows: uia <box|rich|notepad> <length> <selected: 0|1>. The reading is done by a program of its own.
using System.Diagnostics; using System.Windows.Automation; using System.Windows.Automation.Text;
if (args[0] == "read")
{
    var e = AutomationElement.FromHandle(nint.Parse(args[1]));
    if (!e.TryGetCurrentPattern(TextPattern.Pattern, out object p)) { Console.Write("no text pattern "); return 0; }
    var ranges = ((TextPattern)p).GetSelection(); Console.Write($"{ranges.Length} ranges "); Console.Out.Flush();
    if (args[2] == "safe" && ranges.All(r => r.CompareEndpoints(TextPatternRangeEndpoint.Start, r, TextPatternRangeEndpoint.End) == 0)) { Console.Write("empty "); return 0; }
    foreach (var r in ranges) Console.Write($"\"{r.GetText(args[2] == "safe" ? 10000 : int.Parse(args[2]))}\" ");
    return 0;
}
int bad = 0; string me = Environment.ProcessPath!;
var t = new Thread(() =>
{
    foreach (string kind in new[] { "box", "multi", "rich" })
        foreach (bool selected in new[] { false, true })
        {
            TextBoxBase b = kind == "rich" ? new RichTextBox() : new TextBox { Multiline = kind == "multi" };
            var f = new Form { Controls = { b } }; b.Dock = DockStyle.Fill; f.Show(); b.Text = "hello world"; if (selected) b.Select(0, 5);
            nint h = b.Handle;
            foreach (string how in new[] { "10000", "-1", "100", "safe" })
            {
                using var r = Process.Start(new ProcessStartInfo(me, ["read", $"{h}", how]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
                var o = r.StandardOutput.ReadToEndAsync(); var er = r.StandardError.ReadToEndAsync();
                while (!r.HasExited) { Application.DoEvents(); Thread.Sleep(5); }
                if (r.ExitCode != 0) bad++;
                Console.WriteLine($"{Environment.Version} {kind,-6} selected {selected,-5} length {how,-6}: exit {r.ExitCode:x} {o.Result}");
            }
            f.Close();
        }
});
t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); Console.WriteLine($"{bad} ended by an error"); return 0;
