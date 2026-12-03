namespace AVASyntheticPatients.Core;

/// <summary>A generated population: the patients, and the clinics, practitioners and payers they share.</summary>
public sealed class Population
{
    public required Settings Settings { get; init; }
    public required IReadOnlyList<PatientRecord> Patients { get; init; }
    public required Providers Providers { get; init; }

    public DateTime AsOf => Settings.AsOf.ToDateTime(new TimeOnly(23, 59));

    public PatientRecord Patient(int number) =>
        number >= 1 && number <= Patients.Count ? Patients[number - 1] : throw new ArgumentException($"There are {Patients.Count} patients; {number} isn't one (they count from 1).");

    public IEnumerable<Claim> Claims => Patients.SelectMany(p => p.Claims);
}

/// <summary>The clinics, hospital and urgent care, their practitioners, and the payers.</summary>
public sealed class Providers
{
    public required IReadOnlyList<Organization> Clinics { get; init; }
    public required Organization Hospital { get; init; }
    public required Organization UrgentCare { get; init; }
    public required IReadOnlyList<Practitioner> FamilyDoctors { get; init; }
    public required IReadOnlyList<Practitioner> Pediatricians { get; init; }
    public required IReadOnlyList<Practitioner> EmergencyDoctors { get; init; }
    public required Practitioner Cardiologist { get; init; }
    public required Practitioner Obstetrician { get; init; }
    public required Practitioner Hospitalist { get; init; }
    public required Payer Medicare { get; init; }
    public required Payer Medicaid { get; init; }
    public required IReadOnlyList<Payer> Commercial { get; init; }

    public IEnumerable<Organization> Organizations => [.. Clinics, Hospital, UrgentCare];

    public IEnumerable<Practitioner> Practitioners => [.. FamilyDoctors, .. Pediatricians, .. EmergencyDoctors, Cardiologist, Obstetrician, Hospitalist];

    public IEnumerable<Payer> Payers => [Medicare, Medicaid, .. Commercial];

    public static Providers Make(Settings s)
    {
        var r = new Random(RandomExtensions.Mix(s.Seed, 0, 1));
        var state = Places.States[s.State.ToUpperInvariant()];
        Address Where() => new(Places.Street(r), Places.Town(r), state.Code, Places.Zip(r, state));
        Organization Org(string name, string taxonomy) => new()
        {
            Id = r.Uuid(), Npi = Places.Npi(r), Name = name, Address = Where(), Phone = Places.Phone(r, state), Tin = r.Digits(9), Taxonomy = taxonomy,
        };
        Practitioner Doc(string specialty, string taxonomy) => new()
        {
            Id = r.Uuid(), Npi = Places.Npi(r), Given = r.Chance(0.5) ? r.Pick(Places.FemaleNames) : r.Pick(Places.MaleNames), Family = r.Pick(Places.Surnames),
            Specialty = specialty, Taxonomy = taxonomy,
        };
        Payer Pay(string name, PayerKind kind, string id) => new() { Id = r.Uuid(), Name = name, Kind = kind, PayerId = id, Address = Where(), Tin = r.Digits(9) };
        var clinics = new[] { "Family Medicine", "Community Health Center", "Primary Care" }.Select(kind => Org($"{Places.Town(r)} {kind}", "261QP2300X")).ToList();
        return new Providers
        {
            Clinics = clinics,
            Hospital = Org($"{Places.Town(r)} General Hospital", "282N00000X"),
            UrgentCare = Org($"{Places.Town(r)} Urgent Care", "261QU0200X"),
            FamilyDoctors = Enumerable.Range(0, 6).Select(_ => Doc("Family Medicine", "207Q00000X")).ToList(),
            Pediatricians = Enumerable.Range(0, 2).Select(_ => Doc("Pediatrics", "208000000X")).ToList(),
            EmergencyDoctors = Enumerable.Range(0, 2).Select(_ => Doc("Emergency Medicine", "207P00000X")).ToList(),
            Cardiologist = Doc("Cardiovascular Disease", "207RC0000X"),
            Obstetrician = Doc("Obstetrics & Gynecology", "207V00000X"),
            Hospitalist = Doc("Hospitalist", "208M00000X"),
            Medicare = Pay("Medicare Part B", PayerKind.Medicare, "SYNMB1"),
            Medicaid = Pay($"{state.Name} Medicaid", PayerKind.Medicaid, "SYNMC1"),
            Commercial = [Pay("Bluepine Health Plan", PayerKind.Commercial, "SYNBP1"), Pay("Harborstone Insurance", PayerKind.Commercial, "SYNHS1"), Pay("Northvale Mutual Health", PayerKind.Commercial, "SYNNV1")],
        };
    }
}
