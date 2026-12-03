using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using AVASyntheticPatients.Core;

namespace AVASyntheticPatients;

/// <summary>The tabs: population, patient, output, checks and statistics.</summary>
public sealed partial class MainWindow
{
    public sealed record VisitRow(Encounter Encounter, string Text, bool Denied);
    public sealed record FindingRow(Finding Finding, string Text);

    public ListBox PatientList { get; } = new() { Background = Look.Sheet };
    public TextBox FilterBox { get; } = new() { Watermark = "Name or MRN", MinWidth = 220 };
    public ComboBox ConditionFilter { get; } = new() { MinWidth = 180 };
    public ComboBox InsuranceFilter { get; } = new() { ItemsSource = new[] { "Any insurance", "Medicare", "Medicaid", "Commercial", "Uninsured" }, SelectedIndex = 0 };
    public TextBlock PopulationCount { get; } = new() { Foreground = Look.Heading, VerticalAlignment = VerticalAlignment.Center };
    public SelectableTextBlock Details { get; } = new() { Foreground = Look.Text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8) };
    public ListBox VisitList { get; } = new() { Background = Look.Sheet };
    public WrapPanel Trends { get; } = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
    public ComboBox OutputFormat { get; } = new() { ItemsSource = Output.Views, SelectedItem = "fhir", MinWidth = 180 };
    public SelectableTextBlock OutputText { get; } = new() { FontFamily = Look.Mono, FontSize = Look.FontSize, Foreground = Look.Text, Margin = new Thickness(10), TextWrapping = TextWrapping.NoWrap };
    public TextBlock OutputNote { get; } = new() { Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    public Button CheckButton { get; } = new() { Content = "Check Everything" };
    public ListBox CheckResults { get; } = new() { Background = Look.Sheet };
    public TextBlock CheckVerdict { get; } = new() { Foreground = Look.Heading, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    public WrapPanel StatisticsPanel { get; } = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };

    /// <summary>The findings the last check found, and how many files it checked.</summary>
    public List<Finding> Findings { get; private set; } = [];
    public int FilesChecked { get; private set; }

    // ───────────────────────────── population ─────────────────────────────

    private Control BuildPopulationPage()
    {
        FilterBox.TextChanged += (_, _) => FillPopulation();
        ConditionFilter.SelectionChanged += (_, _) => FillPopulation();
        InsuranceFilter.SelectionChanged += (_, _) => FillPopulation();
        PatientList.ItemTemplate = new FuncDataTemplate<PatientRow>((r, _) => r == null ? new TextBlock() : new TextBlock { Text = r.Text, FontFamily = Look.Mono, FontSize = 12, Foreground = Look.Text });
        PatientList.SelectionChanged += (_, _) => { if (!_filling && PatientList.SelectedItem is PatientRow r) Select(r.Patient); };
        PatientList.DoubleTapped += (_, _) => { if (PatientList.SelectedItem is PatientRow) Tabs.SelectedIndex = PatientTab; };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10), Children = { FilterBox, ConditionFilter, InsuranceFilter, PopulationCount } };
        var page = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(PatientList);
        return page;
    }

    private void FillConditionFilter()
    {
        _filling = true;
        var keep = ConditionFilter.SelectedItem as string;
        var items = new List<string> { "Any condition" };
        items.AddRange(Codes.All.Select(k => k.Snomed.Display));
        ConditionFilter.ItemsSource = items;
        ConditionFilter.SelectedItem = keep != null && items.Contains(keep) ? keep : items[0];
        _filling = false;
    }

    /// <summary>Shows the patients that match the filters.</summary>
    public void FillPopulation()
    {
        if (_filling || Population is not { } pop) return;
        var today = pop.Settings.AsOf;
        var asOf = pop.AsOf;
        IEnumerable<PatientRecord> found = pop.Patients;
        if (FilterBox.Text?.Trim() is { Length: > 0 } text)
            found = found.Where(p => p.Person.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Person.Mrn.Contains(text, StringComparison.Ordinal));
        if (ConditionFilter.SelectedIndex > 0 && Codes.All[ConditionFilter.SelectedIndex - 1] is var k)
            found = found.Where(p => p.Conditions.Any(c => c.Snomed == k.Snomed && (!k.Chronic || c.ActiveOn(asOf))));
        found = InsuranceFilter.SelectedIndex switch
        {
            1 => found.Where(p => p.CoverageOn(today)?.Payer.Kind == PayerKind.Medicare),
            2 => found.Where(p => p.CoverageOn(today)?.Payer.Kind == PayerKind.Medicaid),
            3 => found.Where(p => p.CoverageOn(today)?.Payer.Kind == PayerKind.Commercial),
            4 => found.Where(p => p.CoverageOn(today) == null),
            _ => found,
        };
        var rows = found.Select(p => new PatientRow(p,
            $"{p.Number,5}  {Cut(p.Person.Name, 26),-26} {p.Person.AgeOn(today),3} {(p.Person.Sex == Sex.Female ? "F" : "M")}  {p.Person.Mrn}  {Cut(p.CoverageOn(today)?.Payer.Name ?? "Uninsured", 22),-22} {string.Join(", ", p.ActiveProblems(asOf).Select(c => c.Snomed.Display))}")).ToList();
        _filling = true;
        PatientList.ItemsSource = rows;
        PatientList.SelectedItem = rows.FirstOrDefault(r => r.Patient == Patient);
        _filling = false;
        PopulationCount.Text = rows.Count == pop.Patients.Count ? $"{rows.Count:N0} patients" : $"{rows.Count:N0} of {pop.Patients.Count:N0} patients";
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..(n - 1)] + "…" : s;

    // ───────────────────────────── patient ─────────────────────────────

    private Control BuildPatientPage()
    {
        VisitList.ItemTemplate = new FuncDataTemplate<VisitRow>((r, _) => r == null ? new TextBlock() : new TextBlock { Text = r.Text, FontFamily = Look.Mono, FontSize = 11.5, Foreground = r.Denied ? Look.Warning : Look.Text });
        var left = new Grid { RowDefinitions = new RowDefinitions("5*,4,4*") };
        left.Children.Add(new ScrollViewer { Content = Details, Background = Look.Card });
        var split = new GridSplitter { Background = Look.Border, ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(split, 1);
        left.Children.Add(split);
        var visitsTitle = new TextBlock { Text = "VISITS, NEWEST FIRST   (orange: a claim denied in whole or part)", Foreground = Look.Heading, FontSize = 11, Margin = new Thickness(10, 6, 10, 2) };
        var visits = new DockPanel();
        DockPanel.SetDock(visitsTitle, Dock.Top);
        visits.Children.Add(visitsTitle);
        visits.Children.Add(VisitList);
        Grid.SetRow(visits, 2);
        left.Children.Add(visits);
        var trendsTitle = new TextBlock { Text = "RESULTS OVER TIME   (shaded: reference range · orange: out of range)", Foreground = Look.Heading, FontSize = 11, Margin = new Thickness(10, 6, 10, 0) };
        var right = new DockPanel();
        DockPanel.SetDock(trendsTitle, Dock.Top);
        right.Children.Add(trendsTitle);
        right.Children.Add(new ScrollViewer { Content = Trends });
        var page = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,4,6*") };
        page.Children.Add(left);
        var vsplit = new GridSplitter { Background = Look.Border, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(vsplit, 1);
        page.Children.Add(vsplit);
        Grid.SetColumn(right, 2);
        page.Children.Add(right);
        return page;
    }

    private void FillPatient()
    {
        Trends.Children.Clear();
        if (Patient is not { } p || Population is not { } pop)
        {
            Details.Inlines?.Clear();
            VisitList.ItemsSource = null;
            return;
        }
        var asOf = pop.AsOf;
        var today = pop.Settings.AsOf;
        string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var inl = Details.Inlines!;
        inl.Clear();
        void Head(string s) { inl.Add(new LineBreak()); inl.Add(new Run(s) { Foreground = Look.Accent, FontWeight = FontWeight.Bold, FontSize = 11.5 }); inl.Add(new LineBreak()); }
        void Line(string s, IBrush? colour = null) { inl.Add(new Run(s) { Foreground = colour ?? Look.Text }); inl.Add(new LineBreak()); }
        var person = p.Person;
        inl.Add(new Run($"{p.Number}. {person.Name}") { FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Look.Text });
        inl.Add(new LineBreak());
        Line($"{person.Sex}, {person.AgeOn(today)} (born {person.BirthDate:yyyy-MM-dd}) · MRN {person.Mrn} · SSN {person.Ssn}", Look.Dim);
        Line($"{person.Address.Line}, {person.Address.City}, {person.Address.State} {person.Address.Zip} · {person.Phone} · {person.Email}", Look.Dim);
        Line($"{person.Race.Display}, {person.Ethnicity.Display} · {(person.Language == "es" ? "Spanish" : "English")} · {p.SmokingStatus.Display}", Look.Dim);
        Line($"Dr. {p.Pcp.Name} ({p.Pcp.Specialty}), {p.Clinic.Name}", Look.Dim);
        Head("INSURANCE");
        foreach (var c in p.Coverages) Line($"{c.Payer.Name}, {c.Plan} · member {c.MemberId} · {c.Start:yyyy-MM-dd} to {(c.End is { } e ? e.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "now")}");
        if (p.Coverages.Count == 0) Line("Uninsured: visits are self-pay.", Look.Dim);
        Head("PROBLEMS");
        foreach (var c in p.Conditions.Where(c => c.Chronic || c.Snomed == Codes.HeartAttack.Snomed || c.Snomed == Codes.Pregnancy.Snomed))
            Line($"{c.Snomed.Display} ({c.Icd10.Value}) · {D(c.Onset)}{(c.Resolved is { } r && r <= asOf ? $" to {D(r)}" : "")}", c.ActiveOn(asOf) ? Look.Text : Look.Dim);
        var acute = p.Conditions.Count(c => !c.Chronic && c.Snomed != Codes.HeartAttack.Snomed && c.Snomed != Codes.Pregnancy.Snomed);
        if (acute > 0) Line($"and {acute} acute illness{(acute == 1 ? "" : "es")} (colds, strep, ear infections, sprains)", Look.Dim);
        Head("MEDICATIONS");
        foreach (var m in p.Medications.Where(m => !m.Course)) Line($"{m.Drug.Display} · {m.StatusOn(asOf)} · since {D(m.Start)}", m.ActiveOn(asOf) ? Look.Text : Look.Dim);
        if (p.Allergies.Count > 0)
        {
            Head("ALLERGIES");
            foreach (var a in p.Allergies) Line($"{a.Substance.Display}: {a.Reaction.Display} ({a.Criticality})", a.Criticality == "high" ? Look.Warning : Look.Text);
        }
        Head("IMMUNIZATIONS");
        Line(string.Join(" · ", p.Immunizations.GroupBy(i => i.Vaccine.Display).Select(g => $"{g.Key} ×{g.Count()}")), Look.Text);
        Head("CLAIMS");
        var claims = p.Claims;
        Line($"{claims.Count} claims: {claims.Count(c => c.Status == ClaimStatus.Paid)} paid, {claims.Count(c => c.Status == ClaimStatus.Denied)} denied, {claims.Count(c => c.Status == ClaimStatus.Pending)} pending · charged {claims.Sum(c => c.Charge):N2}, paid {claims.Sum(c => c.PaidAmount):N2}, patient owed {claims.Sum(c => c.PatientResponsibility):N2}");

        VisitList.ItemsSource = p.Encounters.AsEnumerable().Reverse().Select(e =>
        {
            var claim = p.Claims.FirstOrDefault(c => c.Encounter == e);
            var denied = claim != null && (claim.Status == ClaimStatus.Denied || claim.Lines.Any(l => l.Adjustments.Any(a => a.Group == "CO" && a.Reason != Codes.Contractual)));
            var billing = claim == null ? (e.Lines.Count > 0 && e.Coverage == null ? "self-pay" : "") : claim.Status switch
            {
                ClaimStatus.Paid => $"paid {claim.PaidAmount:0.00}{(denied ? " (a line denied)" : "")}",
                ClaimStatus.Denied => $"denied CO-{claim.DenialReason}",
                _ => "pending",
            };
            return new VisitRow(e, $"{D(e.Start)}  {e.Kind.ToString().ToLowerInvariant(),-12} {Cut(e.Type.Display, 30),-30} {string.Join(",", e.Diagnoses.Take(3).Select(d => d.Value)),-22} {billing}", denied);
        }).ToList();

        foreach (var s in Series.Of(p).Take(12))
            Trends.Children.Add(new TrendChart { Series = s, Width = 380, Height = 180, Margin = new Thickness(6) });
        if (Trends.Children.Count == 0)
            Trends.Children.Add(new TextBlock { Text = "Not enough results over time to draw.", Foreground = Look.Dim, Margin = new Thickness(10) });
    }

    // ───────────────────────────── output ─────────────────────────────

    private Control BuildOutputPage()
    {
        OutputFormat.SelectionChanged += (_, _) => FillOutput();
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(10),
            Children = { new TextBlock { Text = "This patient as", VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Heading }, OutputFormat, OutputNote },
        };
        var page = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(new ScrollViewer { Content = OutputText, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Background = Look.Sheet });
        return page;
    }

    /// <summary>Shows the selected patient in the format chosen.</summary>
    public void FillOutput()
    {
        if (Patient is not { } p || Population is not { } pop || OutputFormat.SelectedItem is not string format)
        {
            OutputText.Inlines?.Clear();
            return;
        }
        var text = Output.ForPatient(pop, p, format);
        var shown = text.Length > 400_000 ? text[..400_000] : text;
        if (format is "fhir" or "fhir-transaction" or "ndjson") RawText.Fill(OutputText.Inlines!, shown, -1, 0, json: true);
        else Plain(OutputText.Inlines!, shown, format);
        var lines = text.Count(c => c == '\n');
        OutputNote.Text = $"{text.Length / 1024.0:N0} KB, {lines:N0} lines{(shown.Length < text.Length ? " (the start shown)" : "")}. Write Files writes everyone; this is {p.Person.Name}'s part.";
    }

    /// <summary>HL7, X12 or CSV, with segment IDs (or a CSV's headings) in the accent colour and separators dimmed.</summary>
    private static void Plain(InlineCollection inlines, string text, string format)
    {
        inlines.Clear();
        var hl7 = format.StartsWith("hl7", StringComparison.Ordinal);
        var x12 = format.StartsWith("x12", StringComparison.Ordinal);
        var separators = hl7 ? "|^~&" : x12 ? "*:~" : ",";
        foreach (var line in text.Split('\n'))
        {
            var i = 0;
            if ((hl7 || x12) && line.Length >= 2)
            {
                var end = line.IndexOfAny(hl7 ? ['|'] : ['*']);
                if (end > 0)
                {
                    inlines.Add(new Run(line[..end]) { Foreground = Look.Accent, FontWeight = FontWeight.Bold });
                    i = end;
                }
            }
            else if (line.StartsWith('#'))
            {
                inlines.Add(new Run(line) { Foreground = Look.Accent, FontWeight = FontWeight.Bold });
                inlines.Add(new LineBreak());
                continue;
            }
            var from = i;
            for (; i <= line.Length; i++)
            {
                if (i < line.Length && !separators.Contains(line[i])) continue;
                if (i > from) inlines.Add(new Run(line[from..i]) { Foreground = Look.Text });
                if (i < line.Length) inlines.Add(new Run(line[i].ToString()) { Foreground = Look.Separator });
                from = i + 1;
            }
            inlines.Add(new LineBreak());
        }
    }

    // ───────────────────────────── checks ─────────────────────────────

    private Control BuildChecksPage()
    {
        CheckButton.Click += (_, _) => _ = RunChecks();
        CheckResults.ItemTemplate = new FuncDataTemplate<FindingRow>((r, _) => r == null ? new TextBlock() : new TextBlock { Text = r.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Look.Warning });
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(10), Children = { CheckButton, CheckVerdict } };
        var hint = new TextBlock
        {
            Text = "Makes every file the formats ticked on the left would write, and checks them: FHIR against the R4 definitions and invariants (AVA FHIR Explorer's validator); HL7 v2 messages' structure, codes and values; X12 envelopes, segment counts, HL hierarchy, NPI check digits, every 837 claim adding up to its lines and every 835 balancing to the cent.",
            Foreground = Look.Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 6),
        };
        var top = new StackPanel { Children = { bar, hint } };
        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        page.Children.Add(CheckResults);
        return page;
    }

    private void ClearChecks()
    {
        Findings = [];
        FilesChecked = 0;
        CheckResults.ItemsSource = null;
        CheckVerdict.Text = "Not checked yet.";
        CheckVerdict.Foreground = Look.Heading;
    }

    /// <summary>Checks everything the ticked formats would write, off the window's thread.</summary>
    public async Task RunChecks()
    {
        if (Population is not { } pop) return;
        var formats = ChosenFormats.Where(f => f != "csv").ToList();
        if (formats.Count == 0) { CheckVerdict.Text = "Tick a format other than CSV to check."; return; }
        CheckButton.IsEnabled = false;
        CheckVerdict.Foreground = Look.Heading;
        CheckVerdict.Text = "Checking…";
        try
        {
            var progress = new Progress<string>(s => CheckVerdict.Text = s);
            var (files, findings) = await Task.Run(() =>
            {
                var found = new List<Finding>();
                var n = 0;
                foreach (var f in Output.Files(pop, formats))
                {
                    n++;
                    found.AddRange(Output.Check(f));
                    if (n % 10 == 0) ((IProgress<string>)progress).Report($"Checking… {n:N0} files");
                }
                return (n, found);
            });
            Findings = findings;
            FilesChecked = files;
            CheckResults.ItemsSource = findings.Take(5000).Select(f => new FindingRow(f, $"{f.File}  {f.Where}: {f.Text}")).ToList();
            CheckVerdict.Text = findings.Count == 0 ? $"{files:N0} files checked ({string.Join(", ", formats)}): every one is sound." : $"{findings.Count:N0} findings in {findings.Select(f => f.File).Distinct().Count():N0} of {files:N0} files.";
            CheckVerdict.Foreground = findings.Count == 0 ? Look.Good : Look.Warning;
        }
        finally
        {
            CheckButton.IsEnabled = true;
        }
    }

    // ───────────────────────────── statistics ─────────────────────────────

    private Control BuildStatisticsPage() => new ScrollViewer { Content = StatisticsPanel };

    private void FillStatistics()
    {
        StatisticsPanel.Children.Clear();
        if (Population is not { } pop) return;
        var st = Statistics.Of(pop);
        string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        void Chart(string title, IEnumerable<(string Label, double Value, string Text)> bars) =>
            StatisticsPanel.Children.Add(new BarChart { Title = title, Bars = bars.Select(b => (b.Label, b.Value, b.Text, (double?)null)).ToList(), Width = 400, Margin = new Thickness(6) });
        Chart($"Ages ({N(st.Patients)} patients, {st.Female * 100.0 / Math.Max(1, st.Patients):0}% female)", st.Ages.Select(a => (a.Band, (double)a.Count, N(a.Count))));
        Chart("Chronic conditions among adults", st.Conditions.Select(c => (c.Condition.Snomed.Display, c.AdultShare * 100, $"{c.AdultShare * 100:0.0}% ({N(c.AdultsWithIt)})")));
        Chart("Insurance today", st.Payers.Select(p => (p.Payer, (double)p.Count, N(p.Count))));
        Chart($"Visits ({N(st.Encounters.Sum(e => e.Count))})", st.Encounters.Select(e => (e.Kind.ToString(), (double)e.Count, N(e.Count))));
        Chart("Records", [("Observations", st.Observations, N(st.Observations)), ("Medications", st.Medications, N(st.Medications)), ("Immunizations", st.Immunizations, N(st.Immunizations)),
            ("Heart attacks", st.HeartAttacks, N(st.HeartAttacks)), ("Births", st.Births, N(st.Births))]);
        Chart($"Claims ({N(st.Claims.Sum(c => c.Count))})", st.Claims.Select(c => (c.Status.ToString(), (double)c.Count, N(c.Count))).Append(("Paid, a line denied", st.LinesDenied, N(st.LinesDenied))));
        if (st.Denials.Count > 0) Chart("Denials by reason (lines)", st.Denials.Select(d => (Cut(d.Reason, 26), (double)d.Count, N(d.Count))));
        Chart("Money", [("Charged", (double)st.Charged, st.Charged.ToString("N0", CultureInfo.InvariantCulture)), ("Allowed", (double)st.Allowed, st.Allowed.ToString("N0", CultureInfo.InvariantCulture)),
            ("Paid by payers", (double)st.Paid, st.Paid.ToString("N0", CultureInfo.InvariantCulture)), ("Owed by patients", (double)st.PatientOwes, st.PatientOwes.ToString("N0", CultureInfo.InvariantCulture))]);
    }

    private async Task ExportStatistics()
    {
        if (Population is not { } pop) return;
        var target = await PickSaveFile("Export the patients and claims (.csv or .xlsx)", $"seed{pop.Settings.Seed}-patients.xlsx");
        if (target == null) return;
        var tables = new Core.Writers.CsvWriter(pop).Tables();
        var table = tables.First(t => t.Title == "patients");
        if (!Export.TableExtensions.Contains(Path.GetExtension(target).ToLowerInvariant())) target += ".csv";
        Export.Write(target, table);
        Say($"Exported {table.Rows.Count:N0} patients to {Path.GetFileName(target)}.");
    }
}
