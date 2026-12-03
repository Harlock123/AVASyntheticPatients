using System.Text.Json.Serialization;

namespace AVASyntheticPatients.Core;

/// <summary>
/// What to generate. The same settings always give the same people: everything comes from <see cref="Seed"/>, and
/// patient 7 is the same patient whether 10 or 10,000 are made.
/// </summary>
public sealed record Settings
{
    [JsonPropertyName("seed")] public int Seed { get; init; } = 1;
    [JsonPropertyName("patients")] public int Patients { get; init; } = 100;
    [JsonPropertyName("min_age")] public int MinAge { get; init; } = 0;
    [JsonPropertyName("max_age")] public int MaxAge { get; init; } = 90;
    /// <summary>The generator's "today": no record is later.</summary>
    [JsonPropertyName("as_of")] public DateOnly AsOf { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    /// <summary>How many years of visits, results and claims each record holds (problems and drugs from before are kept).</summary>
    [JsonPropertyName("years")] public int Years { get; init; } = 10;
    /// <summary>The US state people live in (its ZIP codes and area codes; the towns and streets are made up).</summary>
    [JsonPropertyName("state")] public string State { get; init; } = "OR";
    /// <summary>The share of people under 65 on Medicaid (children are about twice as likely).</summary>
    [JsonPropertyName("medicaid_share")] public double MedicaidShare { get; init; } = 0.18;
    /// <summary>The share of people under 65 with no insurance.</summary>
    [JsonPropertyName("uninsured_share")] public double UninsuredShare { get; init; } = 0.06;
    /// <summary>The share of claims a payer denies, in whole or in part, beyond those for lapsed coverage.</summary>
    [JsonPropertyName("denial_rate")] public double DenialRate { get; init; } = 0.06;
    /// <summary>How sick people are: 1 is typical; 2 doubles the rate of every chronic condition, 0.5 halves it.</summary>
    [JsonPropertyName("illness")] public double Illness { get; init; } = 1.0;

    /// <summary>What's wrong with these settings, or null.</summary>
    public string? Problem() =>
        Patients is < 1 or > 100_000 ? "patients is from 1 to 100,000."
        : MinAge < 0 || MaxAge > 110 || MinAge > MaxAge ? "Ages are from 0 to 110, the least first."
        : Years is < 1 or > 30 ? "years is from 1 to 30."
        : !Places.States.ContainsKey(State.ToUpperInvariant()) ? $"state is one of {string.Join(", ", Places.States.Keys)}."
        : MedicaidShare is < 0 or > 1 || UninsuredShare is < 0 or > 1 || MedicaidShare + UninsuredShare > 1 ? "medicaid_share and uninsured_share are from 0 to 1, and add up to 1 at most."
        : DenialRate is < 0 or > 0.5 ? "denial_rate is from 0 to 0.5."
        : Illness is < 0 or > 5 ? "illness is from 0 to 5."
        : AsOf.Year is < 1950 or > 2100 ? "as_of is a date from 1950 to 2100."
        : null;
}
