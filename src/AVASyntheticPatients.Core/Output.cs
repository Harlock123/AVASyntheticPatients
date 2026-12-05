using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AVASyntheticPatients.Core.Writers;

namespace AVASyntheticPatients.Core;

/// <summary>A file the generator writes: where it goes (relative to the output folder), its kind, and its text.</summary>
public sealed record OutputFile(string Path, string Kind, string Text);

/// <summary>One file type inside a format: its key (as a choice names it), a short label, and what it holds.</summary>
public sealed record FormatPart(string Key, string Label, string Description);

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

    /// <summary>
    /// The file types inside a format, which can be chosen one by one: "x12:834,837P" writes just those two, where
    /// "x12" writes every X12 transaction. A format with none listed here is all or nothing.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<FormatPart>> Parts = new Dictionary<string, IReadOnlyList<FormatPart>>
    {
        ["hl7"] =
        [
            new("adt", "ADT", "Admissions, discharges, registrations and transfers (adt.hl7)"),
            new("oru", "ORU", "ORU^R01 lab results (oru.hl7)"),
            new("vxu", "VXU", "VXU^V04 vaccinations (vxu.hl7)"),
            new("siu", "SIU", "SIU^S12 appointments (siu.hl7)"),
            new("orm", "ORM", "ORM^O01 lab orders (orm.hl7)"),
            new("dft", "DFT", "DFT^P03 charges (dft.hl7)"),
            new("rde", "RDE", "RDE^O11 prescriptions (rde.hl7)"),
            new("mdm", "MDM", "MDM^T02 notes (mdm.hl7)"),
        ],
        ["x12"] =
        [
            new("837P", "837P", "Professional claims, 005010X222A1"),
            new("837I", "837I", "Institutional (hospital) claims, 005010X223A2"),
            new("277CA", "277CA", "Claim acknowledgments, 005010X214"),
            new("835", "835", "Remittances, 005010X221A1"),
            new("270", "270", "Eligibility inquiries, 005010X279A1"),
            new("271", "271", "Eligibility responses, 005010X279A1"),
            new("276", "276", "Claim status inquiries, 005010X212"),
            new("277", "277", "Claim status responses, 005010X212"),
            new("278-request", "278 req", "Prior authorization requests, 005010X217"),
            new("278-response", "278 resp", "Prior authorization responses, 005010X217"),
            new("834", "834", "Enrollment and maintenance, 005010X220A1"),
        ],
        ["ncpdp"] =
        [
            new("requests", "requests", "B1 billing requests, a file per drug plan"),
            new("responses", "responses", "The plans' responses: paid, rejected"),
        ],
        ["cda"] =
        [
            new("discharge-summary", "discharge", "A Discharge Summary for each hospital stay"),
            new("progress-note", "progress", "A Progress Note for each visit in the last year"),
        ],
        ["csv"] = new[]
        {
            "households", "patients", "coverages", "encounters", "conditions", "observations", "medications", "immunizations",
            "allergies", "procedures", "claims", "claim_lines", "prior_authorizations", "pharmacy_claims", "notes",
        }.Select(t => new FormatPart(t, t, $"csv/{t}.csv")).ToList(),
    };

    /// <summary>
    /// Reads a choice of formats: each a format ("x12", every file type in it), or a format and some of its file types
    /// ("x12:834,837P", or "x12:834+837P"). Since a command line splits on commas, a file type standing on its own after
    /// "x12:834" is taken as the same format's ("x12:834", "837P"). Case doesn't matter. Returns each format chosen with
    /// its file types, or null for all of them; throws on anything it doesn't know.
    /// </summary>
    public static Dictionary<string, HashSet<string>?> Parse(IEnumerable<string> formats)
    {
        var chosen = new Dictionary<string, HashSet<string>?>();
        string? last = null;
        string Format(string name) =>
            Formats.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"\"{name}\" isn't a format. The formats are {string.Join(", ", Formats.Keys)}.");
        FormatPart? PartOf(string format, string name) =>
            Parts.GetValueOrDefault(format)?.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Label.Equals(name, StringComparison.OrdinalIgnoreCase));
        void Add(string format, string name)
        {
            var part = PartOf(format, name) ?? throw new ArgumentException(Parts.ContainsKey(format)
                ? $"\"{name}\" isn't one of {format}'s file types: {string.Join(", ", Parts[format].Select(p => p.Key))}."
                : $"{format} is written whole; it has no file types to choose.");
            if (chosen.TryGetValue(format, out var set) && set == null) return;
            (chosen[format] = set ?? [])!.Add(part.Key);
        }
        foreach (var token in formats.SelectMany(f => f.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            var colon = token.IndexOf(':');
            if (colon >= 0)
            {
                last = Format(token[..colon].Trim());
                var names = token[(colon + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (names.Length == 0) chosen[last] = null;
                foreach (var n in names) Add(last, n);
            }
            else if (Formats.Keys.Any(k => k.Equals(token, StringComparison.OrdinalIgnoreCase)))
            {
                chosen[Format(token)] = null;
                last = null;
            }
            else if (last != null && PartOf(last, token) != null) Add(last, token);
            else Format(token);
        }
        // Every file type of a format is the whole format.
        foreach (var (f, set) in chosen.ToList())
            if (set != null && Parts.TryGetValue(f, out var all) && all.All(p => set.Contains(p.Key))) chosen[f] = null;
        return chosen;
    }

    /// <summary>A choice of formats written out the way <see cref="Parse"/> reads it, in the formats' order: "fhir", "x12:837P+834".</summary>
    public static List<string> Describe(IReadOnlyDictionary<string, HashSet<string>?> chosen) =>
        [.. Formats.Keys.Where(chosen.ContainsKey).Select(f => chosen[f] is { } set
            ? $"{f}:{string.Join("+", Parts[f].Where(p => set.Contains(p.Key)).Select(p => p.Key))}"
            : f)];

    /// <summary>The same choice of formats without one of them (the checks leave out CSV, which has nothing to check).</summary>
    public static List<string> Without(IEnumerable<string> formats, string format)
    {
        var chosen = Parse(formats);
        chosen.Remove(format);
        return Describe(chosen);
    }

    /// <param name="x12OneFile">
    /// One X12 file per transaction (x12/834.x12) holding every payer's interchange one after another, in place of a
    /// file per transaction and payer (x12/834-SYNBP1.x12), which is how trading partners exchange them.
    /// </param>
    public static IEnumerable<OutputFile> Files(Population population, IEnumerable<string> formats, IEnumerable<PatientRecord>? patients = null, bool x12OneFile = false)
    {
        var chosen = (patients ?? population.Patients).ToList();
        var want = Parse(formats);
        bool Has(string format, string? part = null) => want.TryGetValue(format, out var set) && (set == null || part == null || set.Contains(part));
        var fhir = new FhirWriter(population);
        if (Has("fhir"))
            foreach (var p in chosen) yield return new($"fhir/{FileName(p)}.json", "fhir", FhirWriter.Json(fhir.Bundle(p)));
        if (Has("fhir-transaction"))
            foreach (var p in chosen) yield return new($"fhir-transactions/{FileName(p)}.json", "fhir", FhirWriter.Json(fhir.Bundle(p, "transaction")));
        if (Has("ndjson"))
            foreach (var (type, lines) in fhir.Bulk(chosen)) yield return new($"ndjson/{type}.ndjson", "ndjson", string.Concat(lines.Select(l => l + "\n")));
        if (Has("hl7"))
        {
            var hl7 = new Hl7Writer(population);
            (string Part, Func<IEnumerable<Hl7Message>> Messages)[] feeds =
            [
                ("adt", () => hl7.Adt(chosen)), ("oru", () => hl7.Oru(chosen)), ("vxu", () => hl7.Vxu(chosen)), ("siu", () => hl7.Siu(chosen)),
                ("orm", () => hl7.Orm(chosen)), ("dft", () => hl7.Dft(chosen)), ("rde", () => hl7.Rde(chosen)), ("mdm", () => hl7.Mdm(chosen)),
            ];
            foreach (var (part, messages) in feeds)
                if (Has("hl7", part)) yield return new($"hl7/{part}.hl7", "hl7", Hl7Writer.File(messages()));
        }
        if (Has("x12"))
        {
            var x12 = new X12Writer(population).All(chosen, t => Has("x12", X12Name(t)));
            if (x12OneFile)
                foreach (var t in x12.GroupBy(x => X12Name(x.Transaction)).OrderBy(g => Parts["x12"].ToList().FindIndex(p => p.Key == g.Key)))
                    yield return new($"x12/{t.Key}.x12", "x12", string.Concat(t.Select(x => x.Text)));
            else
                foreach (var x in x12)
                    yield return new($"x12/{X12Name(x.Transaction)}-{x.Payer.PayerId}.x12", "x12", x.Text);
        }
        if (Has("ncpdp"))
            foreach (var n in new NcpdpWriter(population).All(chosen).Where(n => Has("ncpdp", n.Responses ? "responses" : "requests")))
                yield return new($"ncpdp/{n.Payer.PayerId}-{(n.Responses ? "responses" : "requests")}.ncpdp", "ncpdp", n.Text);
        if (Has("cda"))
            foreach (var d in new CdaWriter(population).All(chosen, discharge: Has("cda", "discharge-summary"), progress: Has("cda", "progress-note")))
                yield return new(CdaWriter.FileName(d), "cda", d.Xml);
        if (Has("csv"))
            foreach (var t in new CsvWriter(population).Tables(chosen).Where(t => Has("csv", t.Title))) yield return new($"csv/{t.Title}.csv", "csv", Export.Csv(t));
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
        "x12" => CheckX12(f),
        "ncpdp" => Checks.Ncpdp(f.Path, f.Text),
        "cda" => Checks.Cda(f.Path, f.Text),
        _ => [],
    };

    /// <summary>An X12 file, an interchange at a time when it holds several (one per payer); a finding says which.</summary>
    private static IEnumerable<Finding> CheckX12(OutputFile f)
    {
        var interchanges = System.Text.RegularExpressions.Regex.Split(f.Text, @"(?=^ISA\*)", System.Text.RegularExpressions.RegexOptions.Multiline).Where(x => x.Length > 0).ToList();
        if (interchanges.Count <= 1) return Checks.X12(f.Path, f.Text);
        return interchanges.SelectMany((x, i) => Checks.X12(f.Path, x).Select(found => found with { Where = $"interchange {i + 1}: {found.Where}" }));
    }

    /// <summary>
    /// Writes the files to a folder that doesn't exist yet or is empty (it never writes over anything), with
    /// manifest.json. Returns the files written, relative to the folder.
    /// </summary>
    public static IReadOnlyList<string> Write(Population population, string folder, IEnumerable<string> formats, IEnumerable<PatientRecord>? patients = null, CancellationToken cancel = default, bool x12OneFile = false)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException($"{folder} isn't empty: give a new folder (nothing is ever written over).");
        var written = new List<string>();
        foreach (var f in Files(population, formats, patients, x12OneFile))
        {
            cancel.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, f.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, f.Text, new UTF8Encoding(f.Kind == "csv"));
            written.Add(f.Path);
        }
        File.WriteAllText(Path.Combine(folder, "manifest.json"), Manifest(population, formats, written, patients?.Count(), x12OneFile));
        written.Add("manifest.json");
        return written;
    }

    public static string Manifest(Population population, IEnumerable<string> formats, IReadOnlyList<string> files, int? patients = null, bool x12OneFile = false)
    {
        var o = new JsonObject
        {
            ["generator"] = "AVA Synthetic Patients",
            ["note"] = "Every person, identifier, address and record here is made up.",
            ["settings"] = JsonSerializer.SerializeToNode(population.Settings),
            ["formats"] = new JsonArray(Describe(Parse(formats)).Select(f => (JsonNode)f).ToArray()),
            ["x12_files"] = x12OneFile ? "one per transaction, every payer's interchange in it" : "one per transaction and payer",
            ["patients"] = patients ?? population.Patients.Count,
            ["files"] = new JsonArray(files.Select(f => (JsonNode)f).ToArray()),
        };
        return o.ToJsonString(FhirWriter.Indented);
    }
}
