using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>How references are written: to urn:uuid fullUrls inside a Bundle, or Type/id in bulk NDJSON.</summary>
public enum RefStyle { Uuid, Relative }

/// <summary>
/// FHIR R4 from a population: each patient as a Bundle (a collection, or a transaction that PUTs every resource), or
/// everyone as bulk-data NDJSON, one file per resource type, as a $export gives it. Every resource the patient's
/// resources refer to (practitioners, organizations, payers) is in their Bundle, so each stands alone.
/// </summary>
public sealed class FhirWriter(Population population)
{
    private readonly Clock _clock = new(population.Settings.State);
    private readonly DateTime _asOf = population.AsOf;

    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string Base = "http://hl7.org/fhir/";
    private const string Terminology = "http://terminology.hl7.org/CodeSystem/";
    public const string MrnSystem = "http://synthetic.example.org/fhir/mrn";
    public const string NpiSystem = "http://hl7.org/fhir/sid/us-npi";
    public const string CarcSystem = "https://x12.org/codes/claim-adjustment-reason-codes";

    // ───────────────────────────── a patient ─────────────────────────────

    /// <summary>A patient's Bundle: "collection" (the default) or "transaction".</summary>
    public JsonObject Bundle(PatientRecord p, string type = "collection")
    {
        var entries = new JsonArray();
        foreach (var (resource, kind, id) in Resources(p, RefStyle.Uuid))
        {
            var entry = new JsonObject { ["fullUrl"] = "urn:uuid:" + id, ["resource"] = resource };
            if (type == "transaction") entry["request"] = new JsonObject { ["method"] = "PUT", ["url"] = $"{kind}/{id}" };
            entries.Add(entry);
        }
        return new JsonObject
        {
            ["resourceType"] = "Bundle",
            ["id"] = p.Person.Id,
            ["meta"] = new JsonObject { ["lastUpdated"] = _clock.Fhir(_asOf) },
            ["type"] = type,
            ["timestamp"] = _clock.Fhir(_asOf),
            ["entry"] = entries,
        };
    }

    /// <summary>A patient's resources, the shared ones they refer to first, then theirs in order of time.</summary>
    public IEnumerable<(JsonObject Resource, string Type, string Id)> Resources(PatientRecord p, RefStyle style)
    {
        var refs = new Refs(style);
        foreach (var o in p.Organizations) yield return (Organization(o, provider: true), "Organization", o.Id);
        foreach (var payer in p.Payers) yield return (Payer(payer), "Organization", payer.Id);
        foreach (var pr in p.Practitioners) yield return (Practitioner(pr), "Practitioner", pr.Id);
        foreach (var r in PatientOwn(p, refs)) yield return r;
    }

    /// <summary>The patient's own resources (not the shared practitioners, organizations and payers).</summary>
    public IEnumerable<(JsonObject Resource, string Type, string Id)> PatientOwn(PatientRecord p, RefStyle style) => PatientOwn(p, new Refs(style));

    private IEnumerable<(JsonObject Resource, string Type, string Id)> PatientOwn(PatientRecord p, Refs refs)
    {
        yield return (Patient(p, refs), "Patient", p.Person.Id);
        foreach (var c in p.Coverages) yield return (Coverage(p, c, refs), "Coverage", c.Id);
        foreach (var a in p.Allergies) yield return (Allergy(p, a, refs), "AllergyIntolerance", a.Id);
        foreach (var c in p.Conditions.Where(c => c.Encounter == null)) yield return (Condition(p, c, refs), "Condition", c.Id);
        foreach (var m in p.Medications.Where(m => m.Encounter == null)) yield return (MedicationRequest(p, m, refs), "MedicationRequest", m.Id);
        foreach (var e in p.Encounters)
        {
            yield return (Encounter(p, e, refs), "Encounter", e.Id);
            foreach (var c in p.Conditions.Where(c => c.Encounter == e)) yield return (Condition(p, c, refs), "Condition", c.Id);
            foreach (var o in p.Observations.Where(o => o.Encounter == e)) yield return (Observation(p, o, refs), "Observation", o.Id);
            foreach (var r in p.Reports.Where(r => r.Encounter == e)) yield return (Report(p, r, refs), "DiagnosticReport", r.Id);
            foreach (var x in p.Procedures.Where(x => x.Encounter == e)) yield return (Procedure(p, x, refs), "Procedure", x.Id);
            foreach (var m in p.Medications.Where(m => m.Encounter == e)) yield return (MedicationRequest(p, m, refs), "MedicationRequest", m.Id);
            foreach (var i in p.Immunizations.Where(i => i.Encounter == e)) yield return (Immunization(p, i, refs), "Immunization", i.Id);
            foreach (var c in p.Claims.Where(c => c.Encounter == e))
            {
                yield return (Claim(p, c, refs), "Claim", c.Id);
                if (c.Status != ClaimStatus.Pending) yield return (Eob(p, c, refs), "ExplanationOfBenefit", Eob(c));
            }
        }
    }

    /// <summary>The ExplanationOfBenefit's id: the claim's, turned (it's a resource of its own).</summary>
    public static string Eob(Claim c) => c.Id[..^12] + new string(c.Id[^12..].Reverse().ToArray());

    private sealed class Refs(RefStyle style)
    {
        public JsonObject To(string type, string id, string? display = null)
        {
            var o = new JsonObject { ["reference"] = style == RefStyle.Uuid ? "urn:uuid:" + id : $"{type}/{id}" };
            if (display != null) o["display"] = display;
            return o;
        }
    }

    // ───────────────────────────── shared resources ─────────────────────────────

    public JsonObject Organization(Organization o, bool provider) => new()
    {
        ["resourceType"] = "Organization",
        ["id"] = o.Id,
        ["identifier"] = new JsonArray(new JsonObject { ["system"] = NpiSystem, ["value"] = o.Npi }, new JsonObject { ["system"] = "urn:oid:2.16.840.1.113883.4.4", ["value"] = o.Tin }),
        ["active"] = true,
        ["type"] = new JsonArray(Concept(Terminology + "organization-type", provider ? "prov" : "pay", provider ? "Healthcare Provider" : "Payer")),
        ["name"] = o.Name,
        ["telecom"] = new JsonArray(new JsonObject { ["system"] = "phone", ["value"] = o.Phone, ["use"] = "work" }),
        ["address"] = new JsonArray(Address(o.Address, "work")),
    };

    public JsonObject Payer(Payer p) => new()
    {
        ["resourceType"] = "Organization",
        ["id"] = p.Id,
        ["identifier"] = new JsonArray(new JsonObject { ["system"] = "http://synthetic.example.org/fhir/payer-id", ["value"] = p.PayerId }),
        ["active"] = true,
        ["type"] = new JsonArray(Concept(Terminology + "organization-type", "pay", "Payer")),
        ["name"] = p.Name,
        ["address"] = new JsonArray(Address(p.Address, "work")),
    };

    public JsonObject Practitioner(Practitioner p) => new()
    {
        ["resourceType"] = "Practitioner",
        ["id"] = p.Id,
        ["identifier"] = new JsonArray(new JsonObject { ["system"] = NpiSystem, ["value"] = p.Npi }),
        ["active"] = true,
        ["name"] = new JsonArray(new JsonObject { ["family"] = p.Family, ["given"] = new JsonArray(p.Given), ["prefix"] = new JsonArray("Dr.") }),
        ["qualification"] = new JsonArray(new JsonObject { ["code"] = new JsonObject { ["coding"] = new JsonArray(Coding("http://nucc.org/provider-taxonomy", p.Taxonomy, p.Specialty)), ["text"] = p.Specialty } }),
    };

    // ───────────────────────────── the patient's ─────────────────────────────

    private JsonObject Patient(PatientRecord rec, Refs refs)
    {
        var p = rec.Person;
        return new JsonObject
        {
            ["resourceType"] = "Patient",
            ["id"] = p.Id,
            ["extension"] = new JsonArray(
                UsCore("us-core-race", p.Race),
                UsCore("us-core-ethnicity", p.Ethnicity),
                new JsonObject { ["url"] = "http://hl7.org/fhir/us/core/StructureDefinition/us-core-birthsex", ["valueCode"] = p.Sex == Sex.Female ? "F" : "M" }),
            ["identifier"] = new JsonArray(
                new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "MR", "Medical record number"), ["system"] = MrnSystem, ["value"] = p.Mrn },
                new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "SS", "Social Security number"), ["system"] = "http://hl7.org/fhir/sid/us-ssn", ["value"] = p.Ssn }),
            ["active"] = true,
            ["name"] = new JsonArray(new JsonObject { ["use"] = "official", ["family"] = p.Family, ["given"] = new JsonArray(p.Given, p.Middle) }),
            ["telecom"] = new JsonArray(
                new JsonObject { ["system"] = "phone", ["value"] = p.Phone, ["use"] = "home" },
                new JsonObject { ["system"] = "email", ["value"] = p.Email }),
            ["gender"] = p.Sex == Sex.Female ? "female" : "male",
            ["birthDate"] = Clock.Date(p.BirthDate),
            ["address"] = new JsonArray(Address(p.Address, "home")),
            ["maritalStatus"] = Concept(Terminology + "v3-MaritalStatus", p.MaritalStatus, p.MaritalStatus switch { "M" => "Married", "S" => "Never Married", "D" => "Divorced", "W" => "Widowed", _ => "unknown" }),
            ["communication"] = new JsonArray(new JsonObject
            {
                ["language"] = Concept("urn:ietf:bcp:47", p.Language == "es" ? "es" : "en-US", p.Language == "es" ? "Spanish" : "English (United States)"),
                ["preferred"] = true,
            }),
            ["generalPractitioner"] = new JsonArray(refs.To("Practitioner", rec.Pcp.Id, "Dr. " + rec.Pcp.Name)),
            ["managingOrganization"] = refs.To("Organization", rec.Clinic.Id, rec.Clinic.Name),
        };
    }

    private static JsonObject UsCore(string name, Code c) => new()
    {
        ["url"] = "http://hl7.org/fhir/us/core/StructureDefinition/" + name,
        ["extension"] = new JsonArray(
            new JsonObject { ["url"] = "ombCategory", ["valueCoding"] = Coding(c.System, c.Value, c.Display) },
            new JsonObject { ["url"] = "text", ["valueString"] = c.Display }),
    };

    private JsonObject Coverage(PatientRecord p, Coverage c, Refs refs)
    {
        var period = new JsonObject { ["start"] = Clock.Date(c.Start) };
        if (c.End is { } end) period["end"] = Clock.Date(end);
        var classes = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "plan", "Plan"), ["value"] = c.Payer.PayerId + "-" + (c.Group ?? "IND"), ["name"] = c.Plan });
        if (c.Group != null) classes.Add(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "group", "Group"), ["value"] = c.Group });
        return new JsonObject
        {
            ["resourceType"] = "Coverage",
            ["id"] = c.Id,
            ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "MB", "Member Number"), ["value"] = c.MemberId }),
            ["status"] = c.End is { } e && e < DateOnly.FromDateTime(_asOf) ? "cancelled" : "active",
            ["subscriberId"] = c.MemberId,
            ["beneficiary"] = refs.To("Patient", p.Person.Id),
            ["relationship"] = Concept(Terminology + "subscriber-relationship", "self", "Self"),
            ["period"] = period,
            ["payor"] = new JsonArray(refs.To("Organization", c.Payer.Id, c.Payer.Name)),
            ["class"] = classes,
        };
    }

    private JsonObject Allergy(PatientRecord p, Allergy a, Refs refs) => new()
    {
        ["resourceType"] = "AllergyIntolerance",
        ["id"] = a.Id,
        ["clinicalStatus"] = Concept(Terminology + "allergyintolerance-clinical", "active", "Active"),
        ["verificationStatus"] = Concept(Terminology + "allergyintolerance-verification", "confirmed", "Confirmed"),
        ["type"] = "allergy",
        ["category"] = new JsonArray(a.Category),
        ["criticality"] = a.Criticality,
        ["code"] = Concept(a.Substance),
        ["patient"] = refs.To("Patient", p.Person.Id),
        ["recordedDate"] = _clock.Fhir(a.Recorded),
        ["reaction"] = new JsonArray(new JsonObject { ["manifestation"] = new JsonArray(Concept(a.Reaction)), ["severity"] = a.Criticality == "high" ? "severe" : "mild" }),
    };

    private JsonObject Encounter(PatientRecord p, Encounter e, Refs refs)
    {
        var o = new JsonObject
        {
            ["resourceType"] = "Encounter",
            ["id"] = e.Id,
            ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "VN", "Visit number"), ["system"] = "http://synthetic.example.org/fhir/visit", ["value"] = e.VisitNumber }),
            ["status"] = "finished",
            ["class"] = Coding("http://terminology.hl7.org/CodeSystem/v3-ActCode", e.Class, e.Class switch { "EMER" => "emergency", "IMP" => "inpatient encounter", _ => "ambulatory" }),
            ["type"] = new JsonArray(Concept(e.Type)),
            ["subject"] = refs.To("Patient", p.Person.Id, p.Person.Name),
            ["participant"] = new JsonArray(new JsonObject
            {
                ["type"] = new JsonArray(Concept("http://terminology.hl7.org/CodeSystem/v3-ParticipationType", "PPRF", "primary performer")),
                ["individual"] = refs.To("Practitioner", e.Practitioner.Id, "Dr. " + e.Practitioner.Name),
            }),
            ["period"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) },
            ["serviceProvider"] = refs.To("Organization", e.Organization.Id, e.Organization.Name),
        };
        if (e.Reason != null) o["reasonCode"] = new JsonArray(Concept(e.Reason));
        if (e.IsInpatient)
            o["hospitalization"] = new JsonObject { ["dischargeDisposition"] = Concept(Terminology + "discharge-disposition", "home", "Home") };
        return o;
    }

    private JsonObject Condition(PatientRecord p, Condition c, Refs refs)
    {
        var active = c.ActiveOn(_asOf);
        var o = new JsonObject
        {
            ["resourceType"] = "Condition",
            ["id"] = c.Id,
            ["clinicalStatus"] = Concept(Terminology + "condition-clinical", active ? "active" : "resolved", active ? "Active" : "Resolved"),
            ["verificationStatus"] = Concept(Terminology + "condition-ver-status", "confirmed", "Confirmed"),
            ["category"] = new JsonArray(c.Chronic
                ? Concept(Terminology + "condition-category", "problem-list-item", "Problem List Item")
                : Concept(Terminology + "condition-category", "encounter-diagnosis", "Encounter Diagnosis")),
            ["code"] = new JsonObject
            {
                ["coding"] = new JsonArray(Coding(c.Snomed), Coding(c.Icd10)),
                ["text"] = c.Snomed.Display,
            },
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["onsetDateTime"] = _clock.Fhir(c.Onset),
            ["recordedDate"] = _clock.Fhir(c.Encounter?.Start ?? c.Onset),
        };
        if (c.Encounter != null) o["encounter"] = refs.To("Encounter", c.Encounter.Id);
        if (c.Resolved is { } end && end <= _asOf) o["abatementDateTime"] = _clock.Fhir(end);
        return o;
    }

    private JsonObject Observation(PatientRecord p, Observation ob, Refs refs)
    {
        var o = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["id"] = ob.Id,
            ["status"] = "final",
            ["category"] = new JsonArray(Concept(Terminology + "observation-category", ob.Category, ob.Category switch
            {
                "vital-signs" => "Vital Signs", "laboratory" => "Laboratory", "social-history" => "Social History", _ => "Survey",
            })),
            ["code"] = Concept(ob.Code),
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["encounter"] = refs.To("Encounter", ob.Encounter.Id),
            ["effectiveDateTime"] = _clock.Fhir(ob.When),
            ["issued"] = _clock.Fhir(ob.Category == "laboratory" ? ob.When.AddHours(3) : ob.When),
        };
        if (ob.Value is { } v) o["valueQuantity"] = Quantity(v, ob.Unit, ob.Ucum);
        if (ob.Answer is { } a) o["valueCodeableConcept"] = Concept(a);
        if (ob.Interpretation is { } i)
            o["interpretation"] = new JsonArray(Concept(Terminology + "v3-ObservationInterpretation", i, i switch { "H" => "High", "L" => "Low", _ => "Normal" }));
        if (ob.Low != null || ob.High != null)
        {
            var range = new JsonObject();
            if (ob.Low is { } low) range["low"] = Quantity(low, ob.Unit, ob.Ucum);
            if (ob.High is { } high) range["high"] = Quantity(high, ob.Unit, ob.Ucum);
            o["referenceRange"] = new JsonArray(range);
        }
        if (ob.Components.Count > 0)
            o["component"] = new JsonArray(ob.Components.Select(c => (JsonNode)new JsonObject { ["code"] = Concept(c.Code), ["valueQuantity"] = Quantity(c.Value, c.Unit, c.Ucum) }).ToArray());
        return o;
    }

    private JsonObject Report(PatientRecord p, Report r, Refs refs) => new()
    {
        ["resourceType"] = "DiagnosticReport",
        ["id"] = r.Id,
        ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "FILL", "Filler Identifier"), ["system"] = "http://synthetic.example.org/fhir/lab-order", ["value"] = r.OrderNumber }),
        ["status"] = "final",
        ["category"] = new JsonArray(Concept(Terminology + "v2-0074", "LAB", "Laboratory")),
        ["code"] = Concept(r.Panel),
        ["subject"] = refs.To("Patient", p.Person.Id),
        ["encounter"] = refs.To("Encounter", r.Encounter.Id),
        ["effectiveDateTime"] = _clock.Fhir(r.When),
        ["issued"] = _clock.Fhir(r.When.AddHours(3)),
        ["performer"] = new JsonArray(refs.To("Organization", r.Encounter.Organization.Id, r.Encounter.Organization.Name)),
        ["result"] = new JsonArray(r.Results.Select(o => (JsonNode)refs.To("Observation", o.Id, o.Code.Display)).ToArray()),
    };

    private JsonObject Procedure(PatientRecord p, Procedure x, Refs refs)
    {
        var o = new JsonObject
        {
            ["resourceType"] = "Procedure",
            ["id"] = x.Id,
            ["status"] = "completed",
            ["code"] = Concept(x.Code),
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["encounter"] = refs.To("Encounter", x.Encounter.Id),
            ["performedDateTime"] = _clock.Fhir(x.When),
            ["performer"] = new JsonArray(new JsonObject { ["actor"] = refs.To("Practitioner", x.Encounter.Practitioner.Id, "Dr. " + x.Encounter.Practitioner.Name) }),
        };
        if (x.Reason != null) o["reasonReference"] = new JsonArray(refs.To("Condition", x.Reason.Id, x.Reason.Snomed.Display));
        return o;
    }

    private JsonObject MedicationRequest(PatientRecord p, Medication m, Refs refs)
    {
        var o = new JsonObject
        {
            ["resourceType"] = "MedicationRequest",
            ["id"] = m.Id,
            ["status"] = m.StatusOn(_asOf),
            ["intent"] = "order",
            ["medicationCodeableConcept"] = Concept(m.Drug),
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["authoredOn"] = _clock.Fhir(m.Start),
            ["requester"] = refs.To("Practitioner", (m.Encounter?.Practitioner ?? p.Pcp).Id),
            ["dosageInstruction"] = new JsonArray(new JsonObject { ["sequence"] = 1, ["text"] = m.Dosage }),
        };
        if (m.Encounter != null) o["encounter"] = refs.To("Encounter", m.Encounter.Id);
        if (m.Reason != null) o["reasonReference"] = new JsonArray(refs.To("Condition", m.Reason.Id, m.Reason.Snomed.Display));
        if (m.Stopped is { } end && end <= _asOf)
            o["dispenseRequest"] = new JsonObject { ["validityPeriod"] = new JsonObject { ["start"] = _clock.Fhir(m.Start), ["end"] = _clock.Fhir(end) } };
        return o;
    }

    private JsonObject Immunization(PatientRecord p, Immunization i, Refs refs) => new()
    {
        ["resourceType"] = "Immunization",
        ["id"] = i.Id,
        ["status"] = "completed",
        ["vaccineCode"] = Concept(i.Vaccine),
        ["patient"] = refs.To("Patient", p.Person.Id),
        ["encounter"] = refs.To("Encounter", i.Encounter.Id),
        ["occurrenceDateTime"] = _clock.Fhir(i.When),
        ["primarySource"] = true,
        ["lotNumber"] = i.Lot,
        ["performer"] = new JsonArray(new JsonObject
        {
            ["function"] = Concept("http://terminology.hl7.org/CodeSystem/v2-0443", "AP", "Administering Provider"),
            ["actor"] = refs.To("Practitioner", i.Encounter.Practitioner.Id),
        }),
    };

    // ───────────────────────────── claims ─────────────────────────────

    private JsonObject Claim(PatientRecord p, Claim c, Refs refs)
    {
        var e = c.Encounter;
        return new JsonObject
        {
            ["resourceType"] = "Claim",
            ["id"] = c.Id,
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = "http://synthetic.example.org/fhir/claim", ["value"] = c.Number }),
            ["status"] = "active",
            ["type"] = Concept(Terminology + "claim-type", "professional", "Professional"),
            ["use"] = "claim",
            ["patient"] = refs.To("Patient", p.Person.Id),
            ["billablePeriod"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) },
            ["created"] = Clock.Date(c.Submitted),
            ["insurer"] = refs.To("Organization", c.Coverage.Payer.Id, c.Coverage.Payer.Name),
            ["provider"] = refs.To("Organization", e.Organization.Id, e.Organization.Name),
            ["priority"] = Concept(Terminology + "processpriority", "normal", "Normal"),
            ["careTeam"] = new JsonArray(new JsonObject { ["sequence"] = 1, ["provider"] = refs.To("Practitioner", e.Practitioner.Id) }),
            ["diagnosis"] = new JsonArray(e.Diagnoses.Select((d, i) => (JsonNode)new JsonObject { ["sequence"] = i + 1, ["diagnosisCodeableConcept"] = Concept(d) }).ToArray()),
            ["insurance"] = new JsonArray(new JsonObject { ["sequence"] = 1, ["focal"] = true, ["coverage"] = refs.To("Coverage", c.Coverage.Id) }),
            ["item"] = new JsonArray(c.Lines.Select((l, i) => (JsonNode)new JsonObject
            {
                ["sequence"] = i + 1,
                ["careTeamSequence"] = new JsonArray(1),
                ["diagnosisSequence"] = new JsonArray(l.Pointers.Select(x => (JsonNode)x).ToArray()),
                ["productOrService"] = Concept(l.Service),
                ["servicedDate"] = Clock.Date(e.Start),
                ["locationCodeableConcept"] = Concept("https://www.cms.gov/Medicare/Coding/place-of-service-codes/Place_of_Service_Code_Set", e.PlaceOfService, PlaceName(e.PlaceOfService)),
                ["quantity"] = new JsonObject { ["value"] = l.Units },
                ["unitPrice"] = Money(l.Charge / l.Units),
                ["net"] = Money(l.Charge),
                ["encounter"] = new JsonArray(refs.To("Encounter", e.Id)),
            }).ToArray()),
            ["total"] = Money(c.Charge),
        };
    }

    private static string PlaceName(string pos) => pos switch { "20" => "Urgent Care Facility", "21" => "Inpatient Hospital", "23" => "Emergency Room – Hospital", _ => "Office" };

    private JsonObject Eob(PatientRecord p, Claim c, Refs refs)
    {
        var e = c.Encounter;
        JsonObject Adj(string code, string display, decimal amount) => new() { ["category"] = Concept(Terminology + "adjudication", code, display), ["amount"] = Money(amount) };
        var items = new JsonArray();
        for (var i = 0; i < c.Lines.Count; i++)
        {
            var l = c.Lines[i];
            var adj = new JsonArray(Adj("submitted", "Submitted Amount", l.Charge), Adj("eligible", "Eligible Amount", l.Allowed));
            var pr = l.Adjustments.Where(a => a.Group == "PR").ToList();
            if (pr.FirstOrDefault(a => a.Reason == Codes.Copay) is { } copay) adj.Add(Adj("copay", "CoPay", copay.Amount));
            if (pr.FirstOrDefault(a => a.Reason == Codes.Deductible) is { } ded) adj.Add(Adj("deductible", "Deductible", ded.Amount));
            adj.Add(Adj("benefit", "Benefit Amount", l.Paid));
            foreach (var denial in l.Adjustments.Where(a => a.Group == "CO" && a.Reason != Codes.Contractual))
                adj.Add(new JsonObject
                {
                    ["category"] = Concept(Terminology + "adjudication", "submitted", "Submitted Amount"),
                    ["reason"] = Concept(CarcSystem, denial.Reason, Codes.Denials.GetValueOrDefault(denial.Reason, "Denied")),
                    ["amount"] = Money(denial.Amount),
                });
            items.Add(new JsonObject
            {
                ["sequence"] = i + 1,
                ["productOrService"] = Concept(l.Service),
                ["servicedDate"] = Clock.Date(e.Start),
                ["quantity"] = new JsonObject { ["value"] = l.Units },
                ["net"] = Money(l.Charge),
                ["adjudication"] = adj,
            });
        }
        var o = new JsonObject
        {
            ["resourceType"] = "ExplanationOfBenefit",
            ["id"] = Eob(c),
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = "http://synthetic.example.org/fhir/payer-claim", ["value"] = c.PayerClaimNumber }),
            ["status"] = "active",
            ["type"] = Concept(Terminology + "claim-type", "professional", "Professional"),
            ["use"] = "claim",
            ["patient"] = refs.To("Patient", p.Person.Id),
            ["billablePeriod"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) },
            ["created"] = Clock.Date(c.Paid!.Value),
            ["insurer"] = refs.To("Organization", c.Coverage.Payer.Id, c.Coverage.Payer.Name),
            ["provider"] = refs.To("Organization", e.Organization.Id, e.Organization.Name),
            ["claim"] = refs.To("Claim", c.Id),
            ["outcome"] = c.Status == ClaimStatus.Denied ? "error" : "complete",
            ["disposition"] = c.Status == ClaimStatus.Denied ? $"Denied: {c.DenialReason} {Codes.Denials.GetValueOrDefault(c.DenialReason!, "")}".Trim() : "Paid",
            ["insurance"] = new JsonArray(new JsonObject { ["focal"] = true, ["coverage"] = refs.To("Coverage", c.Coverage.Id) }),
            ["item"] = items,
            ["total"] = new JsonArray(Adj("submitted", "Submitted Amount", c.Charge), Adj("benefit", "Benefit Amount", c.PaidAmount)),
        };
        if (c.Status != ClaimStatus.Denied)
            o["payment"] = new JsonObject { ["date"] = Clock.Date(c.Paid.Value), ["amount"] = Money(c.PaidAmount), ["identifier"] = new JsonObject { ["value"] = c.Check ?? "" } };
        return o;
    }

    // ───────────────────────────── bulk data ─────────────────────────────

    /// <summary>Everyone as bulk-data NDJSON: a line per resource, grouped by type (the shared resources once).</summary>
    public IReadOnlyDictionary<string, List<string>> Bulk(IEnumerable<PatientRecord>? patients = null)
    {
        var files = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string type, JsonObject r)
        {
            if (!files.TryGetValue(type, out var list)) files[type] = list = [];
            list.Add(r.ToJsonString(Compact));
        }
        var chosen = (patients ?? population.Patients).ToList();
        foreach (var o in chosen.SelectMany(p => p.Organizations).Distinct()) Add("Organization", Organization(o, provider: true));
        foreach (var payer in chosen.SelectMany(p => p.Payers).Distinct()) Add("Organization", Payer(payer));
        foreach (var pr in chosen.SelectMany(p => p.Practitioners).Distinct()) Add("Practitioner", Practitioner(pr));
        foreach (var p in chosen)
            foreach (var (resource, type, _) in PatientOwn(p, RefStyle.Relative)) Add(type, resource);
        return files;
    }

    // ───────────────────────────── pieces ─────────────────────────────

    private static JsonObject Address(Address a, string use) => new()
    {
        ["use"] = use,
        ["line"] = new JsonArray(a.Line),
        ["city"] = a.City,
        ["state"] = a.State,
        ["postalCode"] = a.Zip,
        ["country"] = "US",
    };

    public static JsonObject Coding(string system, string code, string display) => new() { ["system"] = system, ["code"] = code, ["display"] = display };

    private static JsonObject Coding(Code c) => Coding(c.System, c.Value, c.Display);

    private static JsonObject Concept(string system, string code, string display) => new() { ["coding"] = new JsonArray(Coding(system, code, display)), ["text"] = display };

    private static JsonObject Concept(Code c) => Concept(c.System, c.Value, c.Display);

    private static JsonObject Quantity(decimal v, string unit, string ucum) => new() { ["value"] = v, ["unit"] = unit, ["system"] = Code.Ucum, ["code"] = ucum };

    private static JsonObject Money(decimal v) => new() { ["value"] = Math.Round(v, 2), ["currency"] = "USD" };

    public static string Json(JsonNode n) => n.ToJsonString(Indented);

    public static string Text(decimal d) => d.ToString(CultureInfo.InvariantCulture);
}
