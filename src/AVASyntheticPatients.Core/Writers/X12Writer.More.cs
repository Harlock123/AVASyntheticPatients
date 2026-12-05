using System.Globalization;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>The rest of X12: 837I hospital claims, 277CA acknowledgments, 276/277 claim status, 278 prior authorization and 834 enrollment.</summary>
public sealed partial class X12Writer
{
    // ───────────────────────────── 837I ─────────────────────────────

    public X12File? Claims837I(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var claims = patients.SelectMany(p => p.Claims).Where(c => c.Coverage.Payer == payer && c.Institutional).OrderBy(c => c.Submitted).ThenBy(c => c.Number).ToList();
        if (claims.Count == 0) return null;
        var f = new Interchange(this, payer.PayerId, "HC", "005010X223A2");
        foreach (var week in claims.GroupBy(c => Monday(c.Submitted)))
        {
            var t = f.Transaction("837");
            t.Add("BHT", "0019", "00", $"I{week.Key:yyyyMMdd}{payer.PayerId}", D(week.First().Submitted), "1800", "CH");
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
                    var rec = Owner(patients, c);
                    var e = c.Encounter;
                    var filing = payer.Kind switch { PayerKind.Medicare => "MA", PayerKind.Medicaid => "MC", _ => "CI" };
                    Insured(t, ref hl, billing, rec.Person, c.Coverage, payer, filing);
                    t.Add("CLM", c.Number, M(c.Charge), "", "", $"{c.BillType[1..3]}:A:1", "", "A", "Y", "Y");
                    if (e.IsInpatient) t.Add("DTP", "435", "DT", e.Start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture));
                    t.Add("DTP", "434", "RD8", $"{D(e.Start)}-{D(e.End)}");
                    if (e.IsInpatient) t.Add("CL1", e.AdmitType, e.AdmitSource, e.DischargeStatus);
                    if (rec.Authorizations.FirstOrDefault(a => a.Encounter == e) is { } auth) t.Add("REF", "G1", auth.Number);
                    t.Add("HI", $"ABK:{Icd(e.Diagnoses[0])}");
                    if (e.IsInpatient) t.Add("HI", $"ABJ:{Icd(e.Diagnoses[0])}");
                    if (e.Diagnoses.Count > 1) t.Add("HI", [.. e.Diagnoses.Skip(1).Take(12).Select(d => $"ABF:{Icd(d)}")]);
                    if (e.IsInpatient && e.Pcs.Count > 0)
                    {
                        var when = D(rec.Procedures.FirstOrDefault(x => x.Encounter == e)?.When ?? e.Start);
                        t.Add("HI", [.. e.Pcs.Select((x, i) => $"{(i == 0 ? "BBR" : "BBQ")}:{x.Value}:D8:{when}")]);
                    }
                    if (e.Drg != null && e.IsInpatient) t.Add("HI", $"DR:{e.Drg.Value}");
                    t.Add("NM1", "71", "1", Up(e.Practitioner.Family), Up(e.Practitioner.Given), "", "", "", "XX", e.Practitioner.Npi);
                    t.Add("PRV", "AT", "PXC", e.Practitioner.Taxonomy);
                    var lx = 0;
                    foreach (var l in c.Lines)
                    {
                        t.Add("LX", N(++lx));
                        t.Add("SV2", l.Revenue!, l.Hcpcs is { } h ? $"HC:{h.Value}" : "", M(l.Charge), "UN", N(l.Units));
                        if (!e.IsInpatient) t.Add("DTP", "472", "D8", D(e.Start));
                    }
                }
            }
            t.Close();
        }
        return new X12File("837I", payer, f.Close());
    }

    private static string Icd(Code c) => c.Value.Replace(".", "", StringComparison.Ordinal);

    // ───────────────────────────── 277CA ─────────────────────────────

    /// <summary>
    /// The payer's acknowledgment of each week's claims (277CA): received and accepted into adjudication, claim by
    /// claim, with the counts and amounts, for the professional and hospital claims alike.
    /// </summary>
    public X12File? Acknowledgments(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var claims = patients.SelectMany(p => p.Claims).Where(c => c.Coverage.Payer == payer).OrderBy(c => c.Submitted).ThenBy(c => c.Number).ToList();
        if (claims.Count == 0) return null;
        var f = new Interchange(this, payer.PayerId, "HN", "005010X214", fromPayer: true);
        foreach (var batch in claims.GroupBy(c => (Monday(c.Submitted), c.Institutional)))
        {
            var (week, institutional) = batch.Key;
            var received = batch.Max(c => c.Submitted).AddDays(1);
            var t = f.Transaction("277");
            t.Add("BHT", "0085", "08", $"CA{week:yyyyMMdd}{(institutional ? "I" : "P")}", D(received), "0600", "TH");
            t.Add("HL", "1", "", "20", "1");
            t.Add("NM1", "PR", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
            t.Add("TRN", "1", $"{payer.PayerId}{week:yyMMdd}{(institutional ? "I" : "P")}");
            t.Add("DTP", "050", "D8", D(received));
            t.Add("DTP", "009", "D8", D(received));
            t.Add("HL", "2", "1", "21", "1");
            t.Add("NM1", "41", "2", Submitter, "", "", "", "", "46", SubmitterId);
            t.Add("TRN", "2", $"{(institutional ? "I" : "B")}{week:yyyyMMdd}{payer.PayerId}");
            t.Add("STC", "A1:19:PR", D(received), "WQ", M(batch.Sum(c => c.Charge)));
            t.Add("QTY", "90", N(batch.Count()));
            t.Add("AMT", "YU", M(batch.Sum(c => c.Charge)));
            var hl = 2;
            foreach (var byProvider in batch.GroupBy(c => c.Encounter.Organization))
            {
                var org = byProvider.Key;
                var provider = ++hl;
                t.Add("HL", N(provider), "2", "19", "1");
                t.Add("NM1", "85", "2", Up(org.Name), "", "", "", "", "XX", org.Npi);
                t.Add("TRN", "1", $"{org.Npi}{week:yyMMdd}");
                t.Add("QTY", "QA", N(byProvider.Count()));
                t.Add("AMT", "YU", M(byProvider.Sum(c => c.Charge)));
                foreach (var c in byProvider)
                {
                    var p = Owner(patients, c).Person;
                    var e = c.Encounter;
                    t.Add("HL", N(++hl), N(provider), "PT");
                    t.Add("NM1", "QC", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.Coverage.MemberId);
                    t.Add("TRN", "2", c.Number);
                    t.Add("STC", "A2:20", D(received), "WQ", M(c.Charge));
                    t.Add("REF", "1K", c.PayerClaimNumber!);
                    if (c.Institutional) t.Add("REF", "BLT", c.BillType[1..]);
                    t.Add("DTP", "472", "RD8", $"{D(e.Start)}-{D(e.End)}");
                }
            }
            t.Close();
        }
        return new X12File("277CA", payer, f.Close());
    }

    // ───────────────────────────── 276 and 277 ─────────────────────────────

    /// <summary>
    /// The status of claims (276 asks, 277 answers): those still pending on "today", and those sent in the month
    /// before it. Pending ones are in process (P1); decided ones are paid (F1) or denied (F2), with the amount, date
    /// and check.
    /// </summary>
    public (X12File Inquiry, X12File Answer)? StatusInquiry(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var today = population.Settings.AsOf;
        var claims = patients.SelectMany(p => p.Claims)
            .Where(c => c.Coverage.Payer == payer && (c.Status == ClaimStatus.Pending || c.Submitted > today.AddDays(-30)))
            .OrderBy(c => c.Encounter.Organization.Name).ThenBy(c => c.Number).ToList();
        if (claims.Count == 0) return null;
        var q = new Interchange(this, payer.PayerId, "HR", "005010X212");
        var a = new Interchange(this, payer.PayerId, "HN", "005010X212", fromPayer: true);
        foreach (var byProvider in claims.GroupBy(c => c.Encounter.Organization))
        {
            var org = byProvider.Key;
            var t276 = q.Transaction("276");
            var t277 = a.Transaction("277");
            var reference = $"S{today:yyyyMMdd}{org.Npi[^4..]}";
            t276.Add("BHT", "0010", "13", reference, D(today), "1800");
            t277.Add("BHT", "0010", "08", reference, D(today), "1805", "DG");
            foreach (var t in new[] { t276, t277 })
            {
                t.Add("HL", "1", "", "20", "1");
                t.Add("NM1", "PR", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
                t.Add("HL", "2", "1", "21", "1");
                t.Add("NM1", "41", "2", Submitter, "", "", "", "", "46", SubmitterId);
                t.Add("HL", "3", "2", "19", "1");
                t.Add("NM1", "1P", "2", Up(org.Name), "", "", "", "", "XX", org.Npi);
            }
            var hl = 3;
            foreach (var c in byProvider)
            {
                var p = Owner(patients, c).Person;
                var e = c.Encounter;
                var trace = $"ST{c.Number}";
                var dependent = c.Coverage.Subscriber;
                // The subscriber (2000D), and the dependent (2000E) when the patient is one.
                foreach (var t in new[] { t276, t277 })
                {
                    t.Add("HL", N(hl + 1), "3", "22", dependent == null ? "0" : "1");
                    if (dependent == null && t == t276) t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                    if (dependent == null) t.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.Coverage.MemberId);
                    else t.Add("NM1", "IL", "1", Up(dependent.Family), Up(dependent.Given), dependent.Middle[..1], "", "", "MI", c.Coverage.SubscriberId);
                    if (dependent != null)
                    {
                        t.Add("HL", N(hl + 2), N(hl + 1), "23");
                        if (t == t276) t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                        t.Add("NM1", "QC", "1", Up(p.Family), Up(p.Given), p.Middle[..1]);
                    }
                }
                hl += dependent == null ? 1 : 2;
                t276.Add("TRN", "1", trace);
                if (c.Institutional) t276.Add("REF", "BLT", c.BillType[1..]);
                t276.Add("REF", "EJ", c.Number);
                t276.Add("AMT", "T3", M(c.Charge));
                t276.Add("DTP", "472", "RD8", $"{D(e.Start)}-{D(e.End)}");

                t277.Add("TRN", "2", trace);
                if (c.Status == ClaimStatus.Pending)
                    t277.Add("STC", "P1:20", D(today), "", M(c.Charge));
                else if (c.Status == ClaimStatus.Denied)
                    t277.Add("STC", "F2:1", D(c.Paid!.Value), "", M(c.Charge), "0", D(c.Paid.Value));
                else
                    t277.Add("STC", "F1:65", D(c.Paid!.Value), "", M(c.Charge), M(c.PaidAmount), D(c.Paid.Value), c.PaidAmount > 0 ? "CHK" : "NON", D(c.Paid.Value), c.Check ?? "");
                t277.Add("REF", "1K", c.PayerClaimNumber!);
                if (c.Institutional) t277.Add("REF", "BLT", c.BillType[1..]);
                t277.Add("REF", "EJ", c.Number);
                t277.Add("DTP", "472", "RD8", $"{D(e.Start)}-{D(e.End)}");
            }
            t276.Close();
            t277.Close();
        }
        return (new X12File("276", payer, q.Close()), new X12File("277", payer, a.Close()));
    }

    // ───────────────────────────── 278 ─────────────────────────────

    /// <summary>Prior authorization (278): each request a hospital sent the payer, and the payer's answer, certified with a number.</summary>
    public (X12File Request, X12File Response)? Authorizations(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        var auths = patients.SelectMany(p => p.Authorizations.Select(a => (p, a))).Where(x => x.a.Coverage.Payer == payer).OrderBy(x => x.a.Requested).ToList();
        if (auths.Count == 0) return null;
        var q = new Interchange(this, payer.PayerId, "HI", "005010X217");
        var r = new Interchange(this, payer.PayerId, "HI", "005010X217", fromPayer: true);
        foreach (var (rec, auth) in auths)
        {
            var e = auth.Encounter;
            var org = e.Organization;
            var p = rec.Person;
            var c = auth.Coverage;
            var t278 = q.Transaction("278");
            var t279 = r.Transaction("278");
            var reference = $"UM{auth.Number}";
            t278.Add("BHT", "0007", "13", reference, D(auth.Requested), auth.Requested.ToString("HHmm", CultureInfo.InvariantCulture));
            t279.Add("BHT", "0007", "11", reference, D(auth.Requested), auth.Requested.AddMinutes(40).ToString("HHmm", CultureInfo.InvariantCulture));
            var trace = $"T{auth.Number}";
            foreach (var t in new[] { t278, t279 })
            {
                t.Add("HL", "1", "", "20", "1");
                t.Add("NM1", "X3", "2", Up(payer.Name), "", "", "", "", "PI", payer.PayerId);
                t.Add("HL", "2", "1", "21", "1");
                t.Add("NM1", "1P", "2", Up(org.Name), "", "", "", "", "XX", org.Npi);
                var subscriberSelf = c.Subscriber == null;
                t.Add("HL", "3", "2", "22", "1");
                if (subscriberSelf)
                {
                    t.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "MI", c.MemberId);
                    t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                }
                else
                {
                    var s = c.Subscriber!;
                    t.Add("NM1", "IL", "1", Up(s.Family), Up(s.Given), s.Middle[..1], "", "", "MI", c.SubscriberId);
                    t.Add("HL", "4", "3", "23", "1");
                    t.Add("NM1", "QC", "1", Up(p.Family), Up(p.Given), p.Middle[..1]);
                    t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M");
                }
                var eventHl = subscriberSelf ? 4 : 5;
                t.Add("HL", N(eventHl), N(eventHl - 1), "EV", auth.Category == "HS" ? "1" : "0");
                t.Add("TRN", t == t278 ? "1" : "2", trace, "9" + org.Tin);
                t.Add("UM", auth.Category, "I", auth.Category == "HS" ? "2" : "", $"{e.PlaceOfService}:B", "", auth.Level);
                if (t == t279 && auth.Category == "AR") t.Add("HCR", auth.Decision, auth.Number);
                if (auth.Category == "AR") t.Add("DTP", "435", "D8", D(e.Start));
                else t.Add("DTP", "472", "D8", D(e.Start));
                t.Add("HI", $"ABK:{Icd(auth.Diagnosis)}");
                if (auth.Category == "AR") t.Add("CL1", e.AdmitType);
                t.Add("NM1", "FA", "2", Up(org.Name), "", "", "", "", "XX", org.Npi);
                if (auth.Category == "HS" && auth.Service is { } service)
                {
                    t.Add("HL", N(eventHl + 1), N(eventHl), "SS", "0");
                    t.Add("UM", "HS", "I", "2");
                    if (t == t279) t.Add("HCR", auth.Decision, auth.Number);
                    t.Add("DTP", "472", "D8", D(e.Start));
                    t.Add("SV1", $"HC:{service.Value}", "", "UN", "1");
                }
            }
            t278.Close();
            t279.Close();
        }
        return (new X12File("278", payer, q.Close()), new X12File("278R", payer, r.Close()));
    }

    // ───────────────────────────── 834 ─────────────────────────────

    /// <summary>
    /// Enrollment (834) from each sponsor (an employer, or the state's Medicaid program) to the payer: each month's
    /// additions (021, with why: 28 initial enrollment, 02 birth, 41 re-enrollment) and terminations (024: 07 end of
    /// benefits, 03 death) of the members the history covers.
    /// </summary>
    public X12File? Enrollment(Payer payer, IReadOnlyList<PatientRecord> patients)
    {
        if (payer.Kind is PayerKind.Medicare or PayerKind.PartD) return null;
        var from = population.Settings.AsOf.AddYears(-population.Settings.Years);
        var today = population.Settings.AsOf;
        var events = new List<(DateOnly Day, bool Add, PatientRecord Rec, Coverage C)>();
        foreach (var rec in patients)
            foreach (var c in rec.Coverages.Where(c => c.Payer == payer && c.Sponsor != null))
            {
                if (c.Start >= from && c.Start <= today) events.Add((c.Start, true, rec, c));
                if (c.End is { } end && end >= from && end <= today) events.Add((end, false, rec, c));
            }
        if (events.Count == 0) return null;
        var f = new Interchange(this, payer.PayerId, "BE", "005010X220A1", fromPayer: false);
        foreach (var batch in events.GroupBy(x => (x.C.Sponsor!, x.C.SponsorTin, new DateOnly(x.Day.Year, x.Day.Month, 1))).OrderBy(g => g.Key.Item3).ThenBy(g => g.Key.Item1))
        {
            var (sponsor, tin, month) = batch.Key;
            var t = f.Transaction("834");
            var sent = month.AddMonths(1).AddDays(-1) > today ? today : month.AddMonths(1).AddDays(-1);
            t.Add("BGN", "00", $"EN{month:yyyyMM}{tin![^4..]}", D(sent), "1200", "", "", "", "2");
            var group = batch.First().C.Group;
            if (group != null) t.Add("REF", "38", group);
            t.Add("N1", "P5", Up(sponsor), "FI", tin);
            t.Add("N1", "IN", Up(payer.Name), "FI", payer.Tin);
            foreach (var (day, add, rec, c) in batch.OrderBy(x => x.Day).ThenBy(x => x.Rec.Number))
            {
                var p = rec.Person;
                var self = c.Subscriber == null;
                var reason = add ? c.StartReason : c.EndReason ?? "07";
                t.Add("INS", self ? "Y" : "N", Relationship(c), add ? "021" : "024", reason, "A", "", "", self && c.Payer.Kind == PayerKind.Commercial ? "FT" : "");
                t.Add("REF", "0F", c.SubscriberId);
                if (c.Group != null) t.Add("REF", "1L", c.Group);
                t.Add("DTP", add ? "356" : "357", "D8", D(day));
                t.Add("NM1", "IL", "1", Up(p.Family), Up(p.Given), p.Middle[..1], "", "", "34", p.Ssn.Replace("-", "", StringComparison.Ordinal));
                t.Add("PER", "IP", "", "HP", new string(p.Phone.Where(char.IsAsciiDigit).ToArray()));
                t.Add("N3", Up(p.Address.Line));
                t.Add("N4", Up(p.Address.City), p.Address.State, p.Address.Zip);
                t.Add("DMG", "D8", D(p.BirthDate), p.Sex == Sex.Female ? "F" : "M", p.MaritalStatus switch { "M" => "M", "D" => "D", "W" => "W", _ => "I" });
                var family = c.Payer.Kind == PayerKind.Commercial && p.Household.Plan != null && p.Household.Members.Count > 1;
                t.Add("HD", add ? "021" : "024", "", "HLT", Up(c.Plan), family ? "FAM" : "IND");
                t.Add("DTP", add ? "348" : "349", "D8", D(day));
            }
            t.Close();
        }
        return new X12File("834", payer, f.Close());
    }
}
