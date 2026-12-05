using System.Globalization;
using System.Text;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>An HL7 v2 message the writer made: when it happened, its type, and its text (segments ending in CR).</summary>
public sealed record Hl7Message(DateTime When, string Type, string ControlId, PatientRecord Patient, string Text);

/// <summary>
/// HL7 v2.5.1 feeds from a population, as an interface engine would see them: ADT (A04 for each outpatient or
/// emergency visit, A01 and A03 for a hospital stay, with next of kin), ORU^R01 (each lab report with its results),
/// VXU^V04 (the vaccines given at a visit), SIU^S12 (each planned visit as it's booked), ORM^O01 (each lab order),
/// DFT^P03 (each visit's charges, the practitioner's and the hospital's), RDE^O11 (each prescription) and MDM^T02 (each
/// note, a line to an OBX). Each feed is in time order across everyone; values are escaped as HL7 requires.
/// </summary>
public sealed partial class Hl7Writer(Population population)
{
    private readonly Clock _clock = new(population.Settings.State);
    private const string Sender = "AVASYNTH";

    public IEnumerable<Hl7Message> Adt(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, AdtFor);

    public IEnumerable<Hl7Message> Oru(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, OruFor);

    public IEnumerable<Hl7Message> Vxu(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, VxuFor);

    public IEnumerable<Hl7Message> Siu(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, SiuFor);

    public IEnumerable<Hl7Message> Orm(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, OrmFor);

    public IEnumerable<Hl7Message> Dft(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, DftFor);

    public IEnumerable<Hl7Message> Rde(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, RdeFor);

    public IEnumerable<Hl7Message> Mdm(IEnumerable<PatientRecord>? patients = null) => Ordered(patients, MdmFor);

    /// <summary>A feed's messages as a file: each message's segments end in CR, and a line break separates messages.</summary>
    public static string File(IEnumerable<Hl7Message> messages) => string.Concat(messages.Select(m => m.Text + "\n"));

    private IEnumerable<Hl7Message> Ordered(IEnumerable<PatientRecord>? patients, Func<PatientRecord, IEnumerable<(DateTime When, string Type, Func<string, string> Text)>> make)
    {
        var all = (patients ?? population.Patients).SelectMany(p => make(p).Select(m => (p, m))).OrderBy(x => x.m.When).ThenBy(x => x.p.Number).ToList();
        var n = 0;
        foreach (var (p, m) in all)
        {
            var id = $"{m.Type.Replace("^", "", StringComparison.Ordinal)}{m.When:yyyyMMdd}{++n:D6}";
            yield return new Hl7Message(m.When, m.Type, id, p, m.Text(id));
        }
    }

    // ───────────────────────────── ADT ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> AdtFor(PatientRecord p)
    {
        foreach (var e in p.Encounters)
        {
            if (e.IsInpatient)
            {
                yield return (e.Start, "ADT^A01", id => Adt(p, e, "A01", e.Start, id, discharged: false));
                yield return (e.End, "ADT^A03", id => Adt(p, e, "A03", e.End, id, discharged: true));
            }
            else yield return (e.Start, "ADT^A04", id => Adt(p, e, "A04", e.Start, id, discharged: false));
        }
    }

    private string Adt(PatientRecord p, Encounter e, string evn, DateTime when, string id, bool discharged)
    {
        var b = new Builder();
        b.Msh(_clock.Hl7(when), e.Organization, $"ADT^{evn}^ADT_A01", id);
        b.Seg("EVN", (1, evn), (2, _clock.Hl7(when)));
        Pid(b, p, when);
        Nk1(b, p);
        Pv1(b, e, discharged);
        var i = 0;
        foreach (var d in e.Diagnoses)
            b.Seg("DG1", (1, N(++i)), (3, $"{E(d.Value)}^{E(d.Display)}^I10"), (5, _clock.Hl7(e.Start)), (6, discharged ? "F" : i == 1 && e.IsInpatient ? "A" : "W"));
        if (e.Coverage is { } c) In1(b, p, c);
        return b.Text;
    }

    // ───────────────────────────── ORU ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> OruFor(PatientRecord p) =>
        p.Reports.Select(r => (r.When.AddHours(3), "ORU^R01", (Func<string, string>)(id => Oru(p, r, id))));

    private string Oru(PatientRecord p, Report r, string id)
    {
        var e = r.Encounter;
        var b = new Builder();
        b.Msh(_clock.Hl7(r.When.AddHours(3)), e.Organization, "ORU^R01^ORU_R01", id);
        Pid(b, p, r.When);
        Pv1(b, e, discharged: false);
        var orderer = Xcn(e.Practitioner);
        b.Seg("ORC", (1, "RE"), (2, $"{r.OrderNumber}^{Sender}"), (3, $"{r.OrderNumber}^LAB"), (5, "CM"), (9, _clock.Hl7(r.When)), (12, orderer));
        b.Seg("OBR", (1, "1"), (2, $"{r.OrderNumber}^{Sender}"), (3, $"{r.OrderNumber}^LAB"), (4, $"{E(r.Panel.Value)}^{E(r.Panel.Display)}^LN"),
            (7, _clock.Hl7(r.When)), (16, orderer), (22, _clock.Hl7(r.When.AddHours(3))), (24, "LAB"), (25, "F"));
        var i = 0;
        foreach (var o in r.Results)
        {
            var range = o.Low != null && o.High != null ? $"{T(o.Low.Value)}-{T(o.High.Value)}" : o.High != null ? $"<{T(o.High.Value)}" : o.Low != null ? $">{T(o.Low.Value)}" : "";
            b.Seg("OBX", (1, N(++i)), (2, "NM"), (3, $"{E(o.Code.Value)}^{E(o.Code.Display)}^LN"), (5, T(o.Value!.Value)), (6, $"{E(o.Ucum)}^{E(o.Unit)}^UCUM"),
                (7, E(range)), (8, o.Interpretation ?? ""), (11, "F"), (14, _clock.Hl7(o.When)));
        }
        return b.Text;
    }

    // ───────────────────────────── VXU ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> VxuFor(PatientRecord p) =>
        p.Immunizations.GroupBy(i => i.Encounter).Select(g => (g.Max(i => i.When), "VXU^V04", (Func<string, string>)(id => Vxu(p, g.Key, g.ToList(), id))));

    private string Vxu(PatientRecord p, Encounter e, List<Immunization> given, string id)
    {
        var b = new Builder();
        b.Msh(_clock.Hl7(given[^1].When), e.Organization, "VXU^V04^VXU_V04", id);
        Pid(b, p, given[^1].When);
        foreach (var i in given)
        {
            b.Seg("ORC", (1, "RE"), (3, $"{i.Id[..8].ToUpperInvariant()}^{Sender}"), (12, Xcn(e.Practitioner)));
            b.Seg("RXA", (1, "0"), (2, "1"), (3, _clock.Hl7(i.When)), (4, _clock.Hl7(i.When)), (5, $"{E(i.Vaccine.Value)}^{E(i.Vaccine.Display)}^CVX"),
                (6, "0.5"), (7, "mL^mL^UCUM"), (9, "00^New immunization record^NIP001"), (10, Xcn(e.Practitioner)), (11, $"^^^{E(e.Organization.Name)}"),
                (15, i.Lot), (20, "CP"), (21, "A"));
            b.Seg("RXR", (1, "C28161^Intramuscular^NCIT"), (2, "LD^Left Arm^HL70163"));
        }
        return b.Text;
    }

    // ───────────────────────────── shared segments ─────────────────────────────

    private void Pid(Builder b, PatientRecord rec, DateTime when)
    {
        var p = rec.Person;
        var digits = new string(p.Phone.Where(char.IsAsciiDigit).ToArray());
        var dead = p.Deceased is { } died && died <= when.AddMinutes(1);
        var phone = $"^PRN^PH^^^{digits[..3]}^{digits[3..]}" + (p.Email.Length > 0 ? $"~^NET^Internet^{E(p.Email)}" : "");
        b.Seg("PID",
            (1, "1"),
            (3, $"{p.Mrn}^^^{Sender}^MR"),
            (5, $"{E(p.Family)}^{E(p.Given)}^{E(p.Middle)}^^^^L"),
            (7, Clock.Hl7Date(p.BirthDate)),
            (8, p.Sex == Sex.Female ? "F" : "M"),
            (10, $"{p.Race.Value}^{E(p.Race.Display)}^CDCREC"),
            (11, $"{E(p.Address.Line)}^^{E(p.Address.City)}^{p.Address.State}^{p.Address.Zip}^USA^H"),
            (13, phone),
            (15, p.Language == "es" ? "spa^Spanish^ISO6392" : "eng^English^ISO6392"),
            (16, $"{p.MaritalStatus}^{p.MaritalStatus switch { "M" => "Married", "S" => "Single", "D" => "Divorced", "W" => "Widowed", _ => "Unknown" }}^HL70002"),
            (19, p.Ssn.Replace("-", "", StringComparison.Ordinal)),
            (22, $"{p.Ethnicity.Value}^{E(p.Ethnicity.Display)}^CDCREC"),
            (29, dead ? _clock.Hl7(p.Deceased!.Value) : ""), (30, dead ? "Y" : ""));
    }

    /// <summary>The patient's household as next of kin: parents for a child, a spouse or partner, children.</summary>
    private static void Nk1(Builder b, PatientRecord rec)
    {
        var p = rec.Person;
        var me = p.Member;
        var i = 0;
        foreach (var m in p.Household.Members.Where(m => m.Index != me.Index))
        {
            var relation = (me.IsChild, m.IsChild) switch
            {
                (true, false) => m.Sex == Sex.Female ? "MTH^Mother^HL70063" : "FTH^Father^HL70063",
                (true, true) => "SIB^Sibling^HL70063",
                (false, true) => "CHD^Child^HL70063",
                _ => "SPO^Spouse^HL70063",
            };
            var digits = new string(p.Phone.Where(char.IsAsciiDigit).ToArray());
            b.Seg("NK1", (1, N(++i)), (2, $"{E(m.Family)}^{E(m.Given)}^{E(m.Middle)}"), (3, relation),
                (4, $"{E(p.Address.Line)}^^{E(p.Address.City)}^{p.Address.State}^{p.Address.Zip}^USA^H"), (5, $"^PRN^PH^^^{digits[..3]}^{digits[3..]}"));
        }
    }

    private void Pv1(Builder b, Encounter e, bool discharged)
    {
        var cls = e.Kind switch { EncounterKind.Emergency => "E", EncounterKind.Inpatient => "I", _ => "O" };
        var service = e.IsInpatient ? e.Drg?.Value switch { "807" => "OBS", "795" => "NUR", "522" => "ORT", "066" => "NEU", "322" => "CAR", _ => "SUR" } : e.Kind == EncounterKind.Emergency ? "EM" : "OUT";
        var fields = new List<(int, string)>
        {
            (1, "1"), (2, cls), (3, e.IsInpatient ? $"CARD^{e.Start.Day % 20 + 101}^1^{E(e.Organization.Name)}" : $"^^^{E(e.Organization.Name)}"),
            (4, e.IsInpatient ? e.AdmitType switch { "3" => "C", "4" => "N", _ => "E" } : "R"), (7, Xcn(e.Practitioner)), (10, service),
            (18, cls), (19, $"{e.VisitNumber}^^^{Sender}^VN"), (20, e.Coverage == null ? "SP" : e.Coverage.Payer.Kind switch { PayerKind.Medicare => "MCR", PayerKind.Medicaid => "MCD", _ => "COM" }),
            (44, _clock.Hl7(e.Start)),
        };
        if (discharged) fields.AddRange([(36, e.DischargeStatus), (45, _clock.Hl7(e.End))]);
        b.Seg("PV1", [.. fields]);
    }

    private void In1(Builder b, PatientRecord rec, Coverage c)
    {
        var p = rec.Person;
        var a = c.Payer.Address;
        b.Seg("IN1", (1, "1"), (2, $"{E(c.Payer.PayerId)}^{E(c.Plan)}"), (3, $"{E(c.Payer.PayerId)}^^^{Sender}"), (4, E(c.Payer.Name)),
            (5, $"{E(a.Line)}^^{E(a.City)}^{a.State}^{a.Zip}"), (8, c.Group ?? ""), (12, Clock.Hl7Date(c.Start)), (13, c.End is { } end ? Clock.Hl7Date(end) : ""),
            (15, c.Payer.Kind switch { PayerKind.Medicare => "MC", PayerKind.Medicaid => "MD", _ => "HM" }),
            (16, c.Subscriber is { } s ? $"{E(s.Family)}^{E(s.Given)}^{E(s.Middle)}" : $"{E(p.Family)}^{E(p.Given)}^{E(p.Middle)}"),
            (17, c.Relationship switch { "spouse" => "SPO^Spouse^HL70063", "child" => "CHD^Child^HL70063", _ => "SEL^Self^HL70063" }),
            (18, Clock.Hl7Date(c.Subscriber?.BirthDate ?? p.BirthDate)), (36, E(c.MemberId)));
    }

    private static string Xcn(Practitioner d) => $"{d.Npi}^{E(d.Family)}^{E(d.Given)}^^^Dr^^^NPI^L^^^NPI";

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string T(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    /// <summary>A value with HL7's separators escaped: | ^ ~ \ &amp;.</summary>
    public static string E(string s)
    {
        if (s.IndexOfAny(['|', '^', '~', '\\', '&', '\r', '\n']) < 0) return s;
        var sb = new StringBuilder();
        foreach (var c in s)
            sb.Append(c switch { '|' => "\\F\\", '^' => "\\S\\", '~' => "\\R\\", '\\' => "\\E\\", '&' => "\\T\\", '\r' or '\n' => " ", _ => c.ToString() });
        return sb.ToString();
    }

    private sealed class Builder
    {
        private readonly StringBuilder _sb = new();

        public string Text => _sb.ToString();

        public void Msh(string time, Organization from, string type, string id) =>
            _sb.Append("MSH|^~\\&|").Append(Sender).Append('|').Append(E(from.Name)).Append('^').Append(from.Npi).Append("^NPI|RECEIVER|RECEIVER_FACILITY|")
               .Append(time).Append("||").Append(type).Append('|').Append(id).Append("|P|2.5.1|||AL|NE\r");

        public void Seg(string id, params (int Index, string Value)[] fields)
        {
            var max = fields.Length == 0 ? 0 : fields.Max(f => f.Index);
            var values = new string[max + 1];
            values[0] = id;
            foreach (var (i, v) in fields) values[i] = v;
            var line = string.Join('|', values.Select(v => v ?? ""));
            _sb.Append(line.TrimEnd('|')).Append('\r');
        }
    }
}
