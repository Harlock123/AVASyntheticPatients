namespace AVASyntheticPatients.Core;

/// <summary>A coded concept: its system's URL (as FHIR names it), the code, and what it means.</summary>
public sealed record Code(string System, string Value, string Display)
{
    public const string Snomed = "http://snomed.info/sct";
    public const string Icd10 = "http://hl7.org/fhir/sid/icd-10-cm";
    public const string Loinc = "http://loinc.org";
    public const string RxNorm = "http://www.nlm.nih.gov/research/umls/rxnorm";
    public const string Cvx = "http://hl7.org/fhir/sid/cvx";
    public const string Cpt = "http://www.ama-assn.org/go/cpt";
    public const string Ucum = "http://unitsofmeasure.org";

    /// <summary>The code system's short name, as HL7 v2 and the CSV name it: SCT, I10, LN, RXNORM, CVX, CPT.</summary>
    public string Short => System switch
    {
        Snomed => "SCT",
        Icd10 => "I10",
        Loinc => "LN",
        RxNorm => "RXNORM",
        Cvx => "CVX",
        Cpt => "CPT",
        _ => "L",
    };

    public override string ToString() => $"{Value} {Display}";
}

public enum Sex { Female, Male }

public enum PayerKind { Medicare, Medicaid, Commercial }

public enum EncounterKind { Wellness, Office, Urgent, Emergency, Inpatient, Prenatal, Immunization }

public sealed record Address(string Line, string City, string State, string Zip);

/// <summary>A made-up person: who the patient is.</summary>
public sealed class Person
{
    public required string Id { get; init; }
    public required string Mrn { get; init; }
    public required string Given { get; init; }
    public required string Middle { get; init; }
    public required string Family { get; init; }
    public required Sex Sex { get; init; }
    public required DateOnly BirthDate { get; init; }
    public required Address Address { get; init; }
    public required string Phone { get; init; }
    public required string Email { get; init; }
    /// <summary>A Social Security number in the 999 range, which is never issued.</summary>
    public required string Ssn { get; init; }
    public required Code Race { get; init; }
    public required Code Ethnicity { get; init; }
    public required string MaritalStatus { get; init; }
    public required string Language { get; init; }

    public string Name => $"{Given} {Middle[..1]}. {Family}";

    public int AgeOn(DateOnly day) => day.Year - BirthDate.Year - (day < BirthDate.AddYears(day.Year - BirthDate.Year) ? 1 : 0);
}

public sealed class Practitioner
{
    public required string Id { get; init; }
    public required string Npi { get; init; }
    public required string Given { get; init; }
    public required string Family { get; init; }
    public required string Specialty { get; init; }
    /// <summary>The NUCC provider taxonomy code.</summary>
    public required string Taxonomy { get; init; }

    public string Name => $"{Given} {Family}";
}

public sealed class Organization
{
    public required string Id { get; init; }
    public required string Npi { get; init; }
    public required string Name { get; init; }
    public required Address Address { get; init; }
    public required string Phone { get; init; }
    /// <summary>The federal tax ID (EIN), nine digits.</summary>
    public required string Tin { get; init; }
    public required string Taxonomy { get; init; }
}

public sealed class Payer
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required PayerKind Kind { get; init; }
    /// <summary>The payer's electronic ID on claims.</summary>
    public required string PayerId { get; init; }
    public required Address Address { get; init; }
    public required string Tin { get; init; }

    /// <summary>The X12 claim filing indicator (SBR09, CLP06): MB, MC or CI.</summary>
    public string FilingIndicator => Kind switch { PayerKind.Medicare => "MB", PayerKind.Medicaid => "MC", _ => "CI" };
}

public sealed class Coverage
{
    public required string Id { get; init; }
    public required Payer Payer { get; init; }
    public required string MemberId { get; init; }
    public required string Plan { get; init; }
    public string? Group { get; init; }
    public required DateOnly Start { get; init; }
    public DateOnly? End { get; set; }
    public decimal Copay { get; init; }
    public decimal Deductible { get; init; }
    /// <summary>The share the patient pays after the deductible, 0.2 for 20%.</summary>
    public decimal Coinsurance { get; init; }

    public bool Covers(DateOnly day) => day >= Start && (End == null || day <= End);
}

public sealed class Encounter
{
    public required string Id { get; init; }
    public required string VisitNumber { get; init; }
    public required EncounterKind Kind { get; init; }
    public required DateTime Start { get; init; }
    public required DateTime End { get; set; }
    public required Code Type { get; init; }
    public Code? Reason { get; set; }
    public required Practitioner Practitioner { get; init; }
    public required Organization Organization { get; init; }
    /// <summary>The coverage active that day, or null for self-pay.</summary>
    public Coverage? Coverage { get; set; }
    /// <summary>The diagnoses addressed (ICD-10-CM), the reason first, for the claim.</summary>
    public List<Code> Diagnoses { get; } = [];
    /// <summary>What was billed (CPT/HCPCS), in order.</summary>
    public List<ClaimLine> Lines { get; } = [];

    public bool IsInpatient => Kind == EncounterKind.Inpatient;

    /// <summary>The X12 and CMS place of service: 11 office, 20 urgent care, 23 emergency room, 21 inpatient.</summary>
    public string PlaceOfService => Kind switch { EncounterKind.Urgent => "20", EncounterKind.Emergency => "23", EncounterKind.Inpatient => "21", _ => "11" };

    /// <summary>The FHIR v3 ActCode class: AMB, EMER or IMP.</summary>
    public string Class => Kind switch { EncounterKind.Emergency => "EMER", EncounterKind.Inpatient => "IMP", _ => "AMB" };
}

public sealed class Condition
{
    public required string Id { get; init; }
    public required Code Snomed { get; init; }
    public required Code Icd10 { get; init; }
    public required DateTime Onset { get; init; }
    public DateTime? Resolved { get; set; }
    public required Encounter? Encounter { get; init; }
    /// <summary>A long-term problem (on the problem list) rather than an encounter diagnosis.</summary>
    public required bool Chronic { get; init; }

    public bool ActiveOn(DateTime t) => Onset <= t && (Resolved == null || Resolved > t);
}

public sealed record Component(Code Code, decimal Value, string Unit, string Ucum);

public sealed class Observation
{
    public required string Id { get; init; }
    public required Code Code { get; init; }
    /// <summary>The FHIR observation category: vital-signs, laboratory, social-history or survey.</summary>
    public required string Category { get; init; }
    public required DateTime When { get; init; }
    public decimal? Value { get; init; }
    public string Unit { get; init; } = "";
    public string Ucum { get; init; } = "";
    /// <summary>A coded answer instead of a number (smoking status).</summary>
    public Code? Answer { get; init; }
    public decimal? Low { get; init; }
    public decimal? High { get; init; }
    public List<Component> Components { get; } = [];
    public required Encounter Encounter { get; init; }

    /// <summary>H, L or N against the reference range; null without one.</summary>
    public string? Interpretation => Value is not { } v || (Low == null && High == null) ? null : v > High ? "H" : v < Low ? "L" : "N";
}

/// <summary>A lab panel's report: the panel and its results.</summary>
public sealed class Report
{
    public required string Id { get; init; }
    public required string OrderNumber { get; init; }
    public required Code Panel { get; init; }
    public required DateTime When { get; init; }
    public required Encounter Encounter { get; init; }
    public List<Observation> Results { get; } = [];
}

public sealed class Medication
{
    public required string Id { get; init; }
    public required Code Drug { get; init; }
    public required DateTime Start { get; init; }
    public DateTime? Stopped { get; set; }
    public required string Dosage { get; init; }
    public Condition? Reason { get; init; }
    /// <summary>The visit it was prescribed at; null for one started before the history the generator writes.</summary>
    public Encounter? Encounter { get; init; }
    /// <summary>A course with an end (an antibiotic for ten days), not a drug taken until stopped.</summary>
    public bool Course { get; init; }

    public bool ActiveOn(DateTime t) => Start <= t && (Stopped == null || Stopped > t);

    /// <summary>The FHIR MedicationRequest status on <paramref name="asOf"/>: active, completed (a course that ran) or stopped.</summary>
    public string StatusOn(DateTime asOf) => Stopped is not { } end || end > asOf ? "active" : Course ? "completed" : "stopped";
}

public sealed class Immunization
{
    public required string Id { get; init; }
    public required Code Vaccine { get; init; }
    public required DateTime When { get; init; }
    public required string Lot { get; init; }
    public required Encounter Encounter { get; init; }
}

public sealed class Allergy
{
    public required string Id { get; init; }
    public required Code Substance { get; init; }
    /// <summary>food, medication or environment.</summary>
    public required string Category { get; init; }
    public required Code Reaction { get; init; }
    public required string Criticality { get; init; }
    public required DateTime Recorded { get; init; }
}

public sealed class Procedure
{
    public required string Id { get; init; }
    public required Code Code { get; init; }
    public required DateTime When { get; init; }
    public required Encounter Encounter { get; init; }
    public Condition? Reason { get; init; }
}

/// <summary>A line of a claim: a CPT/HCPCS code and what was charged, with the diagnoses it's for.</summary>
public sealed class ClaimLine
{
    public required Code Service { get; init; }
    public int Units { get; init; } = 1;
    public required decimal Charge { get; init; }
    /// <summary>Which of the encounter's diagnoses (from 1) the line is for.</summary>
    public required IReadOnlyList<int> Pointers { get; init; }
    /// <summary>Preventive care (wellness visits, vaccines, screenings): no copay, deductible or coinsurance.</summary>
    public bool Preventive { get; init; }

    // What the payer decided (when it has).
    public decimal Allowed { get; set; }
    public decimal Paid { get; set; }
    public List<Adjustment> Adjustments { get; } = [];
}

/// <summary>A claim adjustment: its group (CO, PR, OA), CARC reason code and amount, as an 835's CAS says it.</summary>
public sealed record Adjustment(string Group, string Reason, decimal Amount);

public enum ClaimStatus { Pending, Paid, Denied }

public sealed class Claim
{
    public required string Id { get; init; }
    /// <summary>The patient control number (CLM01, CLP01).</summary>
    public required string Number { get; init; }
    public required Encounter Encounter { get; init; }
    public required Coverage Coverage { get; init; }
    public required DateOnly Submitted { get; init; }
    public ClaimStatus Status { get; set; }
    public DateOnly? Paid { get; set; }
    public string? PayerClaimNumber { get; set; }
    public string? Check { get; set; }
    /// <summary>Why a denied claim was denied, as a CARC (with a few words), when the whole claim was.</summary>
    public string? DenialReason { get; set; }

    public IReadOnlyList<ClaimLine> Lines => Encounter.Lines;
    public decimal Charge => Lines.Sum(l => l.Charge * 1);
    public decimal PaidAmount => Lines.Sum(l => l.Paid);
    public decimal PatientResponsibility => Lines.Sum(l => l.Adjustments.Where(a => a.Group == "PR").Sum(a => a.Amount));
}

/// <summary>Everything about one made-up patient.</summary>
public sealed class PatientRecord
{
    public required int Number { get; init; }
    public required Person Person { get; init; }
    public required Practitioner Pcp { get; init; }
    public required Organization Clinic { get; init; }
    public Code SmokingStatus { get; set; } = Codes.NeverSmoker;
    public List<Coverage> Coverages { get; } = [];
    public List<Encounter> Encounters { get; } = [];
    public List<Condition> Conditions { get; } = [];
    public List<Observation> Observations { get; } = [];
    public List<Report> Reports { get; } = [];
    public List<Medication> Medications { get; } = [];
    public List<Immunization> Immunizations { get; } = [];
    public List<Allergy> Allergies { get; } = [];
    public List<Procedure> Procedures { get; } = [];
    public List<Claim> Claims { get; } = [];

    /// <summary>The chronic conditions still active on the generator's "today".</summary>
    public IEnumerable<Condition> ActiveProblems(DateTime asOf) => Conditions.Where(c => c.Chronic && c.ActiveOn(asOf));

    public Coverage? CoverageOn(DateOnly day) => Coverages.LastOrDefault(c => c.Covers(day));

    public IEnumerable<Practitioner> Practitioners => Encounters.Select(e => e.Practitioner).Append(Pcp).Distinct();

    public IEnumerable<Organization> Organizations => Encounters.Select(e => e.Organization).Append(Clinic).Distinct();

    public IEnumerable<Payer> Payers => Coverages.Select(c => c.Payer).Distinct();
}
