using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Mcp;

namespace AVASyntheticPatients;

/// <summary>A row in the population list: a patient and the line shown for them.</summary>
public sealed record PatientRow(PatientRecord Patient, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// The window: the settings on the left, with Generate and Write Files; tabs for the population (found by what people
/// have), a patient (their record, visits and claims beside their results as trend graphs), the output (that patient
/// as FHIR, HL7 v2, X12 or CSV), checks of everything the writers make, and statistics. The AI Chat (F12) docks on the
/// right. Built in code; its controls are reachable from tests.
/// </summary>
public sealed partial class MainWindow : Window
{
    private double _fontSize = Look.FontSize;
    private bool _filling;
    private CancellationTokenSource? _generating;

    // ── settings ──
    public NumericUpDown SeedBox { get; } = Number(1, 0, int.MaxValue, spinner: false);
    public NumericUpDown PatientsBox { get; } = Number(100, 1, 100_000);
    public NumericUpDown MinAgeBox { get; } = Number(0, 0, 110);
    public NumericUpDown MaxAgeBox { get; } = Number(90, 0, 110);
    public TextBox AsOfBox { get; } = new() { Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Watermark = "YYYY-MM-DD" };
    public NumericUpDown YearsBox { get; } = Number(10, 1, 30);
    public ComboBox StateBox { get; } = new() { ItemsSource = Places.States.Keys.ToList(), SelectedItem = "OR", HorizontalAlignment = HorizontalAlignment.Stretch };
    public NumericUpDown MedicaidBox { get; } = Number(18, 0, 100);
    public NumericUpDown UninsuredBox { get; } = Number(6, 0, 100);
    public NumericUpDown DenialBox { get; } = Number(6, 0, 50);
    public Slider IllnessSlider { get; } = new() { Minimum = 0.25, Maximum = 3, Value = 1, TickFrequency = 0.25, IsSnapToTickEnabled = true };
    public TextBlock IllnessText { get; } = new() { Foreground = Look.Dim, FontSize = 11 };
    public Button GenerateButton { get; } = new() { Content = "Generate", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    public Button WriteButton { get; } = new() { Content = "Write Files…", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    public Dictionary<string, CheckBox> FormatBoxes { get; } = Output.Formats.Keys.ToDictionary(k => k, k => Output.Parts.ContainsKey(k)
        ? new GroupCheckBox { Content = k, IsChecked = true, FontSize = 12 }
        : new CheckBox { Content = k, IsChecked = k != "fhir-transaction", FontSize = 12 });

    public TabControl Tabs { get; } = new();
    public TextBlock txtStatusBar { get; } = new() { Foreground = Look.Heading, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    public Border ChatHolder { get; } = new() { Width = 440, IsVisible = false, BorderBrush = Look.Border, BorderThickness = new Thickness(1, 0, 0, 0) };
    /// <summary>Where pictures of the view for agents are drawn: no size, clipped, so nothing shows.</summary>
    public Panel AgentStage { get; } = new() { Width = 0, Height = 0, ClipToBounds = true, IsHitTestVisible = false };
    public MenuItem ChatMenuItem { get; } = new() { Header = "AI _Chat", InputGesture = new KeyGesture(Key.F12), ToggleType = MenuItemToggleType.CheckBox };
    public MenuItem AllowAgentsMenuItem { get; } = new() { Header = "_Allow AI Agents (MCP)", ToggleType = MenuItemToggleType.CheckBox };

    /// <summary>Asks for a folder (title); null when cancelled (tests replace it).</summary>
    public Func<string, Task<string?>> PickFolder { get; set; }

    /// <summary>Asks where to save (title, suggested name); null when cancelled (tests replace it).</summary>
    public Func<string, string, Task<string?>> PickSaveFile { get; set; }

    /// <summary>Asks for a file to open (title); null when cancelled (tests replace it).</summary>
    public Func<string, Task<string?>> PickFile { get; set; }

    /// <summary>The population on show (made here or by an agent).</summary>
    public Population? Population { get; private set; }

    /// <summary>The patient selected, or null.</summary>
    public PatientRecord? Patient { get; private set; }

    public const int PopulationTab = 0, PatientTab = 1, OutputTab = 2, ChecksTab = 3, StatisticsTab = 4;

    public MainWindow() : this(null) { }

    public MainWindow(Settings? start)
    {
        Title = "AVA Synthetic Patients";
        Width = 1440;
        Height = 900;
        MinWidth = 900;
        MinHeight = 520;
        Background = Look.Window;
        PickFolder = AskForFolder;
        PickSaveFile = AskWhereToSave;
        PickFile = AskForFile;

        var root = new DockPanel();
        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        var status = new Border { Child = txtStatusBar, Background = Look.Bar, BorderBrush = Look.Border, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 5) };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        DockPanel.SetDock(ChatHolder, Dock.Right);
        root.Children.Add(ChatHolder);
        DockPanel.SetDock(AgentStage, Dock.Right);
        root.Children.Add(AgentStage);

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("280,4,*") };
        main.Children.Add(BuildSettings());
        var split = new GridSplitter { Background = Look.Border, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(split, 1);
        main.Children.Add(split);
        Grid.SetColumn(Tabs, 2);
        main.Children.Add(Tabs);
        Tabs.ItemsSource = new[]
        {
            new TabItem { Header = "Population", Content = BuildPopulationPage(), FontSize = 14 },
            new TabItem { Header = "Patient", Content = BuildPatientPage(), FontSize = 14 },
            new TabItem { Header = "Output", Content = BuildOutputPage(), FontSize = 14 },
            new TabItem { Header = "Checks", Content = BuildChecksPage(), FontSize = 14 },
            new TabItem { Header = "Statistics", Content = BuildStatisticsPage(), FontSize = 14 },
        };
        Tabs.SelectionChanged += (_, _) => { if (!_filling && Tabs.SelectedIndex == OutputTab) FillOutput(); };
        root.Children.Add(main);
        Content = root;
        KeyDown += OnKey;
        SetUpAgents();
        if (AgentSettings.WriteFormats is { } remembered) ChooseFormats(remembered);
        X12OneFileBox.IsChecked = AgentSettings.X12OneFile;
        UseTheme(AgentSettings.Theme);

        // Start with a population: the one asked for on the command line, else the defaults.
        ShowSettings(start ?? new Settings());
        Use(Generator.Generate(start ?? new Settings()));
    }

    private static NumericUpDown Number(double value, double min, double max, bool spinner = true) => new()
    {
        Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = 1, FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch,
        ShowButtonSpinner = spinner,
    };

    private Menu BuildMenu()
    {
        MenuItem Item(string header, Action click, Key? key = null, KeyModifiers mods = KeyModifiers.Control)
        {
            var m = new MenuItem { Header = header };
            if (key is { } k) m.InputGesture = new KeyGesture(k, mods);
            m.Click += (_, _) => click();
            return m;
        }
        var file = new MenuItem
        {
            Header = "_File",
            ItemsSource = new object[]
            {
                Item("_Generate", () => _ = Generate(), Key.G),
                Item("_Write Files…", () => _ = WriteFiles(), Key.S),
                new Separator(),
                Item("_Open Settings…", () => _ = OpenSettings(), Key.O),
                Item("Save Settings _As…", () => _ = SaveSettings()),
                Item("Export _Statistics…", () => _ = ExportStatistics()),
                new Separator(),
                Item("E_xit", Close),
            },
        };
        var view = new MenuItem
        {
            Header = "_View",
            ItemsSource = new object[]
            {
                Item("_Bigger Text", () => SetFont(_fontSize + 1), Key.OemPlus),
                Item("_Smaller Text", () => SetFont(_fontSize - 1), Key.OemMinus),
                new Separator(),
                ThemeMenu,
            },
        };
        ChatMenuItem.Click += OnToggleChatClick;
        AllowAgentsMenuItem.Click += OnAllowAgentsClick;
        var ai = new MenuItem
        {
            Header = "_AI",
            ItemsSource = new object[]
            {
                ChatMenuItem,
                new Separator(),
                Item("_Working Folder…", () => OnWorkingFolderClick(null, new RoutedEventArgs())),
                new Separator(),
                AllowAgentsMenuItem,
                Item("C_onnect an Agent…", () => _ = ShowConnect()),
            },
        };
        var help = new MenuItem
        {
            Header = "_Help",
            ItemsSource = new object[] { Item("_About", () => _ = ShowAbout()) },
        };
        return new Menu { ItemsSource = new[] { file, view, ai, help }, Background = Look.Bar };
    }

    private Control BuildSettings()
    {
        var form = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10) };
        void Heading(string text) => form.Children.Add(new TextBlock { Text = text, Foreground = Look.Heading, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) });
        void Row(string label, Control c, string? tip = null)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("118,*") };
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Text, FontSize = 12.5 };
            g.Children.Add(l);
            Grid.SetColumn(c, 1);
            g.Children.Add(c);
            if (tip != null) ToolTip.SetTip(g, tip);
            form.Children.Add(g);
        }
        Heading("PEOPLE");
        var dice = new Button { Content = "New", Padding = new Thickness(8, 4), Margin = new Thickness(6, 0, 0, 0) };
        dice.Click += (_, _) => SeedBox.Value = Random.Shared.Next(1, 1_000_000);
        var seedRow = new DockPanel();
        DockPanel.SetDock(dice, Dock.Right);
        seedRow.Children.Add(dice);
        seedRow.Children.Add(SeedBox);
        Row("Seed", seedRow, "The same seed and settings always make the same people.");
        Row("Patients", PatientsBox);
        Row("Youngest", MinAgeBox);
        Row("Oldest", MaxAgeBox);
        Row("State", StateBox, "Their ZIP codes and area codes; towns and streets are made up.");
        Heading("HISTORY");
        Row("As of", AsOfBox, "The generator's today: nothing is later.");
        Row("Years", YearsBox, "Years of visits, results and claims in each record.");
        IllnessSlider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) IllnessText.Text = $"Chronic conditions at {IllnessSlider.Value:0.##}× typical US rates"; };
        IllnessText.Text = "Chronic conditions at 1× typical US rates";
        Row("Illness", IllnessSlider, "1 is typical; 2 doubles the rate of every chronic condition.");
        form.Children.Add(IllnessText);
        Heading("INSURANCE AND CLAIMS");
        Row("Medicaid %", MedicaidBox, "Of people under 65 (children twice as likely).");
        Row("Uninsured %", UninsuredBox, "Of people under 65.");
        Row("Denied %", DenialBox, "Of claims, beyond those for lapsed coverage.");
        GenerateButton.Margin = new Thickness(0, 12, 0, 0);
        GenerateButton.Click += (_, _) => _ = Generate();
        form.Children.Add(GenerateButton);
        AddFormatPicker(form);
        WriteButton.Click += (_, _) => _ = WriteFiles();
        form.Children.Add(WriteButton);
        form.Children.Add(new TextBlock
        {
            Text = "Every person, identifier, address and record is made up: common names, invented towns, 555-01xx phones, Social Security numbers starting with 9.",
            Foreground = Look.Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        return new ScrollViewer { Content = form, Background = Look.Bar };
    }

    // ───────────────────────────── settings ─────────────────────────────

    /// <summary>The settings in the form; an exception saying what's wrong if they don't make sense.</summary>
    public Settings ReadSettings()
    {
        var asOf = DateOnly.TryParseExact(AsOfBox.Text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new ArgumentException("As of is a date written YYYY-MM-DD.");
        var s = new Settings
        {
            Seed = (int)(SeedBox.Value ?? 1), Patients = (int)(PatientsBox.Value ?? 100), MinAge = (int)(MinAgeBox.Value ?? 0), MaxAge = (int)(MaxAgeBox.Value ?? 90),
            AsOf = asOf, Years = (int)(YearsBox.Value ?? 10), State = StateBox.SelectedItem as string ?? "OR",
            MedicaidShare = (double)(MedicaidBox.Value ?? 18) / 100, UninsuredShare = (double)(UninsuredBox.Value ?? 6) / 100,
            DenialRate = (double)(DenialBox.Value ?? 6) / 100, Illness = IllnessSlider.Value,
        };
        return s.Problem() is { } problem ? throw new ArgumentException(problem) : s;
    }

    /// <summary>Puts settings in the form.</summary>
    public void ShowSettings(Settings s)
    {
        SeedBox.Value = s.Seed;
        PatientsBox.Value = s.Patients;
        MinAgeBox.Value = s.MinAge;
        MaxAgeBox.Value = s.MaxAge;
        AsOfBox.Text = s.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        YearsBox.Value = s.Years;
        StateBox.SelectedItem = s.State;
        MedicaidBox.Value = (decimal)Math.Round(s.MedicaidShare * 100, 1);
        UninsuredBox.Value = (decimal)Math.Round(s.UninsuredShare * 100, 1);
        DenialBox.Value = (decimal)Math.Round(s.DenialRate * 100, 1);
        IllnessSlider.Value = s.Illness;
    }

    // ───────────────────────────── generating ─────────────────────────────

    /// <summary>Makes the population the form describes, off the window's thread, and shows it.</summary>
    public async Task<bool> Generate()
    {
        Settings s;
        try
        {
            s = ReadSettings();
        }
        catch (ArgumentException e)
        {
            Say(e.Message);
            return false;
        }
        _generating?.Cancel();
        var cancel = _generating = new CancellationTokenSource();
        GenerateButton.IsEnabled = false;
        var progress = new Progress<int>(n => Say($"Making patients… {n:N0} of {s.Patients:N0}"));
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var population = await Task.Run(() => Generator.Generate(s, progress, cancel.Token), cancel.Token);
            Use(population);
            Say($"Made {s.Patients:N0} patients (seed {s.Seed}) in {clock.Elapsed.TotalSeconds:0.0} s: {population.Patients.Sum(p => p.Encounters.Count):N0} visits, {population.Claims.Count():N0} claims.");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            GenerateButton.IsEnabled = true;
        }
    }

    /// <summary>Shows a population (made here, or by an agent): the list, the first patient, the statistics.</summary>
    public void Use(Population population)
    {
        Population = population;
        ShowSettings(population.Settings);
        Title = $"Seed {population.Settings.Seed}, {population.Settings.Patients:N0} patients - AVA Synthetic Patients";
        FillConditionFilter();
        FillPopulation();
        FillStatistics();
        ClearChecks();
        Select(population.Patients.Count > 0 ? population.Patients[0] : null);
    }

    /// <summary>Selects a patient: their record, their graphs and their output.</summary>
    public void Select(PatientRecord? p)
    {
        Patient = p;
        _filling = true;
        if (PatientList.ItemsSource is IEnumerable<PatientRow> rows) PatientList.SelectedItem = rows.FirstOrDefault(r => r.Patient == p);
        _filling = false;
        FillPatient();
        if (Tabs.SelectedIndex == OutputTab) FillOutput();
    }

    // ───────────────────────────── writing ─────────────────────────────

    /// <summary>Write Files…: the population's files, in a new folder inside the one chosen.</summary>
    public async Task<string?> WriteFiles()
    {
        if (Population is not { } population) return null;
        var formats = ChosenFormats;
        if (formats.Count == 0) { Say("Tick at least one format to write."); return null; }
        var parent = await PickFolder("Choose where to put the new folder of files");
        if (parent == null) return null;
        var name = $"synthetic-seed{population.Settings.Seed}-{population.Settings.Patients}";
        var folder = Path.Combine(parent, name);
        for (var n = 2; Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(); n++) folder = Path.Combine(parent, $"{name}-{n}");
        WriteButton.IsEnabled = false;
        try
        {
            Say($"Writing {string.Join(", ", formats)}…");
            var oneFile = X12OneFileBox.IsChecked == true;
            var written = await Task.Run(() => Output.Write(population, folder, formats, x12OneFile: oneFile));
            Say($"Wrote {written.Count:N0} files to {folder}.");
            return folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't write the files: {e.Message}");
            return null;
        }
        finally
        {
            WriteButton.IsEnabled = true;
        }
    }

    private async Task OpenSettings()
    {
        var path = await PickFile("Open settings (.json)");
        if (path == null) return;
        try
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<Settings>(await File.ReadAllTextAsync(path)) ?? throw new FormatException("The file holds no settings.");
            if (s.Problem() is { } problem) throw new FormatException(problem);
            ShowSettings(s);
            await Generate();
        }
        catch (Exception e) when (e is IOException or FormatException or System.Text.Json.JsonException)
        {
            Say($"Couldn't read the settings: {e.Message}");
        }
    }

    private async Task SaveSettings()
    {
        var path = await PickSaveFile("Save the settings", $"seed{SeedBox.Value:0}.json");
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(ReadSettings(), Core.Writers.FhirWriter.Indented));
            Say($"Saved the settings to {Path.GetFileName(path)}: open them to make the same patients again.");
        }
        catch (ArgumentException e)
        {
            Say(e.Message);
        }
    }

    private async Task<string?> AskForFolder(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private async Task<string?> AskWhereToSave(string title, string suggested)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = suggested, ShowOverwritePrompt = true });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> AskForFile(string title)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private void SetFont(double size)
    {
        _fontSize = Math.Clamp(size, Look.SmallestFont, Look.BiggestFont);
        OutputText.FontSize = _fontSize;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12)
        {
            ToggleChat();
            e.Handled = true;
        }
    }

    // ───────────────────────────── what agents see of the window ─────────────────────────────

    /// <summary>What the window shows, for agents (get_view, checkpoints).</summary>
    internal ViewState CurrentView => new(Patient?.Number ?? 0, ViewState.Tabs[Math.Clamp(Tabs.SelectedIndex, 0, ViewState.Tabs.Count - 1)],
        Tabs.SelectedIndex == OutputTab ? OutputFormat.SelectedItem as string : null);

    /// <summary>Shows what an agent asked for (show_in_view, restore_checkpoint): the patient, the tab, the format.</summary>
    internal void ShowView(ViewState view)
    {
        if (Population is { } p && view.Patient > 0 && view.Patient <= p.Patients.Count) Select(p.Patient(view.Patient));
        if (view.Format is { } f && Output.Views.Contains(f)) OutputFormat.SelectedItem = f;
        var tab = ViewState.Tabs.ToList().IndexOf(view.Tab);
        if (tab >= 0) Tabs.SelectedIndex = tab;
        if (tab == OutputTab) FillOutput();
    }

    /// <summary>A line in the status bar.</summary>
    internal void Say(string text) => txtStatusBar.Text = text;

    /// <summary>Help › About, centred on this window.</summary>
    public Task ShowAbout() => AVASyntheticPatients.Agents.ChatLook.ShowModal(new AboutDialog(), this);
}
