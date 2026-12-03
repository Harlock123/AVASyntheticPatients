namespace AVASyntheticPatients.Core;

/// <summary>What a population looks like: who's in it, what they have, their visits, and their claims.</summary>
public sealed record Statistics(
    int Patients,
    IReadOnlyList<(string Band, int Count)> Ages,
    int Female,
    IReadOnlyList<(ConditionKind Condition, int Active, int AdultsWithIt, double AdultShare)> Conditions,
    IReadOnlyList<(string Payer, int Count)> Payers,
    IReadOnlyList<(EncounterKind Kind, int Count)> Encounters,
    int Observations,
    int Medications,
    int Immunizations,
    int HeartAttacks,
    int Births,
    IReadOnlyList<(ClaimStatus Status, int Count)> Claims,
    IReadOnlyList<(string Reason, int Count)> Denials,
    int LinesDenied,
    decimal Charged,
    decimal Allowed,
    decimal Paid,
    decimal PatientOwes)
{
    public static Statistics Of(Population population)
    {
        var ps = population.Patients;
        var asOf = population.AsOf;
        var today = population.Settings.AsOf;
        var adults = ps.Where(p => p.Person.AgeOn(today) >= 18).ToList();
        var claims = population.Claims.ToList();
        string Band(int age) => age < 18 ? "0–17" : age < 35 ? "18–34" : age < 50 ? "35–49" : age < 65 ? "50–64" : age < 80 ? "65–79" : "80+";
        string[] bands = ["0–17", "18–34", "35–49", "50–64", "65–79", "80+"];
        return new Statistics(
            ps.Count,
            bands.Select(b => (b, ps.Count(p => Band(p.Person.AgeOn(today)) == b))).ToList(),
            ps.Count(p => p.Person.Sex == Sex.Female),
            Codes.Chronic.Select(k =>
            {
                var active = ps.Count(p => p.Conditions.Any(c => c.Snomed == k.Snomed && c.ActiveOn(asOf)));
                var adult = adults.Count(p => p.Conditions.Any(c => c.Snomed == k.Snomed && c.ActiveOn(asOf)));
                return (k, active, adult, adults.Count == 0 ? 0 : (double)adult / adults.Count);
            }).ToList(),
            ps.GroupBy(p => p.CoverageOn(today)?.Payer.Name ?? "Uninsured").OrderByDescending(g => g.Count()).Select(g => (g.Key, g.Count())).ToList(),
            ps.SelectMany(p => p.Encounters).GroupBy(e => e.Kind).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(),
            ps.Sum(p => p.Observations.Count),
            ps.Sum(p => p.Medications.Count),
            ps.Sum(p => p.Immunizations.Count),
            ps.Count(p => p.Conditions.Any(c => c.Snomed == Codes.HeartAttack.Snomed)),
            ps.Sum(p => p.Procedures.Count(x => x.Code == Codes.Delivered)),
            claims.GroupBy(c => c.Status).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToList(),
            claims.SelectMany(c => c.Lines.SelectMany(l => l.Adjustments)).Where(a => a.Group == "CO" && a.Reason != Codes.Contractual)
                .GroupBy(a => a.Reason).OrderByDescending(g => g.Count()).Select(g => ($"CO-{g.Key} {Codes.Denials.GetValueOrDefault(g.Key, "")}".Trim(), g.Count())).ToList(),
            claims.Where(c => c.Status == ClaimStatus.Paid).Sum(c => c.Lines.Count(l => l.Adjustments.Any(a => a.Group == "CO" && a.Reason != Codes.Contractual))),
            claims.Sum(c => c.Charge),
            claims.Sum(c => c.Lines.Sum(l => l.Allowed)),
            claims.Sum(c => c.PaidAmount),
            claims.Sum(c => c.PatientResponsibility));
    }
}
