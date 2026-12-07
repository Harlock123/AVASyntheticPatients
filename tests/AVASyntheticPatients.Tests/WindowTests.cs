using System.IO.Pipelines;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AVASyntheticPatients.Agents;
using AVASyntheticPatients.Agents.Chat;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Mcp;
using AVASyntheticPatients.Tests.Agents;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static AVASyntheticPatients.Tests.Agents.FakeModelServer;

namespace AVASyntheticPatients.Tests;

/// <summary>The window, driven headless: generating, finding patients, a patient's record, the output, checks, statistics and writing files.</summary>
public sealed class WindowTests
{
    private static void Settle(int times = 20)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
    }

    internal static MainWindow Open(int patients = 40, int seed = 11)
    {
        var window = new MainWindow(Pop.Settings(patients, seed));
        window.AgentSettings.ChatOpen = false;
        window.Show();
        Settle();
        return window;
    }

    private static string Text(SelectableTextBlock t) => string.Concat(t.Inlines!.Select(i => i is Run r ? r.Text : "\n"));

    [Fact]
    public void It_starts_with_a_population_and_generates_another_from_the_settings() => HeadlessApp.Run(() =>
    {
        var w = Open();
        try
        {
            Assert.Equal(40, w.Population!.Patients.Count);
            Assert.Equal(40, ((IEnumerable<PatientRow>)w.PatientList.ItemsSource!).Count());
            Assert.Equal(1, w.Patient!.Number);
            Assert.Equal("11", w.SeedBox.Value!.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("2026-11-30", w.AsOfBox.Text);

            w.SeedBox.Value = 99;
            w.PatientsBox.Value = 25;
            w.MinAgeBox.Value = 65;
            w.StateBox.SelectedItem = "TX";
            Assert.True(AgentTests.Wait(w.Generate()));
            Assert.Equal(25, w.Population.Patients.Count);
            Assert.Equal(99, w.Population.Settings.Seed);
            Assert.All(w.Population.Patients, p => Assert.True(p.Person.AgeOn(Pop.AsOf) >= 65));
            Assert.All(w.Population.Patients, p => Assert.Equal("TX", p.Person.Address.State));
            Assert.StartsWith("Made 25 patients (seed 99)", w.txtStatusBar.Text);
            Assert.Equal(Generator.Generate(w.ReadSettings()).Patient(3).Person.Name, w.Population.Patient(3).Person.Name);

            w.AsOfBox.Text = "someday";
            Assert.False(AgentTests.Wait(w.Generate()));
            Assert.Contains("YYYY-MM-DD", w.txtStatusBar.Text);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Patients_are_found_by_what_they_have_and_shown_with_their_record_graphs_and_output() => HeadlessApp.Run(() =>
    {
        var w = Open(120, 3);
        try
        {
            w.ConditionFilter.SelectedItem = Codes.Diabetes.Snomed.Display;
            Settle();
            var diabetics = ((IEnumerable<PatientRow>)w.PatientList.ItemsSource!).ToList();
            Assert.NotEmpty(diabetics);
            Assert.All(diabetics, r => Assert.Contains(r.Patient.Conditions, c => c.Snomed == Codes.Diabetes.Snomed && c.ActiveOn(w.Population!.AsOf)));
            Assert.Contains(" of 120 patients", w.PopulationCount.Text);
            w.InsuranceFilter.SelectedIndex = 1;
            Settle();
            Assert.All((IEnumerable<PatientRow>)w.PatientList.ItemsSource!, r => Assert.Equal(PayerKind.Medicare, r.Patient.CoverageOn(Pop.AsOf)!.Payer.Kind));
            w.InsuranceFilter.SelectedIndex = 0;
            w.FilterBox.Text = diabetics[0].Patient.Person.Mrn;
            Settle();
            Assert.Single((IEnumerable<PatientRow>)w.PatientList.ItemsSource!);
            w.FilterBox.Text = "";
            w.ConditionFilter.SelectedIndex = 0;
            Settle();

            var p = diabetics.Select(r => r.Patient).First(x => x.Observations.Count(o => o.Code == Codes.A1c.Code) >= 2);
            w.Select(p);
            Settle();
            var details = Text(w.Details);
            Assert.Contains(p.Person.Name, details);
            Assert.Contains("Diabetes mellitus type 2", details);
            Assert.Contains("metformin", details);
            Assert.Contains(w.Trends.Children.OfType<TrendChart>(), t => t.Series!.Code == Codes.A1c.Code.Value);
            Assert.Equal(p.Encounters.Count, ((IEnumerable<MainWindow.VisitRow>)w.VisitList.ItemsSource!).Count());

            w.Tabs.SelectedIndex = MainWindow.OutputTab;
            w.OutputFormat.SelectedItem = "hl7-oru";
            Assert.Contains($"PID|1||{p.Person.Mrn}^^^AVASYNTH^MR", w.OutputText.Text);
            w.OutputFormat.SelectedItem = "fhir";
            Assert.Contains("\"resourceType\"", w.OutputText.Text);
            w.OutputFormat.SelectedItem = "x12-837";
            Assert.Contains("CLM*", w.OutputText.Text);
            Assert.Contains("KB", w.OutputNote.Text);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Checks_statistics_and_writing_files() => HeadlessApp.Run(() =>
    {
        var w = Open(15, 4);
        try
        {
            foreach (var box in w.FormatBoxes.Values) box.IsChecked = true;
            AgentTests.Wait(w.RunChecks().ContinueWith(_ => true), 120);
            Assert.Empty(w.Findings);
            Assert.True(w.FilesChecked > 30, $"{w.FilesChecked}");
            Assert.Contains("every one is sound", w.CheckVerdict.Text);

            Assert.True(w.StatisticsPanel.Children.OfType<BarChart>().Count() >= 6);
            Assert.Contains(w.StatisticsPanel.Children.OfType<BarChart>(), c => c.Title.StartsWith("Ages (15 patients", StringComparison.Ordinal));

            var parent = Pop.Folder();
            w.PickFolder = _ => Task.FromResult<string?>(parent);
            var folder = AgentTests.Wait(w.WriteFiles());
            Assert.Equal(Path.Combine(parent, "synthetic-seed4-15"), folder);
            Assert.True(File.Exists(Path.Combine(folder!, "manifest.json")));
            Assert.Equal(15, Directory.GetFiles(Path.Combine(folder!, "fhir")).Length);
            Assert.True(File.Exists(Path.Combine(folder!, "x12", "835-SYNMB1.x12")) || Directory.GetFiles(Path.Combine(folder!, "x12"), "835-*").Length > 0);
            // Again: a new folder beside it, never over the first.
            Assert.Equal(Path.Combine(parent, "synthetic-seed4-15-2"), AgentTests.Wait(w.WriteFiles()));
            foreach (var box in w.FormatBoxes.Values) box.IsChecked = false;
            Assert.Null(AgentTests.Wait(w.WriteFiles()));
            Assert.Contains("Tick at least one format", w.txtStatusBar.Text);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Agents_make_populations_and_show_patients_in_the_window() => HeadlessApp.Run(() =>
    {
        var w = Open(10, 2);
        w.AgentSettings.WorkingFolder = Pop.Folder();
        var bridge = AgentTests.Wait(McpToolBridge.StartAsync(w.Agents.ChatHost(() => w.AgentRoot, () => "Claude")));
        try
        {
            JsonElement Call(string tool, object args)
            {
                var o = AgentTests.Wait(bridge.CallAsync(tool, JsonSerializer.SerializeToElement(args).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())), 60);
                Assert.False(o.IsError, $"{tool}: {o.Text}");
                return JsonDocument.Parse(o.Text).RootElement.Clone();
            }
            Call("generate", new { seed = 5, patients = 30, as_of = "2026-11-30" });
            Settle();
            Assert.Equal(30, w.Population!.Patients.Count);
            Assert.Equal(5, (int)w.SeedBox.Value!.Value);
            Assert.Contains("Claude", w.txtStatusBar.Text);
            Call("show_in_view", new { patient = 7, tab = "output", format = "x12-837" });
            Settle();
            Assert.Equal(7, w.Patient!.Number);
            Assert.Equal(MainWindow.OutputTab, w.Tabs.SelectedIndex);
            Assert.Equal("x12-837", w.OutputFormat.SelectedItem);
            var view = Call("get_view", new { });
            Assert.Equal(7, view.GetProperty("patient").GetInt32());
            Assert.Equal("output", view.GetProperty("tab").GetString());
            Assert.Equal(w.Population.Patient(7).Person.Name, view.GetProperty("name").GetString());
        }
        finally
        {
            AgentTests.Wait(bridge.DisposeAsync().AsTask().ContinueWith(_ => true));
            w.Close();
        }
    });

    [Fact]
    public void Formats_are_chosen_whole_or_by_file_type_and_remembered() => HeadlessApp.Run(() =>
    {
        var w = Open(5, 1);
        try
        {
            void Click(Button b) => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Click(w.NoFormatsButton);
            Assert.Empty(w.ChosenFormats);
            Assert.All(w.PartBoxes.Values.SelectMany(p => p.Values), c => Assert.False(c.IsChecked));
            Click(w.AllFormatsButton);
            Assert.Equal(Output.Formats.Keys, w.ChosenFormats);
            Assert.Equal("11 of 11", w.PartCounts["x12"].Text);

            // Just the 834 and 837P of the X12 files: the X12 box goes half-ticked.
            Click(w.NoFormatsButton);
            Assert.False(w.PartPanels["x12"].IsVisible);
            w.PartBoxes["x12"]["834"].IsChecked = true;
            w.PartBoxes["x12"]["837P"].IsChecked = true;
            Assert.Null(w.FormatBoxes["x12"].IsChecked);
            Assert.Equal("2 of 11", w.PartCounts["x12"].Text);
            Assert.Equal(["x12:837P+834"], w.ChosenFormats);
            Assert.Equal(["x12:837P+834"], w.AgentSettings.WriteFormats);
            if (Environment.GetEnvironmentVariable("FORMATS_PNG") is { Length: > 0 } png)
            {
                var form = (StackPanel)w.PartPanels["x12"].Parent!;
                var row = (DockPanel)form.Children[form.Children.IndexOf(w.PartPanels["x12"]) - 1];
                ((Button)row.Children[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                w.FormatBoxes["fhir"].IsChecked = true;
                ((ScrollViewer)form.Parent!).Offset = new Avalonia.Vector(0, 10000);
                Settle();
                w.CaptureRenderedFrame()?.Save(png);
                Assert.True(w.PartPanels["x12"].IsVisible);
                w.FormatBoxes["fhir"].IsChecked = false;
            }

            // Clicking a half-ticked format ticks all of it; clicking again clears it.
            w.FormatBoxes["x12"].RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Assert.True(w.FormatBoxes["x12"].IsChecked);
            Assert.All(w.PartBoxes["x12"].Values, c => Assert.True(c.IsChecked));
            w.FormatBoxes["x12"].RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Assert.Empty(w.ChosenFormats);

            // X12 as one file per transaction: off unless chosen, and remembered.
            Assert.False(w.X12OneFileBox.IsChecked);
            w.X12OneFileBox.IsChecked = true;
            Assert.True(w.AgentSettings.X12OneFile);
            w.X12OneFileBox.IsChecked = false;

            // A choice put back, as the next run does from the settings.
            w.ChooseFormats(["fhir", "hl7:adt", "csv:patients+claims"]);
            Assert.Equal(["fhir", "hl7:adt", "csv:patients+claims"], w.ChosenFormats);
            Assert.True(w.FormatBoxes["fhir"].IsChecked);
            Assert.Null(w.FormatBoxes["hl7"].IsChecked);
            Assert.False(w.FormatBoxes["x12"].IsChecked);
        }
        finally
        {
            w.ChooseFormats(Output.Formats.Keys.Where(k => k != "fhir-transaction"));
            w.AgentSettings.WriteFormats = null;
            w.Close();
        }
    });

    [Fact]
    public void About_opens_centred_on_the_window_and_ok_closes_it() => HeadlessApp.Run(() =>
    {
        var w = Open(5, 1);
        try
        {
            var shown = w.ShowAbout();
            Settle();
            var about = Assert.Single(w.OwnedWindows.OfType<AboutDialog>());
            Assert.Equal(WindowStartupLocation.CenterOwner, about.WindowStartupLocation);
            Assert.Contains(about.GetVisualDescendants(), v => v is AboutArt);
            Assert.True(about.Ok.IsDefault && about.Ok.IsCancel);
            Assert.Equal(AboutDialog.GuideUrl, about.Guide.NavigateUri?.ToString());
            Assert.True(about.Guide.IsVisible);
            if (Environment.GetEnvironmentVariable("ABOUT_PNG") is { Length: > 0 } png) about.CaptureRenderedFrame()?.Save(png);
            about.Ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle();
            Assert.True(shown.IsCompleted);
            Assert.Empty(w.OwnedWindows);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void F12_opens_and_closes_the_ai_chat() => HeadlessApp.Run(() =>
    {
        var w = new MainWindow();
        w.ChatKeys = (new ApiKeyStore(null, null), new ApiKeyStore(null, null));
        w.AgentSettings.ChatOpen = false;
        w.Show();
        try
        {
            w.Focus();
            w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.F12 });
            Assert.True(w.ChatHolder.IsVisible);
            Assert.True(w.ChatMenuItem.IsChecked);
            Assert.NotNull(w.Chat);
            w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.F12 });
            Assert.False(w.ChatHolder.IsVisible);
        }
        finally { w.Close(); }
    });
}

/// <summary>The window's doors for outside agents: the pipe for <c>AVASyntheticPatients --mcp --attach</c>, and the network door.</summary>
public sealed class LiveAgentTests
{
    [Fact]
    public void An_outside_agent_attaches_through_the_pipe_and_shows_a_patient_in_the_window() => HeadlessApp.Run(() =>
    {
        var root = Pop.Folder();
        var w = new MainWindow(Pop.Settings(12)) { AgentPipe = "avasyntheticpatients-test-" + Guid.NewGuid().ToString("N") };
        w.Show();
        Assert.StartsWith("AI agents may connect", w.SetAllowAgents(true));
        Assert.True(LiveListener.Answers(w.AgentPipe));
        var bridge = new LiveBridge(w.AgentPipe, root);
        Pipe up = new(), down = new();
        var server = McpServer.Create(new StreamServerTransport(up.Reader.AsStream(), down.Writer.AsStream(), "attach"), bridge.Options());
        using var stop = new CancellationTokenSource();
        var serving = Task.Run(() => server.RunAsync(stop.Token));
        var client = AgentTests.Wait(McpClient.CreateAsync(new StreamClientTransport(up.Writer.AsStream(), down.Reader.AsStream())));
        try
        {
            Assert.Contains("live app", client.ServerInstructions);
            var tools = AgentTests.Wait(client.ListToolsAsync().AsTask());
            Assert.Equal(AgentTests.ToolNames.Length, tools.Count);
            var listed = AgentTests.Wait(client.CallToolAsync("list_patients", new Dictionary<string, object?> { ["limit"] = 3 }).AsTask());
            Assert.False(listed.IsError == true, string.Join(" ", listed.Content.OfType<TextContentBlock>().Select(t => t.Text)));
            Assert.Contains(w.Population!.Patient(1).Person.Name, string.Join(" ", listed.Content.OfType<TextContentBlock>().Select(t => t.Text)));
            var shown = AgentTests.Wait(client.CallToolAsync("show_in_view", new Dictionary<string, object?> { ["patient"] = 4, ["tab"] = "patient" }).AsTask());
            Assert.False(shown.IsError == true, string.Join(" ", shown.Content.OfType<TextContentBlock>().Select(t => t.Text)));
            Assert.Equal(4, w.Patient!.Number);
            Assert.Equal(MainWindow.PatientTab, w.Tabs.SelectedIndex);
        }
        finally
        {
            AgentTests.Wait(client.DisposeAsync().AsTask().ContinueWith(_ => true));
            stop.Cancel();
            AgentTests.Wait(serving.ContinueWith(_ => true));
            AgentTests.Wait(bridge.DisposeAsync().AsTask().ContinueWith(_ => true));
            Assert.Equal("AI agents are shut out.", w.SetAllowAgents(false));
            AgentTests.Wait(w.Agents.StopAsync().ContinueWith(_ => true));
            w.Close();
        }
    });

    [Fact]
    public void The_network_door_opens_on_the_settings_and_wants_the_token() => HeadlessApp.Run(() =>
    {
        var w = new MainWindow();
        w.Show();
        try
        {
            Assert.Equal(8782, new AgentSettings().NetworkAgentsPort);
            Assert.Equal(8782, McpCommandLine.NetworkPort);
            Assert.Equal("AVASYNTHETICPATIENTS_MCP_TOKEN", McpCommandLine.TokenVariable);
            w.AgentSettings.AllowNetworkAgents = true;
            w.AgentSettings.NetworkAgentsAddress = "localhost";
            w.AgentSettings.NetworkAgentsPort = 0;
            w.AgentSettings.NetworkAgentsFolder = Pop.Folder();
            Assert.StartsWith("AI agents on other computers may connect", AgentTests.Wait(w.SyncNetworkAsync()));
            using var http = new HttpClient();
            var refused = AgentTests.Wait(http.PostAsync(w.Agents.NetworkUrls.First(), new StringContent("{}", System.Text.Encoding.UTF8, "application/json")));
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, refused.StatusCode);
            w.AgentSettings.Save();
            Assert.DoesNotContain(w.NetworkToken, File.ReadAllText(AgentSettings.Path));
            Assert.StartsWith(AgentSettings.FolderOverride!, AgentSettings.Path);
        }
        finally
        {
            w.AgentSettings.AllowNetworkAgents = false;
            AgentTests.Wait(w.SyncNetworkAsync());
            w.Close();
        }
    });

    [Fact]
    public void The_pipe_name_and_command_line_have_this_programs_names() => HeadlessApp.Run(() =>
    {
        Assert.StartsWith("AVASyntheticPatients-mcp-", LiveProtocol.PipeName);
        Assert.Contains("AVASYNTHETICPATIENTS_MCP_TOKEN", McpCommandLine.Usage);
        Assert.Contains("--generate FOLDER", McpCommandLine.Usage);
        Assert.Contains("--seed N", McpCommandLine.Usage);
        Assert.EndsWith("AVASyntheticPatients", Path.GetDirectoryName(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AVASyntheticPatients", "x")));
        var output = new MemoryStream();
        var log = new StringWriter();
        Assert.Equal(2, AgentTests.Wait(McpCommandLine.RunAsync(["--mcp", "--bogus"], () => throw new InvalidOperationException(), new AVASyntheticPatients.Tests.Agents.AvaloniaThread(), new MemoryStream(), output, log)));
        Assert.Contains("Unknown option --bogus", log.ToString());
        Assert.Equal(0, output.Length);
    });
}

/// <summary>
/// The README's pictures (SYNTH_SHOTS set to a folder): the population, a patient's record with their trends, their
/// output as FHIR and as an 835, the checks, the statistics, and the AI Chat answering on a scripted local model. Off
/// unless SYNTH_SHOTS is set.
/// </summary>
public sealed class Screenshots
{
    private static void Settle(int times = 30)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static void Save(Window w, string path)
    {
        Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(path);
    }

    [Fact]
    public void Main_window() => HeadlessApp.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("SYNTH_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var w = new MainWindow(Pop.Settings(250, 2026)) { Width = 1600, Height = 960 };
        w.AgentSettings.ChatOpen = false;
        w.Show();
        try
        {
            var pop = w.Population!;
            var star = pop.Patients.Where(p => p.Conditions.Any(c => c.Snomed == Codes.Diabetes.Snomed && c.Encounter != null && c.Onset > pop.AsOf.AddYears(-6)) && p.Conditions.Any(c => c.Snomed == Codes.Hypertension.Snomed))
                .OrderByDescending(p => p.Observations.Count(o => o.Code == Codes.A1c.Code)).First();
            w.Select(star);
            Save(w, Path.Combine(dir, "population.png"));
            w.Tabs.SelectedIndex = MainWindow.PatientTab;
            Save(w, Path.Combine(dir, "main-window.png"));
            w.Tabs.SelectedIndex = MainWindow.OutputTab;
            w.OutputFormat.SelectedItem = "fhir";
            Save(w, Path.Combine(dir, "fhir.png"));
            w.OutputFormat.SelectedItem = "hl7-oru";
            Save(w, Path.Combine(dir, "hl7.png"));
            w.OutputFormat.SelectedItem = "x12-835";
            Save(w, Path.Combine(dir, "x12.png"));
            w.Tabs.SelectedIndex = MainWindow.StatisticsTab;
            Save(w, Path.Combine(dir, "statistics.png"));
            foreach (var box in w.FormatBoxes.Values) box.IsChecked = box.Content as string != "ndjson";
            w.SeedBox.Value = 2026;
            w.PatientsBox.Value = 60;
            AgentTests.Wait(w.Generate());
            AgentTests.Wait(w.RunChecks().ContinueWith(_ => true), 300);
            w.Tabs.SelectedIndex = MainWindow.ChecksTab;
            Save(w, Path.Combine(dir, "checks.png"));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Ai_chat() => HeadlessApp.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("SYNTH_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var root = Pop.Folder();
        var w = new MainWindow(Pop.Settings(20, 1)) { Width = 1640, Height = 960 };
        w.ChatKeys = (new ApiKeyStore(null, null), new ApiKeyStore(null, null));
        w.AgentSettings.ChatProvider = "OpenAICompatible";
        w.AgentSettings.ChatServerUrl = "http://localhost:1234/v1";
        w.AgentSettings.ChatServerModel = "qwen3-8b";
        w.AgentSettings.WorkingFolder = root;
        w.Show();
        try
        {
            if (!w.ChatHolder.IsVisible) w.ToggleChat();
            // The model's words are scripted, but what they say is what the tools find: work it out from the same population.
            var pop = Generator.Generate(new Settings { Seed = 835, Patients = 200, DenialRate = 0.15, AsOf = Pop.AsOf });
            var medicare = pop.Patients.SelectMany(p => p.Claims.Select(c => (p, c))).Where(t => t.c.Coverage.Payer.Kind == PayerKind.Medicare).ToList();
            var denied = medicare.Where(t => t.c.Status == ClaimStatus.Denied).ToList();
            var byReason = denied.GroupBy(t => t.c.DenialReason).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {(g.Key == "16" ? "for missing information (CARC 16, remark MA130)" : g.Key == "50" ? "as not medically necessary (CARC 50)" : $"for CARC {g.Key}")}");
            var partly = medicare.Count(t => t.c.Status == ClaimStatus.Paid && t.c.Lines.Any(l => l.Adjustments.Any(a => a.Group == "CO" && a.Reason != Codes.Contractual)));
            var first = denied.First().p.Number;
            var server = new FakeModelServer("http://localhost:1234/v1")
                .Reply(Say("I'll make 200 patients, then find the Medicare claims that were denied."), Call("c1", "generate", new { seed = 835, patients = 200, denial_rate = 0.15, as_of = "2026-11-30" }))
                .Reply(Call("c2", "list_claims", new { status = "denied", payer = "Medicare", limit = 5 }))
                .Reply(Call("c3", "check_output", new { formats = new[] { "x12" } }))
                .Reply(Say("Showing you the first one's remittance."), Call("c4", "show_in_view", new { patient = first, tab = "output", format = "x12-835" }))
                .Reply(Say($"Made 200 patients from seed 835. Medicare denied {denied.Count} claims outright: {string.Join(" and ", byReason)}. Another {partly} were paid with a line denied. Patient {first}'s remittance is on the Output tab.\n\nEvery 837 adds up and every 835 balances. write_files will put them in a folder with the CSV claims tables to check your posting against."));
            var panel = w.Chat!;
            panel.ServerFactory = (_, key) => server.Client(key);
            panel.Input.Text = "Make me test data for our remittance posting: Medicare claims that were denied, of every kind.";
            panel.Send();
            AgentTests.Wait(panel.Running.ContinueWith(_ => true), 120);
            Save(w, Path.Combine(dir, "ai-chat.png"));
            panel.SetupOpen = true;
            Save(w, Path.Combine(dir, "ai-chat-setup.png"));
            panel.SetupOpen = false;
            panel.ToggleTimeline();
            Save(w, Path.Combine(dir, "ai-chat-timeline.png"));
        }
        finally { w.Close(); }
    });
}
