using System.Globalization;
using System.Xml.Linq;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>A C-CDA document the writer made: whose, which note, and its XML.</summary>
public sealed record CdaDocument(PatientRecord Patient, Note Note, string Xml);

/// <summary>
/// Notes as HL7 C-CDA R2.1 documents: a Discharge Summary for every hospital stay and a Progress Note for each visit in
/// the record's last year. Each has the US Realm Header (patient, author, custodian, legal authenticator, the encounter)
/// and the sections its document template calls for, written as narrative (the "entries optional" section templates):
/// for a progress note, subjective, objective, assessment, plan, allergies and medications; for a discharge summary,
/// allergies, hospital course, discharge diagnoses, procedures, discharge medications and the plan. A note an agent
/// rewrote goes in whole, in the assessment and plan (or hospital course) section.
/// </summary>
public sealed class CdaWriter(Population population)
{
    private static readonly XNamespace V3 = "urn:hl7-org:v3";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly XNamespace Sdtc = "urn:hl7-org:sdtc";
    private readonly Clock _clock = new(population.Settings.State);
    private const string Loinc = "2.16.840.1.113883.6.1";
    private const string NpiOid = "2.16.840.1.113883.4.6";
    /// <summary>The generator's MRNs: under HL7's root for examples.</summary>
    public const string MrnOid = "2.16.840.1.113883.19.5.99999.1";

    /// <summary>The documents: discharge summaries, progress notes, or both.</summary>
    public IEnumerable<CdaDocument> All(IEnumerable<PatientRecord>? patients = null, bool discharge = true, bool progress = true)
    {
        var lastYear = population.AsOf.AddYears(-1);
        foreach (var p in patients ?? population.Patients)
            foreach (var n in Notes.For(p, population.AsOf).Where(n => n.IsDischargeSummary ? discharge : progress && n.When > lastYear))
                yield return new CdaDocument(p, n, Document(p, n));
    }

    /// <summary>The path a document is written to: the patient's folder, then the visit and kind.</summary>
    public static string FileName(CdaDocument d) =>
        $"cda/{Output.FileName(d.Patient)}/{d.Note.Encounter.VisitNumber}-{(d.Note.IsDischargeSummary ? "discharge-summary" : "progress-note")}.xml";

    private string Ts(DateTime t) => _clock.Hl7(t);

    private static XElement E(string name, params object?[] content) => new(V3 + name, content);

    private static XElement Template(string root, string? extension = null) =>
        E("templateId", new XAttribute("root", root), extension == null ? null : new XAttribute("extension", extension));

    private static XElement Coded(string name, string code, string system, string display, string? systemName = null) =>
        E(name, new XAttribute("code", code), new XAttribute("codeSystem", system), systemName == null ? null : new XAttribute("codeSystemName", systemName), new XAttribute("displayName", display));

    private static XElement Addr(Address a, string use) =>
        E("addr", new XAttribute("use", use), E("streetAddressLine", a.Line), E("city", a.City), E("state", a.State), E("postalCode", a.Zip), E("country", "US"));

    private static XElement Tel(string phone, string use) =>
        E("telecom", new XAttribute("use", use), new XAttribute("value", "tel:+1" + new string(phone.Where(char.IsAsciiDigit).ToArray())));

    private static XElement Name(string given, string? middle, string family, string? prefix = null) =>
        E("name", prefix == null ? null : E("prefix", prefix), E("given", given), middle == null ? null : E("given", middle), E("family", family));

    private static XElement Author(Practitioner d, Organization where, DateTime? time, string element, Func<DateTime, string> ts) =>
        E(element,
            time is { } t ? E("time", new XAttribute("value", ts(t))) : null,
            E(element == "author" ? "assignedAuthor" : "assignedEntity",
                E("id", new XAttribute("root", NpiOid), new XAttribute("extension", d.Npi)),
                element == "author" ? Coded("code", d.Taxonomy, "2.16.840.1.113883.6.101", d.Specialty, "NUCC") : null,
                Addr(where.Address, "WP"), Tel(where.Phone, "WP"),
                E("assignedPerson", Name(d.Given, null, d.Family, "Dr."))));

    public string Document(PatientRecord rec, Note note)
    {
        var p = rec.Person;
        var e = note.Encounter;
        var discharge = note.IsDischargeSummary;
        var recordTarget = E("recordTarget", E("patientRole",
            E("id", new XAttribute("root", MrnOid), new XAttribute("extension", p.Mrn)),
            E("id", new XAttribute("root", "2.16.840.1.113883.4.1"), new XAttribute("extension", p.Ssn)),
            Addr(p.Address, "HP"), Tel(p.Phone, "HP"),
            E("patient",
                E("name", new XAttribute("use", "L"), E("given", p.Given), E("given", p.Middle), E("family", p.Family)),
                Coded("administrativeGenderCode", p.Sex == Sex.Female ? "F" : "M", "2.16.840.1.113883.5.1", p.Sex == Sex.Female ? "Female" : "Male", "AdministrativeGender"),
                E("birthTime", new XAttribute("value", p.BirthDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture))),
                p.Deceased is { } died ? new XElement(Sdtc + "deceasedInd", new XAttribute("value", "true")) : null,
                p.Deceased is { } d2 ? new XElement(Sdtc + "deceasedTime", new XAttribute("value", Ts(d2))) : null,
                Coded("maritalStatusCode", p.MaritalStatus, "2.16.840.1.113883.5.2", p.MaritalStatus switch { "M" => "Married", "D" => "Divorced", "W" => "Widowed", _ => "Never Married" }, "MaritalStatus"),
                Coded("raceCode", p.Race.Value, "2.16.840.1.113883.6.238", p.Race.Display, "CDC Race and Ethnicity"),
                Coded("ethnicGroupCode", p.Ethnicity.Value, "2.16.840.1.113883.6.238", p.Ethnicity.Display, "CDC Race and Ethnicity"),
                E("languageCommunication", E("languageCode", new XAttribute("code", p.Language == "es" ? "es" : "en")), E("preferenceInd", new XAttribute("value", "true")))),
            E("providerOrganization", E("id", new XAttribute("root", NpiOid), new XAttribute("extension", rec.Clinic.Npi)), E("name", rec.Clinic.Name),
                Tel(rec.Clinic.Phone, "WP"), Addr(rec.Clinic.Address, "WP"))));

        var encounter = E("componentOf", E("encompassingEncounter",
            E("id", new XAttribute("root", "2.16.840.1.113883.19.5.99999.2"), new XAttribute("extension", e.VisitNumber)),
            Coded("code", e.Class, "2.16.840.1.113883.5.4", e.Class switch { "IMP" => "inpatient encounter", "EMER" => "emergency", _ => "ambulatory" }, "ActCode"),
            E("effectiveTime", E("low", new XAttribute("value", Ts(e.Start))), E("high", new XAttribute("value", Ts(e.End)))),
            discharge ? Coded("dischargeDispositionCode", e.DischargeStatus, "2.16.840.1.113883.6.301.5", e.DischargeStatus switch
            {
                "03" => "Discharged/transferred to skilled nursing facility", "06" => "Discharged/transferred to home under care of home health service", "20" => "Expired",
                _ => "Discharged to home or self care",
            }, "NUBC UB-04 FL17 Patient Status") : null,
            E("responsibleParty", E("assignedEntity", E("id", new XAttribute("root", NpiOid), new XAttribute("extension", e.Practitioner.Npi)),
                E("assignedPerson", Name(e.Practitioner.Given, null, e.Practitioner.Family, "Dr.")))),
            E("location", E("healthCareFacility", E("id", new XAttribute("root", NpiOid), new XAttribute("extension", e.Organization.Npi)),
                E("location", E("name", e.Organization.Name), Addr(e.Organization.Address, "WP"))))));

        var doc = E("ClinicalDocument",
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(XNamespace.Xmlns + "sdtc", Sdtc),
            E("realmCode", new XAttribute("code", "US")),
            E("typeId", new XAttribute("root", "2.16.840.1.113883.1.3"), new XAttribute("extension", "POCD_HD000040")),
            Template("2.16.840.1.113883.10.20.22.1.1"), Template("2.16.840.1.113883.10.20.22.1.1", "2015-08-01"),
            discharge ? Template("2.16.840.1.113883.10.20.22.1.8") : Template("2.16.840.1.113883.10.20.22.1.9"),
            discharge ? Template("2.16.840.1.113883.10.20.22.1.8", "2015-08-01") : Template("2.16.840.1.113883.10.20.22.1.9", "2015-08-01"),
            E("id", new XAttribute("root", note.Id)),
            Coded("code", note.Type.Value, Loinc, discharge ? "Discharge summary" : "Progress note", "LOINC"),
            E("title", note.Title),
            E("effectiveTime", new XAttribute("value", Ts(note.When))),
            Coded("confidentialityCode", "N", "2.16.840.1.113883.5.25", "normal", "Confidentiality"),
            E("languageCode", new XAttribute("code", "en-US")),
            E("setId", new XAttribute("root", note.Id)),
            E("versionNumber", new XAttribute("value", "1")),
            recordTarget,
            Author(note.Author, e.Organization, note.When, "author", Ts),
            E("custodian", E("assignedCustodian", E("representedCustodianOrganization",
                E("id", new XAttribute("root", NpiOid), new XAttribute("extension", e.Organization.Npi)), E("name", e.Organization.Name),
                Tel(e.Organization.Phone, "WP"), Addr(e.Organization.Address, "WP")))),
            E("legalAuthenticator", E("time", new XAttribute("value", Ts(note.When))), E("signatureCode", new XAttribute("code", "S")),
                E("assignedEntity", E("id", new XAttribute("root", NpiOid), new XAttribute("extension", note.Author.Npi)),
                    Addr(e.Organization.Address, "WP"), Tel(e.Organization.Phone, "WP"), E("assignedPerson", Name(note.Author.Given, null, note.Author.Family, "Dr.")))),
            E("documentationOf", E("serviceEvent", new XAttribute("classCode", "PCPR"),
                E("effectiveTime", E("low", new XAttribute("value", Ts(e.Start))), E("high", new XAttribute("value", Ts(e.End)))))),
            encounter,
            E("component", E("structuredBody", (discharge ? DischargeSections(rec, note) : ProgressSections(rec, note)).Select(s => E("component", s)))));
        return new XDeclaration("1.0", "UTF-8", null) + "\n" + doc.ToString(SaveOptions.None);
    }

    // ───────────────────────────── sections ─────────────────────────────

    private static XElement Section(string code, string title, IEnumerable<XElement> templates, object text, (string Code, string Display)? translation = null)
    {
        var coded = Coded("code", code, Loinc, title, "LOINC");
        if (translation is { } t) coded.Add(Coded("translation", t.Code, Loinc, t.Display, "LOINC"));
        return E("section", templates, coded, E("title", title), E("text", text));
    }

    private static IEnumerable<XElement> Templates(string root, string? extension) =>
        extension == null ? [Template(root)] : [Template(root), Template(root, extension)];

    private static XElement List(IEnumerable<string> items, string empty)
    {
        var all = items.ToList();
        return all.Count == 0 ? E("paragraph", empty) : E("list", all.Select(i => E("item", i)));
    }

    private static XElement Paragraphs(string text) =>
        E("list", text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Select(l => E("item", l)));

    private static XElement AllergySection(PatientRecord p, DateTime when) => Section("48765-2", "Allergies and adverse reactions", Templates("2.16.840.1.113883.10.20.22.2.6", "2015-08-01"),
        List(p.Allergies.Where(a => a.Recorded <= when).Select(a => $"{a.Substance.Display}: {a.Reaction.Display} ({a.Criticality} criticality)"), "No known allergies."));

    private IEnumerable<XElement> ProgressSections(PatientRecord p, Note note)
    {
        var e = note.Encounter;
        var obs = p.Observations.Where(o => o.Encounter == e).ToList();
        yield return AllergySection(p, e.Start);
        yield return Section("10160-0", "Medications", Templates("2.16.840.1.113883.10.20.22.2.1", "2014-06-09"),
            List(p.Medications.Where(m => m.ActiveOn(e.Start)).Select(m => $"{m.Drug.Display}: {m.Dosage}"), "No current medications."));
        yield return Section("61150-9", "Subjective", Templates("2.16.840.1.113883.10.20.21.2.2", null),
            E("paragraph", $"Seen for {(e.Reason?.Display ?? e.Type.Display).ToLowerInvariant()}."));
        var objective = obs.Where(o => o.Value != null || o.Components.Count > 0)
            .Select(o => o.Components.Count > 0 ? $"{o.Code.Display}: {string.Join("/", o.Components.Select(c => c.Value.ToString(CultureInfo.InvariantCulture)))} mmHg"
                : $"{o.Code.Display}: {o.Value!.Value.ToString(CultureInfo.InvariantCulture)} {o.Unit}".TrimEnd());
        yield return Section("61149-1", "Objective", Templates("2.16.840.1.113883.10.20.21.2.1", null), List(objective, "No measurements recorded."));
        if (note.Rewritten)
            yield return Section("51847-2", "Assessment and plan", Templates("2.16.840.1.113883.10.20.22.2.9", "2014-06-09"), Paragraphs(note.Text));
        else
        {
            yield return Section("51848-0", "Assessment", Templates("2.16.840.1.113883.10.20.22.2.8", null), List(e.Diagnoses.Select(d => $"{d.Display} ({d.Value})"), "No diagnoses recorded."));
            yield return Section("18776-5", "Plan of treatment", Templates("2.16.840.1.113883.10.20.22.2.10", "2014-06-09"),
                List(p.Medications.Where(m => m.Encounter == e).Select(m => $"Start {m.Drug.Display}: {m.Dosage}")
                    .Concat(p.Immunizations.Where(i => i.Encounter == e).Select(i => $"Given {i.Vaccine.Display}"))
                    .Concat(p.Procedures.Where(x => x.Encounter == e).Select(x => $"Performed {x.Code.Display.ToLowerInvariant()}")), "Continue current care."));
        }
    }

    private IEnumerable<XElement> DischargeSections(PatientRecord p, Note note)
    {
        var e = note.Encounter;
        yield return AllergySection(p, e.End);
        yield return Section("8648-8", "Hospital course", Templates("1.3.6.1.4.1.19376.1.5.3.1.3.5", null), Paragraphs(note.Rewritten ? note.Text : Course(note.Text)));
        yield return Section("11535-2", "Hospital discharge diagnosis", Templates("2.16.840.1.113883.10.20.22.2.24", "2015-08-01"),
            List(e.Diagnoses.Select(d => $"{d.Display} ({d.Value})"), "None recorded."), ("78375-3", "Discharge diagnosis Narrative"));
        yield return Section("47519-4", "Procedures", Templates("2.16.840.1.113883.10.20.22.2.7", "2014-06-09"),
            List(p.Procedures.Where(x => x.Encounter == e).Select(x => $"{x.Code.Display}, {x.When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"), "No procedures."));
        yield return Section("10183-2", "Hospital discharge medications", Templates("2.16.840.1.113883.10.20.22.2.11", "2015-08-01"),
            List(p.Medications.Where(m => m.Start <= e.End && (m.Stopped == null || m.Stopped > e.End)).Select(m => $"{m.Drug.Display}: {m.Dosage}"), "None."));
        yield return Section("18776-5", "Plan of treatment", Templates("2.16.840.1.113883.10.20.22.2.10", "2014-06-09"),
            E("paragraph", e.DischargeStatus == "20" ? "The patient died during the stay." : $"Follow up with {p.Pcp.Name} within two weeks."));
    }

    /// <summary>The hospital course from a discharge summary's text: the paragraph under its heading.</summary>
    private static string Course(string text)
    {
        var lines = text.Split('\n');
        var i = Array.FindIndex(lines, l => l.Trim() == "HOSPITAL COURSE");
        return i < 0 || i + 1 >= lines.Length ? text : lines[i + 1];
    }
}
