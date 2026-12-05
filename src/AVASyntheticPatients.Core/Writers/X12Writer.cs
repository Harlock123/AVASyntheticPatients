using System.Globalization;
using System.Text;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>An X12 file the writer made: which transaction (837P, 837I, 835, 270, 271, 276, 277, 278, 278R, 277CA, 834), for which payer, and its text.</summary>
public sealed record X12File(string Transaction, Payer Payer, string Text);

/// <summary>
/// HIPAA X12 005010 from a population, a file per payer for each transaction: 837P (005010X222A1) and 837I
/// (005010X223A2) claims, a transaction set for each week's submissions; 277CA (005010X214) acknowledgments of them;
/// 835 (005010X221A1) remittances, one for each payment (a payer's check to one provider), balanced to the cent;
/// 270/271 (005010X279A1) eligibility for everyone the payer covers or covered in the last year; 276/277 (005010X212)
/// status of the claims still open or lately sent; 278 (005010X217) prior authorization requests and responses; and
/// 834 (005010X220A1) enrollment, the members each sponsor added and ended, month by month. Segments end with ~ and a
/// line break. Medicare Part D plans take no X12 (their claims are NCPDP).
/// </summary>
public sealed partial class X12Writer(Population population)
{
    private const string Submitter = "AVA SYNTHETIC CLEARINGHOUSE";
    private const string SubmitterId = "AVASYNTH";
    private readonly DateTime _now = population.AsOf.Date.AddHours(18);
    private int _isa;

    /// <summary>Every transaction for every payer, or only those <paramref name="want"/> takes (by file name: 837P, 278-request…), building no others.</summary>
    public IEnumerable<X12File> All(IEnumerable<PatientRecord>? patients = null, Func<string, bool>? want = null)
    {
        var chosen = (patients ?? population.Patients).ToList();
        bool W(string name) => want?.Invoke(name) ?? true;
        IEnumerable<X12File> Pair((X12File, X12File)? pair, string first, string second)
        {
            if (pair is not { } both) yield break;
            var (q, a) = both;
            if (W(first)) yield return q;
            if (W(second)) yield return a;
        }
        foreach (var payer in population.Providers.MedicalPayers)
        {
            if (W("837P") && Claims837(payer, chosen) is { } claims) yield return claims;
            if (W("837I") && Claims837I(payer, chosen) is { } facility) yield return facility;
            if (W("277CA") && Acknowledgments(payer, chosen) is { } ack) yield return ack;
            if (W("835") && Remittance835(payer, chosen) is { } remit) yield return remit;
            if (W("270") || W("271"))
                foreach (var f in Pair(Eligibility(payer, chosen), "270", "271")) yield return f;
            if (W("276") || W("277"))
                foreach (var f in Pair(StatusInquiry(payer, chosen), "276", "277")) yield return f;
            if (W("278-request") || W("278-response"))
                foreach (var f in Pair(Authorizations(payer, chosen), "278-request", "278-response")) yield return f;
            if (W("834") && Enrollment(payer, chosen) is { } enrolment) yield return enrolment;
        }
    }

    /// <summary>The patient whose claim it is.</summary>
    private static PatientRecord Owner(IReadOnlyList<PatientRecord> patients, Claim c) => patients.First(x => x.Claims.Contains(c));

    /// <summary>
    /// The subscriber loop (2000B/2010BA) of a claim, and the patient loop (2000C/2010CA) when the patient is a
    /// dependent. Returns the HL number the claim goes under.
    /// </summary>
    private static int Insured(Transaction t, ref int hl, int parent, Person p, Coverage c, Payer payer, string filing)
    {
        var self = c.Relationship == "self" || c.Subscriber == null;
        var subscriber = ++hl;
        t.Add("HL", N(subscriber), N(parent), "22", self ? "0" : "1");
        t.Add("SBR", "P", self ? "18" : "", c.Group ?? "", "", "", "", "", "", filing);
        if (self)
        {
            t.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.MemberId);
            t.Add("N3", Up(p.Address.Line));
            t.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
            t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
            t.Add("NM1", "PR", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
            return subscriber;
        }
        var s = c.Subscriber!;
        t.Add("NM1", "IL", "1", Up(s.Family), Up(s.Given), s.Middle[..1], "", "", "MI", c.SubscriberId);
        t.Add("N3", Up(p.Address.Line));
        t.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
        t.Add("DMG", "D8", D(s.BirthDate), s.Sex == Sex.Female ? "F" : "M");
        t.Add("NM1", "PR", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
        var patient = ++hl;
        t.Add("HL", N(patient), N(subscriber), "23", "0");
        t.Add("PAT", Relationship(c));
        t.Add("NM1", "QC", "1", Up(p.Family), Up(p.Given), p.Middle[..1]);
        t.Add("N3", Up(p.Address.Line));
        t.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
        t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
        return patient;
    }

    /// <summary>X12's individual relationship code: 18 self, 01 spouse, 19 child.</summary>
    private static string Relationship(Coverage c) => c.Relationship switch { "spouse" => "01", "child" => "19", _ => "18" };

    // ───────────────────────────── 837P ─────────────────────────────

    public X12File? Claims837(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var claims = patients.SelectMany(p => p.Claims).Where(c => c.Coverage.Payer == payer && !c.Institutional).OrderBy(c => c.Submitted).ThenBy(c => c.Number).ToList();
        if (claims.Count == 0) return null;
        var f = new Interchange(this, payer.PayerId, "HC", "005010X222A1");
        foreach (var week in claims.GroupBy(c => Monday(c.Submitted)))
        {
            var t = f.Transaction("837");
            var first = week.First().Submitted;
            t.Add("BHT", "0019", "00", $"B{week.Key:yyyyMMdd}{payer.PayerId}", D(first), "1800", "CH");
            t.Add("NM1", "41", "2", Submitter, "", "", "", "", "46", SubmitterId);
            t.Add("PER", "IC", "CLAIMS DESK", "TE", "5555550100");
            t.Add("NM1", "40", "2", Up(payer.Name), "", "", "", "", "46", payer.PayerId);
            var hl = 0;
            foreach (var byProvider in week.GroupBy(c => c.Encounter.Organization))
            {
                var org = byProvider.Key;
                var billing = ++hl;
                t.Add("HL", N(billing), "", "20", "1");
                t.Add("PRV", "BI", "PXC", org.Taxonomy);
                t.Add("NM1", "85", "2", Up(org.Name), "", "", "", "", "XX", org.Npi);
                t.Add("N3", Up(org.Address.Line));
                t.Add("N4", Up(org.Address.City), org.Address.State, org.Address.Zip + Zip4(org.Npi));
                t.Add("REF", "EI", org.Tin);
                foreach (var c in byProvider)
                {
                    var p = Owner(patients, c).Person;
                    var e = c.Encounter;
                    Insured(t, ref hl, billing, p, c.Coverage, payer, payer.FilingIndicator);
                    t.Add("CLM", c.Number, M(c.Charge), "", "", $"{e.PlaceOfService}:B:1", "Y", "A", "Y", "Y");
                    if (e.IsInpatient) t.Add("DTP", "435", "D8", D(e.Start));
                    t.Add("HI", [.. e.Diagnoses.Select((d, i) => $"{(i == 0 ? "ABK" : "ABF")}:{d.Value.Replace(".", "", StringComparison.Ordinal)}")]);
                    t.Add("NM1", "82", "1", Up(e.Practitioner.Family), Up(e.Practitioner.Given), "", "", "", "XX", e.Practitioner.Npi);
                    t.Add("PRV", "PE", "PXC", e.Practitioner.Taxonomy);
                    var lx = 0;
                    foreach (var l in c.Lines)
                    {
                        t.Add("LX", N(++lx));
                        t.Add("SV1", $"HC:{l.Service.Value}", M(l.Charge), "UN", N(l.Units), "", "", string.Join(':', l.Pointers.Take(4)));
                        t.Add("DTP", "472", "D8", D(e.Start));
                    }
                }
            }
            t.Close();
        }
        return new X12File("837P", payer, f.Close());
    }

    // ───────────────────────────── 835 ─────────────────────────────

    public X12File? Remittance835(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var decided = patients.SelectMany(p => p.Claims).Where(c => c.Coverage.Payer == payer && c.Status != ClaimStatus.Pending).ToList();
        if (decided.Count == 0) return null;
        var f = new Interchange(this, payer.PayerId, "HP", "005010X221A1", fromPayer: true);
        foreach (var payment in decided.GroupBy(c => (c.Paid!.Value, c.Encounter.Organization)).OrderBy(g => g.Key.Value).ThenBy(g => g.Key.Organization.Name))
        {
            var (date, org) = payment.Key;
            var total = payment.Sum(c => c.PaidAmount);
            var t = f.Transaction("835");
            if (total > 0) t.Add("BPR", "I", M(total), "C", "CHK", "", "", "", "", "", "", "", "", "", "", "", D(date));
            else t.Add("BPR", "H", "0", "C", "NON", "", "", "", "", "", "", "", "", "", "", "", D(date));
            t.Add("TRN", "1", Trace(payment), "1" + payer.Tin);
            t.Add("DTM", "405", D(date));
            t.Add("N1", "PR", Up(payer.Name));
            t.Add("N3", Up(payer.Address.Line));
            t.Add("N4", Up(payer.Address.City), payer.Address.State, payer.Address.Zip);
            t.Add("PER", "BL", "PROVIDER SERVICES", "TE", "5555550199");
            t.Add("N1", "PE", Up(org.Name), "XX", org.Npi);
            t.Add("N3", Up(org.Address.Line));
            t.Add("N4", Up(org.Address.City), org.Address.State, org.Address.Zip);
            t.Add("REF", "TJ", org.Tin);
            t.Add("LX", "1");
            foreach (var c in payment.OrderBy(c => c.Number))
            {
                var p = Owner(patients, c).Person;
                var e = c.Encounter;
                var filing = payer.Kind switch { PayerKind.Medicare => c.Institutional && e.IsInpatient ? "MA" : "MB", PayerKind.Medicaid => "MC", _ => "12" };
                var drg = c.Institutional && e.IsInpatient && e.Drg != null;
                // CLP08: the place of service on a professional claim, the facility type (the bill type's first two digits) on a hospital's.
                t.Add("CLP", [c.Number, c.Status == ClaimStatus.Denied ? "4" : "1", M(c.Charge), M(c.PaidAmount), M(c.PatientResponsibility), filing, c.PayerClaimNumber!,
                    c.Institutional ? c.BillType[1..3] : e.PlaceOfService, "1", .. drg ? new[] { "", e.Drg!.Value } : []]);
                t.Add("NM1", "QC", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.Coverage.MemberId);
                if (c.Coverage.Subscriber is { } sub) t.Add("NM1", "IL", "1", Up(sub.Family), Up(sub.Given), sub.Middle[..1], "", "", "MI", c.Coverage.SubscriberId);
                if (!c.Institutional) t.Add("NM1", "82", "1", Up(e.Practitioner.Family), Up(e.Practitioner.Given), "", "", "", "XX", e.Practitioner.Npi);
                t.Add("DTM", "232", D(e.Start));
                t.Add("DTM", "233", D(e.End));
                foreach (var g in c.ClaimAdjustments.GroupBy(a => a.Group))
                {
                    var parts = new List<string> { g.Key };
                    foreach (var a in g) parts.AddRange([a.Reason, M(a.Amount), ""]);
                    t.Add("CAS", [.. parts]);
                }
                if (drg) continue;   // a DRG-paid stay is paid as a whole, with no service lines
                foreach (var l in c.Lines)
                {
                    if (l.Hcpcs is { } hcpcs) t.Add("SVC", $"HC:{hcpcs.Value}", M(l.Charge), M(l.Paid), l.Revenue ?? "", N(l.Units));
                    else t.Add("SVC", $"NU:{l.Revenue}", M(l.Charge), M(l.Paid), "", N(l.Units));
                    t.Add("DTM", "472", D(e.Start));
                    foreach (var g in l.Adjustments.GroupBy(a => a.Group))
                    {
                        var parts = new List<string> { g.Key };
                        foreach (var a in g) parts.AddRange([a.Reason, M(a.Amount), ""]);
                        t.Add("CAS", [.. parts]);
                    }
                    if (l.Allowed > 0) t.Add("AMT", "B6", M(l.Allowed));
                    if (l.Adjustments.Any(a => a.Reason == "16")) t.Add("LQ", "HE", "MA130");
                }
            }
            t.Close();
        }
        return new X12File("835", payer, f.Close());
    }

    /// <summary>The check number of a payment: the one the generator gave its claims.</summary>
    private static string Trace(IEnumerable<Claim> payment) => payment.First().Check ?? "0";

    // ───────────────────────────── 270 and 271 ─────────────────────────────

    /// <summary>Who to ask about: each patient's latest coverage with the payer, if it's current or ended in the last year.</summary>
    private List<(Person Person, Coverage Coverage, Organization Clinic)> Members(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var day = population.Settings.AsOf;
        return patients.Select(p => (p, c: p.Coverages.LastOrDefault(c => c.Payer == payer)))
            .Where(x => x.c != null && x.p.Person.Deceased == null && (x.c.End == null || x.c.End >= day.AddYears(-1)))
            .Select(x => (x.p.Person, x.c!, x.p.Clinic)).ToList();
    }

    public (X12File Inquiry, X12File Answer)? Eligibility(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var members = Members(payer, patients);
        if (members.Count == 0) return null;
        var asked = population.Settings.AsOf.AddDays(7);
        var q = new Interchange(this, payer.PayerId, "HS", "005010X279A1");
        var a = new Interchange(this, payer.PayerId, "HB", "005010X279A1", fromPayer: true);
        foreach (var byClinic in members.GroupBy(m => m.Clinic))
        {
            var clinic = byClinic.Key;
            var t270 = q.Transaction("270");
            var t271 = a.Transaction("271");
            var reference = $"E{population.Settings.AsOf:yyyyMMdd}{clinic.Npi[^4..]}";
            t270.Add("BHT", "0022", "13", reference, D(population.Settings.AsOf), "1800");
            t271.Add("BHT", "0022", "11", reference, D(population.Settings.AsOf), "1805");
            foreach (var t in new[] { t270, t271 })
            {
                t.Add("HL", "1", "", "20", "1");
                t.Add("NM1", "PR", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
                t.Add("HL", "2", "1", "21", "1");
                t.Add("NM1", "1P", "2", Up(clinic.Name), "", "", "", "", "XX", clinic.Npi);
            }
            var hl = 2;
            foreach (var (p, c, _) in byClinic)
            {
                hl++;
                var trace = $"{p.Mrn}{asked:MMdd}";
                var dependent = c.Subscriber is { } sub ? sub : null;
                if (dependent != null)
                {
                    // A dependent: the subscriber first (2000C), then the dependent (2000D), who is asked about.
                    foreach (var t in new[] { t270, t271 })
                    {
                        t.Add("HL", N(hl), "2", "22", "1");
                        t.Add("NM1", "IL", "1", Up(dependent.Family), Up(dependent.Given), dependent.Middle[..1], "", "", "MI", c.SubscriberId);
                    }
                    hl++;
                    t270.Add("HL", N(hl), N(hl - 1), "23", "0");
                    t270.Add("TRN", "1", trace, "9" + clinic.Tin);
                    t270.Add("NM1", "03", "1", Up(p.Family), Up(p.Given), p.Middle[..1]);
                    t270.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                    t270.Add("DTP", "291", "D8", D(asked));
                    t270.Add("EQ", "30");
                    t271.Add("HL", N(hl), N(hl - 1), "23", "0");
                    t271.Add("TRN", "2", trace, "9" + clinic.Tin);
                    t271.Add("NM1", "03", "1", Up(p.Family), Up(p.Given), p.Middle[..1]);
                    t271.Add("N3", Up(p.Address.Line));
                    t271.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
                    t271.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                    t271.Add("INS", "N", Relationship(c));
                }
                else
                {
                    t270.Add("HL", N(hl), "2", "22", "0");
                    t270.Add("TRN", "1", trace, "9" + clinic.Tin);
                    t270.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.MemberId);
                    t270.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                    t270.Add("DTP", "291", "D8", D(asked));
                    t270.Add("EQ", "30");

                    t271.Add("HL", N(hl), "2", "22", "0");
                    t271.Add("TRN", "2", trace, "9" + clinic.Tin);
                    t271.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.MemberId);
                    t271.Add("N3", Up(p.Address.Line));
                    t271.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
                    t271.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                }
                var active = c.Covers(asked);
                t271.Add("DTP", active ? "346" : "347", "D8", D(active ? c.Start : c.End!.Value));
                var type = payer.Kind switch { PayerKind.Medicare => "MB", PayerKind.Medicaid => "MC", _ => "C1" };
                if (!active)
                {
                    t271.Add("EB", "6", "IND", "30", type);
                    continue;
                }
                t271.Add("EB", "1", "IND", "30", type, Up(c.Plan));
                if (c.Copay > 0) t271.Add("EB", "B", "IND", "98", type, "", "27", M(c.Copay));
                if (c.Deductible > 0)
                {
                    var used = population.Patients.First(x => x.Person == p).Claims.Where(x => x.Coverage == c && x.Encounter.Start.Year == asked.Year && !(x.Institutional && x.Encounter.IsInpatient && c.Payer.Kind == PayerKind.Medicare))
                        .SelectMany(x => x.AllAdjustments).Where(x => x.Group == "PR" && x.Reason == Codes.Deductible).Sum(x => x.Amount);
                    t271.Add("EB", "C", "IND", "30", type, "", "23", M(c.Deductible));
                    t271.Add("EB", "C", "IND", "30", type, "", "29", M(Math.Max(0, c.Deductible - used)));
                }
                if (c.Coinsurance > 0) t271.Add("EB", "A", "IND", "30", type, "", "", "", M(c.Coinsurance));
            }
            t270.Close();
            t271.Close();
        }
        return (new X12File("270", payer, q.Close()), new X12File("271", payer, a.Close()));
    }

    // ───────────────────────────── envelopes ─────────────────────────────

    private sealed class Interchange
    {
        private readonly StringBuilder _sb = new();
        private readonly string _control;
        private readonly string _group;
        private readonly string _version;
        private int _sets;

        public Interchange(X12Writer w, string payerId, string functional, string version, bool fromPayer = false)
        {
            _control = (++w._isa).ToString("000000000", CultureInfo.InvariantCulture);
            _version = version;
            _group = (w._isa).ToString(CultureInfo.InvariantCulture);
            var (from, to) = fromPayer ? (payerId, SubmitterId) : (SubmitterId, payerId);
            var now = w._now;
            _sb.Append($"ISA*00*{"",-10}*00*{"",-10}*ZZ*{from,-15}*ZZ*{to,-15}*{now:yyMMdd}*{now:HHmm}*^*00501*{_control}*0*T*:~\n");
            _sb.Append($"GS*{functional}*{from}*{to}*{now:yyyyMMdd}*{now:HHmm}*{_group}*X*{version}~\n");
        }

        public Transaction Transaction(string code) => new(this, code, (++_sets).ToString("0000", CultureInfo.InvariantCulture));

        public void Append(string s) => _sb.Append(s);

        public string Version => _version;

        public string Close()
        {
            _sb.Append($"GE*{_sets}*{_group}~\n");
            _sb.Append($"IEA*1*{_control}~\n");
            return _sb.ToString();
        }
    }

    private sealed class Transaction
    {
        private readonly Interchange _f;
        private readonly string _control;
        private readonly StringBuilder _sb = new();
        private int _count;

        public Transaction(Interchange f, string code, string control)
        {
            _f = f;
            _control = control;
            Add("ST", code, control, f.Version);
        }

        public void Add(string id, params string[] elements)
        {
            var last = elements.Length;
            while (last > 0 && elements[last - 1].Length == 0) last--;
            _sb.Append(id);
            for (var i = 0; i < last; i++) _sb.Append('*').Append(elements[i]);
            _sb.Append("~\n");
            _count++;
        }

        public void Close()
        {
            Add("SE", (_count + 1).ToString(CultureInfo.InvariantCulture), _control);
            _f.Append(_sb.ToString());
        }
    }

    // ───────────────────────────── values ─────────────────────────────

    private static string D(DateOnly d) => Clock.X12Date(d);

    private static string D(DateTime d) => Clock.X12Date(d);

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>An amount as X12 writes it: no trailing zeros after the point, no point for whole dollars.</summary>
    public static string M(decimal d) => (d % 1 == 0 ? decimal.Truncate(d) : d).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A name in capitals with nothing X12 uses as a separator.</summary>
    private static string Up(string s) => new(s.ToUpperInvariant().Select(c => c is '*' or '~' or ':' or '^' ? ' ' : c).ToArray());

    private static string Zip4(string npi) => npi[^4..];

    private static DateOnly Monday(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
}
