using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Core.Writers;

namespace AVASyntheticPatients.Tests;

/// <summary>The generator and its writers: the same people every time, lives that hang together, and files that check out.</summary>
public sealed class CoreTests
{
    // ───────────────────────────── the same people ─────────────────────────────

    [Fact]
    public void The_same_settings_make_the_same_people_and_a_patient_doesnt_depend_on_how_many_are_made()
    {
        var a = Generator.Generate(Pop.Settings(12));
        var b = Generator.Generate(Pop.Settings(12));
        var bigger = Pop.Make(40);
        string Fhir(Population p, int n) => FhirWriter.Json(new FhirWriter(p).Bundle(p.Patient(n)));
        Assert.Equal(Fhir(a, 5), Fhir(b, 5));
        Assert.Equal(Fhir(a, 5), Fhir(bigger, 5));
        Assert.Equal(Hl7Writer.File(new Hl7Writer(a).Oru()), Hl7Writer.File(new Hl7Writer(b).Oru()));
        var other = Generator.Generate(Pop.Settings(12, seed: 12));
        Assert.NotEqual(a.Patient(5).Person.Name + a.Patient(5).Person.BirthDate, other.Patient(5).Person.Name + other.Patient(5).Person.BirthDate);
        Assert.Contains("the least first", new Settings { MinAge = 50, MaxAge = 20 }.Problem());
        Assert.Null(Pop.Settings().Problem());
        Assert.NotNull(new Settings { State = "ZZ" }.Problem());
    }

    // ───────────────────────────── a population ─────────────────────────────

    [Fact]
    public void A_population_looks_like_one()
    {
        var pop = Generator.Generate(Pop.Settings(400, seed: 3));
        var st = Statistics.Of(pop);
        double Adult(ConditionKind k) => st.Conditions.First(c => c.Condition == k).AdultShare;
        Assert.InRange(Adult(Codes.Hypertension), 0.18, 0.50);
        Assert.InRange(Adult(Codes.Diabetes), 0.05, 0.22);
        Assert.InRange(Adult(Codes.Obesity), 0.18, 0.50);
        Assert.InRange(Adult(Codes.Hyperlipidemia), 0.10, 0.40);
        Assert.InRange(st.Female / (double)st.Patients, 0.40, 0.62);
        Assert.All(pop.Patients, p => Assert.InRange(p.Person.AgeOn(Pop.AsOf), 0, 90));
        Assert.InRange(pop.Patients.Average(p => p.Encounters.Count), 8, 60);
        // Ids are unique across everyone.
        var ids = pop.Patients.SelectMany(p => new[] { p.Person.Id }.Concat(p.Encounters.Select(e => e.Id)).Concat(p.Observations.Select(o => o.Id)).Concat(p.Claims.Select(c => c.Id))).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(pop.Patients.Count, pop.Patients.Select(p => p.Person.Mrn).Distinct().Count());
        // Nothing happens before birth or after today; visits are in order.
        foreach (var p in pop.Patients)
        {
            var born = p.Person.BirthDate.ToDateTime(TimeOnly.MinValue);
            Assert.All(p.Encounters, e => Assert.InRange(e.Start, born, pop.AsOf.AddDays(1)));
            Assert.Equal(p.Encounters.OrderBy(e => e.Start), p.Encounters);
            Assert.All(p.Claims, c => Assert.True(c.Submitted <= Pop.AsOf));
        }
        // Everyone made up: 555-01xx phones, 9xx Social Security numbers, valid NPIs.
        Assert.All(pop.Patients, p => Assert.Matches(@"^\(\d{3}\) 555-01\d\d$", p.Person.Phone));
        Assert.All(pop.Patients, p => Assert.StartsWith("9", p.Person.Ssn));
        Assert.All(pop.Providers.Practitioners, d => Assert.True(Checks.Npi(d.Npi), d.Npi));
        Assert.True(Checks.Npi("1234567893"));
        Assert.False(Checks.Npi("1234567890"));
        Assert.All(pop.Patients.SelectMany(p => p.Coverages).Where(c => c.Payer.Kind == PayerKind.Medicare),
            c => Assert.Matches("^[1-9][AC-HJKMNP-RT-Y][AC-HJKMNP-RT-Y0-9][0-9][AC-HJKMNP-RT-Y][AC-HJKMNP-RT-Y0-9][0-9][AC-HJKMNP-RT-Y]{2}[0-9]{2}$", c.MemberId));
    }

    [Fact]
    public void Lives_hang_together()
    {
        var pop = Generator.Generate(Pop.Settings(400, seed: 3));
        // A diabetic diagnosed in the record starts metformin that day, and their HbA1c comes down.
        var diabetics = pop.Patients.Where(p => p.Conditions.Any(c => c.Snomed == Codes.Diabetes.Snomed && c.Encounter != null)).ToList();
        Assert.NotEmpty(diabetics);
        foreach (var p in diabetics)
        {
            var dx = p.Conditions.First(c => c.Snomed == Codes.Diabetes.Snomed);
            Assert.Contains(p.Medications, m => m.Drug == Codes.Metformin && m.Start == dx.Encounter!.Start);
        }
        var treated = diabetics.Select(p => p.Observations.Where(o => o.Code == Codes.A1c.Code && o.When >= p.Conditions.First(c => c.Snomed == Codes.Diabetes.Snomed).Onset).OrderBy(o => o.When).ToList()).Where(a => a.Count >= 4).ToList();
        Assert.NotEmpty(treated);
        Assert.True(treated.Count(a => a[^1].Value < a[0].Value) >= treated.Count * 0.8, "HbA1c should fall on metformin for most.");
        // Turning 65 brings Medicare from the first of the birthday month.
        foreach (var p in pop.Patients.Where(p => p.Person.AgeOn(Pop.AsOf) >= 66 && p.Person.AgeOn(Pop.AsOf) < 74 && p.Person.Deceased == null))
        {
            var medicare = Assert.Single(p.Coverages, c => c.Payer.Kind == PayerKind.Medicare);
            var sixtyFive = p.Person.BirthDate.AddYears(65);
            Assert.Equal(new DateOnly(sixtyFive.Year, sixtyFive.Month, 1), medicare.Start);
            Assert.All(p.Coverages.Where(c => c != medicare && !c.PharmacyOnly), c => Assert.True(c.End < medicare.Start));
            Assert.All(p.Coverages.Where(c => c.PharmacyOnly), c => Assert.True(c.Start >= medicare.Start));
        }
        // A baby born in the record gets hepatitis B at the newborn visit and the 2-month vaccines.
        var baby = pop.Patients.First(p => p.Person.BirthDate > Pop.AsOf.AddYears(-3) && p.Person.BirthDate < Pop.AsOf.AddMonths(-4));
        var vaccines = baby.Immunizations.Select(i => i.Vaccine.Value).ToList();
        Assert.Contains("08", vaccines);
        Assert.Contains("20", vaccines);
        Assert.Contains(baby.Encounters, e => e.Kind == EncounterKind.Wellness && e.Lines.Any(l => l.Service.Value is "99381" or "99391"));
        // A heart attack: an emergency visit with a high troponin, then a stay with a catheterization and a stent.
        var mi = pop.Patients.First(p => p.Conditions.Any(c => c.Snomed == Codes.HeartAttack.Snomed));
        Assert.Contains(mi.Encounters, e => e.Kind == EncounterKind.Emergency);
        Assert.Contains(mi.Observations, o => o.Code == Codes.Troponin.Code && o.Interpretation == "H");
        var stay = mi.Encounters.First(e => e.IsInpatient);
        Assert.Contains(stay.Lines, l => l.Service.Value == "92928");
        Assert.Contains(mi.Medications, m => m.Drug == Codes.Clopidogrel);
        // A birth: prenatal visits not billed on their own, the delivery billed globally.
        var mother = pop.Patients.First(p => p.Procedures.Any(x => x.Code == Codes.Delivered));
        Assert.All(mother.Encounters.Where(e => e.Kind == EncounterKind.Prenatal), e => Assert.DoesNotContain(e.Lines, l => l.Service.Value.StartsWith("992", StringComparison.Ordinal)));
        Assert.Contains(mother.Encounters, e => e.Lines.Any(l => l.Service.Value == "59400"));
        // Someone allergic to penicillin never gets amoxicillin.
        Assert.All(pop.Patients.Where(p => p.Allergies.Any(a => a.Substance == Codes.Penicillin)), p => Assert.DoesNotContain(p.Medications, m => m.Drug == Codes.Amoxicillin));
    }

    [Fact]
    public void Claims_are_paid_denied_or_pending_and_every_line_adds_up()
    {
        var pop = Generator.Generate(Pop.Settings(300, seed: 5) with { DenialRate = 0.2 });
        var claims = pop.Claims.ToList();
        Assert.Contains(claims, c => c.Status == ClaimStatus.Paid);
        Assert.Contains(claims, c => c.Status == ClaimStatus.Denied);
        Assert.Contains(claims, c => c.Status == ClaimStatus.Pending);
        foreach (var c in claims.Where(c => c.Status != ClaimStatus.Pending))
        {
            // A line adds up; a stay paid by its DRG adds up as a whole.
            if (c.ClaimAdjustments.Count > 0) Assert.Equal(c.Charge, c.ClaimPaid + c.ClaimAdjustments.Sum(a => a.Amount));
            else foreach (var l in c.Lines) Assert.Equal(l.Charge, l.Paid + l.Adjustments.Sum(a => a.Amount));
            Assert.True(c.Paid!.Value.DayOfWeek == DayOfWeek.Friday && c.Paid <= Pop.AsOf);
            Assert.NotNull(c.Check);
        }
        Assert.All(claims.Where(c => c.Status == ClaimStatus.Denied), c => Assert.Equal(0, c.PaidAmount));
        Assert.All(claims.Where(c => c.Status == ClaimStatus.Pending), c => Assert.Equal(0, c.PaidAmount));
        // Preventive care costs the patient nothing.
        Assert.All(claims.SelectMany(c => c.Lines).Where(l => l.Preventive), l => Assert.DoesNotContain(l.Adjustments, a => a.Group == "PR"));
        // A claim billed to a plan after it ended is denied for that (CARC 27).
        Assert.All(claims.Where(c => c.DenialReason == "27"), c => Assert.False(c.Coverage.Covers(DateOnly.FromDateTime(c.Encounter.Start))));
        Assert.All(claims.Where(c => c.DenialReason != "27"), c => Assert.True(c.Coverage.Covers(DateOnly.FromDateTime(c.Encounter.Start))));
        // Copays only on commercial plans' visits.
        Assert.All(claims.Where(c => c.Coverage.Payer.Kind != PayerKind.Commercial).SelectMany(c => c.Lines).SelectMany(l => l.Adjustments), a => Assert.NotEqual(Codes.Copay, a.Reason));
    }

    // ───────────────────────────── the files ─────────────────────────────

    [Fact]
    public void Every_fhir_bundle_validates_against_r4_and_its_references_resolve()
    {
        var pop = Pop.Make(40);
        var files = Output.Files(pop, ["fhir", "fhir-transaction"], pop.Patients.Take(25)).ToList();
        Assert.Equal(50, files.Count);
        foreach (var f in files) Assert.Empty(Output.Check(f));
        var bundle = (JsonObject)JsonNode.Parse(files[0].Text)!;
        var urls = bundle["entry"]!.AsArray().Select(e => (string)e!["fullUrl"]!).ToHashSet();
        var refs = Regex.Matches(files[0].Text, "\"reference\": \"(urn:uuid:[0-9a-f-]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(refs);
        Assert.All(refs, r => Assert.Contains(r, urls));
        var tx = (JsonObject)JsonNode.Parse(files[25].Text)!;
        Assert.Equal("transaction", (string?)tx["type"]);
        Assert.All(tx["entry"]!.AsArray(), e => Assert.Equal("PUT", (string?)e!["request"]!["method"]));
        // Bulk NDJSON: a file per type, references as Type/id, and it validates too.
        var nd = Output.Files(pop, ["ndjson"], pop.Patients.Take(4)).ToList();
        Assert.Contains(nd, f => f.Path == "ndjson/Patient.ndjson");
        Assert.Contains(nd, f => f.Path == "ndjson/ExplanationOfBenefit.ndjson");
        Assert.All(nd, f => Assert.Empty(Output.Check(f)));
        Assert.Contains("\"reference\":\"Patient/", nd.First(f => f.Path == "ndjson/Observation.ndjson").Text);
    }

    [Fact]
    public void Hl7_feeds_are_sound_and_hold_every_visit_result_and_vaccine()
    {
        var pop = Pop.Make(40);
        var w = new Hl7Writer(pop);
        var adt = w.Adt().ToList();
        var oru = w.Oru().ToList();
        var vxu = w.Vxu().ToList();
        Assert.Equal(pop.Patients.Sum(p => p.Encounters.Count(e => !e.IsInpatient) + 2 * p.Encounters.Count(e => e.IsInpatient)), adt.Count);
        Assert.Equal(pop.Patients.Sum(p => p.Reports.Count), oru.Count);
        Assert.Equal(pop.Patients.Sum(p => p.Immunizations.Select(i => i.Encounter).Distinct().Count()), vxu.Count);
        Assert.Equal(adt.OrderBy(m => m.When), adt);
        foreach (var f in Output.Files(pop, ["hl7"])) Assert.Empty(Output.Check(f));
        var first = oru[0];
        Assert.Contains($"PID|1||{first.Patient.Person.Mrn}^^^AVASYNTH^MR", first.Text);
        Assert.Contains("|2.5.1|", first.Text);
        Assert.Equal("a\\F\\b\\S\\c\\T\\d", Hl7Writer.E("a|b^c&d"));
        // The checks catch what's wrong.
        var broken = Hl7Writer.File(oru.Take(1)).Replace("|2.5.1|", "|2.3|").Replace("|NM|", "|NM|").Replace("||F|||", "||X|||");
        Assert.Contains(Checks.Hl7("x.hl7", broken), f => f.Where.Contains("MSH-12", StringComparison.Ordinal));
        Assert.Contains(Checks.Hl7("x.hl7", broken), f => f.Where.Contains("-11", StringComparison.Ordinal));
    }

    [Fact]
    public void X12_files_are_sound_claims_add_up_and_remittances_balance()
    {
        var pop = Generator.Generate(Pop.Settings(60, seed: 8) with { DenialRate = 0.2 });
        var files = new X12Writer(pop).All().ToList();
        Assert.Contains(files, f => f.Transaction == "837P");
        Assert.Contains(files, f => f.Transaction == "835");
        Assert.Contains(files, f => f.Transaction == "270");
        Assert.Contains(files, f => f.Transaction == "271");
        foreach (var f in files) Assert.Empty(Checks.X12(f.Transaction, f.Text));
        // Every claim billed is in an 837, every decided claim in an 835, at its amounts.
        HashSet<string> Segments(string transaction, string id) =>
            files.Where(f => f.Transaction == transaction).SelectMany(f => f.Text.Split("~\n")).Where(x => x.StartsWith(id + "*", StringComparison.Ordinal))
                .Select(x => string.Join('*', x.Split('*').Take(id == "CLM" ? 3 : 5))).ToHashSet();
        var clm = Segments("837P", "CLM").Concat(Segments("837I", "CLM")).ToHashSet();
        var clp = Segments("835", "CLP");
        foreach (var c in pop.Claims)
        {
            Assert.Contains($"CLM*{c.Number}*{X12Writer.M(c.Charge)}", clm);
            if (c.Status != ClaimStatus.Pending) Assert.Contains($"CLP*{c.Number}*{(c.Status == ClaimStatus.Denied ? "4" : "1")}*{X12Writer.M(c.Charge)}*{X12Writer.M(c.PaidAmount)}", clp);
            else Assert.DoesNotContain(clp, x => x.StartsWith($"CLP*{c.Number}*", StringComparison.Ordinal));
        }
        // The checks catch a remittance that doesn't balance, a wrong count and a bad NPI.
        var remit = files.First(f => f.Transaction == "835" && f.Text.Contains("BPR*I*", StringComparison.Ordinal)).Text;
        var bpr = Regex.Match(remit, @"BPR\*I\*([0-9.]+)\*");
        var tampered = remit.Remove(bpr.Groups[1].Index, bpr.Groups[1].Length).Insert(bpr.Groups[1].Index, "999999.99");
        Assert.Contains(Checks.X12("835", tampered), f => f.Text.Contains("BPR02", StringComparison.Ordinal));
        var se = Regex.Match(remit, @"SE\*(\d+)\*");
        Assert.Contains(Checks.X12("835", remit.Remove(se.Groups[1].Index, se.Groups[1].Length).Insert(se.Groups[1].Index, "3")), f => f.Text.Contains("SE01", StringComparison.Ordinal));
        var npi = Regex.Match(remit, @"\*XX\*(\d{10})~");
        var badNpi = remit.Remove(npi.Groups[1].Index + 9, 1).Insert(npi.Groups[1].Index + 9, ((npi.Groups[1].Value[9] - '0' + 1) % 10).ToString(CultureInfo.InvariantCulture));
        Assert.Contains(Checks.X12("835", badNpi), f => f.Text.Contains("NPI", StringComparison.Ordinal));
        // The ISA is 106 characters to its terminator, and says this is test data.
        Assert.Equal('~', remit[105]);
        Assert.Equal("T", remit.Split('~')[0].Split('*')[15]);
    }

    [Fact]
    public void Csv_tables_join_up_and_a_patient_shows_in_every_format()
    {
        var pop = Pop.Make(40);
        var tables = new CsvWriter(pop).Tables().ToDictionary(t => t.Title);
        Assert.Equal(15, tables.Count);
        Assert.Equal(40, tables["patients"].Rows.Count);
        Assert.Equal(pop.Claims.Count(), tables["claims"].Rows.Count);
        var encounters = tables["encounters"].Rows.Select(r => r[0]).ToHashSet();
        Assert.All(tables["observations"].Rows, r => Assert.Contains(r[2], encounters));
        Assert.StartsWith("Id,MRN,BirthDate", Export.Csv(tables["patients"]));
        foreach (var view in Output.Views)
            Assert.False(string.IsNullOrWhiteSpace(Output.ForPatient(pop, pop.Patient(3), view)), view);
        Assert.Throws<ArgumentException>(() => Output.ForPatient(pop, pop.Patient(3), "pdf"));
    }

    [Fact]
    public void Files_go_into_a_new_folder_with_a_manifest_and_never_over_anything()
    {
        var pop = Pop.Make(12, seed: 11);
        var folder = Path.Combine(Pop.Folder(), "out");
        var written = Output.Write(pop, folder, ["fhir", "hl7", "x12", "csv", "ndjson"]);
        Assert.Contains("manifest.json", written);
        Assert.True(File.Exists(Path.Combine(folder, "hl7", "adt.hl7")));
        Assert.Equal(12, Directory.GetFiles(Path.Combine(folder, "fhir")).Length);
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")))!;
        Assert.Equal(11, (int)manifest["settings"]!["seed"]!);
        Assert.Throws<IOException>(() => Output.Write(pop, folder, ["csv"]));
        Assert.Throws<ArgumentException>(() => Output.Write(pop, Path.Combine(Pop.Folder(), "x"), ["pdf"]));

        // The command line does the same, and checks first when asked.
        var target = Path.Combine(Pop.Folder(), "cli");
        var said = new StringWriter();
        var errors = new StringWriter();
        Assert.Equal(0, GenerateCommand.Run(["--generate", target, "--seed", "4", "--patients", "8", "--as-of", "2026-11-30", "--formats", "fhir,x12", "--check"], said, errors));
        Assert.Contains("every file is sound", said.ToString());
        Assert.Equal(8, Directory.GetFiles(Path.Combine(target, "fhir")).Length);
        Assert.Equal(1, GenerateCommand.Run(["--generate", target, "--patients", "3"], new StringWriter(), errors));
        Assert.Equal(2, GenerateCommand.Run(["--generate", target, "--patients", "0"], new StringWriter(), new StringWriter()));
        Assert.Equal(2, GenerateCommand.Run(["--generate"], new StringWriter(), new StringWriter()));
    }
}
