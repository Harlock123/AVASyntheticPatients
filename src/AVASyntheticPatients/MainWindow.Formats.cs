using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AVASyntheticPatients.Core;

namespace AVASyntheticPatients;

/// <summary>
/// A format's checkbox when the format has file types inside it: ticked for all of them, half for some, clear for
/// none. Clicking it from half ticks them all, as a file manager's does.
/// </summary>
public sealed class GroupCheckBox : CheckBox
{
    protected override Type StyleKeyOverride => typeof(CheckBox);

    protected override void Toggle() => IsChecked = IsChecked != true;
}

/// <summary>
/// The WRITE section: a checkbox per format, All and None, and for a format with file types inside it (X12's 834,
/// 837P…; HL7's ADT, ORU…; the CSV tables) an arrow that opens a checkbox for each. What's chosen is remembered
/// between runs.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The checkboxes for each format's file types, by format and then by file type.</summary>
    public Dictionary<string, Dictionary<string, CheckBox>> PartBoxes { get; } =
        Output.Parts.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(p => p.Key, p => new CheckBox { Content = p.Label, FontSize = 11.5, MinWidth = 78, IsChecked = true }));

    public Dictionary<string, Control> PartPanels { get; } = [];
    public Dictionary<string, TextBlock> PartCounts { get; } = [];
    public Button AllFormatsButton { get; } = SmallButton("All", "Tick every format and every file type.");
    public Button NoFormatsButton { get; } = SmallButton("None", "Clear every format.");

    /// <summary>X12 as one file per transaction (x12/834.x12) rather than a file per transaction and payer, the default.</summary>
    public CheckBox X12OneFileBox { get; } = new() { Content = "One file per transaction", FontSize = 11.5 };

    private bool _syncingFormats;

    private static Button SmallButton(string text, string tip)
    {
        var b = new Button { Content = text, FontSize = 11, Padding = new Thickness(8, 1), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(b, tip);
        return b;
    }

    /// <summary>The WRITE heading with All and None, and the formats under it.</summary>
    private void AddFormatPicker(StackPanel form)
    {
        var heading = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { AllFormatsButton, NoFormatsButton } };
        DockPanel.SetDock(buttons, Dock.Right);
        heading.Children.Add(buttons);
        heading.Children.Add(new TextBlock { Text = "WRITE", Foreground = Look.Heading, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        form.Children.Add(heading);
        AllFormatsButton.Click += (_, _) => SetAllFormats(true);
        NoFormatsButton.Click += (_, _) => SetAllFormats(false);

        foreach (var (key, box) in FormatBoxes)
        {
            ToolTip.SetTip(box, Output.Formats[key]);
            var row = new DockPanel();
            if (!PartBoxes.TryGetValue(key, out var parts))
            {
                row.Children.Add(new Border { Width = 20 });
                row.Children.Add(box);
                form.Children.Add(row);
                box.IsCheckedChanged += (_, _) => FormatsChanged();
                continue;
            }

            var arrow = new Button
            {
                Content = "▸", Width = 20, Padding = new Thickness(0), FontSize = 16, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Look.Heading, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            ToolTip.SetTip(arrow, $"Choose which {key} files to write");
            var count = new TextBlock { Foreground = Look.Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            DockPanel.SetDock(arrow, Dock.Left);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(arrow);
            row.Children.Add(count);
            row.Children.Add(box);
            form.Children.Add(row);

            var panel = new WrapPanel { Margin = new Thickness(44, 0, 0, 6), IsVisible = false };
            foreach (var part in Output.Parts[key])
            {
                var child = parts[part.Key];
                ToolTip.SetTip(child, part.Description);
                child.IsCheckedChanged += (_, _) => { if (!_syncingFormats) { SyncGroup(key); FormatsChanged(); } };
                panel.Children.Add(child);
            }
            if (key == "x12")
            {
                ToolTip.SetTip(X12OneFileBox, "Off (the usual way): a file per transaction and payer, x12/834-SYNBP1.x12, each one interchange addressed to that payer.\n"
                    + "On: x12/834.x12 holds every payer's interchange, one after another, each still addressed to its own payer.");
                X12OneFileBox.IsCheckedChanged += (_, _) => AgentSettings.X12OneFile = X12OneFileBox.IsChecked == true;
            }
            Control shown = key == "x12"
                ? new StackPanel { Margin = panel.Margin, IsVisible = false, Children = { panel, X12OneFileBox } }
                : panel;
            if (key == "x12") { panel.Margin = new Thickness(0); panel.IsVisible = true; }
            form.Children.Add(shown);
            PartPanels[key] = shown;
            PartCounts[key] = count;
            arrow.Click += (_, _) =>
            {
                shown.IsVisible = !shown.IsVisible;
                arrow.Content = shown.IsVisible ? "▾" : "▸";
            };

            box.IsCheckedChanged += (_, _) =>
            {
                if (_syncingFormats) return;
                if (box.IsChecked is bool all)
                {
                    _syncingFormats = true;
                    foreach (var c in parts.Values) c.IsChecked = all;
                    _syncingFormats = false;
                }
                SyncGroup(key);
                FormatsChanged();
            };
            SyncGroup(key);
        }
    }

    /// <summary>A format's checkbox and count from its file types' checkboxes.</summary>
    private void SyncGroup(string key)
    {
        var parts = PartBoxes[key].Values;
        var on = parts.Count(c => c.IsChecked == true);
        _syncingFormats = true;
        FormatBoxes[key].IsChecked = on == parts.Count ? true : on == 0 ? false : null;
        _syncingFormats = false;
        if (PartCounts.TryGetValue(key, out var count))
        {
            count.Text = $"{on} of {parts.Count}";
            count.Foreground = on == 0 ? Look.Dim : on == parts.Count ? Look.Dim : Look.Value;
        }
    }

    private void SetAllFormats(bool on)
    {
        _syncingFormats = true;
        foreach (var box in FormatBoxes.Values) box.IsChecked = on;
        foreach (var c in PartBoxes.Values.SelectMany(p => p.Values)) c.IsChecked = on;
        _syncingFormats = false;
        foreach (var key in PartBoxes.Keys) SyncGroup(key);
        FormatsChanged();
    }

    /// <summary>
    /// The formats chosen on the left, the way Output reads them: "fhir" for a whole format, "x12:834+837P" for some
    /// of its file types.
    /// </summary>
    public List<string> ChosenFormats
    {
        get
        {
            var chosen = new List<string>();
            foreach (var (key, box) in FormatBoxes)
            {
                if (!PartBoxes.TryGetValue(key, out var parts))
                {
                    if (box.IsChecked == true) chosen.Add(key);
                    continue;
                }
                var on = Output.Parts[key].Where(p => parts[p.Key].IsChecked == true).Select(p => p.Key).ToList();
                if (on.Count == parts.Count) chosen.Add(key);
                else if (on.Count > 0) chosen.Add($"{key}:{string.Join("+", on)}");
            }
            return chosen;
        }
    }

    /// <summary>Ticks exactly these formats and file types (as <see cref="ChosenFormats"/> gives them); anything it can't read is left as it is.</summary>
    public void ChooseFormats(IEnumerable<string> formats)
    {
        Dictionary<string, HashSet<string>?> want;
        try { want = Output.Parse(formats); }
        catch (ArgumentException) { return; }
        _syncingFormats = true;
        foreach (var (key, box) in FormatBoxes)
        {
            var set = want.GetValueOrDefault(key);
            var on = want.ContainsKey(key);
            if (PartBoxes.TryGetValue(key, out var parts))
                foreach (var (part, c) in parts) c.IsChecked = on && (set == null || set.Contains(part));
            else box.IsChecked = on;
        }
        _syncingFormats = false;
        foreach (var key in PartBoxes.Keys) SyncGroup(key);
    }

    /// <summary>Remembers the choice; the settings are saved when the window closes.</summary>
    private void FormatsChanged()
    {
        if (_syncingFormats) return;
        AgentSettings.WriteFormats = ChosenFormats;
    }
}
