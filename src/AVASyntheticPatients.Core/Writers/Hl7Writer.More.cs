using System.Globalization;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>SIU^S12 scheduling, ORM^O01 lab orders, DFT^P03 charges, RDE^O11 prescriptions and MDM^T02 notes.</summary>
public sealed partial class Hl7Writer
{
    /// <summary>A number from an id, the same every time, for times the record doesn't hold (when a visit was booked).</summary>
    private static int Spread(string id, int range) => (int)((uint)id.Aggregate(17, (h, c) => h * 31 + c) % (uint)range);

    // ───────────────────────────── SIU ─────────────────────────────

    /// <summary>The visits that were booked ahead: wellness, prenatal, counselling, procedures and follow-ups.</summary>
    private static bool Booked(Encounter e) =>
        e.Kind is EncounterKind.Wellness or EncounterKind.Prenatal or EncounterKind.Behavioral or EncounterKind.Outpatient
        || (e.Kind == EncounterKind.Office && e.Type == Codes.FollowUp);

    private IEnumerable<(DateTime, string, Func<string, string>)> SiuFor(PatientRecord p) =>
        p.Encounters.Where(Booked).Select(e =>
        {
            var booked = e.Start.Date.AddDays(-(3 + Spread(e.Id, 40))).AddHours(9 + Spread(e.VisitNumber, 8)).AddMinutes(Spread(e.Id, 60));
            return (booked, "SIU^S12", (Func<string, string>)(id => Siu(p, e, booked, id)));
        });

    private string Siu(PatientRecord p, Encounter e, DateTime booked, string id)
    {
        var b = new Builder();
        var minutes = (int)(e.End - e.Start).TotalMinutes;
        b.Msh(_clock.Hl7(booked), e.Organization, "SIU^S12^SIU_S12", id);
        b.Seg("SCH", (1, $"{e.VisitNumber}^{Sender}"), (2, $"{e.VisitNumber}^SCHED"), (6, "NEW^New appointment^HL70276"),
            (7, $"{E(e.Type.Value)}^{E(e.Type.Display)}^SCT"), (8, e.Kind == EncounterKind.Wellness ? "ROUTINE^Routine^HL70277" : "FOLLOWUP^Follow-up^HL70277"),
            (9, N(minutes)), (10, "min^minutes^UCUM"), (16, Xcn(e.Practitioner)), (20, Xcn(e.Practitioner)), (25, "Booked^Booked^HL70278"));
        b.Seg("TQ1", (1, "1"), (7, _clock.Hl7(e.Start)), (8, _clock.Hl7(e.End)));
        Pid(b, p, booked);
        Pv1(b, e, discharged: false);
        b.Seg("RGS", (1, "1"), (2, "A"));
        b.Seg("AIS", (1, "1"), (2, "A"), (3, $"{E(e.Type.Value)}^{E(e.Type.Display)}^SCT"), (4, _clock.Hl7(e.Start)), (7, N(minutes)), (8, "min^minutes^UCUM"));
        b.Seg("AIG", (1, "1"), (2, "A"), (3, Xcn(e.Practitioner)), (4, $"{E(e.Practitioner.Taxonomy)}^{E(e.Practitioner.Specialty)}^NUCC"));
        b.Seg("AIL", (1, "1"), (2, "A"), (3, $"^^^{E(e.Organization.Name)}"));
        return b.Text;
    }

    // ───────────────────────────── ORM ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> OrmFor(PatientRecord p) =>
        p.Reports.Select(r => (r.When.AddMinutes(-10), "ORM^O01", (Func<string, string>)(id => Orm(p, r, id))));

    private string Orm(PatientRecord p, Report r, string id)
    {
        var e = r.Encounter;
        var ordered = r.When.AddMinutes(-10);
        var b = new Builder();
        b.Msh(_clock.Hl7(ordered), e.Organization, "ORM^O01^ORM_O01", id);
        Pid(b, p, ordered);
        Pv1(b, e, discharged: false);
        if (e.Coverage is { } c) In1(b, p, c);
        var orderer = Xcn(e.Practitioner);
        b.Seg("ORC", (1, "NW"), (2, $"{r.OrderNumber}^{Sender}"), (5, "SC"), (9, _clock.Hl7(ordered)), (12, orderer), (15, _clock.Hl7(ordered)));
        b.Seg("OBR", (1, "1"), (2, $"{r.OrderNumber}^{Sender}"), (4, $"{E(r.Panel.Value)}^{E(r.Panel.Display)}^LN"), (7, _clock.Hl7(r.When)), (16, orderer),
            (27, $"^^^{_clock.Hl7(r.When)}^^R"));
        var i = 0;
        foreach (var d in e.Diagnoses.Take(4)) b.Seg("DG1", (1, N(++i)), (3, $"{E(d.Value)}^{E(d.Display)}^I10"), (6, "W"));
        return b.Text;
    }

    // ───────────────────────────── DFT ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> DftFor(PatientRecord p)
    {
        foreach (var e in p.Encounters)
        {
            if (e.Lines.Count > 0) yield return (e.End.AddHours(1), "DFT^P03", id => Dft(p, e, e.Lines, facility: false, id));
            if (e.FacilityLines.Count > 0) yield return (e.End.AddHours(2), "DFT^P03", id => Dft(p, e, e.FacilityLines, facility: true, id));
        }
    }

    private string Dft(PatientRecord p, Encounter e, IReadOnlyList<ClaimLine> lines, bool facility, string id)
    {
        var posted = e.End.AddHours(facility ? 2 : 1);
        var b = new Builder();
        b.Msh(_clock.Hl7(posted), e.Organization, "DFT^P03^DFT_P03", id);
        b.Seg("EVN", (1, "P03"), (2, _clock.Hl7(posted)));
        Pid(b, p, posted);
        Pv1(b, e, discharged: e.IsInpatient);
        var dx = string.Join('~', e.Diagnoses.Take(4).Select(d => $"{E(d.Value)}^{E(d.Display)}^I10"));
        var i = 0;
        foreach (var l in lines)
        {
            // FT1-7 is the hospital's (or practice's) own charge code; FT1-25 the CPT/HCPCS code, when the line has one.
            var charge = $"{(facility ? l.Revenue : "PRO")}{l.Hcpcs?.Value ?? "0000"}";
            b.Seg("FT1", (1, N(++i)), (4, $"{_clock.Hl7(e.Start)}^{_clock.Hl7(e.End)}"), (5, _clock.Hl7(posted)), (6, "CG"),
                (7, $"{charge}^{E(l.Service.Display)}^99CDM"), (10, N(l.Units)), (11, $"{T(l.Charge)}&USD"), (19, dx),
                (20, Xcn(e.Practitioner)), (25, l.Hcpcs is { } h ? $"{E(h.Value)}^{E(h.Display)}^C4" : ""));
        }
        var n = 0;
        foreach (var d in e.Diagnoses) b.Seg("DG1", (1, N(++n)), (3, $"{E(d.Value)}^{E(d.Display)}^I10"), (6, "F"));
        if (e.Coverage is { } c) In1(b, p, c);
        return b.Text;
    }

    // ───────────────────────────── RDE ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> RdeFor(PatientRecord p) =>
        p.Medications.Where(m => m.Encounter != null).Select(m => (m.Start.AddMinutes(15), "RDE^O11", (Func<string, string>)(id => Rde(p, m, id))));

    private string Rde(PatientRecord p, Medication m, string id)
    {
        var e = m.Encounter!;
        var when = m.Start.AddMinutes(15);
        var b = new Builder();
        b.Msh(_clock.Hl7(when), e.Organization, "RDE^O11^RDE_O11", id);
        Pid(b, p, when);
        Pv1(b, e, discharged: false);
        var placer = $"RX{m.Id[..8].ToUpperInvariant()}";
        b.Seg("ORC", (1, "NW"), (2, $"{placer}^{Sender}"), (5, "IP"), (9, _clock.Hl7(when)), (12, Xcn(e.Practitioner)));
        var product = Codes.Products.GetValueOrDefault(m.Drug.Value);
        var unit = product?.Unit switch { "GM" => "g^gram^UCUM", "ML" => "mL^milliliter^UCUM", _ => "{tbl}^tablet^UCUM" };
        var days = m.Stopped is { } stop && m.Course ? Math.Max(1, (int)Math.Round((stop - m.Start).TotalDays)) : 30;
        var dispense = product == null ? 1 : Math.Ceiling(product.PerMonth * Math.Min(days, 30) / 30);
        b.Seg("RXE", (2, $"{E(m.Drug.Value)}^{E(m.Drug.Display)}^RXNORM"), (3, "1"), (5, unit), (7, $"^{E(m.Dosage)}"),
            (10, T(dispense)), (11, unit), (12, m.Course ? "0" : "11"), (13, Xcn(e.Practitioner)));
        b.Seg("TQ1", (1, "1"), (7, _clock.Hl7(m.Start)), (8, m.Stopped is { } end ? _clock.Hl7(end) : ""));
        var inhaled = product?.Unit == "GM";
        var sublingual = m.Drug == Codes.Buprenorphine;
        b.Seg("RXR", (1, inhaled ? "IH^Inhalation^HL70162" : sublingual ? "SL^Sublingual^HL70162" : "PO^Oral^HL70162"));
        return b.Text;
    }

    // ───────────────────────────── MDM ─────────────────────────────

    private IEnumerable<(DateTime, string, Func<string, string>)> MdmFor(PatientRecord p) =>
        Notes.For(p, population.AsOf).Select(n => (n.When, "MDM^T02", (Func<string, string>)(id => Mdm(p, n, id))));

    private string Mdm(PatientRecord p, Note n, string id)
    {
        var e = n.Encounter;
        var b = new Builder();
        b.Msh(_clock.Hl7(n.When), e.Organization, "MDM^T02^MDM_T02", id);
        b.Seg("EVN", (1, "T02"), (2, _clock.Hl7(n.When)));
        Pid(b, p, n.When);
        Pv1(b, e, discharged: e.IsInpatient);
        b.Seg("TXA", (1, "1"), (2, n.IsDischargeSummary ? "DS" : "PN"), (3, "TX"), (4, _clock.Hl7(e.Start)), (5, Xcn(n.Author)), (6, _clock.Hl7(n.When)),
            (12, $"{n.Id}^{Sender}"), (17, "AU"), (22, $"{Xcn(n.Author)}^^{_clock.Hl7(n.When)}"));
        var i = 0;
        foreach (var line in n.Text.Split('\n'))
            b.Seg("OBX", (1, N(++i)), (2, "TX"), (3, $"{E(n.Type.Value)}^{E(n.Type.Display)}^LN"), (5, E(line.TrimEnd('\r'))), (11, "F"), (14, _clock.Hl7(n.When)));
        return b.Text;
    }
}
