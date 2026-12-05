using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Tests.Agents;

namespace AVASyntheticPatients.Tests;

/// <summary>
/// The user guide's pictures: every tab, every kind of output, the WRITE choices, themes, About and Connect an Agent.
/// Only with MANUAL_SHOTS=folder (docs/manual/build.sh sets it); otherwise it does nothing.
/// </summary>
public sealed class ManualShots
{
    private static void Settle(int times = 30)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static void Save(TopLevel w, string dir, string name)
    {
        Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(5);
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(dir, name + ".png"));
    }

    [Fact]
    public void User_guide() => HeadlessApp.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("MANUAL_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var w = new MainWindow(Pop.Settings(250, 2026)) { Width = 1600, Height = 960 };
        w.AgentSettings.ChatOpen = false;
        w.Show();
        try
        {
            w.UseTheme("Dark");
            w.ChooseFormats(Output.Formats.Keys.Where(k => k != "fhir-transaction"));
            var pop = w.Population!;
            // Someone with diabetes and high blood pressure, followed for years: the record and the graphs.
            var star = pop.Patients.Where(p => p.Conditions.Any(c => c.Snomed == Codes.Diabetes.Snomed && c.Encounter != null && c.Onset > pop.AsOf.AddYears(-6)) && p.Conditions.Any(c => c.Snomed == Codes.Hypertension.Snomed))
                .OrderByDescending(p => p.Observations.Count(o => o.Code == Codes.A1c.Code)).First();
            // Someone with a hospital stay, prior authorization, prescriptions filled and an employer plan: the claims views.
            var stay = pop.Patients.Where(p => p.Encounters.Any(e => e.IsInpatient) && p.Authorizations.Count > 0 && p.Fills.Any(f => f.Coverage != null) && p.Coverages.Any(c => c.Sponsor != null))
                .OrderByDescending(p => p.Encounters.Count(e => e.IsInpatient)).FirstOrDefault()
                ?? pop.Patients.First(p => p.Encounters.Any(e => e.IsInpatient));

            // Someone whose employer or Medicaid enrolled them (or a family member) in the record's years: the 834.
            var enrolled = pop.Patients.First(p => Output.ForPatient(pop, p, "x12-834").Contains("INS*", StringComparison.Ordinal) && p.Coverages.Any(c => c.Relationship != "self"));

            w.Select(star);
            w.Tabs.SelectedIndex = MainWindow.PopulationTab;
            Save(w, dir, "population");
            w.ConditionFilter.SelectedItem = Codes.Diabetes.Snomed.Display;
            w.InsuranceFilter.SelectedItem = "Medicare";
            Save(w, dir, "population-filtered");
            w.ConditionFilter.SelectedIndex = 0;
            w.InsuranceFilter.SelectedIndex = 0;
            w.Select(star);

            w.Tabs.SelectedIndex = MainWindow.PatientTab;
            Save(w, dir, "patient");
            w.Select(stay);
            Save(w, dir, "patient-stay");

            w.Tabs.SelectedIndex = MainWindow.OutputTab;
            foreach (var (view, who) in new[]
            {
                ("fhir", star), ("ndjson", star), ("hl7-adt", stay), ("hl7-oru", star), ("hl7-vxu", star), ("hl7-mdm", stay),
                ("x12-837", star), ("x12-837i", stay), ("x12-835", star), ("x12-834", enrolled), ("x12-271", star), ("x12-278", stay), ("x12-277ca", star),
                ("ncpdp", stay), ("cda", stay), ("notes", stay), ("csv", star),
            })
            {
                w.Select(who);
                w.OutputFormat.SelectedItem = view;
                Save(w, dir, "output-" + view);
            }

            w.Tabs.SelectedIndex = MainWindow.StatisticsTab;
            Save(w, dir, "statistics");

            // The WRITE choices: just X12's 837P and 834, the list opened, scrolled into view.
            w.ChooseFormats(["fhir", "x12:837P+834"]);
            var panel = w.PartPanels["x12"];
            var form = (StackPanel)panel.Parent!;
            var row = (DockPanel)form.Children[form.Children.IndexOf(panel) - 1];
            ((Button)row.Children[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            ((ScrollViewer)form.Parent!).Offset = new Vector(0, 10000);
            Save(w, dir, "write-choices");
            ((Button)row.Children[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            ((ScrollViewer)form.Parent!).Offset = new Vector(0, 0);

            // Themes, each on the Patient tab.
            w.Select(star);
            w.Tabs.SelectedIndex = MainWindow.PatientTab;
            foreach (var theme in new[] { "Light", "Nord", "Solarized Light", "Dracula", "Gruvbox Dark", "High Contrast Light" })
            {
                w.UseTheme(theme);
                Save(w, dir, "theme-" + theme.ToLowerInvariant().Replace(' ', '-'));
            }
            w.UseTheme("Dark");

            // Checks, on a smaller population so they finish quickly.
            w.ChooseFormats(Output.Formats.Keys.Where(k => k is not "fhir-transaction" and not "ndjson"));
            w.SeedBox.Value = 2026;
            w.PatientsBox.Value = 60;
            AgentTests.Wait(w.Generate());
            AgentTests.Wait(w.RunChecks().ContinueWith(_ => true), 300);
            w.Tabs.SelectedIndex = MainWindow.ChecksTab;
            Save(w, dir, "checks");

            // The About box and Connect an Agent, on their own.
            var about = new AboutDialog();
            about.Show(w);
            Save(about, dir, "about");
            about.Close();
            _ = w.ShowConnect();
            Settle();
            var connect = w.OwnedWindows.Last();
            // A guide others read: example paths in place of this computer's.
            foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(connect))
            {
                if (v is SelectableTextBlock t && t.Text is { } text)
                    t.Text = text.Replace(Environment.ProcessPath ?? "\u0000", "/opt/AVASyntheticPatients/AVASyntheticPatients", StringComparison.Ordinal)
                        .Replace(w.AgentRoot, "~/Documents/synthetic", StringComparison.Ordinal);
                if (v is TextBox { Watermark: { } mark } box && mark.Contains(Path.DirectorySeparatorChar)) box.Watermark = "~/Documents";
            }
            Save(connect, dir, "connect-agent");
            connect.Close();
            Settle();
        }
        finally { w.Close(); }
    });
}
