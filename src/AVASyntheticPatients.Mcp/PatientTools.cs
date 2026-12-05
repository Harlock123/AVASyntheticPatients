using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AVASyntheticPatients.Core;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AVASyntheticPatients.Mcp;

/// <summary>
/// The MCP tools: what an agent can do with the generator. It makes a population (the same settings always give the
/// same people), looks at it (statistics, patients found by what they have, one patient's record, that patient as
/// FHIR, HL7 v2, X12 or CSV), checks what the writers produce, and writes the files into a new folder inside the
/// working folder. Everything is made up, so nothing needs hiding. Failures come back as MCP tool errors
/// (<see cref="McpException"/>) that say what to do instead.
/// </summary>
/// <remarks>Parameter names are the JSON names agents see, hence snake_case. Patients count from 1.</remarks>
public sealed partial class PatientTools(IExplorerHost host)
{
    private readonly Workspace _files = new(() => host.Root);

    /// <summary>The most patients, claims or findings a call lists.</summary>
    public const int MaxResults = 500;

    /// <summary>The longest text get_patient_as returns; longer goes to a file with write_files.</summary>
    public const int MaxText = 60_000;

    private const string PatientHelp = "The patient's number in the population, from 1 (list_patients gives them).";

    // ───────────────────────────── the generator ─────────────────────────────

    [McpServerTool(Name = "describe_generator", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("What the generator makes and how: its settings and their defaults, the conditions it gives people (with their SNOMED CT and ICD-10-CM codes), the formats it writes, and the code systems it uses. Start here.")]
    public Task<string> DescribeGenerator(CancellationToken cancel = default) =>
        Plain("described the generator", () =>
        {
            var d = new Settings();
            return new JsonObject
            {
                ["settings"] = new JsonObject
                {
                    ["seed"] = $"Any whole number (default {d.Seed}). The same seed and settings always make the same people; patient 7 is the same whether 10 or 10,000 are made.",
                    ["patients"] = $"How many, 1 to 100,000 (default {d.Patients}).",
                    ["min_age"] = "The youngest, in years (default 0).",
                    ["max_age"] = "The oldest (default 90). Ages are spread as a population's are: as many young as middle-aged, fewer old.",
                    ["as_of"] = "The generator's today, YYYY-MM-DD (default: today). Nothing is later.",
                    ["years"] = $"Years of visits, results and claims in each record, 1 to 30 (default {d.Years}). Problems and drugs from before are kept.",
                    ["state"] = $"Where people live: {string.Join(", ", Places.States.Keys)} (default {d.State}). Its ZIP codes and area codes; towns and streets are made up.",
                    ["medicaid_share"] = $"The share under 65 on Medicaid (default {d.MedicaidShare}); children twice as likely.",
                    ["uninsured_share"] = $"The share under 65 with no insurance (default {d.UninsuredShare}).",
                    ["denial_rate"] = $"The share of claims payers deny in whole or part (default {d.DenialRate}), beyond those for lapsed coverage.",
                    ["illness"] = "How sick people are: 1 is typical US rates, 2 doubles every chronic condition, 0.5 halves them.",
                },
                ["conditions"] = new JsonArray(Codes.All.Select(k => (JsonNode)new JsonObject
                {
                    ["key"] = k.Key, ["snomed"] = $"{k.Snomed.Value} {k.Snomed.Display}", ["icd10"] = $"{k.Icd10.Value} {k.Icd10.Display}", ["chronic"] = k.Chronic,
                }).ToArray()),
                ["life"] = "People live in households (singles, couples, families, single parents, older people) that share an address, a family name, means and an employer's plan with a subscriber and dependents; a household's children are born to its mother, so her delivery and the baby's newborn stay match. Each person is lived month by month: wellness visits on the pediatric schedule then yearly, CDC childhood and adult vaccines and a flu shot most seasons, chronic conditions starting by age and risk (obesity, smoking, food insecurity) and followed up with labs that move with treatment (HbA1c falls on metformin, blood pressure on lisinopril, LDL on atorvastatin), anxiety and depression with screening scores, alcohol use found by AUDIT-C, opioid dependence treated with buprenorphine, cancers of the breast, colon and prostate found by mammograms, colonoscopies and PSA tests (or symptoms, later) and treated with surgery, Alzheimer's disease, colds, strep, ear infections, sprains and broken wrists, heart attacks, strokes and broken hips with emergency visits and hospital stays, and pregnancies. Social needs (food, housing, transport) are screened for and change care. People die at rates that rise with age and illness, and nothing happens after. Insurance changes (a new plan, a lapse, Medicare and Part D at 65) and drives claims (the practitioner's and the hospital's, stays paid by DRG), prior authorizations, payments, deductibles, copays and denials; prescriptions are filled at a pharmacy and billed to the drug plan. Every visit has a note.",
                ["formats"] = new JsonObject(Output.Formats.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
                ["format_parts"] = new JsonObject(Output.Parts.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonObject(kv.Value.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Description)))))),
                ["choosing_parts"] = "A format can be narrowed to some of its file types, written \"x12:834,837P\" (or \"x12:834+837P\"): only the X12 834 and 837P files. \"x12\" alone is every X12 file type.",
                ["patient_views"] = new JsonArray(Output.Views.Select(v => (JsonNode)v).ToArray()),
                ["code_systems"] = "SNOMED CT and ICD-10-CM (conditions), ICD-10-PCS (hospital procedures), MS-DRG v42.1, LOINC (labs, vital signs, surveys, social needs, notes), RxNorm and NDC (drugs), CVX (vaccines), CPT/HCPCS numbers and UB-04 revenue codes (claims), X12 CARCs (denials), NCPDP reject codes, NUCC taxonomy, CDC race and ethnicity. FHIR resources claim US Core 6.1 and CARIN Blue Button 2.0 profiles; C-CDA documents are R2.1.",
                ["made_up"] = "Every person, identifier, address and record is made up: names are common ones, towns and streets invented, phones in 555-0100 to 555-0199, Social Security numbers start with 9 (never issued), NPIs have valid check digits but belong to no one.",
            };
        }, cancel);

    [McpServerTool(Name = "generate", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Makes a population and makes it the current one (the window shows it). Every setting is optional; describe_generator explains them. The same settings always make the same people. Returns the population's statistics.")]
    public async Task<string> Generate(
        [Description("The seed: any whole number. Default 1.")] int? seed = null,
        [Description("How many patients, 1 to 100,000. Default 100.")] int? patients = null,
        [Description("The youngest age. Default 0.")] int? min_age = null,
        [Description("The oldest age. Default 90.")] int? max_age = null,
        [Description("The generator's today, YYYY-MM-DD. Default: today.")] string? as_of = null,
        [Description("Years of history in each record, 1 to 30. Default 10.")] int? years = null,
        [Description("The US state: OR, WA, CA, TX, NY, IL, FL, OH, GA or MA. Default OR.")] string? state = null,
        [Description("The share under 65 on Medicaid, 0 to 1. Default 0.18.")] double? medicaid_share = null,
        [Description("The share under 65 uninsured, 0 to 1. Default 0.06.")] double? uninsured_share = null,
        [Description("The share of claims denied, 0 to 0.5. Default 0.06.")] double? denial_rate = null,
        [Description("How sick: 1 typical, 2 twice the chronic conditions, 0.5 half. Default 1.")] double? illness = null,
        CancellationToken cancel = default)
    {
        Settings s;
        try
        {
            var d = new Settings();
            s = d with
            {
                Seed = seed ?? d.Seed, Patients = patients ?? d.Patients, MinAge = min_age ?? d.MinAge, MaxAge = max_age ?? d.MaxAge,
                AsOf = as_of is { Length: > 0 } ? DateOnly.ParseExact(as_of.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture) : d.AsOf,
                Years = years ?? d.Years, State = (state ?? d.State).Trim().ToUpperInvariant(), MedicaidShare = medicaid_share ?? d.MedicaidShare,
                UninsuredShare = uninsured_share ?? d.UninsuredShare, DenialRate = denial_rate ?? d.DenialRate, Illness = illness ?? d.Illness,
            };
            if (s.Problem() is { } problem) throw new ArgumentException(problem);
        }
        catch (FormatException)
        {
            throw new McpException($"as_of \"{as_of}\" isn't a date written YYYY-MM-DD.");
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message);
        }
        var population = await Task.Run(() => Generator.Generate(s, cancel: cancel), cancel).ConfigureAwait(false);
        await Run($"made {s.Patients:N0} patients (seed {s.Seed})", session => { session.Use(population); return true; }, cancel).ConfigureAwait(false);
        var o = Stats(population);
        o["note"] = "This is now the current population: the other tools work on it, and the window shows it.";
        return o.ToJsonString(Json.Options);
    }

    [McpServerTool(Name = "summarize_population", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("The current population's statistics: its settings, ages, sexes, households, deaths, each long-term condition's prevalence (all, and among adults, to compare with US rates), social needs found, insurance, visits by kind, results, drugs, vaccines, events (births, heart attacks, strokes, fractures, cancers), notes, claims by status (and the hospital's), denials by reason, prior authorizations, prescriptions filled, and what was charged, allowed, paid and left to patients.")]
    public Task<string> SummarizePopulation(CancellationToken cancel = default) => Answer("summarized the population", Stats, cancel);

    private static JsonObject Stats(Population population)
    {
        var st = Statistics.Of(population);
        string Money(decimal d) => d.ToString("N2", CultureInfo.InvariantCulture);
        return new JsonObject
        {
            ["settings"] = JsonSerializer.SerializeToNode(population.Settings),
            ["patients"] = st.Patients,
            ["female"] = st.Female,
            ["households"] = st.Households,
            ["deaths"] = st.Deaths,
            ["ages"] = new JsonObject(st.Ages.Select(a => KeyValuePair.Create(a.Band, (JsonNode?)a.Count))),
            ["conditions"] = new JsonArray(st.Conditions.Select(c => (JsonNode)new JsonObject
            {
                ["condition"] = c.Condition.Key, ["active"] = c.Active, ["adults_with_it"] = c.AdultsWithIt, ["adult_prevalence"] = Math.Round(c.AdultShare * 100, 1) + "%",
            }).ToArray()),
            ["social_needs"] = new JsonObject(st.SocialNeeds.Select(n => KeyValuePair.Create(n.Need.Key, (JsonNode?)n.Count))),
            ["insurance_today"] = new JsonObject(st.Payers.Select(p => KeyValuePair.Create(p.Payer, (JsonNode?)p.Count))),
            ["visits"] = new JsonObject(st.Encounters.Select(e => KeyValuePair.Create(e.Kind.ToString().ToLowerInvariant(), (JsonNode?)e.Count))),
            ["observations"] = st.Observations,
            ["medications"] = st.Medications,
            ["immunizations"] = st.Immunizations,
            ["events"] = new JsonObject(st.Events.Select(e => KeyValuePair.Create(e.Event.ToLowerInvariant().Replace(' ', '_'), (JsonNode?)e.Count))),
            ["notes"] = st.Notes,
            ["claims"] = new JsonObject(st.Claims.Select(c => KeyValuePair.Create(c.Status.ToString().ToLowerInvariant(), (JsonNode?)c.Count))),
            ["hospital_claims"] = st.HospitalClaims,
            ["prior_authorizations"] = st.Authorizations,
            ["prescriptions_filled"] = new JsonObject(st.Fills.Select(f => KeyValuePair.Create(f.Status, (JsonNode?)f.Count))),
            ["denials"] = new JsonObject(st.Denials.Select(d => KeyValuePair.Create(d.Reason, (JsonNode?)d.Count))),
            ["lines_denied_on_paid_claims"] = st.LinesDenied,
            ["money"] = new JsonObject
            {
                ["charged"] = Money(st.Charged), ["allowed"] = Money(st.Allowed), ["paid"] = Money(st.Paid), ["patients_owe"] = Money(st.PatientOwes), ["drug_plans_paid"] = Money(st.PharmacyPaid),
            },
        };
    }

    // ───────────────────────────── patients ─────────────────────────────

    [McpServerTool(Name = "list_patients", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Finds patients in the current population by what they are and have, to pick test cases: \"a diabetic on Medicare\", \"a child with asthma\", \"someone with a denied claim\". Each with their number, name, age, sex, MRN, insurance today, active problems and how many visits and claims.")]
    public Task<string> ListPatients(
        [Description("Has this condition active today (describe_generator lists the keys: diabetes, hypertension, asthma…), or has ever had an acute one (nstemi, strep, pregnancy…). Optional.")] string? condition = null,
        [Description("Insured today by: medicare, medicaid, commercial, uninsured, or a payer's name. Optional.")] string? insurance = null,
        [Description("At least this age. Optional.")] int? min_age = null,
        [Description("At most this age. Optional.")] int? max_age = null,
        [Description("female or male. Optional.")] string? sex = null,
        [Description("Only patients with a claim in this state: denied, pending or paid. Optional.")] string? claim = null,
        [Description("Only patients with a hospital stay. Optional.")] bool? inpatient = null,
        [Description("Only patients who died (true), or who are alive (false). Optional.")] bool? deceased = null,
        [Description("How many to list at most. Default 50.")] int limit = 50,
        CancellationToken cancel = default) =>
        Answer("listed patients", population =>
        {
            var today = population.Settings.AsOf;
            var asOf = population.AsOf;
            IEnumerable<PatientRecord> found = population.Patients;
            if (condition is { Length: > 0 })
            {
                var k = Codes.All.FirstOrDefault(x => x.Key.Equals(condition.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"\"{condition}\" isn't a condition key. They are {string.Join(", ", Codes.All.Select(x => x.Key))}.");
                found = found.Where(p => p.Conditions.Any(c => c.Snomed == k.Snomed && (!k.Chronic || c.ActiveOn(asOf))));
            }
            if (insurance is { Length: > 0 })
            {
                var want = insurance.Trim();
                found = found.Where(p => p.CoverageOn(today) is var c && (want.ToLowerInvariant() switch
                {
                    "uninsured" or "none" or "self-pay" => c == null,
                    "medicare" => c?.Payer.Kind == PayerKind.Medicare,
                    "medicaid" => c?.Payer.Kind == PayerKind.Medicaid,
                    "commercial" => c?.Payer.Kind == PayerKind.Commercial,
                    _ => c != null && c.Payer.Name.Contains(want, StringComparison.OrdinalIgnoreCase),
                }));
            }
            if (min_age is { } lo) found = found.Where(p => p.Person.AgeOn(today) >= lo);
            if (max_age is { } hi) found = found.Where(p => p.Person.AgeOn(today) <= hi);
            if (sex is { Length: > 0 })
            {
                var female = sex.Trim().ToLowerInvariant() switch { "female" or "f" => true, "male" or "m" => false, _ => throw new ArgumentException("sex is female or male.") };
                found = found.Where(p => p.Person.Sex == (female ? Sex.Female : Sex.Male));
            }
            if (claim is { Length: > 0 })
            {
                var status = Enum.TryParse<ClaimStatus>(claim.Trim(), true, out var x) ? x : throw new ArgumentException("claim is denied, pending or paid.");
                found = found.Where(p => p.Claims.Any(c => c.Status == status));
            }
            if (inpatient == true) found = found.Where(p => p.Encounters.Any(e => e.IsInpatient));
            if (deceased is { } dead) found = found.Where(p => (p.Person.Deceased != null) == dead);
            var list = found.ToList();
            return new JsonObject
            {
                ["count"] = list.Count,
                ["patients"] = new JsonArray(list.Take(Math.Clamp(limit, 1, MaxResults)).Select(p => (JsonNode)Brief(population, p)).ToArray()),
            };
        }, cancel);

    private static JsonObject Brief(Population population, PatientRecord p) => new()
    {
        ["patient"] = p.Number,
        ["name"] = p.Person.Name,
        ["age"] = p.Person.AgeOn(population.Settings.AsOf),
        ["sex"] = p.Person.Sex.ToString().ToLowerInvariant(),
        ["mrn"] = p.Person.Mrn,
        ["insurance"] = p.Person.Deceased is { } died ? $"died {died:yyyy-MM-dd}" : p.CoverageOn(population.Settings.AsOf)?.Payer.Name ?? "uninsured",
        ["problems"] = new JsonArray(p.ActiveProblems(population.AsOf).Select(c => (JsonNode)c.Snomed.Display).ToArray()),
        ["visits"] = p.Encounters.Count,
        ["claims"] = p.Claims.Count,
    };

    [McpServerTool(Name = "get_patient", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("One patient's record: who they are and their household, their insurance over time (and whose plan it is), problems (active and past) and social needs, drugs, allergies, vaccines, their latest results and how each test has moved, their most recent visits, prior authorizations, prescriptions filled, and their claims (the practitioner's and the hospital's) with what was paid or why it was denied.")]
    public Task<string> GetPatient(
        [Description(PatientHelp)] int patient,
        [Description("How many of the latest visits and claims to list. Default 10.")] int recent = 10,
        CancellationToken cancel = default) =>
        Answer("read a patient", population =>
        {
            var p = population.Patient(patient);
            var asOf = population.AsOf;
            var person = p.Person;
            string T(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var o = Brief(population, p);
            o["id"] = person.Id;
            o["born"] = T(person.BirthDate.ToDateTime(TimeOnly.MinValue));
            o["address"] = $"{person.Address.Line}, {person.Address.City}, {person.Address.State} {person.Address.Zip}";
            o["phone"] = person.Phone;
            o["race"] = person.Race.Display;
            o["ethnicity"] = person.Ethnicity.Display;
            o["smoking"] = p.SmokingStatus.Display;
            o["pcp"] = $"Dr. {p.Pcp.Name} ({p.Pcp.Specialty}), {p.Clinic.Name}";
            if (person.Deceased is { } died) o["died"] = died.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            var h = person.Household;
            o["household"] = new JsonObject
            {
                ["kind"] = h.Kind, ["income"] = h.Income.ToString().ToLowerInvariant(),
                ["members"] = new JsonArray(h.Members.Select(m => (JsonNode)$"{m.Name}, {m.Role}, born {m.BirthDate:yyyy-MM-dd}{(m.Index == person.MemberIndex ? " (this patient)" : m.Number is { } n && n <= population.Patients.Count ? $" (patient {n})" : "")}").ToArray()),
            };
            o["coverages"] = new JsonArray(p.Coverages.Select(c => (JsonNode)$"{c.Payer.Name} {c.Plan}, member {c.MemberId}{(c.Subscriber is { } s ? $" ({c.Relationship} of {s.Name}, subscriber {c.SubscriberId})" : "")}, {c.Start:yyyy-MM-dd} to {(c.End is { } e ? e.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "now")}").ToArray());
            o["conditions"] = new JsonArray(p.Conditions.Where(c => c.Chronic || c.ActiveOn(asOf) || Codes.Kind(c.Snomed) is { } k && k.Key is "nstemi" or "pregnancy" or "stroke" or "hip-fracture")
                .Select(c => (JsonNode)$"{c.Snomed.Display} ({c.Icd10.Value}) from {T(c.Onset)}{(c.Resolved is { } r && r <= asOf ? $" to {T(r)}" : "")}").ToArray());
            o["acute_illnesses"] = p.Conditions.Count(c => !c.Chronic);
            o["medications"] = new JsonArray(p.Medications.Where(m => !m.Course || m.ActiveOn(asOf)).Select(m => (JsonNode)$"{m.Drug.Display} ({m.StatusOn(asOf)}) from {T(m.Start)}").ToArray());
            o["allergies"] = new JsonArray(p.Allergies.Select(a => (JsonNode)$"{a.Substance.Display}: {a.Reaction.Display} ({a.Criticality})").ToArray());
            o["vaccines"] = new JsonArray(p.Immunizations.GroupBy(i => i.Vaccine.Display).Select(g => (JsonNode)$"{g.Key} ×{g.Count()} (last {T(g.Max(i => i.When))})").ToArray());
            o["results"] = new JsonArray(p.Observations.Where(x => x.Value != null && x.Category is "laboratory" or "survey")
                .GroupBy(x => x.Code.Display).Select(g =>
                {
                    var series = g.OrderBy(x => x.When).ToList();
                    var last = series[^1];
                    return (JsonNode)$"{g.Key}: {last.Value} {last.Unit} on {T(last.When)}{(last.Interpretation is "H" or "L" ? $" ({last.Interpretation})" : "")}{(series.Count > 1 ? $"; first {series[0].Value} on {T(series[0].When)}, {series.Count} results" : "")}";
                }).ToArray());
            var bp = p.Observations.Where(x => x.Code == Codes.BloodPressure).OrderBy(x => x.When).ToList();
            if (bp.Count > 0) o["blood_pressure"] = $"{bp[^1].Components[0].Value}/{bp[^1].Components[1].Value} mmHg on {T(bp[^1].When)}, {bp.Count} readings";
            o["recent_visits"] = new JsonArray(p.Encounters.TakeLast(Math.Clamp(recent, 1, 100)).Select(e => (JsonNode)new JsonObject
            {
                ["visit"] = e.VisitNumber, ["date"] = T(e.Start), ["kind"] = e.Kind.ToString().ToLowerInvariant(), ["type"] = e.Type.Display,
                ["diagnoses"] = string.Join(", ", e.Diagnoses.Select(d => d.Value)), ["billed"] = string.Join(", ", e.Lines.Select(l => l.Service.Value)),
                ["hospital_billed"] = e.FacilityLines.Count == 0 ? null : string.Join(", ", e.FacilityLines.Select(l => l.Hcpcs is { } x ? $"{l.Revenue}/{x.Value}" : l.Revenue)) + (e.Drg is { } drg ? $"; DRG {drg.Value}" : ""),
                ["where"] = e.Organization.Name, ["who"] = "Dr. " + e.Practitioner.Name,
            }).ToArray());
            o["claims"] = new JsonArray(p.Claims.TakeLast(Math.Clamp(recent, 1, 100)).Select(c => (JsonNode)new JsonObject
            {
                ["claim"] = c.Number, ["type"] = c.Institutional ? "institutional" : "professional", ["date"] = T(c.Encounter.Start), ["payer"] = c.Coverage.Payer.Name, ["status"] = c.Status.ToString().ToLowerInvariant(),
                ["charged"] = c.Charge, ["paid"] = c.PaidAmount, ["patient_owes"] = c.PatientResponsibility,
                ["denied"] = c.DenialReason is { } d ? $"CO-{d} {Codes.Denials.GetValueOrDefault(d, "")}" : c.Lines.SelectMany(l => l.Adjustments).FirstOrDefault(a => a.Group == "CO" && a.Reason != Codes.Contractual) is { } a ? $"a line: CO-{a.Reason} {Codes.Denials.GetValueOrDefault(a.Reason, "")}" : null,
            }).ToArray());
            o["prior_authorizations"] = new JsonArray(p.Authorizations.Select(x => (JsonNode)$"{x.Number}: {(x.Category == "AR" ? "admission" : "service " + x.Service?.Value)} on {T(x.Encounter.Start)}, {x.Coverage.Payer.Name}, {(x.Decision == "A1" ? "certified" : x.Decision)}").ToArray());
            var filled = p.Fills.Where(f => f.Status != "rejected").ToList();
            o["prescriptions_filled"] = new JsonObject
            {
                ["fills"] = filled.Count, ["cash"] = filled.Count(f => f.Status == "cash"), ["rejected_first"] = p.Fills.Count(f => f.Status == "rejected"),
                ["drugs"] = string.Join(", ", filled.GroupBy(f => f.Medication.Drug.Display).Select(g => $"{g.Key} ×{g.Count()}")),
            };
            o["totals"] = $"{p.Encounters.Count} visits, {p.Observations.Count} observations, {p.Reports.Count} lab reports, {p.Claims.Count} claims, {p.Fills.Count} pharmacy claims, {Notes.For(p, asOf).Count()} notes";
            return o;
        }, cancel);

    [McpServerTool(Name = "get_patient_as", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("One patient as a file would hold them: fhir (a collection Bundle), fhir-transaction, ndjson; hl7-adt, hl7-oru, hl7-vxu, hl7-siu, hl7-orm, hl7-dft, hl7-rde, hl7-mdm (their messages, a segment per line); x12-837 (professional claims), x12-837i (hospital claims), x12-277ca, x12-835, x12-270, x12-271, x12-276, x12-277, x12-278, x12-834; ncpdp (pharmacy claims and responses); cda (their latest C-CDA document); notes (their notes as text); or csv (their rows in every table). Long ones are cut short: write_files writes them whole.")]
    public Task<string> GetPatientAs(
        [Description(PatientHelp)] int patient,
        [Description("One of describe_generator's patient_views: fhir, hl7-adt, hl7-mdm, x12-837, x12-837i, x12-835, x12-278, x12-834, ncpdp, cda, notes, csv and the rest.")] string format,
        CancellationToken cancel = default) =>
        Answer("read a patient's file", population =>
        {
            var text = Output.ForPatient(population, population.Patient(patient), format);
            var o = new JsonObject { ["patient"] = patient, ["format"] = format.Trim().ToLowerInvariant(), ["length"] = text.Length };
            if (text.Length > MaxText)
            {
                o["text"] = text[..MaxText];
                o["note"] = $"Cut short at {MaxText:N0} of {text.Length:N0} characters. write_files with patients [{patient}] writes it whole.";
            }
            else o["text"] = text;
            return o;
        }, cancel);

    [McpServerTool(Name = "list_claims", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Claims across the current population, to find test cases for billing and remittance work: by status (paid, denied, pending), by denial reason (a CARC: 16, 27, 50, 97, 197), by payer. Each with its patient, date, payer, charge, payment and why it was denied.")]
    public Task<string> ListClaims(
        [Description("paid, denied or pending. Optional.")] string? status = null,
        [Description("Only claims with this denial reason code (CARC), on the claim or a line: 16, 27, 50, 97 or 197. Optional.")] string? reason = null,
        [Description("Only this payer (part of its name: Medicare, Bluepine…). Optional.")] string? payer = null,
        [Description("How many to list at most. Default 50.")] int limit = 50,
        CancellationToken cancel = default) =>
        Answer("listed claims", population =>
        {
            var claims = population.Patients.SelectMany(p => p.Claims.Select(c => (p, c)));
            if (status is { Length: > 0 })
            {
                var s = Enum.TryParse<ClaimStatus>(status.Trim(), true, out var x) ? x : throw new ArgumentException("status is paid, denied or pending.");
                claims = claims.Where(t => t.c.Status == s);
            }
            if (reason is { Length: > 0 })
            {
                var carc = reason.Trim().Replace("CO-", "", StringComparison.OrdinalIgnoreCase);
                claims = claims.Where(t => t.c.AllAdjustments.Any(a => a.Reason == carc && a.Group == "CO"));
            }
            if (payer is { Length: > 0 }) claims = claims.Where(t => t.c.Coverage.Payer.Name.Contains(payer.Trim(), StringComparison.OrdinalIgnoreCase));
            var list = claims.ToList();
            return new JsonObject
            {
                ["count"] = list.Count,
                ["claims"] = new JsonArray(list.Take(Math.Clamp(limit, 1, MaxResults)).Select(t => (JsonNode)new JsonObject
                {
                    ["claim"] = t.c.Number, ["type"] = t.c.Institutional ? "institutional" : "professional", ["patient"] = t.p.Number, ["name"] = t.p.Person.Name, ["date"] = t.c.Encounter.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["payer"] = t.c.Coverage.Payer.Name, ["member_id"] = t.c.Coverage.MemberId, ["status"] = t.c.Status.ToString().ToLowerInvariant(),
                    ["charged"] = t.c.Charge, ["paid"] = t.c.PaidAmount, ["check"] = t.c.Status == ClaimStatus.Pending ? null : t.c.Check,
                    ["adjustments"] = string.Join(", ", t.c.AllAdjustments.Where(a => a.Reason != Codes.Contractual).GroupBy(a => $"{a.Group}-{a.Reason}").Select(g => $"{g.Key} {g.Sum(a => a.Amount):0.00}")),
                }).ToArray()),
            };
        }, cancel);

    // ───────────────────────────── notes ─────────────────────────────

    [McpServerTool(Name = "get_note", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("A patient's notes: with no visit, the list of them (visit number, date, kind, whether rewritten); with a visit number, that note's text and the facts of the visit it was written from, to rewrite it in a clinician's own words with write_note. Every visit (but a vaccine-only one) has a progress note, every hospital stay a discharge summary.")]
    public Task<string> GetNote(
        [Description(PatientHelp)] int patient,
        [Description("The visit's number (V…), from this list or get_patient. Omit it to list the patient's notes.")] string? visit = null,
        CancellationToken cancel = default) =>
        Answer("read a note", population =>
        {
            var p = population.Patient(patient);
            if (visit is not { Length: > 0 })
                return new JsonObject
                {
                    ["patient"] = patient,
                    ["notes"] = new JsonArray(Notes.For(p, population.AsOf).Select(n => (JsonNode)new JsonObject
                    {
                        ["visit"] = n.Encounter.VisitNumber, ["date"] = n.When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["kind"] = n.Title, ["rewritten"] = n.Rewritten,
                    }).ToArray()),
                };
            var note = Notes.Of(p, visit.Trim(), population.AsOf) ?? throw new ArgumentException($"Patient {patient} has no note for visit \"{visit}\" (get_note with no visit lists them).");
            return new JsonObject
            {
                ["patient"] = patient, ["visit"] = note.Encounter.VisitNumber, ["kind"] = note.Title, ["author"] = "Dr. " + note.Author.Name,
                ["date"] = note.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), ["rewritten"] = note.Rewritten, ["text"] = note.Text,
            };
        }, cancel);

    [McpServerTool(Name = "write_note", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Replaces a visit's note with your own words (a fuller history, a clinician's voice), keeping to the facts get_note gives: no new diagnoses, drugs or results. The note then goes out as written in every format that carries notes (FHIR DocumentReference, HL7 MDM, C-CDA, the notes CSV). Empty text puts the generator's note back. Rewritten notes are part of the population until it's made again.")]
    public Task<string> WriteNote(
        [Description(PatientHelp)] int patient,
        [Description("The visit's number (V…).")] string visit,
        [Description("The note's new text, plain, with line breaks; or empty to put the generator's back.")] string text,
        CancellationToken cancel = default) =>
        Answer("wrote a note", population =>
        {
            var p = population.Patient(patient);
            var key = visit.Trim();
            if (Notes.Of(p, key, population.AsOf) == null) throw new ArgumentException($"Patient {patient} has no note for visit \"{visit}\" (get_note with no visit lists them).");
            if (string.IsNullOrWhiteSpace(text)) p.NoteTexts.Remove(key);
            else if (text.Length > 20_000) throw new ArgumentException("A note is at most 20,000 characters.");
            else p.NoteTexts[key] = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
            return new JsonObject { ["patient"] = patient, ["visit"] = key, ["rewritten"] = p.NoteTexts.ContainsKey(key), ["length"] = p.NoteTexts.GetValueOrDefault(key)?.Length ?? 0 };
        }, cancel);

    // ───────────────────────────── checks and files ─────────────────────────────

    [McpServerTool(Name = "check_output", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Makes the files for the current population (or some patients) without writing them, and checks them: FHIR against the R4 definitions and invariants, HL7 v2 structure and values (every message type), X12 envelopes, counts, HL hierarchy, NPIs and money (837P and 837I claims add up; every 835 balances, by line or, for a DRG-paid stay, by claim; 834 members are complete; 277CA totals agree), NCPDP transmissions (header, NPIs, NDCs, pricing that adds up) and C-CDA documents (header, templates, required sections). Returns each file with its findings; none means it's sound.")]
    public Task<string> CheckOutput(
        [Description("The formats to check: fhir, fhir-transaction, ndjson, hl7, x12, ncpdp, cda, each whole or narrowed to some file types (\"x12:834,837P\", \"hl7:adt\"; describe_generator lists them). Default all but ndjson (which is checked a type at a time and is slow on big populations).")] List<string>? formats = null,
        [Description("Only these patients (their numbers). Default: everyone.")] List<int>? patients = null,
        CancellationToken cancel = default) =>
        Answer("checked the output", population =>
        {
            var chosen = patients is { Count: > 0 } ? patients.Select(population.Patient).ToList() : null;
            var want = formats is { Count: > 0 } ? formats : ["fhir", "fhir-transaction", "hl7", "x12", "ncpdp", "cda"];
            var files = new JsonArray();
            var total = 0;
            var findings = 0;
            foreach (var f in Output.Files(population, Output.Without(want, "csv"), chosen))
            {
                cancel.ThrowIfCancellationRequested();
                total++;
                var found = Output.Check(f).ToList();
                findings += found.Count;
                if (found.Count > 0)
                    files.Add(new JsonObject { ["file"] = f.Path, ["findings"] = found.Count, ["first"] = new JsonArray(found.Take(10).Select(x => (JsonNode)$"{x.Where}: {x.Text}").ToArray()) });
            }
            return new JsonObject
            {
                ["files_checked"] = total,
                ["findings"] = findings,
                ["files_with_findings"] = files,
                ["verdict"] = findings == 0 ? "Every file checked is sound." : $"{findings} findings in {files.Count} files.",
            };
        }, cancel);

    [McpServerTool(Name = "write_files", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false)]
    [Description("Writes the current population (or some patients) as files into a new folder inside the working folder: fhir/ (a Bundle per patient), fhir-transactions/, ndjson/ (bulk data by resource type), hl7/ (ADT, ORU, VXU, SIU, ORM, DFT, RDE and MDM feeds), x12/ (837P, 837I, 277CA, 835, 270/271, 276/277, 278 and 834 per payer), ncpdp/ (pharmacy claims and responses per drug plan), cda/ (C-CDA documents per patient), csv/ (tables), and manifest.json with the settings that make them again. Never writes into a folder that has anything in it.")]
    public Task<string> WriteFiles(
        [Description("The new folder, relative to the working folder: \"synthetic/clinic-100\".")] string folder,
        [Description("The formats: fhir, fhir-transaction, ndjson, hl7, x12, ncpdp, cda, csv, each whole or narrowed to some file types: \"x12:834,837P\" writes only the X12 834 and 837P files, \"csv:patients+claims\" two tables (describe_generator lists them). Default all.")] List<string>? formats = null,
        [Description("Only these patients (their numbers). Default: everyone.")] List<int>? patients = null,
        [Description("X12 as one file per transaction (x12/834.x12) with every payer's interchange in it, in place of a file per transaction and payer (x12/834-SYNBP1.x12, the default, as trading partners exchange them).")] bool x12_one_file = false,
        CancellationToken cancel = default) =>
        Answer("wrote files", population =>
        {
            var full = _files.Resolve(folder);
            var chosen = patients is { Count: > 0 } ? patients.Select(population.Patient).ToList() : null;
            var want = formats is { Count: > 0 } ? formats : [.. Output.Formats.Keys];
            var written = Output.Write(population, full, want, chosen, cancel, x12_one_file);
            foreach (var f in written) _files.Wrote(Path.Combine(full, f));
            return new JsonObject
            {
                ["folder"] = _files.Relative(full),
                ["files"] = written.Count,
                ["by_kind"] = new JsonObject(written.GroupBy(f => f.Contains('/', StringComparison.Ordinal) ? f[..f.IndexOf('/')] : "manifest").Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Count()))),
                ["first"] = new JsonArray(written.Take(20).Select(f => (JsonNode)f).ToArray()),
            };
        }, cancel);

    // ───────────────────────────── the view ─────────────────────────────

    [McpServerTool(Name = "render_view", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("A picture of a patient as the window shows them: their summary beside their record in a format (fhir, hl7-oru, x12-835…). Use it to show the person a patient.")]
    public async Task<CallToolResult> RenderView(
        [Description(PatientHelp)] int patient,
        [Description("The format beside the summary. Default fhir.")] string format = "fhir",
        [Description("Scale, from 0.5 to 2. Default 1.")] double scale = 1,
        CancellationToken cancel = default)
    {
        if (scale is < 0.5 or > 2) throw new McpException("scale is from 0.5 to 2.");
        var population = await Current(cancel).ConfigureAwait(false);
        ViewPicture view;
        try
        {
            view = await Task.Run(() => Picture(population, patient, format), cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not McpException and not OperationCanceledException)
        {
            throw new McpException(Explain(e), e);
        }
        var png = await Run("looked at a patient", _ => host.Painter.Picture(view, scale), cancel).ConfigureAwait(false);
        return new CallToolResult { Content = [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = view.Title }] };
    }

    /// <summary>What render_view draws: a patient's summary lines and the start of their record in a format.</summary>
    internal static ViewPicture Picture(Population population, int patient, string format)
    {
        var p = population.Patient(patient);
        var asOf = population.AsOf;
        var lines = new List<string>
        {
            $"{p.Person.Sex}, {p.Person.AgeOn(population.Settings.AsOf)}, born {p.Person.BirthDate:yyyy-MM-dd}, MRN {p.Person.Mrn}",
            $"{p.CoverageOn(population.Settings.AsOf)?.Payer.Name ?? "Uninsured"} · Dr. {p.Pcp.Name}, {p.Clinic.Name}",
        };
        lines.AddRange(p.ActiveProblems(asOf).Select(c => "Problem: " + c.Snomed.Display));
        lines.AddRange(p.Medications.Where(m => m.ActiveOn(asOf) && !m.Course).Select(m => "Takes: " + m.Drug.Display));
        lines.Add($"{p.Encounters.Count} visits, {p.Claims.Count} claims, {p.Observations.Count} observations");
        var text = Output.ForPatient(population, p, format);
        return new ViewPicture($"Patient {p.Number}: {p.Person.Name} · {format}", lines, text.Length > 8000 ? text[..8000] : text, ["Synthetic: every person and record here is made up."]);
    }

    [McpServerTool(Name = "get_view", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("What the person is looking at in the window: the population's settings, the patient selected, the tab, and on the Output tab the format.")]
    public async Task<string> GetView(CancellationToken cancel = default)
    {
        var (view, population) = await Run("looked at the view", s => (s.View, s.Population), cancel).ConfigureAwait(false);
        var o = new JsonObject
        {
            ["live"] = host.Live,
            ["tab"] = view.Tab,
            ["patient"] = view.Patient > 0 ? view.Patient : null,
            ["format"] = view.Format,
            ["population"] = population == null ? null : JsonSerializer.SerializeToNode(population.Settings),
        };
        if (population != null && view.Patient > 0 && view.Patient <= population.Patients.Count) o["name"] = population.Patient(view.Patient).Person.Name;
        if (population == null) o["note"] = "No population yet: generate makes one.";
        else if (!host.Live) o["note"] = "There's no window (this is the headless server); show_in_view remembers a view for render_checkpoint.";
        return o.ToJsonString(Json.Options);
    }

    [McpServerTool(Name = "show_in_view", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Selects a patient and a tab in the window (population, patient, output, checks or statistics), and on the Output tab a format, so the person sees what you're talking about. Changes only what the window shows.")]
    public async Task<string> ShowInView(
        [Description(PatientHelp + " 0 for none.")] int patient = 0,
        [Description("population, patient, output, checks or statistics. Default patient.")] string tab = "patient",
        [Description("On the output tab: the format (fhir, hl7-oru, x12-835…). Optional.")] string? format = null,
        CancellationToken cancel = default)
    {
        var t = tab.Trim().ToLowerInvariant();
        if (!ViewState.Tabs.Contains(t)) throw new McpException($"tab is one of {string.Join(", ", ViewState.Tabs)}.");
        if (format is { Length: > 0 } && !Output.Views.Contains(format.Trim().ToLowerInvariant())) throw new McpException($"format is one of {string.Join(", ", Output.Views)}.");
        var population = await Current(cancel).ConfigureAwait(false);
        if (patient < 0 || patient > population.Patients.Count) throw new McpException($"There are {population.Patients.Count} patients; {patient} isn't one.");
        return await Run("showed a patient", s =>
        {
            s.Show(new ViewState(patient, t, format?.Trim().ToLowerInvariant()));
            return new JsonObject { ["shown"] = patient, ["tab"] = t, ["format"] = format, ["live"] = host.Live }.ToJsonString(Json.Options);
        }, cancel).ConfigureAwait(false);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    /// <summary>The current population, or an error saying how to make one.</summary>
    private async Task<Population> Current(CancellationToken cancel) =>
        await Run("read the population", s => s.Population, cancel).ConfigureAwait(false)
        ?? throw new McpException("There's no population yet. Call generate (with a seed and a number of patients) first; the window's Generate button makes one too.");

    /// <summary>Runs a call on the current population (off the window's thread) and answers in JSON.</summary>
    private async Task<string> Answer(string action, Func<Population, JsonObject> work, CancellationToken cancel)
    {
        var population = await Current(cancel).ConfigureAwait(false);
        try
        {
            var result = await Task.Run(() => work(population), cancel).ConfigureAwait(false);
            await Run(action, _ => true, cancel).ConfigureAwait(false);
            return result.ToJsonString(Json.Options);
        }
        catch (Exception e) when (e is not McpException and not OperationCanceledException)
        {
            throw new McpException(Explain(e), e);
        }
    }

    /// <summary>A call that needs no population.</summary>
    private async Task<string> Plain(string action, Func<JsonObject> work, CancellationToken cancel)
    {
        var result = work();
        await Run(action, _ => true, cancel).ConfigureAwait(false);
        return result.ToJsonString(Json.Options);
    }

    private async Task<T> Run<T>(string action, Func<IExplorerSession, T> work, CancellationToken cancel)
    {
        try
        {
            return await host.RunAsync(action, work, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not McpException and not OperationCanceledException)
        {
            throw new McpException(Explain(e), e);
        }
    }

    internal static string Explain(Exception e) => e switch
    {
        ArgumentException or InvalidOperationException or FormatException or NotSupportedException or IOException
            or UnauthorizedAccessException or ExplorerBusyException or JsonException or KeyNotFoundException => e.Message,
        _ => $"Something went wrong ({e.GetType().Name}): {e.Message}",
    };
}
