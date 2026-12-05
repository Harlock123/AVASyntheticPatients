using System.Globalization;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>
/// Flat tables, a row per thing, for spreadsheets and databases: households, patients, coverages, encounters,
/// conditions, observations, medications, immunizations, allergies, procedures, claims, claim lines, prior
/// authorizations, pharmacy claims and notes. Every row carries the patient's id (and the encounter's), so the
/// tables join.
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

        var households = ps.Select(p => p.Person.Household).Distinct().ToList();
        string Yes(bool b) => b ? "yes" : "no";
        return
        [
            Table("households", ["Id", "Kind", "Members", "Patients", "Address", "City", "State", "Zip", "Phone", "Income", "Insurance", "FoodInsecure", "HousingUnstable", "NoTransport"],
                households.Select(h => (IReadOnlyList<string>)[h.Id, h.Kind, h.Members.Count.ToString(CultureInfo.InvariantCulture),
                    string.Join(";", h.Members.Where(m => m.Number is { } n && n <= population.Patients.Count).Select(m => m.Number!.Value.ToString(CultureInfo.InvariantCulture))),
                    h.Address.Line, h.Address.City, h.Address.State, h.Address.Zip, h.Phone, h.Income.ToString(),
                    h.Plan != null ? "employer" : h.Medicaid ? "Medicaid" : "none or Medicare", Yes(h.FoodInsecure), Yes(h.HousingUnstable), Yes(h.NoTransport)])),
            Table("patients", ["Id", "MRN", "BirthDate", "Deceased", "Gender", "First", "Middle", "Last", "SSN", "Race", "Ethnicity", "Address", "City", "State", "Zip", "Phone", "Email", "MaritalStatus", "Language", "Household", "Role", "PcpNpi", "Clinic", "SmokingStatus", "Payer"],
                ps.Select(p => (IReadOnlyList<string>)[p.Person.Id, p.Person.Mrn, D(p.Person.BirthDate), p.Person.Deceased is { } died ? T(died) : "", p.Person.Sex == Sex.Female ? "F" : "M", p.Person.Given, p.Person.Middle, p.Person.Family,
                    p.Person.Ssn, p.Person.Race.Display, p.Person.Ethnicity.Display, p.Person.Address.Line, p.Person.Address.City, p.Person.Address.State, p.Person.Address.Zip,
                    p.Person.Phone, p.Person.Email, p.Person.MaritalStatus, p.Person.Language, p.Person.Household.Id, p.Person.Member.Role, p.Pcp.Npi, p.Clinic.Name, p.SmokingStatus.Display,
                    p.Person.Deceased != null ? "Deceased" : p.CoverageOn(population.Settings.AsOf)?.Payer.Name ?? "Uninsured"])),
            Table("coverages", ["Id", "Patient", "Payer", "PayerId", "Kind", "MemberId", "SubscriberId", "Relationship", "Plan", "Group", "Sponsor", "Start", "End", "StartReason", "EndReason", "Copay", "Deductible", "Coinsurance"],
                ps.SelectMany(p => p.Coverages.Select(c => (IReadOnlyList<string>)[c.Id, p.Person.Id, c.Payer.Name, c.Payer.PayerId, c.Payer.Kind.ToString(), c.MemberId, c.SubscriberId, c.Relationship, c.Plan, c.Group ?? "",
                    c.Sponsor ?? "", D(c.Start), D(c.End), c.StartReason, c.End != null ? c.EndReason ?? "" : "", M(c.Copay), M(c.Deductible), c.Coinsurance.ToString(CultureInfo.InvariantCulture)]))),
            Table("encounters", ["Id", "Patient", "VisitNumber", "Start", "Stop", "Class", "Kind", "TypeCode", "Type", "ReasonCode", "Reason", "Diagnoses", "PractitionerNpi", "Practitioner", "OrganizationNpi", "Organization", "Payer", "Drg", "Procedures", "DischargeStatus"],
                ps.SelectMany(p => p.Encounters.Select(e => (IReadOnlyList<string>)[e.Id, p.Person.Id, e.VisitNumber, T(e.Start), T(e.End), e.Class, e.Kind.ToString(), e.Type.Value, e.Type.Display,
                    e.Reason?.Value ?? "", e.Reason?.Display ?? "", string.Join(";", e.Diagnoses.Select(d => d.Value)), e.Practitioner.Npi, e.Practitioner.Name, e.Organization.Npi, e.Organization.Name,
                    e.Coverage?.Payer.Name ?? "Self-pay", e.Drg?.Value ?? "", string.Join(";", e.Pcs.Select(x => x.Value)), e.IsInpatient ? e.DischargeStatus : ""]))),
            Table("conditions", ["Id", "Patient", "Encounter", "Onset", "Resolved", "SnomedCode", "Description", "Icd10Code", "Icd10Description", "Chronic", "Category"],
                ps.SelectMany(p => p.Conditions.Select(c => (IReadOnlyList<string>)[c.Id, p.Person.Id, c.Encounter?.Id ?? "", T(c.Onset), c.Resolved is { } r && r <= _asOf ? T(r) : "",
                    c.Snomed.Value, c.Snomed.Display, c.Icd10.Value, c.Icd10.Display, c.Chronic ? "yes" : "no", c.Category ?? (c.Chronic ? "problem-list-item" : "encounter-diagnosis")]))),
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
            Table("claims", ["Id", "Number", "Type", "BillType", "Drg", "Patient", "Encounter", "Payer", "MemberId", "Submitted", "Status", "Charge", "Allowed", "Paid", "PatientResponsibility", "ClaimAdjustments", "DenialReason", "PayerClaimNumber", "Check", "PaidDate"],
                ps.SelectMany(p => p.Claims.Select(c => (IReadOnlyList<string>)[c.Id, c.Number, c.Institutional ? "institutional" : "professional", c.Institutional ? c.BillType : "",
                    c.Institutional && c.Encounter.IsInpatient ? c.Encounter.Drg?.Value ?? "" : "", p.Person.Id, c.Encounter.Id, c.Coverage.Payer.Name, c.Coverage.MemberId, D(c.Submitted), c.Status.ToString(),
                    M(c.Charge), M(c.Allowed), M(c.PaidAmount), M(c.PatientResponsibility), string.Join(";", c.ClaimAdjustments.Select(a => $"{a.Group}-{a.Reason} {M(a.Amount)}")),
                    c.DenialReason ?? "", c.PayerClaimNumber ?? "", c.Status == ClaimStatus.Pending ? "" : c.Check ?? "", c.Status == ClaimStatus.Pending ? "" : D(c.Paid)]))),
            Table("claim_lines", ["Claim", "Line", "Revenue", "Code", "Description", "Units", "Charge", "Allowed", "Paid", "Adjustments", "Diagnoses"],
                ps.SelectMany(p => p.Claims.SelectMany(c => c.Lines.Select((l, i) => (IReadOnlyList<string>)[c.Number, (i + 1).ToString(CultureInfo.InvariantCulture), l.Revenue ?? "",
                    l.Hcpcs?.Value ?? "", l.Service.Display, l.Units.ToString(CultureInfo.InvariantCulture), M(l.Charge), M(l.Allowed), M(l.Paid),
                    string.Join(";", l.Adjustments.Select(a => $"{a.Group}-{a.Reason} {M(a.Amount)}")), string.Join(";", l.Pointers.Select(x => c.Encounter.Diagnoses[x - 1].Value))])))),
            Table("prior_authorizations", ["Id", "Number", "Patient", "Encounter", "Payer", "MemberId", "Requested", "Category", "Level", "Service", "Diagnosis", "Decision"],
                ps.SelectMany(p => p.Authorizations.Select(a => (IReadOnlyList<string>)[a.Id, a.Number, p.Person.Id, a.Encounter.Id, a.Coverage.Payer.Name, a.Coverage.MemberId, T(a.Requested),
                    a.Category, a.Level, a.Service?.Value ?? "", a.Diagnosis.Value, a.Decision]))),
            Table("pharmacy_claims", ["Id", "Claim", "Patient", "Medication", "Date", "RxNumber", "FillNumber", "Ndc", "RxNormCode", "Drug", "Quantity", "DaysSupply", "Pharmacy", "PrescriberNpi",
                "Payer", "Bin", "Pcn", "CardholderId", "Status", "RejectCode", "IngredientCost", "DispensingFee", "PatientPay", "PlanPaid"],
                ps.SelectMany(p => p.Fills.Select(f => (IReadOnlyList<string>)[f.Id, f.Claim, p.Person.Id, f.Medication.Id, D(f.When), f.RxNumber, f.FillNumber.ToString(CultureInfo.InvariantCulture),
                    f.Ndc, f.Medication.Drug.Value, f.Medication.Drug.Display, f.Quantity.ToString(CultureInfo.InvariantCulture), f.DaysSupply.ToString(CultureInfo.InvariantCulture), f.Pharmacy.Name,
                    f.Prescriber.Npi, f.Coverage?.Payer.Name ?? "Cash", f.Coverage?.Payer.RxBin ?? "", f.Coverage?.Payer.RxPcn ?? "", f.Coverage?.SubscriberId ?? "", f.Status, f.RejectCode ?? "",
                    M(f.IngredientCost), M(f.DispensingFee), M(f.PatientPay), M(f.PlanPaid)]))),
            Table("notes", ["Id", "Patient", "Encounter", "Date", "LoincCode", "Type", "Author", "Rewritten", "Text"],
                ps.SelectMany(p => Notes.For(p, _asOf).Select(n => (IReadOnlyList<string>)[n.Id, p.Person.Id, n.Encounter.Id, T(n.When), n.Type.Value, n.Title, n.Author.Name, Yes(n.Rewritten), n.Text]))),
        ];
    }
}
