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
    public required Payer PartD { get; init; }
    public required Organization ImagingCenter { get; init; }
    public required IReadOnlyList<Organization> Pharmacies { get; init; }
    public required Practitioner Oncologist { get; init; }
    public required Practitioner Gastroenterologist { get; init; }
    public required Practitioner Urologist { get; init; }
    public required Practitioner Surgeon { get; init; }
    public required Practitioner OrthopedicSurgeon { get; init; }
    public required Practitioner Neurologist { get; init; }
    public required Practitioner Radiologist { get; init; }
    public required Practitioner Counselor { get; init; }

    public IEnumerable<Organization> Organizations => [.. Clinics, Hospital, UrgentCare, ImagingCenter, .. Pharmacies];

    public IEnumerable<Practitioner> Practitioners => [.. FamilyDoctors, .. Pediatricians, .. EmergencyDoctors, Cardiologist, Obstetrician, Hospitalist,
        Oncologist, Gastroenterologist, Urologist, Surgeon, OrthopedicSurgeon, Neurologist, Radiologist, Counselor];

    /// <summary>Every payer; the medical ones (not Part D) take X12.</summary>
    public IEnumerable<Payer> Payers => [Medicare, Medicaid, .. Commercial, PartD];

    public IEnumerable<Payer> MedicalPayers => Payers.Where(p => !p.PharmacyOnly);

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
        Payer Pay(string name, PayerKind kind, string id, string bin, string pcn) =>
            new() { Id = r.Uuid(), Name = name, Kind = kind, PayerId = id, Address = Where(), Tin = r.Digits(9), RxBin = bin, RxPcn = pcn };
        // (The order things are made in is kept, so each keeps its numbers as more are added after.)
        var clinics = new[] { "Family Medicine", "Community Health Center", "Primary Care" }.Select(kind => Org($"{Places.Town(r)} {kind}", "261QP2300X")).ToList();
        var hospital = Org($"{Places.Town(r)} General Hospital", "282N00000X");
        var urgent = Org($"{Places.Town(r)} Urgent Care", "261QU0200X");
        var family = Enumerable.Range(0, 6).Select(_ => Doc("Family Medicine", "207Q00000X")).ToList();
        var pediatricians = Enumerable.Range(0, 2).Select(_ => Doc("Pediatrics", "208000000X")).ToList();
        var emergency = Enumerable.Range(0, 2).Select(_ => Doc("Emergency Medicine", "207P00000X")).ToList();
        var cardiologist = Doc("Cardiovascular Disease", "207RC0000X");
        var obstetrician = Doc("Obstetrics & Gynecology", "207V00000X");
        var hospitalist = Doc("Hospitalist", "208M00000X");
        var medicare = Pay("Medicare", PayerKind.Medicare, "SYNMB1", "", "");
        var medicaid = Pay($"{state.Name} Medicaid", PayerKind.Medicaid, "SYNMC1", "999901", "SYNMCD");
        Payer[] commercial = [Pay("Bluepine Health Plan", PayerKind.Commercial, "SYNBP1", "999902", "SYNBPRX"), Pay("Harborstone Insurance", PayerKind.Commercial, "SYNHS1", "999903", "SYNHSRX"),
            Pay("Northvale Mutual Health", PayerKind.Commercial, "SYNNV1", "999904", "SYNNVRX")];
        return new Providers
        {
            Clinics = clinics, Hospital = hospital, UrgentCare = urgent, FamilyDoctors = family, Pediatricians = pediatricians, EmergencyDoctors = emergency,
            Cardiologist = cardiologist, Obstetrician = obstetrician, Hospitalist = hospitalist, Medicare = medicare, Medicaid = medicaid, Commercial = commercial,
            PartD = Pay("Cascade Medicare Rx (PDP)", PayerKind.PartD, "SYNPD1", "999905", "SYNPDP"),
            ImagingCenter = Org($"{Places.Town(r)} Imaging Center", "261QR0200X"),
            Pharmacies = [Org($"{Places.Town(r)} Pharmacy", "3336C0003X"), Org($"{Places.Town(r)} Community Pharmacy", "3336C0003X")],
            Oncologist = Doc("Medical Oncology", "207RX0202X"),
            Gastroenterologist = Doc("Gastroenterology", "207RG0100X"),
            Urologist = Doc("Urology", "208800000X"),
            Surgeon = Doc("General Surgery", "208600000X"),
            OrthopedicSurgeon = Doc("Orthopaedic Surgery", "207X00000X"),
            Neurologist = Doc("Neurology", "2084N0400X"),
            Radiologist = Doc("Diagnostic Radiology", "2085R0202X"),
            Counselor = Doc("Clinical Social Worker", "1041C0700X"),
        };
    }
}
