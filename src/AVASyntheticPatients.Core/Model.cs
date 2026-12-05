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
    /// <summary>HCPCS Level II (the letter codes, G0136).</summary>
    public const string Hcpcs = "https://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets";
    public const string Ucum = "http://unitsofmeasure.org";
    public const string Ndc = "http://hl7.org/fhir/sid/ndc";
    public const string Pcs = "http://www.cms.gov/Medicare/Coding/ICD10";
    public const string Revenue = "https://www.nubc.org/CodeSystem/RevenueCodes";
    public const string Drg = "https://www.cms.gov/Medicare/Medicare-Fee-for-Service-Payment/AcuteInpatientPPS/MS-DRG-Classifications-and-Software";

    /// <summary>The code system's short name, as HL7 v2 and the CSV name it: SCT, I10, LN, RXNORM, CVX, CPT.</summary>
    public string Short => System switch
    {
        Snomed => "SCT",
        Icd10 => "I10",
        Loinc => "LN",
        RxNorm => "RXNORM",
        Cvx => "CVX",
        Cpt => "CPT",
        Hcpcs => "HCPCS",
        Pcs => "I10P",
        Ndc => "NDC",
        Revenue => "UBREV",
        Drg => "DRG",
        _ => "L",
    };

    public override string ToString() => $"{Value} {Display}";
}

public enum Sex { Female, Male }

/// <summary>Who pays: Medicare (Part A and B), Medicaid, a commercial plan, or a Medicare Part D drug plan (pharmacy only).</summary>
public enum PayerKind { Medicare, Medicaid, Commercial, PartD }

/// <summary>
/// What a visit is. Outpatient is a hospital outpatient or imaging-centre procedure (a colonoscopy, a lumpectomy, a
/// mammogram); Behavioral is a counselling session.
/// </summary>
public enum EncounterKind { Wellness, Office, Urgent, Emergency, Inpatient, Prenatal, Immunization, Outpatient, Behavioral }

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
    /// <summary>The household they live in, and which of its members they are.</summary>
    public required Household Household { get; init; }
    public required int MemberIndex { get; init; }
    /// <summary>When they died, if they did before the generator's "today".</summary>
    public DateTime? Deceased { get; set; }

    public HouseholdMember Member => Household.Members[MemberIndex];

    public string Name => $"{Given} {Middle[..1]}. {Family}";

    public int AgeOn(DateOnly day) => day.Year - BirthDate.Year - (day < BirthDate.AddYears(day.Year - BirthDate.Year) ? 1 : 0);
}

/// <summary>How well off a household is: it decides Medicaid, insurance and social needs.</summary>
public enum Income { Low, Middle, High }

/// <summary>A member of a household: a patient if their age is in the settings' range (Number), or someone who isn't made into one.</summary>
public sealed record HouseholdMember(int Index, string Role, string Given, string Middle, string Family, Sex Sex, DateOnly BirthDate)
{
    /// <summary>The member's patient number, if they're one of the patients the settings ask for (it may be beyond the count made).</summary>
    public int? Number { get; set; }

    public bool IsChild => Role == "child";

    public string Name => $"{Given} {Middle[..1]}. {Family}";
}

/// <summary>
/// People who live together: an address and phone, a family name, the members (a head, perhaps a partner, perhaps
/// children), how well off they are, and their social needs. Made from a random stream of its own, so it is the same
/// however many patients are made.
/// </summary>
public sealed class Household
{
    public required int Number { get; init; }
    public required string Id { get; init; }
    public required Address Address { get; init; }
    public required string Phone { get; init; }
    public required Income Income { get; init; }
    public required List<HouseholdMember> Members { get; init; }
    /// <summary>Social needs, found by screening: not enough food, at risk of losing their home, no way to get to care.</summary>
    public bool FoodInsecure { get; init; }
    public bool HousingUnstable { get; init; }
    public bool NoTransport { get; init; }
    /// <summary>The employer plan the household is on (null: Medicaid, uninsured or Medicare).</summary>
    public FamilyPlan? Plan { get; init; }
    public bool Medicaid { get; init; }
    /// <summary>single, couple, family, single-parent, older-single or older-couple.</summary>
    public required string Kind { get; init; }
    public required Code Race { get; init; }
    public required bool Hispanic { get; init; }
    public required bool Spanish { get; init; }

    /// <summary>The children's mother: the female head or partner, if there is one.</summary>
    public HouseholdMember? Mother => Members.FirstOrDefault(m => !m.IsChild && m.Sex == Sex.Female);

    public HouseholdMember? Father => Members.FirstOrDefault(m => !m.IsChild && m.Sex == Sex.Male);
}

/// <summary>One period of a family's employer coverage: the payer, the employer that sponsors it, and who subscribes.</summary>
public sealed record PlanPeriod(Payer Payer, string Plan, string Group, string Sponsor, string SponsorTin, string MemberBase, DateOnly Start, DateOnly? End, bool HighDeductible,
    string StartReason, string? EndReason);

/// <summary>A household's employer coverage over time (a change of carrier, a lapse), with its subscriber.</summary>
public sealed record FamilyPlan(int Subscriber, IReadOnlyList<PlanPeriod> Periods);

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

    /// <summary>The pharmacy benefit's BIN and processor control number on NCPDP claims (made up: 9999xx).</summary>
    public string RxBin { get; init; } = "";
    public string RxPcn { get; init; } = "";

    /// <summary>A Medicare Part D plan: it pays for prescriptions only.</summary>
    public bool PharmacyOnly => Kind == PayerKind.PartD;

    /// <summary>The X12 claim filing indicator (SBR09, CLP06) on a professional claim: MB, MC or CI.</summary>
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
    /// <summary>A high-deductible plan.</summary>
    public bool HighDeductible { get; init; }
    /// <summary>How the patient is related to the subscriber: self, spouse or child.</summary>
    public string Relationship { get; init; } = "self";
    /// <summary>The subscriber (the employee) when it isn't the patient.</summary>
    public HouseholdMember? Subscriber { get; init; }
    /// <summary>The subscriber's member ID (the patient's own when they are the subscriber).</summary>
    public string SubscriberId { get => _subscriberId ?? MemberId; init => _subscriberId = value; }
    private readonly string? _subscriberId;
    /// <summary>The employer (or state program) that sponsors the plan, and its tax ID, for 834 enrollment.</summary>
    public string? Sponsor { get; init; }
    public string? SponsorTin { get; init; }
    /// <summary>Why the coverage started and ended, as an 834's maintenance reason (INS04): 28 initial enrollment, 02 birth, 41 re-enrollment; 07 end of benefits, 03 death.</summary>
    public string StartReason { get; init; } = "28";
    public string? EndReason { get; set; }

    public bool PharmacyOnly => Payer.PharmacyOnly;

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
    /// <summary>What the practitioner billed (CPT/HCPCS), in order: the professional claim.</summary>
    public List<ClaimLine> Lines { get; } = [];
    /// <summary>What the hospital billed (revenue codes, with HCPCS for outpatient services): the institutional claim.</summary>
    public List<ClaimLine> FacilityLines { get; } = [];
    /// <summary>A hospital stay's MS-DRG, and the ICD-10-PCS codes of what was done.</summary>
    public Code? Drg { get; set; }
    public List<Code> Pcs { get; } = [];
    /// <summary>UB-04 admission type (1 emergency, 3 elective, 4 newborn), point of origin (1 non-health-care, 5 born here) and discharge status (01 home, 03 nursing facility, 06 home health, 20 expired).</summary>
    public string AdmitType { get; set; } = "1";
    public string AdmitSource { get; set; } = "1";
    public string DischargeStatus { get; set; } = "01";
    /// <summary>The place of service when it isn't the kind's usual one (22 hospital outpatient).</summary>
    public string? Pos { get; init; }

    public bool IsInpatient => Kind == EncounterKind.Inpatient;

    /// <summary>The X12 and CMS place of service: 11 office, 20 urgent care, 23 emergency room, 21 inpatient, 22 hospital outpatient.</summary>
    public string PlaceOfService => Pos ?? Kind switch { EncounterKind.Urgent => "20", EncounterKind.Emergency => "23", EncounterKind.Inpatient => "21", _ => "11" };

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
    /// <summary>The FHIR category when it isn't problem-list-item or encounter-diagnosis: health-concern for a social need.</summary>
    public string? Category { get; init; }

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
    /// <summary>The CPT/HCPCS code; on a hospital line with none (room and board), the revenue code.</summary>
    public required Code Service { get; init; }
    /// <summary>The UB-04 revenue code, on a hospital's line.</summary>
    public string? Revenue { get; init; }

    /// <summary>The line's CPT/HCPCS code, if it has one.</summary>
    public Code? Hcpcs => Service.System is Code.Cpt or Code.Hcpcs ? Service : null;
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
    /// <summary>A hospital's claim (837I, UB-04) rather than a practitioner's (837P).</summary>
    public bool Institutional { get; init; }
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

    /// <summary>A stay paid by its DRG: the adjustments, allowed and paid amounts are the claim's, not its lines'.</summary>
    public List<Adjustment> ClaimAdjustments { get; } = [];
    public decimal ClaimAllowed { get; set; }
    public decimal ClaimPaid { get; set; }

    public IReadOnlyList<ClaimLine> Lines => Institutional ? Encounter.FacilityLines : Encounter.Lines;
    /// <summary>The UB-04 type of bill: 0111 inpatient, 0131 hospital outpatient.</summary>
    public string BillType => Encounter.IsInpatient ? "0111" : "0131";
    public decimal Charge => Lines.Sum(l => l.Charge);
    public decimal Allowed => Lines.Sum(l => l.Allowed) + ClaimAllowed;
    public decimal PaidAmount => Lines.Sum(l => l.Paid) + ClaimPaid;
    public IEnumerable<Adjustment> AllAdjustments => ClaimAdjustments.Concat(Lines.SelectMany(l => l.Adjustments));
    public decimal PatientResponsibility => AllAdjustments.Where(a => a.Group == "PR").Sum(a => a.Amount);
}

/// <summary>
/// A prior authorization (X12 278): a payer's review of an admission (AR) or a service (HS) before or as it happens,
/// and what it decided (A1 certified, A3 not certified).
/// </summary>
public sealed class Authorization
{
    public required string Id { get; init; }
    public required string Number { get; init; }
    public required Encounter Encounter { get; init; }
    public required Coverage Coverage { get; init; }
    public required DateTime Requested { get; init; }
    /// <summary>AR an admission review; HS a health services review.</summary>
    public required string Category { get; init; }
    /// <summary>The service asked about (CPT), for a services review.</summary>
    public Code? Service { get; init; }
    public required Code Diagnosis { get; init; }
    /// <summary>The X12 HCR01 action: A1 certified in total, A3 not certified.</summary>
    public required string Decision { get; init; }
    /// <summary>UM06: 03 emergency, E elective.</summary>
    public required string Level { get; init; }
}

/// <summary>A prescription filled at a pharmacy, and its claim (NCPDP D.0): paid, rejected, or paid in cash with no coverage.</summary>
public sealed class Fill
{
    public required string Id { get; init; }
    public required Medication Medication { get; init; }
    public required DateOnly When { get; init; }
    public required string RxNumber { get; init; }
    /// <summary>0 for the first fill of the prescription, then 1, 2, …</summary>
    public required int FillNumber { get; init; }
    public required int RefillsAuthorized { get; init; }
    public required decimal Quantity { get; init; }
    public required int DaysSupply { get; init; }
    public required string Ndc { get; init; }
    public required Organization Pharmacy { get; init; }
    public required Practitioner Prescriber { get; init; }
    /// <summary>Who it was billed to, or null for cash.</summary>
    public Coverage? Coverage { get; init; }
    public required string Claim { get; init; }
    public required decimal IngredientCost { get; init; }
    public required decimal DispensingFee { get; init; }
    public required decimal UsualCharge { get; init; }
    public decimal PatientPay { get; set; }
    public decimal PlanPaid { get; set; }
    /// <summary>paid, rejected or cash.</summary>
    public required string Status { get; init; }
    /// <summary>The NCPDP reject code (75 prior authorization required, 79 refill too soon).</summary>
    public string? RejectCode { get; init; }
    public string? AuthNumber { get; init; }

    public decimal GrossDue => IngredientCost + DispensingFee;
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
    public List<Authorization> Authorizations { get; } = [];
    public List<Fill> Fills { get; } = [];
    /// <summary>Notes rewritten by an agent (by visit number), in place of the generator's own words.</summary>
    public Dictionary<string, string> NoteTexts { get; } = [];

    /// <summary>The chronic conditions still active on the generator's "today".</summary>
    public IEnumerable<Condition> ActiveProblems(DateTime asOf) => Conditions.Where(c => c.Chronic && c.ActiveOn(asOf));

    /// <summary>The medical coverage on a day (not a drug-only Part D plan).</summary>
    public Coverage? CoverageOn(DateOnly day) => Coverages.LastOrDefault(c => !c.PharmacyOnly && c.Covers(day));

    /// <summary>Who pays for prescriptions on a day: a Part D plan for someone on Medicare, else their medical plan (Medicare itself doesn't).</summary>
    public Coverage? RxCoverageOn(DateOnly day) =>
        Coverages.LastOrDefault(c => c.PharmacyOnly && c.Covers(day)) ?? (CoverageOn(day) is { } c && c.Payer.Kind != PayerKind.Medicare ? c : null);

    public IEnumerable<Practitioner> Practitioners => Encounters.Select(e => e.Practitioner).Append(Pcp).Concat(Fills.Select(f => f.Prescriber)).Distinct();

    public IEnumerable<Organization> Organizations => Encounters.Select(e => e.Organization).Append(Clinic).Concat(Fills.Select(f => f.Pharmacy)).Distinct();

    public IEnumerable<Payer> Payers => Coverages.Select(c => c.Payer).Distinct();
}
