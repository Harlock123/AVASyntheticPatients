using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AVASyntheticPatients.Core.Writers;

namespace AVASyntheticPatients.Core;

/// <summary>A file the generator writes: where it goes (relative to the output folder), its kind, and its text.</summary>
public sealed record OutputFile(string Path, string Kind, string Text);

/// <summary>
/// The formats and the files they make, laid out in an output folder by kind, with a manifest that records the
/// settings (so the same files can be made again) and what was written.
/// </summary>
public static class Output
{
    /// <summary>The formats, as the settings and the agents' tools name them.</summary>
    public static readonly IReadOnlyDictionary<string, string> Formats = new Dictionary<string, string>
    {
        ["fhir"] = "FHIR R4 JSON: a collection Bundle per patient (fhir/)",
        ["fhir-transaction"] = "FHIR R4 JSON: a transaction Bundle per patient, ready to POST to a server (fhir-transactions/)",
        ["ndjson"] = "FHIR R4 bulk data: an NDJSON file per resource type, as $export writes it (ndjson/)",
        ["hl7"] = "HL7 v2.5.1 feeds: ADT, ORU^R01 lab results, VXU^V04 vaccinations, SIU^S12 scheduling, ORM^O01 lab orders, DFT^P03 charges, RDE^O11 prescriptions, MDM^T02 notes (hl7/)",
        ["x12"] = "X12 005010, a file each per payer: 837P and 837I claims, 277CA acknowledgments, 835 remittances, 270/271 eligibility, 276/277 claim status, 278 prior authorization, 834 enrollment (x12/)",
        ["ncpdp"] = "NCPDP D.0 pharmacy claims: B1 requests and responses, a file each per drug plan (ncpdp/)",
        ["cda"] = "C-CDA R2.1 documents: a Discharge Summary for each hospital stay, a Progress Note for each visit in the last year (cda/)",
        ["csv"] = "CSV tables: households, patients, coverages, encounters, conditions, observations, medications, immunizations, allergies, procedures, claims, claim lines, prior authorizations, pharmacy claims, notes (csv/)",
    };

    public static IEnumerable<OutputFile> Files(Population population, IEnumerable<string> formats, IEnumerable<PatientRecord>? patients = null)
    {
        var chosen = (patients ?? population.Patients).ToList();
        var want = formats.Select(f => f.Trim().ToLowerInvariant()).ToHashSet();
        foreach (var f in want.Where(f => !Formats.ContainsKey(f))) throw new ArgumentException($"\"{f}\" isn't a format. The formats are {string.Join(", ", Formats.Keys)}.");
        var fhir = new FhirWriter(population);
        if (want.Contains("fhir"))
            foreach (var p in chosen) yield return new($"fhir/{FileName(p)}.json", "fhir", FhirWriter.Json(fhir.Bundle(p)));
        if (want.Contains("fhir-transaction"))
            foreach (var p in chosen) yield return new($"fhir-transactions/{FileName(p)}.json", "fhir", FhirWriter.Json(fhir.Bundle(p, "transaction")));
        if (want.Contains("ndjson"))
            foreach (var (type, lines) in fhir.Bulk(chosen)) yield return new($"ndjson/{type}.ndjson", "ndjson", string.Concat(lines.Select(l => l + "\n")));
        if (want.Contains("hl7"))
        {
            var hl7 = new Hl7Writer(population);
            yield return new("hl7/adt.hl7", "hl7", Hl7Writer.File(hl7.Adt(chosen)));
            yield return new("hl7/oru.hl7", "hl7", Hl7Writer.File(hl7.Oru(chosen)));
            yield return new("hl7/vxu.hl7", "hl7", Hl7Writer.File(hl7.Vxu(chosen)));
            yield return new("hl7/siu.hl7", "hl7", Hl7Writer.File(hl7.Siu(chosen)));
            yield return new("hl7/orm.hl7", "hl7", Hl7Writer.File(hl7.Orm(chosen)));
            yield return new("hl7/dft.hl7", "hl7", Hl7Writer.File(hl7.Dft(chosen)));
            yield return new("hl7/rde.hl7", "hl7", Hl7Writer.File(hl7.Rde(chosen)));
            yield return new("hl7/mdm.hl7", "hl7", Hl7Writer.File(hl7.Mdm(chosen)));
        }
        if (want.Contains("x12"))
            foreach (var x in new X12Writer(population).All(chosen))
                yield return new($"x12/{X12Name(x.Transaction)}-{x.Payer.PayerId}.x12", "x12", x.Text);
        if (want.Contains("ncpdp"))
            foreach (var n in new NcpdpWriter(population).All(chosen))
                yield return new($"ncpdp/{n.Payer.PayerId}-{(n.Responses ? "responses" : "requests")}.ncpdp", "ncpdp", n.Text);
        if (want.Contains("cda"))
            foreach (var d in new CdaWriter(population).All(chosen))
                yield return new(CdaWriter.FileName(d), "cda", d.Xml);
        if (want.Contains("csv"))
            foreach (var t in new CsvWriter(population).Tables(chosen)) yield return new($"csv/{t.Title}.csv", "csv", Export.Csv(t));
    }

    /// <summary>An X12 file's name for its transaction: 837P, 837I, 835, 270, 271, 276, 277, 277CA, 834, 278-request, 278-response.</summary>
    public static string X12Name(string transaction) => transaction switch { "278" => "278-request", "278R" => "278-response", _ => transaction };

    /// <summary>The ways one patient can be shown, for the Output tab and get_patient_as.</summary>
    public static readonly IReadOnlyList<string> Views =
    [
        "fhir", "fhir-transaction", "ndjson", "hl7-adt", "hl7-oru", "hl7-vxu", "hl7-siu", "hl7-orm", "hl7-dft", "hl7-rde", "hl7-mdm",
        "x12-837", "x12-837i", "x12-277ca", "x12-835", "x12-270", "x12-271", "x12-276", "x12-277", "x12-278", "x12-834", "ncpdp", "cda", "notes", "csv",
    ];

    /// <summary>One patient in one of <see cref="Views"/>: their Bundle, their messages, their claims and remittances, their rows.</summary>
    public static string ForPatient(Population population, PatientRecord p, string view)
    {
        var one = new[] { p };
        switch (view.Trim().ToLowerInvariant())
        {
            case "fhir": return FhirWriter.Json(new FhirWriter(population).Bundle(p));
            case "fhir-transaction": return FhirWriter.Json(new FhirWriter(population).Bundle(p, "transaction"));
            case "ndjson": return string.Concat(new FhirWriter(population).Bulk(one).SelectMany(kv => kv.Value.Select(l => l + "\n")));
            case "hl7-adt": return Hl7Writer.File(new Hl7Writer(population).Adt(one)).Replace("\r", "\n", StringComparison.Ordinal);
            case "hl7-oru": return Hl7Writer.File(new Hl7Writer(population).Oru(one)).Replace("\r", "\n", StringComparison.Ordinal);
            case "hl7-vxu": return Hl7Writer.File(new Hl7Writer(population).Vxu(one)).Replace("\r", "\n", StringComparison.Ordinal);
            case "hl7-siu": return Hl7(new Hl7Writer(population).Siu(one), "booked visits");
            case "hl7-orm": return Hl7(new Hl7Writer(population).Orm(one), "lab orders");
            case "hl7-dft": return Hl7(new Hl7Writer(population).Dft(one), "charges");
            case "hl7-rde": return Hl7(new Hl7Writer(population).Rde(one), "prescriptions written at a visit");
            case "hl7-mdm": return Hl7(new Hl7Writer(population).Mdm(one), "notes");
            case "x12-837" or "x12-837i" or "x12-277ca" or "x12-835" or "x12-270" or "x12-271" or "x12-276" or "x12-277" or "x12-278" or "x12-834":
                var kind = view.Trim()[4..].ToUpperInvariant() switch { "837" => "837P", var k => k };
                var files = new X12Writer(population).All(one).Where(x => x.Transaction == kind || (kind == "278" && x.Transaction == "278R")).ToList();
                return files.Count == 0 ? $"(No {kind} for this patient: {Missing(kind)}.)" : string.Concat(files.Select(f => f.Text));
            case "ncpdp":
                var rx = new NcpdpWriter(population).ForPatient(p);
                return rx.Length == 0 ? "(No pharmacy claims for this patient: no prescription filled with a drug plan.)" : rx;
            case "cda":
                var docs = new CdaWriter(population).All(one).ToList();
                if (docs.Count == 0) return "(No C-CDA documents for this patient: no hospital stay, and no visit in the last year.)";
                var latest = docs.OrderByDescending(d => d.Note.IsDischargeSummary).ThenByDescending(d => d.Note.When).First();
                return $"<!-- {docs.Count} document{(docs.Count == 1 ? "" : "s")}; showing {(latest.Note.IsDischargeSummary ? "the latest discharge summary" : "the latest progress note")}, {CdaWriter.FileName(latest)} -->\n" + latest.Xml;
            case "notes":
                var notes = Notes.For(p, population.AsOf).ToList();
                return notes.Count == 0 ? "(No notes for this patient.)" : string.Join("\n\n────────────────────────────────────────\n\n", notes.Select(n => n.Text));
            case "csv":
                return string.Join("\n", new CsvWriter(population).Tables(one).Where(t => t.Rows.Count > 0).Select(t => $"# {t.Title}\n{Export.Csv(t)}"));
            default:
                throw new ArgumentException($"\"{view}\" isn't a way to show a patient. The ways are {string.Join(", ", Views)}.");
        }
    }

    private static string Hl7(IEnumerable<Writers.Hl7Message> messages, string what)
    {
        var text = Hl7Writer.File(messages).Replace("\r", "\n", StringComparison.Ordinal);
        return text.Length == 0 ? $"(No {what} for this patient.)" : text;
    }

    private static string Missing(string kind) => kind switch
    {
        "835" => "no claim has been decided yet", "270" or "271" => "no current coverage to ask about", "276" or "277" => "no claim open or sent in the last month",
        "278" => "no prior authorization (they're for hospital stays and surgery under Medicaid and commercial plans)", "834" => "no enrollment change in the history (or not with an employer or Medicaid)",
        "837I" or "277CA" when kind == "837I" => "no hospital claims", _ => "no claims",
    };

    /// <summary>A patient's file name: family, given and the start of their id (Brown_Maria_3f2a9c1d).</summary>
    public static string FileName(PatientRecord p) =>
        $"{Safe(p.Person.Family)}_{Safe(p.Person.Given)}_{p.Person.Id[..8]}";

    private static string Safe(string s) => new(s.Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>The checks for a file, by its kind. NDJSON is checked a resource type at a time, without the others to resolve against.</summary>
    public static IEnumerable<Finding> Check(OutputFile f) => f.Kind switch
    {
        "fhir" => Checks.Fhir(f.Path, f.Text),
        "ndjson" => Checks.Fhir(f.Path, f.Text).Where(x => !x.Text.Contains("isn't in the open files", StringComparison.Ordinal)),
        "hl7" => Checks.Hl7(f.Path, f.Text),
        "x12" => Checks.X12(f.Path, f.Text),
        "ncpdp" => Checks.Ncpdp(f.Path, f.Text),
        "cda" => Checks.Cda(f.Path, f.Text),
        _ => [],
    };

    /// <summary>
    /// Writes the files to a folder that doesn't exist yet or is empty (it never writes over anything), with
    /// manifest.json. Returns the files written, relative to the folder.
    /// </summary>
    public static IReadOnlyList<string> Write(Population population, string folder, IEnumerable<string> formats, IEnumerable<PatientRecord>? patients = null, CancellationToken cancel = default)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException($"{folder} isn't empty: give a new folder (nothing is ever written over).");
        var written = new List<string>();
        foreach (var f in Files(population, formats, patients))
        {
            cancel.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, f.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, f.Text, new UTF8Encoding(f.Kind == "csv"));
            written.Add(f.Path);
        }
        File.WriteAllText(Path.Combine(folder, "manifest.json"), Manifest(population, formats, written, patients?.Count()));
        written.Add("manifest.json");
        return written;
    }

    public static string Manifest(Population population, IEnumerable<string> formats, IReadOnlyList<string> files, int? patients = null)
    {
        var o = new JsonObject
        {
            ["generator"] = "AVA Synthetic Patients",
            ["note"] = "Every person, identifier, address and record here is made up.",
            ["settings"] = JsonSerializer.SerializeToNode(population.Settings),
            ["formats"] = new JsonArray(formats.Select(f => (JsonNode)f).ToArray()),
            ["patients"] = patients ?? population.Patients.Count,
            ["files"] = new JsonArray(files.Select(f => (JsonNode)f).ToArray()),
        };
        return o.ToJsonString(FhirWriter.Indented);
    }
}
