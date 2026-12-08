using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The note editor's toolbar (headings, bullets, checklist, bold, italic, strike), pin, copy and word count.</summary>
public partial class DashboardView
{
    /// <summary>The note's pin was toggled.</summary>
    public event Action<Note>? NotePinToggled;

    void InitNoteTools()
    {
        (string Label, string Name, Func<NoteFormat.Edit> Apply)[] tools =
        [
            ("H1", "Heading", () => Line("# ")),
            ("H2", "Subheading", () => Line("## ")),
            ("•", "Bullet list", () => Line("• ")),
            ("☐", "Checklist", () => Line("[ ] ")),
            ("B", "Bold", () => Wrap("**")),
            ("I", "Italic", () => Wrap("_")),
            ("S", "Strikethrough", () => Wrap("~~")),
        ];
        foreach (var (label, name, apply) in tools)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)Resources["IconButton"],
                FontFamily = FontFamily,
                FontSize = 11.5,
                FontWeight = label == "B" ? FontWeights.Bold : FontWeights.SemiBold,
                FontStyle = label == "I" ? FontStyles.Italic : FontStyles.Normal,
                Width = 26,
                Height = 24,
                ToolTip = name,
            };
            if (label == "S")
            {
                b.Content = new TextBlock { Text = "S", TextDecorations = TextDecorations.Strikethrough };
            }
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) =>
            {
                if (_editing is null)
                {
                    return;
                }
                var e = apply();
                NoteEditor.Text = e.Text; // Raises NoteEdited, which saves.
                NoteEditor.Focus();
                NoteEditor.Select(e.Start, e.Length);
            };
            NoteTools.Children.Add(b);
        }
        NotePinButton.Click += (_, _) =>
        {
            if (_editing is not null)
            {
                NotePinToggled?.Invoke(_editing);
            }
        };
        NoteCopyButton.Click += (_, _) =>
        {
            if (_editing is { Text.Length: > 0 } n)
            {
                try
                {
                    Clipboard.SetText(n.Text);
                    NoteHint.Text = "Copied";
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    NoteHint.Text = "Couldn't copy: the clipboard is busy";
                }
            }
        };
        NoteEditor.TextChanged += (_, _) => UpdateNoteFooter();
    }

    NoteFormat.Edit Line(string prefix) => NoteFormat.ToggleLinePrefix(NoteEditor.Text, NoteEditor.SelectionStart, NoteEditor.SelectionLength, prefix);

    NoteFormat.Edit Wrap(string mark) => NoteFormat.Wrap(NoteEditor.Text, NoteEditor.SelectionStart, NoteEditor.SelectionLength, mark);

    void UpdateNoteFooter()
    {
        int words = NoteFormat.Words(NoteEditor.Text);
        NoteHint.Text = _editing is null ? "" : $"{words} word{(words == 1 ? "" : "s")} · Edited {Ago(DateTimeOffset.Now - _editing.Updated)}";
        NotePinButton.Content = _editing?.Pinned == true ? "" : "";
        NotePinButton.ToolTip = _editing?.Pinned == true ? "Unpin" : "Pin to the top";
        NotePinButton.IsEnabled = NoteCopyButton.IsEnabled = _editing is not null;
        foreach (UIElement b in NoteTools.Children)
        {
            b.IsEnabled = _editing is not null;
        }
    }
}
