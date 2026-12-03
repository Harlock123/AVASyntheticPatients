using System.Globalization;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>
/// Flat tables, a row per thing, for spreadsheets and databases: patients, coverages, encounters, conditions,
/// observations, medications, immunizations, allergies, procedures, claims and claim lines. Every row carries the
/// patient's id (and the encounter's), so the tables join.
/// </summary>
public sealed class CsvWriter(Population population)
{
    private readonly DateTime _asOf = population.AsOf;

    public IReadOnlyList<ExportTable> Tables(IEnumerable<PatientRecord>? patients = null)
    {
        var ps = (patients ?? population.Patients).ToList();
        string T(DateTime d) => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string D(DateOnly? d) => d is { } x ? x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        string M(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);
        string V(decimal? d) => d?.ToString(CultureInfo.InvariantCulture) ?? "";
        ExportTable Table(string name, string[] columns, IEnumerable<IReadOnlyList<string>> rows) => new(name, columns, rows.ToList());

        return
        [
            Table("patients", ["Id", "MRN", "BirthDate", "Gender", "First", "Middle", "Last", "SSN", "Race", "Ethnicity", "Address", "City", "State", "Zip", "Phone", "Email", "MaritalStatus", "Language", "PcpNpi", "Clinic", "SmokingStatus", "Payer"],
                ps.Select(p => (IReadOnlyList<string>)[p.Person.Id, p.Person.Mrn, D(p.Person.BirthDate), p.Person.Sex == Sex.Female ? "F" : "M", p.Person.Given, p.Person.Middle, p.Person.Family,
                    p.Person.Ssn, p.Person.Race.Display, p.Person.Ethnicity.Display, p.Person.Address.Line, p.Person.Address.City, p.Person.Address.State, p.Person.Address.Zip,
                    p.Person.Phone, p.Person.Email, p.Person.MaritalStatus, p.Person.Language, p.Pcp.Npi, p.Clinic.Name, p.SmokingStatus.Display,
                    p.CoverageOn(population.Settings.AsOf)?.Payer.Name ?? "Uninsured"])),
            Table("coverages", ["Id", "Patient", "Payer", "PayerId", "Kind", "MemberId", "Plan", "Group", "Start", "End", "Copay", "Deductible", "Coinsurance"],
                ps.SelectMany(p => p.Coverages.Select(c => (IReadOnlyList<string>)[c.Id, p.Person.Id, c.Payer.Name, c.Payer.PayerId, c.Payer.Kind.ToString(), c.MemberId, c.Plan, c.Group ?? "",
                    D(c.Start), D(c.End), M(c.Copay), M(c.Deductible), c.Coinsurance.ToString(CultureInfo.InvariantCulture)]))),
            Table("encounters", ["Id", "Patient", "VisitNumber", "Start", "Stop", "Class", "Kind", "TypeCode", "Type", "ReasonCode", "Reason", "Diagnoses", "PractitionerNpi", "Practitioner", "OrganizationNpi", "Organization", "Payer"],
                ps.SelectMany(p => p.Encounters.Select(e => (IReadOnlyList<string>)[e.Id, p.Person.Id, e.VisitNumber, T(e.Start), T(e.End), e.Class, e.Kind.ToString(), e.Type.Value, e.Type.Display,
                    e.Reason?.Value ?? "", e.Reason?.Display ?? "", string.Join(";", e.Diagnoses.Select(d => d.Value)), e.Practitioner.Npi, e.Practitioner.Name, e.Organization.Npi, e.Organization.Name,
                    e.Coverage?.Payer.Name ?? "Self-pay"]))),
            Table("conditions", ["Id", "Patient", "Encounter", "Onset", "Resolved", "SnomedCode", "Description", "Icd10Code", "Icd10Description", "Chronic"],
                ps.SelectMany(p => p.Conditions.Select(c => (IReadOnlyList<string>)[c.Id, p.Person.Id, c.Encounter?.Id ?? "", T(c.Onset), c.Resolved is { } r && r <= _asOf ? T(r) : "",
                    c.Snomed.Value, c.Snomed.Display, c.Icd10.Value, c.Icd10.Display, c.Chronic ? "yes" : "no"]))),
            Table("observations", ["Id", "Patient", "Encounter", "Date", "Category", "LoincCode", "Description", "Value", "Units", "Low", "High", "Flag"],
                ps.SelectMany(p => p.Observations.SelectMany(o => o.Components.Count > 0
                    ? o.Components.Select(c => (IReadOnlyList<string>)[o.Id, p.Person.Id, o.Encounter.Id, T(o.When), o.Category, c.Code.Value, c.Code.Display, V(c.Value), c.Unit, "", "", ""])
                    : [(IReadOnlyList<string>)[o.Id, p.Person.Id, o.Encounter.Id, T(o.When), o.Category, o.Code.Value, o.Code.Display, o.Answer?.Display ?? V(o.Value), o.Unit, V(o.Low), V(o.High), o.Interpretation ?? ""]]))),
            Table("medications", ["Id", "Patient", "Encounter", "Start", "Stop", "RxNormCode", "Description", "Dosage", "Status", "ReasonCode", "Reason"],
                ps.SelectMany(p => p.Medications.Select(m => (IReadOnlyList<string>)[m.Id, p.Person.Id, m.Encounter?.Id ?? "", T(m.Start), m.Stopped is { } s && s <= _asOf ? T(s) : "",
                    m.Drug.Value, m.Drug.Display, m.Dosage, m.StatusOn(_asOf), m.Reason?.Snomed.Value ?? "", m.Reason?.Snomed.Display ?? ""]))),
            Table("immunizations", ["Id", "Patient", "Encounter", "Date", "CvxCode", "Description", "Lot"],
                ps.SelectMany(p => p.Immunizations.Select(i => (IReadOnlyList<string>)[i.Id, p.Person.Id, i.Encounter.Id, T(i.When), i.Vaccine.Value, i.Vaccine.Display, i.Lot]))),
            Table("allergies", ["Id", "Patient", "Recorded", "Code", "Description", "Category", "Reaction", "Criticality"],
                ps.SelectMany(p => p.Allergies.Select(a => (IReadOnlyList<string>)[a.Id, p.Person.Id, T(a.Recorded), a.Substance.Value, a.Substance.Display, a.Category, a.Reaction.Display, a.Criticality]))),
            Table("procedures", ["Id", "Patient", "Encounter", "Date", "SnomedCode", "Description", "Reason"],
                ps.SelectMany(p => p.Procedures.Select(x => (IReadOnlyList<string>)[x.Id, p.Person.Id, x.Encounter.Id, T(x.When), x.Code.Value, x.Code.Display, x.Reason?.Snomed.Display ?? ""]))),
            Table("claims", ["Id", "Number", "Patient", "Encounter", "Payer", "MemberId", "Submitted", "Status", "Charge", "Allowed", "Paid", "PatientResponsibility", "DenialReason", "PayerClaimNumber", "Check", "PaidDate"],
                ps.SelectMany(p => p.Claims.Select(c => (IReadOnlyList<string>)[c.Id, c.Number, p.Person.Id, c.Encounter.Id, c.Coverage.Payer.Name, c.Coverage.MemberId, D(c.Submitted), c.Status.ToString(),
                    M(c.Charge), M(c.Lines.Sum(l => l.Allowed)), M(c.PaidAmount), M(c.PatientResponsibility), c.DenialReason ?? "", c.PayerClaimNumber ?? "",
                    c.Status == ClaimStatus.Pending ? "" : c.Check ?? "", c.Status == ClaimStatus.Pending ? "" : D(c.Paid)]))),
            Table("claim_lines", ["Claim", "Line", "Code", "Description", "Units", "Charge", "Allowed", "Paid", "Adjustments", "Diagnoses"],
                ps.SelectMany(p => p.Claims.SelectMany(c => c.Lines.Select((l, i) => (IReadOnlyList<string>)[c.Number, (i + 1).ToString(CultureInfo.InvariantCulture), l.Service.Value, l.Service.Display,
                    l.Units.ToString(CultureInfo.InvariantCulture), M(l.Charge), M(l.Allowed), M(l.Paid), string.Join(";", l.Adjustments.Select(a => $"{a.Group}-{a.Reason} {M(a.Amount)}")),
                    string.Join(";", l.Pointers.Select(x => c.Encounter.Diagnoses[x - 1].Value))])))),
        ];
    }
}
