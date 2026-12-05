using System.Text;
using System.Text.Json.Nodes;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>Claims as CARIN Blue Button explanations of benefit, prescriptions dispensed, and notes as DocumentReferences.</summary>
public sealed partial class FhirWriter
{
    private const string Carin = "http://hl7.org/fhir/us/carin-bb/CodeSystem/";

    /// <summary>The ExplanationOfBenefit's id: the claim's, turned (it's a resource of its own).</summary>
    public static string Eob(Claim c) => c.Id[..^12] + new string(c.Id[^12..].Reverse().ToArray());

    /// <summary>A pharmacy ExplanationOfBenefit's id: the fill's, turned.</summary>
    public static string PharmacyEobId(Fill f) => f.Id[..^12] + new string(f.Id[^12..].Reverse().ToArray());

    private static JsonObject Info(int sequence, string category, string display) => new()
    {
        ["sequence"] = sequence,
        ["category"] = Concept(Carin + "C4BBSupportingInfoType", category, display),
    };

    private static JsonObject Amount(string system, string code, string display, decimal amount) => new()
    {
        ["category"] = Concept(system, code, display),
        ["amount"] = Money(amount),
    };

    private static JsonObject Adj(string code, string display, decimal amount) => Amount(Terminology + "adjudication", code, display, amount);

    private static JsonObject CarinAdj(string code, string display, decimal amount) => Amount(Carin + "C4BBAdjudication", code, display, amount);

    /// <summary>A status slice (network or benefit payment status): in network.</summary>
    private static JsonObject Status(string discriminator, string display) => new()
    {
        ["category"] = Concept(Carin + "C4BBAdjudicationDiscriminator", discriminator, display),
        ["reason"] = Concept(Carin + "C4BBPayerAdjudicationStatus", "innetwork", "In Network"),
    };

    /// <summary>
    /// The adjudication amounts of a line, or of a whole claim paid by its DRG: what was submitted, allowed and paid
    /// always, the patient's shares and what wasn't covered when there are any, and each denial's reason (CARC).
    /// </summary>
    private static JsonArray Adjudication(decimal charge, decimal allowed, decimal paid, IEnumerable<Adjustment> adjustments)
    {
        var list = adjustments.ToList();
        var pr = list.Where(a => a.Group == "PR").ToList();
        var a = new JsonArray(Adj("submitted", "Submitted Amount", charge), Adj("eligible", "Eligible Amount", allowed));
        void Some(JsonObject o, decimal amount)
        {
            if (amount != 0) a.Add(o);
        }
        var copay = pr.Where(x => x.Reason == Codes.Copay).Sum(x => x.Amount);
        var deductible = pr.Where(x => x.Reason == Codes.Deductible).Sum(x => x.Amount);
        var coinsurance = pr.Where(x => x.Reason == Codes.Coinsurance).Sum(x => x.Amount);
        var denied = list.Where(x => x.Group == "CO" && x.Reason != Codes.Contractual).Sum(x => x.Amount);
        Some(Adj("copay", "CoPay", copay), copay);
        Some(Adj("deductible", "Deductible", deductible), deductible);
        Some(CarinAdj("coinsurance", "Co-insurance", coinsurance), coinsurance);
        Some(CarinAdj("noncovered", "Noncovered", denied), denied);
        a.Add(CarinAdj("memberliability", "Member liability", pr.Sum(x => x.Amount)));
        a.Add(CarinAdj("paidtoprovider", "Paid to provider", paid));
        foreach (var denial in list.Where(x => x.Group == "CO" && x.Reason != Codes.Contractual))
            a.Add(new JsonObject
            {
                ["category"] = Concept(Carin + "C4BBAdjudicationDiscriminator", "adjustmentreason", "Adjustment Reason"),
                ["reason"] = Concept(CarcSystem, denial.Reason, Codes.Denials.GetValueOrDefault(denial.Reason, "Denied")),
                ["amount"] = Money(denial.Amount),
            });
        return a;
    }

    private JsonObject Eob(PatientRecord p, Claim c, Refs refs)
    {
        var e = c.Encounter;
        var institutional = c.Institutional;
        var inpatient = institutional && e.IsInpatient;
        var drg = inpatient && e.Drg != null;
        var profile = institutional ? inpatient ? "C4BB-ExplanationOfBenefit-Inpatient-Institutional" : "C4BB-ExplanationOfBenefit-Outpatient-Institutional"
            : "C4BB-ExplanationOfBenefit-Professional-NonClinician";

        var info = new JsonArray();
        var seq = 0;
        var received = Info(++seq, "clmrecvddate", "Claim Received Date");
        received["timingDate"] = Clock.Date(c.Submitted);
        info.Add(received);
        var account = Info(++seq, "patientaccountnumber", "Patient Account Number");
        account["valueString"] = c.Number;
        info.Add(account);
        if (institutional)
        {
            var bill = Info(++seq, "typeofbill", "Type of Bill");
            bill["code"] = Concept("https://www.nubc.org/CodeSystem/TypeOfBill", c.BillType, inpatient ? "Hospital inpatient, admit through discharge" : "Hospital outpatient, admit through discharge");
            info.Add(bill);
        }
        if (inpatient)
        {
            var period = Info(++seq, "admissionperiod", "Admission Period");
            period["timingPeriod"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) };
            info.Add(period);
            var origin = Info(++seq, "pointoforigin", "Point Of Origin");
            origin["code"] = e.AdmitSource == "5" && e.AdmitType == "4"
                ? Concept("https://www.nubc.org/CodeSystem/PointOfOriginNewborn", "5", "Born inside this hospital")
                : Concept("https://www.nubc.org/CodeSystem/PointOfOrigin", e.AdmitSource, "Non-health care facility point of origin");
            info.Add(origin);
            var type = Info(++seq, "admtype", "Admission Type");
            type["code"] = Concept("https://www.nubc.org/CodeSystem/PriorityTypeOfAdmitOrVisit", e.AdmitType, e.AdmitType switch { "1" => "Emergency", "3" => "Elective", "4" => "Newborn", _ => "Urgent" });
            info.Add(type);
            var status = Info(++seq, "discharge-status", "Discharge Status");
            status["code"] = Concept("https://www.nubc.org/CodeSystem/PatDischargeStatus", e.DischargeStatus, e.DischargeStatus switch
            {
                "03" => "Discharged/transferred to skilled nursing facility", "06" => "Discharged/transferred to home under care of organized home health service organization",
                "20" => "Expired", _ => "Discharged to home or self care",
            });
            info.Add(status);
            if (e.Drg != null)
            {
                var d = Info(++seq, "drg", "DRG");
                d["code"] = Concept(e.Drg);
                info.Add(d);
            }
        }

        var items = new JsonArray();
        for (var i = 0; i < c.Lines.Count; i++)
        {
            var l = c.Lines[i];
            var item = new JsonObject { ["sequence"] = i + 1 };
            if (l.Revenue != null) item["revenue"] = Concept(Code.Revenue, l.Revenue, Codes.Revenue[l.Revenue].Words);
            item["productOrService"] = l.Hcpcs is { } h ? Concept(h) : NotApplicable();
            item["servicedDate"] = Clock.Date(e.Start);
            if (!institutional)
                item["locationCodeableConcept"] = Concept("https://www.cms.gov/Medicare/Coding/place-of-service-codes/Place_of_Service_Code_Set", e.PlaceOfService, PlaceName(e.PlaceOfService));
            item["quantity"] = new JsonObject { ["value"] = l.Units };
            item["net"] = Money(l.Charge);
            if (!drg)
            {
                var adjudication = Adjudication(l.Charge, l.Allowed, l.Paid, l.Adjustments);
                if (!institutional) adjudication.Add(Status("benefitpaymentstatus", "Benefit Payment Status"));
                item["adjudication"] = adjudication;
            }
            items.Add(item);
        }

        var diagnosis = new JsonArray(e.Diagnoses.Select((d, i) => (JsonNode)new JsonObject
        {
            ["sequence"] = i + 1,
            ["diagnosisCodeableConcept"] = Concept(d),
            ["type"] = new JsonArray(i == 0
                ? Concept(Terminology + "ex-diagnosistype", "principal", "Principal Diagnosis")
                : institutional ? Concept(Carin + "C4BBClaimDiagnosisType", "other", "Other") : Concept(Carin + "C4BBClaimDiagnosisType", "secondary", "Secondary")),
        }).ToArray());

        var o = new JsonObject
        {
            ["resourceType"] = "ExplanationOfBenefit",
            ["id"] = Eob(c),
            ["meta"] = Meta(profile),
            ["identifier"] = new JsonArray(new JsonObject
            {
                ["type"] = Concept(Carin + "C4BBIdentifierType", "uc", "Unique Claim ID"),
                ["system"] = PayerClaimSystem,
                ["value"] = c.PayerClaimNumber,
            }),
            ["status"] = "active",
            ["type"] = institutional ? Concept(Terminology + "claim-type", "institutional", "Institutional") : Concept(Terminology + "claim-type", "professional", "Professional"),
        };
        if (institutional) o["subType"] = Concept(Carin + "C4BBInstitutionalClaimSubType", inpatient ? "inpatient" : "outpatient", inpatient ? "Inpatient" : "Outpatient");
        o["use"] = "claim";
        o["patient"] = refs.To("Patient", p.Person.Id);
        o["billablePeriod"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) };
        o["created"] = Clock.Date(c.Paid!.Value);
        o["insurer"] = refs.To("Organization", c.Coverage.Payer.Id, c.Coverage.Payer.Name);
        o["provider"] = refs.To("Organization", e.Organization.Id, e.Organization.Name);
        o["payee"] = new JsonObject
        {
            ["type"] = Concept("http://terminology.hl7.org/CodeSystem/payeetype", "provider", "Provider"),
            ["party"] = refs.To("Organization", e.Organization.Id, e.Organization.Name),
        };
        o["claim"] = refs.To("Claim", c.Id);
        o["outcome"] = "complete";
        o["disposition"] = c.Status == ClaimStatus.Denied ? $"Denied: {c.DenialReason} {Codes.Denials.GetValueOrDefault(c.DenialReason!, "")}".Trim() : "Paid";
        o["careTeam"] = new JsonArray(new JsonObject
        {
            ["sequence"] = 1,
            ["provider"] = refs.To("Practitioner", e.Practitioner.Id),
            ["role"] = Concept(Carin + "C4BBClaimCareTeamRole", institutional ? "attending" : "rendering", institutional ? "Attending" : "Rendering provider"),
        });
        o["supportingInfo"] = info;
        o["diagnosis"] = diagnosis;
        if (inpatient && e.Pcs.Count > 0)
        {
            var when = p.Procedures.FirstOrDefault(x => x.Encounter == e)?.When ?? e.Start;
            o["procedure"] = new JsonArray(e.Pcs.Select((x, i) => (JsonNode)new JsonObject
            {
                ["sequence"] = i + 1,
                ["type"] = new JsonArray(Concept(Carin + "C4BBClaimProcedureType", i == 0 ? "principal" : "other", i == 0 ? "Principal" : "Other")),
                ["date"] = _clock.Fhir(when),
                ["procedureCodeableConcept"] = Concept(x),
            }).ToArray());
        }
        o["insurance"] = new JsonArray(new JsonObject { ["focal"] = true, ["coverage"] = refs.To("Coverage", c.Coverage.Id) });
        o["item"] = items;
        // Institutional claims carry the network and benefit payment status at the claim; a DRG-paid stay its amounts too.
        if (institutional)
        {
            var header = drg ? Adjudication(c.Charge, c.Allowed, c.PaidAmount, c.AllAdjustments) : [];
            header.Add(Status("billingnetworkstatus", "Billing Network Status"));
            header.Add(Status("benefitpaymentstatus", "Benefit Payment Status"));
            o["adjudication"] = header;
        }
        var adjustments = c.AllAdjustments.ToList();
        var pr = adjustments.Where(a => a.Group == "PR").ToList();
        o["total"] = new JsonArray(
            Adj("submitted", "Submitted Amount", c.Charge),
            Adj("eligible", "Eligible Amount", c.Allowed),
            Adj("deductible", "Deductible", pr.Where(x => x.Reason == Codes.Deductible).Sum(x => x.Amount)),
            Adj("copay", "CoPay", pr.Where(x => x.Reason == Codes.Copay).Sum(x => x.Amount)),
            CarinAdj("coinsurance", "Co-insurance", pr.Where(x => x.Reason == Codes.Coinsurance).Sum(x => x.Amount)),
            CarinAdj("noncovered", "Noncovered", adjustments.Where(x => x.Group == "CO" && x.Reason != Codes.Contractual).Sum(x => x.Amount)),
            CarinAdj("memberliability", "Member liability", c.PatientResponsibility),
            CarinAdj("paidtoprovider", "Paid to provider", c.PaidAmount));
        var paymentStatus = c.Status == ClaimStatus.Denied ? ("denied", "Denied") : c.AllAdjustments.Any(a => a.Group == "CO" && a.Reason != Codes.Contractual) ? ("partiallypaid", "Partially Paid") : ("paid", "Paid");
        o["payment"] = new JsonObject
        {
            ["type"] = Concept(Carin + "C4BBPayerAdjudicationStatus", paymentStatus.Item1, paymentStatus.Item2),
            ["date"] = Clock.Date(c.Paid.Value),
            ["amount"] = Money(c.PaidAmount),
        };
        if (c.Status != ClaimStatus.Denied && c.Check != null) o["payment"]!["identifier"] = new JsonObject { ["value"] = c.Check };
        return o;
    }

    // ───────────────────────────── pharmacy ─────────────────────────────

    private static JsonObject Ndc(Fill f, Medication m) => new()
    {
        ["coding"] = new JsonArray(Coding(Code.Ndc, f.Ndc, m.Drug.Display), Coding(m.Drug)),
        ["text"] = m.Drug.Display,
    };

    private JsonObject MedicationDispense(PatientRecord p, Fill f, Refs refs)
    {
        var product = Codes.Products[f.Medication.Drug.Value];
        var (unit, ucum) = product.Unit switch { "GM" => ("g", "g"), "ML" => ("mL", "mL"), _ => ("{tbl}", "{tbl}") };
        return new JsonObject
        {
            ["resourceType"] = "MedicationDispense",
            ["id"] = f.Id,
            ["meta"] = Meta("us-core-medicationdispense"),
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = RxSystem, ["value"] = $"{f.RxNumber}-{f.FillNumber}" }),
            ["status"] = "completed",
            ["medicationCodeableConcept"] = Ndc(f, f.Medication),
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["performer"] = new JsonArray(new JsonObject { ["actor"] = refs.To("Organization", f.Pharmacy.Id, f.Pharmacy.Name) }),
            ["authorizingPrescription"] = new JsonArray(refs.To("MedicationRequest", f.Medication.Id)),
            ["type"] = Concept("http://terminology.hl7.org/CodeSystem/v3-ActCode", f.FillNumber == 0 ? "FF" : "RF", f.FillNumber == 0 ? "First Fill" : "Refill"),
            ["quantity"] = new JsonObject { ["value"] = f.Quantity, ["unit"] = unit, ["system"] = Code.Ucum, ["code"] = ucum },
            ["daysSupply"] = new JsonObject { ["value"] = f.DaysSupply, ["unit"] = "days", ["system"] = Code.Ucum, ["code"] = "d" },
            ["whenHandedOver"] = _clock.Fhir(f.When.ToDateTime(new TimeOnly(14, 0))),
            ["dosageInstruction"] = new JsonArray(new JsonObject { ["text"] = f.Medication.Dosage }),
        };
    }

    private JsonObject PharmacyEob(PatientRecord p, Fill f, Refs refs)
    {
        var c = f.Coverage!;
        var product = Codes.Products[f.Medication.Drug.Value];
        var info = new JsonArray();
        var seq = 0;
        var received = Info(++seq, "clmrecvddate", "Claim Received Date");
        received["timingDate"] = Clock.Date(f.When);
        info.Add(received);
        var days = Info(++seq, "dayssupply", "Days Supply");
        days["valueQuantity"] = new JsonObject { ["value"] = f.DaysSupply };
        info.Add(days);
        var refill = Info(++seq, "refillnum", "Refill Number");
        refill["valueQuantity"] = new JsonObject { ["value"] = f.FillNumber };
        info.Add(refill);
        var authorized = Info(++seq, "refillsauthorized", "Refills Authorized");
        authorized["valueQuantity"] = new JsonObject { ["value"] = f.RefillsAuthorized };
        info.Add(authorized);
        var daw = Info(++seq, "dawcode", "DAW (Dispense As Written) Code");
        daw["code"] = Concept("http://terminology.hl7.org/CodeSystem/NCPDPDispensedAsWrittenOrProductSelectionCode", "0", "No product selection indicated");
        info.Add(daw);
        var compound = Info(++seq, "compoundcode", "Compound Code");
        compound["code"] = Concept("http://terminology.hl7.org/CodeSystem/NCPDPCompoundCode", "1", "Not a compound");
        info.Add(compound);
        var brand = Info(++seq, "brandgenericindicator", "Brand Generic Indicator");
        brand["code"] = Concept("http://terminology.hl7.org/CodeSystem/NCPDPBrandGenericIndicator", product.Brand ? "1" : "2", product.Brand ? "Brand" : "Generic");
        info.Add(brand);
        var origin = Info(++seq, "rxorigincode", "Rx Origin Code");
        origin["code"] = Concept("http://terminology.hl7.org/CodeSystem/NCPDPPrescriptionOriginCode", "1", "Written");
        info.Add(origin);
        return new JsonObject
        {
            ["resourceType"] = "ExplanationOfBenefit",
            ["id"] = PharmacyEobId(f),
            ["meta"] = Meta("C4BB-ExplanationOfBenefit-Pharmacy"),
            ["identifier"] = new JsonArray(new JsonObject
            {
                ["type"] = Concept(Carin + "C4BBIdentifierType", "uc", "Unique Claim ID"),
                ["system"] = RxClaimSystem,
                ["value"] = f.Claim,
            }),
            ["status"] = "active",
            ["type"] = Concept(Terminology + "claim-type", "pharmacy", "Pharmacy"),
            ["use"] = "claim",
            ["patient"] = refs.To("Patient", p.Person.Id),
            ["billablePeriod"] = new JsonObject { ["start"] = Clock.Date(f.When), ["end"] = Clock.Date(f.When) },
            ["created"] = Clock.Date(f.When),
            ["insurer"] = refs.To("Organization", c.Payer.Id, c.Payer.Name),
            ["provider"] = refs.To("Organization", f.Pharmacy.Id, f.Pharmacy.Name),
            ["payee"] = new JsonObject
            {
                ["type"] = Concept("http://terminology.hl7.org/CodeSystem/payeetype", "provider", "Provider"),
                ["party"] = refs.To("Organization", f.Pharmacy.Id, f.Pharmacy.Name),
            },
            ["outcome"] = "complete",
            ["careTeam"] = new JsonArray(new JsonObject
            {
                ["sequence"] = 1,
                ["provider"] = refs.To("Practitioner", f.Prescriber.Id),
                ["role"] = Concept(Carin + "C4BBClaimCareTeamRole", "prescribing", "Prescribing provider"),
            }),
            ["supportingInfo"] = info,
            ["insurance"] = new JsonArray(new JsonObject { ["focal"] = true, ["coverage"] = refs.To("Coverage", c.Id) }),
            ["adjudication"] = new JsonArray(Status("billingnetworkstatus", "Billing Network Status"), Status("benefitpaymentstatus", "Benefit Payment Status")),
            ["item"] = new JsonArray(new JsonObject
            {
                ["sequence"] = 1,
                ["productOrService"] = Ndc(f, f.Medication),
                ["servicedDate"] = Clock.Date(f.When),
                ["quantity"] = new JsonObject { ["value"] = f.Quantity },
                ["net"] = Money(f.GrossDue),
                ["adjudication"] = new JsonArray(
                    Adj("submitted", "Submitted Amount", f.GrossDue),
                    CarinAdj("paidtoprovider", "Paid to provider", f.PlanPaid),
                    CarinAdj("paidbypatient", "Paid by patient", f.PatientPay)),
            }),
            ["total"] = new JsonArray(
                Adj("submitted", "Submitted Amount", f.GrossDue),
                Adj("eligible", "Eligible Amount", f.GrossDue),
                CarinAdj("memberliability", "Member liability", f.PatientPay),
                CarinAdj("paidtoprovider", "Paid to provider", f.PlanPaid)),
            ["payment"] = new JsonObject
            {
                ["type"] = Concept(Carin + "C4BBPayerAdjudicationStatus", "paid", "Paid"),
                ["date"] = Clock.Date(f.When),
                ["amount"] = Money(f.PlanPaid),
            },
        };
    }

    // ───────────────────────────── notes ─────────────────────────────

    private JsonObject DocumentReference(PatientRecord p, Note n, Refs refs)
    {
        var e = n.Encounter;
        return new JsonObject
        {
            ["resourceType"] = "DocumentReference",
            ["id"] = n.Id,
            ["meta"] = Meta("us-core-documentreference"),
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = "urn:ietf:rfc:3986", ["value"] = "urn:uuid:" + n.Id }),
            ["status"] = "current",
            ["docStatus"] = "final",
            ["type"] = Concept(n.Type),
            ["category"] = new JsonArray(Concept("http://hl7.org/fhir/us/core/CodeSystem/us-core-documentreference-category", "clinical-note", "Clinical Note")),
            ["subject"] = refs.To("Patient", p.Person.Id),
            ["date"] = _clock.Fhir(n.When),
            ["author"] = new JsonArray(refs.To("Practitioner", n.Author.Id, "Dr. " + n.Author.Name)),
            ["custodian"] = refs.To("Organization", e.Organization.Id, e.Organization.Name),
            ["description"] = n.Title,
            ["content"] = new JsonArray(new JsonObject
            {
                ["attachment"] = new JsonObject
                {
                    ["contentType"] = "text/plain",
                    ["language"] = "en-US",
                    ["data"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(n.Text)),
                    ["title"] = n.Title,
                    ["creation"] = _clock.Fhir(n.When),
                },
            }),
            ["context"] = new JsonObject
            {
                ["encounter"] = new JsonArray(refs.To("Encounter", e.Id)),
                ["period"] = new JsonObject { ["start"] = _clock.Fhir(e.Start), ["end"] = _clock.Fhir(e.End) },
            },
        };
    }
}
