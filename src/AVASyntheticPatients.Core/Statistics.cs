namespace AVASyntheticPatients.Core;

/// <summary>What a population looks like: who's in it, what they have, their visits, and their claims.</summary>
public sealed record Statistics(
    int Patients,
    IReadOnlyList<(string Band, int Count)> Ages,
    int Female,
    int Households,
    int Deaths,
    IReadOnlyList<(ConditionKind Condition, int Active, int AdultsWithIt, double AdultShare)> Conditions,
    IReadOnlyList<(ConditionKind Need, int Count)> SocialNeeds,
    IReadOnlyList<(string Payer, int Count)> Payers,
    IReadOnlyList<(EncounterKind Kind, int Count)> Encounters,
    int Observations,
    int Medications,
    int Immunizations,
    IReadOnlyList<(string Event, int Count)> Events,
    int Notes,
    IReadOnlyList<(ClaimStatus Status, int Count)> Claims,
    int HospitalClaims,
    IReadOnlyList<(string Reason, int Count)> Denials,
    int LinesDenied,
    int Authorizations,
    IReadOnlyList<(string Status, int Count)> Fills,
    decimal Charged,
    decimal Allowed,
    decimal Paid,
    decimal PatientOwes,
    decimal PharmacyPaid)
{
    public int HeartAttacks => Events.FirstOrDefault(e => e.Event == "Heart attacks").Count;

    public int Births => Events.FirstOrDefault(e => e.Event == "Births").Count;

    public static Statistics Of(Population population)
    {
        var ps = population.Patients;
        var asOf = population.AsOf;
        var today = population.Settings.AsOf;
        var adults = ps.Where(p => p.Person.AgeOn(today) >= 18).ToList();
        var claims = population.Claims.ToList();
        var fills = ps.SelectMany(p => p.Fills).ToList();
        string Band(int age) => age < 18 ? "0–17" : age < 35 ? "18–34" : age < 50 ? "35–49" : age < 65 ? "50–64" : age < 80 ? "65–79" : "80+";
        string[] bands = ["0–17", "18–34", "35–49", "50–64", "65–79", "80+"];
        int Ever(ConditionKind k) => ps.Count(p => p.Conditions.Any(c => c.Snomed == k.Snomed));
        return new Statistics(
            ps.Count,
            bands.Select(b => (b, ps.Count(p => Band(p.Person.AgeOn(today)) == b))).ToList(),
            ps.Count(p => p.Person.Sex == Sex.Female),
            ps.Select(p => p.Person.Household).Distinct().Count(),
            ps.Count(p => p.Person.Deceased != null),
            Codes.Chronic.Select(k =>
            {
                var active = ps.Count(p => p.Conditions.Any(c => c.Snomed == k.Snomed && c.ActiveOn(asOf)));
                var adult = adults.Count(p => p.Conditions.Any(c => c.Snomed == k.Snomed && c.ActiveOn(asOf)));
                return (k, active, adult, adults.Count == 0 ? 0 : (double)adult / adults.Count);
            }).ToList(),
            Codes.SocialNeeds.Select(k => (k, Ever(k))).ToList(),
            ps.GroupBy(p => p.Person.Deceased != null ? "Died" : p.CoverageOn(today)?.Payer.Name ?? "Uninsured").OrderByDescending(g => g.Count()).Select(g => (g.Key, g.Count())).ToList(),
            ps.SelectMany(p => p.Encounters).GroupBy(e => e.Kind).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(),
            ps.Sum(p => p.Observations.Count),
            ps.Sum(p => p.Medications.Count),
            ps.Sum(p => p.Immunizations.Count),
            [
                ("Births", ps.Sum(p => p.Procedures.Count(x => x.Code == Codes.Delivered))),
                ("Heart attacks", Ever(Codes.HeartAttack)),
                ("Strokes", Ever(Codes.Stroke)),
                ("Hip fractures", Ever(Codes.HipFracture)),
                ("Wrist fractures", Ever(Codes.WristFracture)),
                ("Cancers found", Ever(Codes.BreastCancer) + Ever(Codes.ColonCancer) + Ever(Codes.ProstateCancer)),
                ("Deaths", ps.Count(p => p.Person.Deceased != null)),
            ],
            ps.Sum(p => p.Encounters.Count(e => e.Kind != EncounterKind.Immunization)),
            claims.GroupBy(c => c.Status).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(),
            claims.Count(c => c.Institutional),
            claims.SelectMany(c => c.AllAdjustments).Where(a => a.Group == "CO" && a.Reason != Codes.Contractual)
                .GroupBy(a => a.Reason).OrderByDescending(g => g.Count()).Select(g => ($"CO-{g.Key} {Codes.Denials.GetValueOrDefault(g.Key, "")}".Trim(), g.Count())).ToList(),
            claims.Where(c => c.Status == ClaimStatus.Paid).Sum(c => c.Lines.Count(l => l.Adjustments.Any(a => a.Group == "CO" && a.Reason != Codes.Contractual))),
            ps.Sum(p => p.Authorizations.Count),
            fills.GroupBy(f => f.Status).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(),
            claims.Sum(c => c.Charge),
            claims.Sum(c => c.Allowed),
            claims.Sum(c => c.PaidAmount),
            claims.Sum(c => c.PatientResponsibility),
            fills.Sum(f => f.PlanPaid));
    }
}
