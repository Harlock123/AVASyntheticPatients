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
        ["hl7"] = "HL7 v2.5.1 feeds: ADT, ORU^R01 lab results and VXU^V04 vaccinations (hl7/)",
        ["x12"] = "X12 005010: 837P claims, 835 remittances, 270/271 eligibility, a file each per payer (x12/)",
        ["csv"] = "CSV tables: patients, coverages, encounters, conditions, observations, medications, immunizations, allergies, procedures, claims, claim lines (csv/)",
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
        }
        if (want.Contains("x12"))
            foreach (var x in new X12Writer(population).All(chosen))
                yield return new($"x12/{x.Transaction}-{x.Payer.PayerId}.x12", "x12", x.Text);
        if (want.Contains("csv"))
            foreach (var t in new CsvWriter(population).Tables(chosen)) yield return new($"csv/{t.Title}.csv", "csv", Export.Csv(t));
    }

    /// <summary>The ways one patient can be shown, for the Output tab and get_patient_as.</summary>
    public static readonly IReadOnlyList<string> Views =
        ["fhir", "fhir-transaction", "ndjson", "hl7-adt", "hl7-oru", "hl7-vxu", "x12-837", "x12-835", "x12-270", "x12-271", "csv"];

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
            case "x12-837" or "x12-835" or "x12-270" or "x12-271":
                var kind = view.Trim()[4..].ToUpperInvariant();
                var files = new X12Writer(population).All(one).Where(x => x.Transaction.TrimEnd('P') == kind).ToList();
                return files.Count == 0 ? $"(No {kind} for this patient{(kind == "835" ? ": no claim has been decided yet" : kind is "270" or "271" ? ": no current coverage to ask about" : ": no claims")}.)" : string.Concat(files.Select(f => f.Text));
            case "csv":
                return string.Join("\n", new CsvWriter(population).Tables(one).Where(t => t.Rows.Count > 0).Select(t => $"# {t.Title}\n{Export.Csv(t)}"));
            default:
                throw new ArgumentException($"\"{view}\" isn't a way to show a patient. The ways are {string.Join(", ", Views)}.");
        }
    }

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
