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
/// resources refer to (practitioners, organizations, payers) is in their Bundle, so each stands alone. Resources
/// claim the US Core 6.1 profiles (and CARIN Blue Button 2.0 for claims data: ExplanationOfBenefit by kind, and the
/// Patient, Coverage, Organization and Practitioner it refers to) in meta.profile.
/// </summary>
public sealed partial class FhirWriter(Population population)
{
    private readonly Clock _clock = new(population.Settings.State);
    private readonly DateTime _asOf = population.AsOf;

    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string Base = "http://hl7.org/fhir/";
    private const string Terminology = "http://terminology.hl7.org/CodeSystem/";
    // Identifier systems for the generator's own numbers, under HL7's root for examples (2.16.840.1.113883.19).
    public const string MrnSystem = "urn:oid:2.16.840.1.113883.19.5.99999.1";
    public const string VisitSystem = "urn:oid:2.16.840.1.113883.19.5.99999.2";
    public const string LabOrderSystem = "urn:oid:2.16.840.1.113883.19.5.99999.3";
    public const string ClaimSystem = "urn:oid:2.16.840.1.113883.19.5.99999.4";
    public const string PayerClaimSystem = "urn:oid:2.16.840.1.113883.19.5.99999.5";
    public const string RxSystem = "urn:oid:2.16.840.1.113883.19.5.99999.6";
    public const string RxClaimSystem = "urn:oid:2.16.840.1.113883.19.5.99999.7";
    public const string MemberSystem = "urn:oid:2.16.840.1.113883.19.5.99999.8";
    private const string TinSystem = "urn:oid:2.16.840.1.113883.4.4";
    public const string NpiSystem = "http://hl7.org/fhir/sid/us-npi";
    public const string CarcSystem = "https://x12.org/codes/claim-adjustment-reason-codes";
    private const string UsCoreBase = "http://hl7.org/fhir/us/core/StructureDefinition/";
    private const string CarinBase = "http://hl7.org/fhir/us/carin-bb/StructureDefinition/";

    /// <summary>meta: when it was last updated (CARIN wants it) and the profiles it claims.</summary>
    private JsonObject Meta(params string[] profiles) => new()
    {
        ["lastUpdated"] = _clock.Fhir(_asOf),
        ["profile"] = new JsonArray(profiles.Select(x => (JsonNode)(x.StartsWith("C4BB", StringComparison.Ordinal) ? CarinBase + x + "|2.0.0" : UsCoreBase + x + "|6.1.0")).ToArray()),
    };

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
        foreach (var m in p.Person.Household.Members.Where(m => m.Index != p.Person.MemberIndex)) yield return (RelatedPerson(p, m, refs), "RelatedPerson", RelatedId(p, m));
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
        foreach (var n in Notes.For(p, _asOf)) yield return (DocumentReference(p, n, refs), "DocumentReference", n.Id);
        foreach (var f in p.Fills.Where(f => f.Status != "rejected"))
        {
            yield return (MedicationDispense(p, f, refs), "MedicationDispense", f.Id);
            if (f.Status == "paid") yield return (PharmacyEob(p, f, refs), "ExplanationOfBenefit", PharmacyEobId(f));
        }
    }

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
        ["meta"] = Meta("us-core-organization", "C4BB-Organization"),
        ["identifier"] = new JsonArray(
            new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "NPI", "National provider identifier"), ["system"] = NpiSystem, ["value"] = o.Npi },
            new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "TAX", "Tax ID number"), ["system"] = TinSystem, ["value"] = o.Tin }),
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
        ["meta"] = Meta("us-core-organization", "C4BB-Organization"),
        ["identifier"] = new JsonArray(
            new JsonObject { ["type"] = Concept("http://hl7.org/fhir/us/carin-bb/CodeSystem/C4BBIdentifierType", "payerid", "Payer ID"), ["value"] = p.PayerId },
            new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "TAX", "Tax ID number"), ["system"] = TinSystem, ["value"] = p.Tin }),
        ["active"] = true,
        ["type"] = new JsonArray(Concept(Terminology + "organization-type", "pay", "Payer")),
        ["name"] = p.Name,
        ["address"] = new JsonArray(Address(p.Address, "work")),
    };

    public JsonObject Practitioner(Practitioner p) => new()
    {
        ["resourceType"] = "Practitioner",
        ["id"] = p.Id,
        ["meta"] = Meta("us-core-practitioner", "C4BB-Practitioner"),
        ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "NPI", "National provider identifier"), ["system"] = NpiSystem, ["value"] = p.Npi }),
        ["active"] = true,
        ["name"] = new JsonArray(new JsonObject { ["family"] = p.Family, ["given"] = new JsonArray(p.Given), ["prefix"] = new JsonArray("Dr.") }),
        // The NUCC taxonomy wants a version the generator doesn't track: the specialty and its code go in as text.
        ["qualification"] = new JsonArray(new JsonObject { ["code"] = new JsonObject { ["text"] = $"{p.Specialty} (NUCC {p.Taxonomy})" } }),
    };

    // ───────────────────────────── the patient's ─────────────────────────────

    private JsonObject Patient(PatientRecord rec, Refs refs)
    {
        var p = rec.Person;
        var telecom = new JsonArray(new JsonObject { ["system"] = "phone", ["value"] = p.Phone, ["use"] = "home" });
        if (p.Email.Length > 0) telecom.Add(new JsonObject { ["system"] = "email", ["value"] = p.Email });
        var o = new JsonObject
        {
            ["resourceType"] = "Patient",
            ["id"] = p.Id,
            ["meta"] = Meta("us-core-patient", "C4BB-Patient"),
            ["extension"] = new JsonArray(
                UsCore("us-core-race", p.Race),
                UsCore("us-core-ethnicity", p.Ethnicity),
                new JsonObject { ["url"] = "http://hl7.org/fhir/us/core/StructureDefinition/us-core-birthsex", ["valueCode"] = p.Sex == Sex.Female ? "F" : "M" }),
            ["identifier"] = new JsonArray(
                new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "MR", "Medical record number"), ["system"] = MrnSystem, ["value"] = p.Mrn },
                new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "SS", "Social Security number"), ["system"] = "http://hl7.org/fhir/sid/us-ssn", ["value"] = p.Ssn },
                new JsonObject
                {
                    ["type"] = Concept(Terminology + "v2-0203", "MB", "Member Number"), ["system"] = MemberSystem,
                    ["value"] = (rec.Coverages.LastOrDefault(c => !c.PharmacyOnly) ?? rec.Coverages.LastOrDefault())?.MemberId ?? p.Mrn,
                }),
            ["active"] = true,
            ["name"] = new JsonArray(new JsonObject { ["use"] = "official", ["family"] = p.Family, ["given"] = new JsonArray(p.Given, p.Middle) }),
            ["telecom"] = telecom,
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
        if (p.Deceased is { } died)
        {
            // deceased[x] goes after birthDate.
            var ordered = new JsonObject();
            foreach (var (k, v) in o.ToList())
            {
                o.Remove(k);
                ordered[k] = v;
                if (k == "birthDate") ordered["deceasedDateTime"] = _clock.Fhir(died);
            }
            return ordered;
        }
        return o;
    }

    /// <summary>A RelatedPerson's id: made from the patient's and the member's, the same every time.</summary>
    public static string RelatedId(PatientRecord p, HouseholdMember m) => p.Person.Id[..24] + (m.Index + 1).ToString("x12", CultureInfo.InvariantCulture);

    /// <summary>Someone in the patient's household: a parent, a spouse or partner, a child or sibling.</summary>
    private JsonObject RelatedPerson(PatientRecord rec, HouseholdMember m, Refs refs)
    {
        var me = rec.Person.Member;
        var (code, display) = (me.IsChild, m.IsChild) switch
        {
            (true, false) => m.Sex == Sex.Female ? ("MTH", "mother") : ("FTH", "father"),
            (true, true) => ("SIB", "sibling"),
            (false, true) => ("CHILD", "child"),
            _ => ("SPS", "spouse"),
        };
        return new JsonObject
        {
            ["resourceType"] = "RelatedPerson",
            ["id"] = RelatedId(rec, m),
            ["meta"] = Meta("us-core-relatedperson"),
            ["active"] = true,
            ["patient"] = refs.To("Patient", rec.Person.Id),
            ["relationship"] = new JsonArray(Concept("http://terminology.hl7.org/CodeSystem/v3-RoleCode", code, display)),
            ["name"] = new JsonArray(new JsonObject { ["family"] = m.Family, ["given"] = new JsonArray(m.Given, m.Middle) }),
            ["telecom"] = new JsonArray(new JsonObject { ["system"] = "phone", ["value"] = rec.Person.Phone, ["use"] = "home" }),
            ["address"] = new JsonArray(Address(rec.Person.Address, "home")),
            ["gender"] = m.Sex == Sex.Female ? "female" : "male",
            ["birthDate"] = Clock.Date(m.BirthDate),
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
        var classes = new JsonArray();
        if (c.Group != null) classes.Add(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "group", "Group"), ["value"] = c.Group, ["name"] = c.Sponsor ?? c.Plan });
        classes.Add(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "plan", "Plan"), ["value"] = c.Payer.PayerId + "-" + (c.Group ?? "IND"), ["name"] = c.Plan });
        if (c.Payer.RxBin.Length > 0)
        {
            classes.Add(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "rxbin", "RX BIN"), ["value"] = c.Payer.RxBin });
            classes.Add(new JsonObject { ["type"] = Concept(Terminology + "coverage-class", "rxpcn", "RX PCN"), ["value"] = c.Payer.RxPcn });
        }
        var (sop, sopName) = c.Payer.Kind switch { PayerKind.Medicare or PayerKind.PartD => ("1", "MEDICARE"), PayerKind.Medicaid => ("2", "MEDICAID"), _ => ("5", "PRIVATE HEALTH INSURANCE") };
        var o = new JsonObject
        {
            ["resourceType"] = "Coverage",
            ["id"] = c.Id,
            ["meta"] = Meta("us-core-coverage", "C4BB-Coverage"),
            ["identifier"] = new JsonArray(new JsonObject
            {
                ["type"] = Concept(Terminology + "v2-0203", "MB", "Member Number"),
                ["value"] = c.MemberId,
                ["assigner"] = refs.To("Organization", c.Payer.Id, c.Payer.Name),
            }),
            ["status"] = c.End is { } e && e < DateOnly.FromDateTime(_asOf) ? "cancelled" : "active",
            ["type"] = Concept("urn:oid:2.16.840.1.113883.3.221.5", sop, sopName),
        };
        if (c.Subscriber is { } sub) o["subscriber"] = refs.To("RelatedPerson", RelatedId(p, sub), sub.Name);
        else o["subscriber"] = refs.To("Patient", p.Person.Id);
        o["subscriberId"] = c.SubscriberId;
        o["beneficiary"] = refs.To("Patient", p.Person.Id);
        if (c.Subscriber != null) o["dependent"] = c.MemberId[^2..];
        o["relationship"] = Concept(Terminology + "subscriber-relationship", c.Relationship, c.Relationship switch { "spouse" => "Spouse", "child" => "Child", _ => "Self" });
        o["period"] = period;
        o["payor"] = new JsonArray(refs.To("Organization", c.Payer.Id, c.Payer.Name));
        o["class"] = classes;
        return o;
    }

    private JsonObject Allergy(PatientRecord p, Allergy a, Refs refs) => new()
    {
        ["resourceType"] = "AllergyIntolerance",
        ["id"] = a.Id,
        ["meta"] = Meta("us-core-allergyintolerance"),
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
            ["meta"] = Meta("us-core-encounter"),
            ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "VN", "Visit number"), ["system"] = VisitSystem, ["value"] = e.VisitNumber }),
            ["status"] = "finished",
            ["class"] = Coding("http://terminology.hl7.org/CodeSystem/v3-ActCode", e.Class, e.Class switch { "EMER" => "emergency", "IMP" => "inpatient encounter", _ => "ambulatory" }),
            ["type"] = new JsonArray(EncounterType(e)),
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
        {
            var (code, display) = e.DischargeStatus switch { "03" => ("snf", "Skilled nursing facility"), "20" => ("exp", "Expired"), "06" => ("home", "Home"), _ => ("home", "Home") };
            o["hospitalization"] = new JsonObject
            {
                ["admitSource"] = e.AdmitSource == "5" ? Concept(Terminology + "admit-source", "born", "Born in hospital")
                    : e.AdmitType == "1" ? Concept(Terminology + "admit-source", "emd", "From accident/emergency department") : Concept(Terminology + "admit-source", "gp", "General Practitioner referral"),
                ["dischargeDisposition"] = Concept(Terminology + "discharge-disposition", code, display),
            };
        }
        o["location"] = new JsonArray(new JsonObject { ["location"] = new JsonObject { ["display"] = e.Organization.Name } });
        return o;
    }

    private JsonObject Condition(PatientRecord p, Condition c, Refs refs)
    {
        var active = c.ActiveOn(_asOf);
        var concern = c.Category == "health-concern";
        var category = new JsonArray(concern
            ? Concept("http://hl7.org/fhir/us/core/CodeSystem/condition-category", "health-concern", "Health Concern")
            : c.Chronic
            ? Concept(Terminology + "condition-category", "problem-list-item", "Problem List Item")
            : Concept(Terminology + "condition-category", "encounter-diagnosis", "Encounter Diagnosis"));
        if (concern) category.Add(Concept("http://hl7.org/fhir/us/core/CodeSystem/us-core-category", "sdoh", "SDOH"));
        var o = new JsonObject
        {
            ["resourceType"] = "Condition",
            ["id"] = c.Id,
            ["meta"] = Meta(c.Chronic ? "us-core-condition-problems-health-concerns" : "us-core-condition-encounter-diagnosis"),
            ["clinicalStatus"] = Concept(Terminology + "condition-clinical", active ? "active" : "resolved", active ? "Active" : "Resolved"),
            ["verificationStatus"] = Concept(Terminology + "condition-ver-status", "confirmed", "Confirmed"),
            ["category"] = category,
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
        var category = new JsonArray(Concept(Terminology + "observation-category", ob.Category, ob.Category switch
        {
            "vital-signs" => "Vital Signs", "laboratory" => "Laboratory", "social-history" => "Social History", _ => "Survey",
        }));
        var sdoh = SocialCodes.Contains(ob.Code.Value);
        if (sdoh) category.Add(Concept("http://hl7.org/fhir/us/core/CodeSystem/us-core-category", "sdoh", "SDOH"));
        var code = Concept(ob.Code);
        if (ob.Code == Codes.OxygenSaturation.Code)
            code["coding"]!.AsArray().Insert(0, Coding(Code.Loinc, "59408-5", "Oxygen saturation in Arterial blood by Pulse oximetry"));
        var o = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["id"] = ob.Id,
            ["meta"] = Meta(ObservationProfile(ob)),
            ["status"] = "final",
            ["category"] = category,
            ["code"] = code,
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["encounter"] = refs.To("Encounter", ob.Encounter.Id),
            ["effectiveDateTime"] = _clock.Fhir(ob.When),
            ["issued"] = _clock.Fhir(ob.Category == "laboratory" ? ob.When.AddHours(3) : ob.When),
            ["performer"] = new JsonArray(ob.Category == "laboratory"
                ? refs.To("Organization", ob.Encounter.Organization.Id, ob.Encounter.Organization.Name)
                : refs.To("Practitioner", ob.Encounter.Practitioner.Id, "Dr. " + ob.Encounter.Practitioner.Name)),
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

    /// <summary>An encounter's type: its SNOMED CT code, and the CPT evaluation-and-management code it was billed with, if one.</summary>
    private static JsonObject EncounterType(Encounter e)
    {
        var o = Concept(e.Type);
        if (e.Lines.FirstOrDefault(l => l.Service.Value.StartsWith("99", StringComparison.Ordinal) && l.Service.System == Code.Cpt) is { } em)
            o["coding"]!.AsArray().Add(Coding(em.Service));
        return o;
    }

    private static readonly HashSet<string> SocialCodes = [Codes.FoodWorry.Value, Codes.FoodDidntLast.Value, Codes.FoodRisk.Value, Codes.HousingStatus.Value, Codes.TransportBarrier.Value];

    /// <summary>The US Core profile an observation claims, by what it is.</summary>
    private static string ObservationProfile(Observation o) => o.Code.Value switch
    {
        "85354-9" => "us-core-blood-pressure", "39156-5" => "us-core-bmi", "8302-2" => "us-core-body-height", "29463-7" => "us-core-body-weight",
        "8867-4" => "us-core-heart-rate", "9279-1" => "us-core-respiratory-rate", "8310-5" => "us-core-body-temperature", "2708-6" => "us-core-pulse-oximetry",
        "72166-2" => "us-core-smokingstatus",
        _ => o.Category == "laboratory" ? "us-core-observation-lab" : "us-core-observation-screening-assessment",
    };

    private JsonObject Report(PatientRecord p, Report r, Refs refs) => new()
    {
        ["resourceType"] = "DiagnosticReport",
        ["id"] = r.Id,
        ["meta"] = Meta("us-core-diagnosticreport-lab"),
        ["identifier"] = new JsonArray(new JsonObject { ["type"] = Concept(Terminology + "v2-0203", "FILL", "Filler Identifier"), ["system"] = LabOrderSystem, ["value"] = r.OrderNumber }),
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
            ["meta"] = Meta("us-core-procedure"),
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
            ["meta"] = Meta("us-core-medicationrequest"),
            ["status"] = m.StatusOn(_asOf),
            ["intent"] = "order",
            ["reportedBoolean"] = false,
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
        ["meta"] = Meta("us-core-immunization"),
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
        var o = new JsonObject
        {
            ["resourceType"] = "Claim",
            ["id"] = c.Id,
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = ClaimSystem, ["value"] = c.Number }),
            ["status"] = "active",
            ["type"] = c.Institutional ? Concept(Terminology + "claim-type", "institutional", "Institutional") : Concept(Terminology + "claim-type", "professional", "Professional"),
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
            ["item"] = new JsonArray(c.Lines.Select((l, i) =>
            {
                var item = new JsonObject
                {
                    ["sequence"] = i + 1,
                    ["careTeamSequence"] = new JsonArray(1),
                    ["diagnosisSequence"] = new JsonArray(l.Pointers.Select(x => (JsonNode)x).ToArray()),
                };
                if (l.Revenue != null) item["revenue"] = Concept(Code.Revenue, l.Revenue, Codes.Revenue[l.Revenue].Words);
                item["productOrService"] = l.Hcpcs is { } h ? Concept(h) : NotApplicable();
                item["servicedDate"] = Clock.Date(e.Start);
                item["locationCodeableConcept"] = Concept("https://www.cms.gov/Medicare/Coding/place-of-service-codes/Place_of_Service_Code_Set", e.PlaceOfService, PlaceName(e.PlaceOfService));
                item["quantity"] = new JsonObject { ["value"] = l.Units };
                item["unitPrice"] = Money(l.Charge / l.Units);
                item["net"] = Money(l.Charge);
                item["encounter"] = new JsonArray(refs.To("Encounter", e.Id));
                return (JsonNode)item;
            }).ToArray()),
            ["total"] = Money(c.Charge),
        };
        if (c.Institutional && e.IsInpatient && e.Pcs.Count > 0)
            o["procedure"] = new JsonArray(e.Pcs.Select((x, i) => (JsonNode)new JsonObject { ["sequence"] = i + 1, ["procedureCodeableConcept"] = Concept(x) }).ToArray());
        return o;
    }

    /// <summary>A line with no CPT/HCPCS code (a hospital's room and board): productOrService is "not applicable".</summary>
    private static JsonObject NotApplicable() => Concept("http://terminology.hl7.org/CodeSystem/data-absent-reason", "not-applicable", "Not Applicable");

    private static string PlaceName(string pos) => pos switch
    {
        "20" => "Urgent Care Facility", "21" => "Inpatient Hospital", "22" => "On Campus-Outpatient Hospital", "23" => "Emergency Room – Hospital", _ => "Office",
    };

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

    /// <summary>
    /// Code systems whose descriptions belong to their publishers (CPT, NDC packages, NUBC, X12): their codings carry
    /// no display, and the CodeableConcept's text has the generator's own words.
    /// </summary>
    private static readonly HashSet<string> NoDisplay = [Code.Cpt, Code.Hcpcs, Code.Ndc, Code.Revenue, CarcSystem];

    public static JsonObject Coding(string system, string code, string display) =>
        NoDisplay.Contains(system) ? new() { ["system"] = system, ["code"] = code } : new() { ["system"] = system, ["code"] = code, ["display"] = display };

    private static JsonObject Coding(Code c) => Coding(c.System, c.Value, c.Display);

    /// <summary>
    /// A CodeableConcept of one coding. The text is written only when the coding has no display (CPT and the other
    /// systems whose descriptions aren't ours to copy): elsewhere it would only repeat the display.
    /// </summary>
    private static JsonObject Concept(string system, string code, string display) =>
        NoDisplay.Contains(system) ? new() { ["coding"] = new JsonArray(Coding(system, code, display)), ["text"] = display } : new() { ["coding"] = new JsonArray(Coding(system, code, display)) };

    private static JsonObject Concept(Code c) => Concept(c.System, c.Value, c.Display);

    private static JsonObject Quantity(decimal v, string unit, string ucum) => new() { ["value"] = v, ["unit"] = unit, ["system"] = Code.Ucum, ["code"] = ucum };

    private static JsonObject Money(decimal v) => new() { ["value"] = Math.Round(v, 2), ["currency"] = "USD" };

    public static string Json(JsonNode n) => n.ToJsonString(Indented);

    public static string Text(decimal d) => d.ToString(CultureInfo.InvariantCulture);
}
