using System.Globalization;
using System.Text.RegularExpressions;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Core.Writers;

namespace AVASyntheticPatients.Tests;

/// <summary>
/// Hospital claims, prior authorization, enrollment, claim status and acknowledgments; NCPDP, the new HL7 messages
/// and C-CDA: each written sound, and each check catching it broken.
/// </summary>
public sealed class FormatTests
{
    private static readonly Lazy<Population> Pop600 = new(() => Generator.Generate(Pop.Settings(600, seed: 9) with { DenialRate = 0.15 }));

    [Fact]
    public void Hospital_claims_are_billed_and_paid_as_hospitals_are()
    {
        var pop = Pop600.Value;
        var claims = pop.Claims.Where(c => c.Institutional).ToList();
        Assert.NotEmpty(claims);
        // Every stay's hospital claim has a DRG and is paid by it; an ER visit that led to a stay has no claim of its own.
        foreach (var c in claims.Where(c => c.Encounter.IsInpatient))
        {
            Assert.NotNull(c.Encounter.Drg);
            Assert.Equal("0111", c.BillType);
            if (c.Status == ClaimStatus.Paid) Assert.Equal(c.Charge, c.ClaimPaid + c.ClaimAdjustments.Sum(a => a.Amount));
        }
        Assert.All(claims, c => Assert.All(c.Lines, l => Assert.Matches("^[0-9]{4}$", l.Revenue!)));
        foreach (var p in pop.Patients)
            foreach (var stay in p.Encounters.Where(e => e.IsInpatient && e.AdmitType == "1"))
                Assert.All(p.Encounters.Where(e => e.Kind == EncounterKind.Emergency && e.End <= stay.Start && stay.Start - e.End < TimeSpan.FromHours(2)), ed => Assert.Empty(ed.FacilityLines));
        // A stay with no prior authorization is denied for it (CO-197); one with authorization has its number on the 837I.
        var unauthorized = claims.Where(c => c.DenialReason == "197").ToList();
        Assert.All(unauthorized, c => Assert.DoesNotContain(pop.Patients.SelectMany(p => p.Authorizations), a => a.Encounter == c.Encounter));
        var files = new X12Writer(pop).All().ToList();
        var auth = pop.Patients.SelectMany(p => p.Authorizations).First(a => a.Category == "AR" && pop.Claims.Any(c => c.Institutional && c.Encounter == a.Encounter));
        Assert.Contains(files, f => f.Transaction == "837I" && f.Text.Contains($"REF*G1*{auth.Number}~", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Transaction == "278R" && f.Text.Contains($"HCR*A1*{auth.Number}~", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_X12_transaction_is_sound_and_the_checks_catch_it_broken()
    {
        var pop = Pop600.Value;
        var files = new X12Writer(pop).All().ToList();
        foreach (var t in new[] { "837P", "837I", "277CA", "835", "270", "271", "276", "277", "278", "278R", "834" }) Assert.Contains(files, f => f.Transaction == t);
        foreach (var f in files) Assert.Empty(Checks.X12(f.Transaction, f.Text));
        // 837I: a line's charge changed, so the claim no longer adds up.
        var facility = files.First(f => f.Transaction == "837I").Text;
        var sv2 = Regex.Match(facility, @"SV2\*\d{4}\*[^*]*\*([0-9.]+)\*");
        Assert.Contains(Checks.X12("837I", facility.Remove(sv2.Groups[1].Index, sv2.Groups[1].Length).Insert(sv2.Groups[1].Index, "1")), f => f.Text.Contains("CLM02", StringComparison.Ordinal));
        // 835: a DRG-paid stay whose payment no longer matches its adjustments.
        var remit = files.First(f => f.Transaction == "835" && Regex.IsMatch(f.Text, @"CLP\*[^~]*\*\*\d{3}~")).Text;
        var clp = Regex.Match(remit, @"CLP\*\d+\*1\*[0-9.]+\*([0-9.]+)\*[^~]*\*\*\d{3}~");
        Assert.True(clp.Success);
        Assert.Contains(Checks.X12("835", remit.Remove(clp.Groups[1].Index, clp.Groups[1].Length).Insert(clp.Groups[1].Index, "1")), f => f.Text.Contains("adjustments", StringComparison.Ordinal));
        // 834: a member with no subscriber identifier.
        var enrolment = files.First(f => f.Transaction == "834").Text;
        var ref0f = Regex.Match(enrolment, @"REF\*0F\*[^~]*~\n");
        Assert.Contains(Checks.X12("834", enrolment.Remove(ref0f.Index, ref0f.Length)), f => f.Text.Contains("REF*0F", StringComparison.Ordinal));
        // 277CA: an accepted amount that isn't the claims'.
        var ack = files.First(f => f.Transaction == "277CA").Text;
        var yu = Regex.Match(ack, @"AMT\*YU\*([0-9.]+)~");
        Assert.Contains(Checks.X12("277CA", ack.Remove(yu.Groups[1].Index, yu.Groups[1].Length).Insert(yu.Groups[1].Index, "1")), f => f.Text.Contains("AMT*YU", StringComparison.Ordinal));
        // 277: a claim's status gone.
        var status = files.First(f => f.Transaction == "277").Text;
        var stc = Regex.Match(status, @"STC\*[^~]*~\n");
        Assert.Contains(Checks.X12("277", status.Remove(stc.Index, stc.Length)), f => f.Text.Contains("no STC", StringComparison.Ordinal));
        // A dependent's claim: the subscriber, then the patient (HL 23 and PAT).
        Assert.Contains(files, f => f.Transaction == "837P" && f.Text.Contains("~\nPAT*19~", StringComparison.Ordinal));
    }

    [Fact]
    public void Pharmacy_claims_are_sound_NCPDP_and_the_check_catches_them_broken()
    {
        var pop = Pop600.Value;
        var files = new NcpdpWriter(pop).All().ToList();
        Assert.Contains(files, f => !f.Responses);
        Assert.Contains(files, f => f.Responses && f.Text.Contains($"{NcpdpWriter.Field}ANR{NcpdpWriter.Field}FA1{NcpdpWriter.Field}FB79", StringComparison.Ordinal));
        foreach (var f in files) Assert.Empty(Checks.Ncpdp(f.Responses ? "responses" : "requests", f.Text));
        // A request is a line for each paid or rejected fill billed to a plan.
        var billed = pop.Patients.SelectMany(p => p.Fills).Count(f => f.Coverage != null);
        Assert.Equal(billed, files.Where(f => !f.Responses).Sum(f => f.Text.Count(c => c == '\n')));
        // Amounts are signed overpunch both ways.
        Assert.Equal("123D", NcpdpWriter.Money(12.34m));
        Assert.Equal("{", NcpdpWriter.Money(0m));
        foreach (var d in new[] { 0m, 0.01m, 1.75m, 10.50m, 123.45m, 9999.99m }) Assert.Equal(d, NcpdpWriter.ReadMoney(NcpdpWriter.Money(d)));
        // Broken: a gross amount that isn't ingredient cost plus fee; an NDC a digit short; a header cut.
        var request = files.First(f => !f.Responses).Text.Split('\n')[0];
        var du = Regex.Match(request, $"{NcpdpWriter.Field}DU([0-9]*[{{A-I}}])");
        Assert.Contains(Checks.Ncpdp("requests", request.Remove(du.Groups[1].Index, du.Groups[1].Length).Insert(du.Groups[1].Index, "1{")), f => f.Text.Contains("Gross amount", StringComparison.Ordinal));
        var d7 = Regex.Match(request, $"{NcpdpWriter.Field}D7([0-9]{{11}})");
        Assert.Contains(Checks.Ncpdp("requests", request.Remove(d7.Groups[1].Index, 1)), f => f.Text.Contains("NDC", StringComparison.Ordinal));
        Assert.Contains(Checks.Ncpdp("requests", request[5..]), f => f.Text.Contains("56", StringComparison.Ordinal));
    }

    [Fact]
    public void The_new_HL7_messages_are_sound_and_the_checks_catch_them_broken()
    {
        var pop = Pop.Make(40);
        var hl7 = new Hl7Writer(pop);
        var feeds = new Dictionary<string, List<Hl7Message>>
        {
            ["SIU"] = hl7.Siu().ToList(), ["ORM"] = hl7.Orm().ToList(), ["DFT"] = hl7.Dft().ToList(), ["RDE"] = hl7.Rde().ToList(), ["MDM"] = hl7.Mdm().ToList(),
        };
        foreach (var (name, messages) in feeds)
        {
            Assert.NotEmpty(messages);
            Assert.Empty(Checks.Hl7(name, Hl7Writer.File(messages)));
        }
        Assert.Contains(hl7.Adt(), m => m.Text.Contains("\rNK1|1|", StringComparison.Ordinal));
        var dft = feeds["DFT"][0].Text;
        Assert.Contains(Checks.Hl7("dft", dft.Replace("|CG|", "|XX|", StringComparison.Ordinal) + "\n"), f => f.Where.Contains("FT1-6", StringComparison.Ordinal));
        var mdm = feeds["MDM"][0].Text;
        Assert.Contains(Checks.Hl7("mdm", Regex.Replace(mdm, "\rTXA[^\r]*", "") + "\n"), f => f.Text.Contains("TXA", StringComparison.Ordinal));
        var rde = feeds["RDE"][0].Text;
        Assert.Contains(Checks.Hl7("rde", rde.Replace("^RXNORM", "^NDC", StringComparison.Ordinal) + "\n"), f => f.Where.Contains("RXE-2", StringComparison.Ordinal));
    }

    [Fact]
    public void CCDA_documents_are_sound_and_the_check_catches_them_broken()
    {
        var pop = Pop600.Value;
        var docs = new CdaWriter(pop).All(pop.Patients.Take(80)).ToList();
        Assert.Contains(docs, d => d.Note.IsDischargeSummary);
        Assert.Contains(docs, d => !d.Note.IsDischargeSummary);
        foreach (var d in docs) Assert.Empty(Checks.Cda(CdaWriter.FileName(d), d.Xml));
        var summary = docs.First(d => d.Note.IsDischargeSummary).Xml;
        Assert.Contains("2.16.840.1.113883.10.20.22.1.8", summary);
        // Broken: not XML; the hospital course gone; a bad NPI.
        Assert.Contains(Checks.Cda("x", summary[..^20]), f => f.Text.Contains("well-formed", StringComparison.Ordinal));
        Assert.Contains(Checks.Cda("x", summary.Replace("1.3.6.1.4.1.19376.1.5.3.1.3.5", "1.2.3", StringComparison.Ordinal)), f => f.Text.Contains("required section", StringComparison.Ordinal));
        var npi = Regex.Match(summary, "root=\"2.16.840.1.113883.4.6\" extension=\"(\\d{10})\"");
        var bad = summary.Remove(npi.Groups[1].Index + 9, 1).Insert(npi.Groups[1].Index + 9, ((npi.Groups[1].Value[9] - '0' + 1) % 10).ToString(CultureInfo.InvariantCulture));
        Assert.Contains(Checks.Cda("x", bad), f => f.Text.Contains("NPI", StringComparison.Ordinal));
    }

    [Fact]
    public void FHIR_claims_data_claims_its_profiles_and_validates()
    {
        var pop = Pop.Make(40);
        var p = pop.Patients.First(x => x.Fills.Any(f => f.Status == "paid") && x.Claims.Any(c => c.Status != ClaimStatus.Pending));
        var json = FhirWriter.Json(new FhirWriter(pop).Bundle(p));
        Assert.Empty(Checks.Fhir("bundle.json", json));
        Assert.Contains("C4BB-ExplanationOfBenefit-Professional-NonClinician|2.0.0", json);
        Assert.Contains("C4BB-ExplanationOfBenefit-Pharmacy|2.0.0", json);
        Assert.Contains("us-core-patient|6.1.0", json);
        Assert.Contains("\"resourceType\": \"DocumentReference\"", json);
        Assert.Contains("\"resourceType\": \"MedicationDispense\"", json);
        // CPT codes go out without AMA's descriptions: the generator's own words are the text.
        Assert.DoesNotMatch("\"system\": \"http://www.ama-assn.org/go/cpt\",\\s*\"code\": \"\\d{5}\",\\s*\"display\"", json);
    }

    [Fact]
    public void A_format_can_be_narrowed_to_some_of_its_file_types()
    {
        // Read the ways a choice can be written: a whole format, some of its file types, a command line's commas.
        var chosen = Output.Parse(["fhir", "x12:834", "837p", "hl7:adt+ORU", "csv:patients"]);
        Assert.Null(chosen["fhir"]);
        Assert.Equal(["834", "837P"], chosen["x12"]!.Order());
        Assert.Equal(["adt", "oru"], chosen["hl7"]!.Order());
        Assert.Equal(["fhir", "hl7:adt+oru", "x12:837P+834", "csv:patients"], Output.Describe(chosen));
        Assert.Null(Output.Parse(["x12:834", "x12"])["x12"]);
        Assert.Null(Output.Parse(["ncpdp:requests+responses"])["ncpdp"]);
        Assert.Equal(["fhir", "x12:834"], Output.Without(["fhir", "csv:claims", "x12:834"], "csv"));
        Assert.Throws<ArgumentException>(() => Output.Parse(["x12:999"]));
        Assert.Throws<ArgumentException>(() => Output.Parse(["fhir:patients"]));
        Assert.Throws<ArgumentException>(() => Output.Parse(["834"]));

        // Only the chosen files are made, and each is sound on its own.
        var pop = global::AVASyntheticPatients.Tests.Pop.Make(60, 3);
        var files = Output.Files(pop, ["x12:834,837P", "hl7:adt", "ncpdp:responses", "cda:discharge-summary", "csv:patients+claims"]).ToList();
        Assert.All(files.Where(f => f.Kind == "x12"), f => Assert.Matches("^x12/(834|837P)-", f.Path));
        Assert.Contains(files, f => f.Path.StartsWith("x12/834-", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Path.StartsWith("x12/837P-", StringComparison.Ordinal));
        Assert.Equal(["hl7/adt.hl7"], files.Where(f => f.Kind == "hl7").Select(f => f.Path));
        Assert.All(files.Where(f => f.Kind == "ncpdp"), f => Assert.EndsWith("-responses.ncpdp", f.Path));
        Assert.All(files.Where(f => f.Kind == "cda"), f => Assert.EndsWith("-discharge-summary.xml", f.Path));
        Assert.Equal(["csv/patients.csv", "csv/claims.csv"], files.Where(f => f.Kind == "csv").Select(f => f.Path));
        Assert.Empty(files.Where(f => f.Kind != "csv").SelectMany(Output.Check));

        // The same 834s as when every X12 file is written, but for the interchange's control numbers.
        static string Body(string x12) => Regex.Replace(x12, @"^(ISA|GS|ST|SE|GE|IEA)\*.*$", "", RegexOptions.Multiline);
        var all = Output.Files(pop, ["x12"]).Where(f => f.Path.StartsWith("x12/834-", StringComparison.Ordinal)).ToDictionary(f => f.Path, f => f.Text);
        var some = files.Where(f => f.Path.StartsWith("x12/834-", StringComparison.Ordinal)).ToList();
        Assert.Equal(all.Count, some.Count);
        Assert.All(some, f => Assert.Equal(Body(all[f.Path].Replace("~", "~\n")), Body(f.Text.Replace("~", "~\n"))));

        // The manifest says what was chosen.
        var folder = Path.Combine(global::AVASyntheticPatients.Tests.Pop.Folder(), "parts");
        Output.Write(pop, folder, ["x12:834", "csv:patients"]);
        Assert.Contains("\"x12:834\"", File.ReadAllText(Path.Combine(folder, "manifest.json")));
    }

    [Fact]
    public void X12_can_be_one_file_per_transaction_with_every_payers_interchange_in_it()
    {
        var pop = global::AVASyntheticPatients.Tests.Pop.Make(60, 3);
        var apart = Output.Files(pop, ["x12:834,837P"]).ToList();
        var together = Output.Files(pop, ["x12:834,837P"], x12OneFile: true).ToList();
        Assert.Equal(["x12/837P.x12", "x12/834.x12"], together.Select(f => f.Path));
        foreach (var (t, file) in new[] { ("837P", together[0]), ("834", together[1]) })
        {
            var payers = apart.Where(f => f.Path.StartsWith($"x12/{t}-", StringComparison.Ordinal)).ToList();
            Assert.True(payers.Count > 1);
            // The payers' interchanges one after another, each still addressed to its payer.
            Assert.Equal(string.Concat(payers.Select(f => f.Text)), file.Text);
            Assert.Equal(payers.Count, Regex.Matches(file.Text, "^ISA\\*", RegexOptions.Multiline).Count);
            Assert.Empty(Output.Check(file));
        }

        // A fault in the second interchange is found, and said to be there.
        var second = together[1].Text.IndexOf("\nISA*", StringComparison.Ordinal) + 1;
        var se = together[1].Text.IndexOf("SE*", second, StringComparison.Ordinal);
        var broken = together[1] with { Text = together[1].Text[..se] + "SE*1" + together[1].Text[(se + 3)..] };
        Assert.Contains(Output.Check(broken), f => f.Where.StartsWith("interchange 2:", StringComparison.Ordinal));

        var folder = Path.Combine(global::AVASyntheticPatients.Tests.Pop.Folder(), "one");
        var written = Output.Write(pop, folder, ["x12:834"], x12OneFile: true);
        Assert.Equal(["x12/834.x12", "manifest.json"], written);
        Assert.Contains("one per transaction, every payer", File.ReadAllText(Path.Combine(folder, "manifest.json")));
    }
}
