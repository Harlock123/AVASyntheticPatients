using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AVASyntheticPatients.Core;

/// <summary>A clinical note: a progress note for a visit, a discharge summary for a stay.</summary>
public sealed record Note(string Id, Encounter Encounter, Code Type, string Title, Practitioner Author, DateTime When, string Text, bool Rewritten)
{
    public bool IsDischargeSummary => Type == Codes.DischargeSummary;
}

/// <summary>
/// The notes of a record, written from it by templates (so the same record always has the same notes): a progress
/// note for each visit (SOAP: what they came for, the measurements and results, the assessment, the plan) and a
/// discharge summary for each hospital stay. An agent may rewrite a note in its own words (<see
/// cref="PatientRecord.NoteTexts"/>), which then replaces the template's.
/// </summary>
public static class Notes
{
    public static IEnumerable<Note> For(PatientRecord p, DateTime asOf)
    {
        foreach (var e in p.Encounters)
        {
            if (e.Kind == EncounterKind.Immunization) continue;
            var discharge = e.IsInpatient;
            var type = discharge ? Codes.DischargeSummary : Codes.ProgressNote;
            var title = discharge ? "Discharge summary" : e.Kind switch
            {
                EncounterKind.Wellness => "Preventive visit note", EncounterKind.Emergency => "Emergency department note", EncounterKind.Urgent => "Urgent care note",
                EncounterKind.Behavioral => "Counselling session note", EncounterKind.Outpatient => "Procedure note", EncounterKind.Prenatal => "Prenatal visit note", _ => "Office visit note",
            };
            var when = discharge ? e.End : e.End.AddMinutes(30);
            var rewritten = p.NoteTexts.TryGetValue(e.VisitNumber, out var own);
            yield return new Note(Id(e), e, type, title, e.Practitioner, when, rewritten ? own! : discharge ? Discharge(p, e) : Progress(p, e, title), rewritten);
        }
    }

    /// <summary>The note of one visit, by visit number.</summary>
    public static Note? Of(PatientRecord p, string visit, DateTime asOf) => For(p, asOf).FirstOrDefault(n => n.Encounter.VisitNumber == visit);

    /// <summary>A note's id: made from its visit's, so it's the same every time.</summary>
    public static string Id(Encounter e)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("note:" + e.Id));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x40);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash, bigEndian: true).ToString();
    }

    private static string D(DateTime t) => t.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static string T(DateTime t) => t.ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture);

    private static string V(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    private static string Header(PatientRecord p, Encounter e, string title)
    {
        var who = p.Person;
        return $"""
            {title.ToUpperInvariant()}
            Patient: {who.Given} {who.Middle} {who.Family}   Date of birth: {who.BirthDate.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)}   MRN: {who.Mrn}
            Visit: {e.VisitNumber}   {e.Organization.Name}
            Clinician: {e.Practitioner.Name}, {e.Practitioner.Specialty}

            """;
    }

    private static string Progress(PatientRecord p, Encounter e, string title)
    {
        var sb = new StringBuilder(Header(p, e, title));
        var person = p.Person;
        var age = person.AgeOn(DateOnly.FromDateTime(e.Start));
        var sex = person.Sex == Sex.Female ? (age < 18 ? "girl" : "woman") : (age < 18 ? "boy" : "man");
        var problems = p.Conditions.Where(c => c.Chronic && c.Category == null && c.ActiveOn(e.Start) && c.Encounter != e).Select(c => c.Snomed.Display.ToLowerInvariant()).Distinct().ToList();
        var meds = p.Medications.Where(m => m.ActiveOn(e.Start) && m.Encounter != e).Select(m => m.Drug.Display).Distinct().ToList();
        var allergies = p.Allergies.Where(a => a.Recorded <= e.Start).Select(a => $"{a.Substance.Display} ({a.Reaction.Display.ToLowerInvariant()})").ToList();
        var reason = e.Kind switch
        {
            EncounterKind.Wellness => "a preventive visit",
            EncounterKind.Prenatal => "routine prenatal care",
            EncounterKind.Behavioral => "a counselling session",
            _ => (e.Reason?.Display ?? e.Type.Display).ToLowerInvariant(),
        };
        sb.AppendLine($"Date of service: {T(e.Start)}");
        sb.AppendLine();
        sb.AppendLine("SUBJECTIVE");
        sb.AppendLine($"{age}-year-old {sex} seen for {reason}.{(problems.Count > 0 ? $" History of {Join(problems)}." : "")}");
        sb.AppendLine($"Current medications: {(meds.Count > 0 ? string.Join("; ", meds) : "none")}.");
        sb.AppendLine($"Allergies: {(allergies.Count > 0 ? string.Join("; ", allergies) : "no known allergies")}.");
        if (p.Person.Household.Members.Count > 1 && age < 18) sb.AppendLine($"Accompanied by a parent.");
        sb.AppendLine();

        sb.AppendLine("OBJECTIVE");
        var obs = p.Observations.Where(o => o.Encounter == e).ToList();
        var vitals = new List<string>();
        if (obs.FirstOrDefault(o => o.Components.Count == 2) is { } bp) vitals.Add($"BP {V(bp.Components[0].Value)}/{V(bp.Components[1].Value)} mmHg");
        void Vital(Test t, string label, string unit)
        {
            if (obs.FirstOrDefault(o => o.Code == t.Code && o.Value != null) is { } o) vitals.Add($"{label} {V(o.Value!.Value)}{unit}");
        }
        Vital(Codes.HeartRate, "HR", "/min");
        Vital(Codes.Temperature, "Temp", " °C");
        Vital(Codes.OxygenSaturation, "SpO2", "%");
        Vital(Codes.Weight, "Weight", " kg");
        Vital(Codes.Bmi, "BMI", "");
        sb.AppendLine(vitals.Count > 0 ? $"Vitals: {string.Join(", ", vitals)}." : "Vitals: not taken.");
        foreach (var o in obs.Where(o => o.Category == "survey" && o.Value != null)) sb.AppendLine($"{Short(o.Code.Display)}: {V(o.Value!.Value)}.");
        var answers = obs.Where(o => o.Category == "survey" && o.Answer != null).ToList();
        if (answers.Count > 0) sb.AppendLine($"Social needs screening: {string.Join("; ", answers.Select(o => $"{Short(o.Code.Display)}: {o.Answer!.Display}"))}.");
        foreach (var r in p.Reports.Where(r => r.Encounter == e))
            sb.AppendLine($"{Short(r.Panel.Display)}: {string.Join(", ", r.Results.Select(o => $"{Short(o.Code.Display)} {V(o.Value!.Value)} {o.Unit}{(o.Interpretation is "H" or "L" ? $" ({o.Interpretation})" : "")}"))}.");
        foreach (var x in p.Procedures.Where(x => x.Encounter == e)) sb.AppendLine($"Performed: {x.Code.Display.ToLowerInvariant()}.");
        sb.AppendLine();

        sb.AppendLine("ASSESSMENT");
        var i = 0;
        foreach (var d in e.Diagnoses) sb.AppendLine($"{++i}. {d.Display} ({d.Value})");
        sb.AppendLine();

        sb.AppendLine("PLAN");
        var plan = new List<string>();
        foreach (var m in p.Medications.Where(m => m.Encounter == e)) plan.Add($"Start {m.Drug.Display}: {m.Dosage.TrimEnd('.')}.");
        foreach (var v in p.Immunizations.Where(v => v.Encounter == e)) plan.Add($"Given {v.Vaccine.Display} vaccine, lot {v.Lot}.");
        if (p.Reports.Any(r => r.Encounter == e)) plan.Add("Results reviewed with the patient.");
        if (e.Kind == EncounterKind.Wellness) plan.Add("Return in one year for the next preventive visit.");
        else if (e.Diagnoses.Any(d => p.Conditions.Any(c => c.Chronic && c.Icd10 == d))) plan.Add("Follow up as scheduled for the conditions above.");
        else if (e.Kind is EncounterKind.Urgent or EncounterKind.Emergency or EncounterKind.Office) plan.Add("Return if not improving or if symptoms worsen.");
        if (plan.Count == 0) plan.Add("Continue current care.");
        foreach (var line in plan) sb.AppendLine($"- {line}");
        sb.AppendLine();
        sb.Append($"Electronically signed by {e.Practitioner.Name} on {D(e.End)}.");
        return sb.ToString();
    }

    private static string Discharge(PatientRecord p, Encounter e)
    {
        var sb = new StringBuilder(Header(p, e, "Discharge summary"));
        var days = Math.Max(1, (int)Math.Round((e.End.Date - e.Start.Date).TotalDays));
        sb.AppendLine($"Admitted: {T(e.Start)}   Discharged: {T(e.End)}   Length of stay: {days} day{(days == 1 ? "" : "s")}");
        sb.AppendLine();
        sb.AppendLine("REASON FOR ADMISSION");
        sb.AppendLine($"{e.Reason?.Display ?? e.Diagnoses.FirstOrDefault()?.Display ?? "Admission"}.");
        sb.AppendLine();
        sb.AppendLine("HOSPITAL COURSE");
        var troponin = p.Observations.Where(o => o.Code == Codes.Troponin.Code && o.When <= e.Start && o.When > e.Start.AddDays(-1)).Select(o => o.Value).FirstOrDefault();
        sb.AppendLine(e.Drg?.Value switch
        {
            "322" => $"Presented to the emergency department with chest pain{(troponin is { } tn ? $"; troponin I was {V(tn)} ng/mL" : "")}. An electrocardiogram and labs were consistent with a non-ST elevation myocardial infarction. Underwent left heart catheterization with placement of a drug-eluting stent in one coronary artery without complication. Started on dual antiplatelet therapy, a beta blocker and a statin.",
            "066" => "Presented to the emergency department with sudden weakness and difficulty speaking. CT of the head showed no hemorrhage; the diagnosis was an ischemic stroke. Managed on the medical floor with neurology following; antiplatelet therapy and a statin were started. Swallowing was evaluated before eating.",
            "522" => "Presented after a fall at home with right hip pain and inability to bear weight. X-ray showed a femoral neck fracture. Underwent hemiarthroplasty of the right hip. Mobilized with physical therapy from the first day after surgery; pain controlled with oral medication.",
            "807" => "Admitted in labor at term. Uncomplicated spontaneous vaginal delivery of a single live infant. Recovery was routine; breastfeeding established.",
            "795" => "Term infant born by vaginal delivery. Newborn examination normal; feeding well, voiding and stooling. Hearing screen and newborn screening done; hepatitis B vaccine offered.",
            "331" => "Admitted for planned resection of a colon cancer found at colonoscopy. Underwent sigmoid colectomy with primary anastomosis. Diet advanced as tolerated; return of bowel function by the third day.",
            "708" => "Admitted for planned laparoscopic radical prostatectomy for prostate cancer. The procedure was uncomplicated. Discharged with a urinary catheter, to be removed at the urology follow-up.",
            _ => "Admitted for care and treated as described below.",
        });
        sb.AppendLine();
        sb.AppendLine("DISCHARGE DIAGNOSES");
        var i = 0;
        foreach (var d in e.Diagnoses) sb.AppendLine($"{++i}. {d.Display} ({d.Value})");
        var procedures = p.Procedures.Where(x => x.Encounter == e).ToList();
        if (procedures.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("PROCEDURES");
            foreach (var x in procedures) sb.AppendLine($"- {x.Code.Display} ({D(x.When)})");
        }
        sb.AppendLine();
        sb.AppendLine("DISCHARGE MEDICATIONS");
        var meds = p.Medications.Where(m => m.Start <= e.End && (m.Stopped == null || m.Stopped > e.End)).ToList();
        if (meds.Count == 0) sb.AppendLine("None.");
        foreach (var m in meds) sb.AppendLine($"- {m.Drug.Display}: {m.Dosage.TrimEnd('.')}.");
        sb.AppendLine();
        sb.AppendLine("DISPOSITION");
        sb.AppendLine(e.DischargeStatus switch
        {
            "20" => $"The patient died on {T(e.End)}. The family was present and was informed.",
            "03" => "Discharged to a skilled nursing facility for rehabilitation.",
            "06" => "Discharged home with home health services.",
            _ => "Discharged home in stable condition.",
        });
        if (e.DischargeStatus != "20")
        {
            sb.AppendLine();
            sb.AppendLine("FOLLOW-UP");
            sb.AppendLine($"See {p.Pcp.Name} within two weeks{(e.Practitioner != p.Pcp && e.Practitioner.Specialty is not ("Hospitalist" or "Pediatrics") ? $", and {e.Practitioner.Name} ({e.Practitioner.Specialty})" : "")}.");
        }
        sb.AppendLine();
        sb.Append($"Electronically signed by {e.Practitioner.Name} on {D(e.End)}.");
        return sb.ToString();
    }

    private static string Join(List<string> items) => items.Count switch { 1 => items[0], 2 => $"{items[0]} and {items[1]}", _ => string.Join(", ", items[..^1]) + ", and " + items[^1] };

    /// <summary>A LOINC display shortened for a note: "Hemoglobin A1c/Hemoglobin.total in Blood" → "Hemoglobin A1c".</summary>
    private static string Short(string display)
    {
        var s = display;
        foreach (var cut in new[] { " [", " in Serum", " in Blood", " in Urine", "/Hemoglobin", " by ", " - " })
            if (s.IndexOf(cut, StringComparison.Ordinal) is var i and > 0) s = s[..i];
        return s.Replace("Total score", "Score", StringComparison.Ordinal);
    }
}
