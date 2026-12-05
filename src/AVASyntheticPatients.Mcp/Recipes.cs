using System.ComponentModel;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace AVASyntheticPatients.Mcp;

/// <summary>
/// Saved recipes, served as MCP prompts: short step-by-step plans for what agents are often asked to do with the
/// generator, written with the real tool names and arguments. Each step that calls a tool shows the call on a line of
/// its own, "→ tool {arguments}", so an agent can follow it as it is or adapt it to its own files (the tests run every
/// recipe through the server, call by call, so a recipe that stops working fails the build).
/// </summary>
[McpServerPromptType]
public static class Recipes
{
    /// <summary>The marker that starts a step's tool call in a recipe's text.</summary>
    public const string CallMarker = "→ ";

    [McpServerPrompt(Name = "fhir_server_test_data", Title = "Test data for a FHIR server")]
    [Description("Makes a population, checks its FHIR, and writes transaction Bundles (to POST to a server) and bulk NDJSON (to $import), with a note of how to make them again.")]
    public static string FhirServerTestData(
        [Description("How many patients (default 50).")] int? patients = null,
        [Description("The seed (default 2026).")] int? seed = null,
        [Description("The folder to write (default \"synthetic/fhir-server\").")] string? folder = null)
    {
        var n = patients ?? 50;
        var f = Or(folder, "synthetic/fhir-server");
        var r = new Recipe($"Make {n} patients as test data for a FHIR server.");
        r.Step("Make them.", "generate", new { seed = seed ?? 2026, patients = n, as_of = "2026-11-30" });
        r.Step("See what's in them: conditions, visits, claims.", "summarize_population", new { });
        r.Step("Check the FHIR against R4 before writing it.", "check_output", new { formats = new[] { "fhir-transaction" } });
        r.Step("Write transaction Bundles (one per patient) and bulk NDJSON.", "write_files", new { folder = f, formats = new[] { "fhir-transaction", "ndjson" } });
        return r.Text("Say where the files are, how many resources of each kind there are, that every Bundle validated, and that the same seed and settings (in manifest.json) make the same patients again. To load: POST each transaction Bundle to the server's base URL, or $import the NDJSON.");
    }

    [McpServerPrompt(Name = "hl7_feed", Title = "An HL7 feed for an interface engine")]
    [Description("Makes ADT, ORU, VXU, SIU, ORM, DFT, RDE and MDM feeds for testing an interface engine or HL7 parser, with a look at a patient's messages.")]
    public static string Hl7Feed(
        [Description("How many patients (default 30).")] int? patients = null,
        [Description("The folder to write (default \"synthetic/hl7-feed\").")] string? folder = null)
    {
        var n = patients ?? 30;
        var f = Or(folder, "synthetic/hl7-feed");
        var r = new Recipe($"Make HL7 v2 feeds from {n} patients.");
        r.Step("Make the patients, two years of history.", "generate", new { seed = 7, patients = n, years = 2, as_of = "2026-11-30" });
        r.Step("Patients with a hospital stay, for A01 and A03.", "list_patients", new { inpatient = true, limit = 5 });
        r.Step("A patient's lab results as ORU^R01 messages.", "get_patient_as", new { patient = 1, format = "hl7-oru" });
        r.Step("And their charges as DFT^P03.", "get_patient_as", new { patient = 1, format = "hl7-dft" });
        r.Step("Check the feeds' messages.", "check_output", new { formats = new[] { "hl7" } });
        r.Step("Write them.", "write_files", new { folder = f, formats = new[] { "hl7" } });
        return r.Text("Say where the feeds are (adt, oru, vxu, siu, orm, dft, rde and mdm .hl7), how many messages of each type, and what they exercise: A04 visits and A01/A03 stays with next of kin (and a death, if any: PID-30 and discharge disposition 20), ORU panels with abnormal flags, VXU with CVX codes and lots, SIU bookings, ORM lab orders, DFT charges (the practitioner's CPT codes and the hospital's revenue codes), RDE prescriptions in RxNorm, and MDM notes. Messages are in time order across patients; segments end in CR.");
    }

    [McpServerPrompt(Name = "billing_test_cases", Title = "Claims and remittances to test billing")]
    [Description("Makes 837P and 837I claims, 277CA acknowledgments, 835 remittances (stays paid by DRG), 276/277 claim status and 278 prior authorizations, with paid, partly denied, denied and pending claims, and lists the denial cases for each reason.")]
    public static string BillingTestCases(
        [Description("How many patients (default 80).")] int? patients = null,
        [Description("The share of claims denied (default 0.15, more than usual, for testing).")] double? denial_rate = null,
        [Description("The folder to write (default \"synthetic/billing\").")] string? folder = null)
    {
        var n = patients ?? 80;
        var f = Or(folder, "synthetic/billing");
        var r = new Recipe($"Make claims and remittances from {n} patients for billing tests.");
        r.Step("Make the patients, with more denials than usual.", "generate", new { seed = 835, patients = n, years = 3, denial_rate = denial_rate ?? 0.15, as_of = "2026-11-30" });
        r.Step("Denied claims: missing information (CARC 16).", "list_claims", new { reason = "16", limit = 10 });
        r.Step("Claims billed after coverage ended (CARC 27).", "list_claims", new { reason = "27", limit = 10 });
        r.Step("Paid claims with a denied line (CARC 97, included in another service).", "list_claims", new { status = "paid", reason = "97", limit = 10 });
        r.Step("Hospital stays denied for want of a prior authorization (CARC 197).", "list_claims", new { reason = "197", limit = 10 });
        r.Step("Claims still waiting for an answer (each has a 276 and a 277 saying so).", "list_claims", new { status = "pending", limit = 10 });
        r.Step("Patients with a hospital stay: their 837I claims are paid by DRG.", "list_patients", new { inpatient = true, limit = 5 });
        r.Step("Check that every 837 adds up and every 835 balances.", "check_output", new { formats = new[] { "x12" } });
        r.Step("Write the X12 and the CSV tables (claims and claim lines to compare against).", "write_files", new { folder = f, formats = new[] { "x12", "csv" } });
        return r.Text("Say where the files are, how many claims were paid, denied and pending (and how many were the hospital's), a test case for each denial reason (claim number, patient, payer), and that csv/claims.csv, csv/claim_lines.csv and csv/prior_authorizations.csv hold the expected answers.");
    }

    [McpServerPrompt(Name = "eligibility_test_cases", Title = "Eligibility test cases")]
    [Description("Finds patients for each eligibility answer (commercial with a copay or a high deductible, Medicare, Medicaid) and shows their 270 and 271.")]
    public static string EligibilityTestCases(
        [Description("How many patients (default 100).")] int? patients = null)
    {
        var n = patients ?? 100;
        var r = new Recipe($"Find eligibility test cases among {n} patients.");
        r.Step("Make the patients.", "generate", new { seed = 271, patients = n, as_of = "2026-11-30" });
        r.Step("People on commercial plans.", "list_patients", new { insurance = "commercial", limit = 10 });
        r.Step("People on Medicare.", "list_patients", new { insurance = "medicare", limit = 5 });
        r.Step("People on Medicaid.", "list_patients", new { insurance = "medicaid", limit = 5 });
        r.Step("One patient's eligibility question.", "get_patient_as", new { patient = 1, format = "x12-270" });
        r.Step("And the payer's answer.", "get_patient_as", new { patient = 1, format = "x12-271" });
        return r.Text("List a test case for each kind of answer (active with a copay, deductible met or not, coinsurance, Medicare, Medicaid, inactive) with the patient's number, name and member ID; x12/270-*.x12 and 271-*.x12 from write_files hold them all.");
    }

    [McpServerPrompt(Name = "condition_cohort", Title = "A cohort with a condition")]
    [Description("Makes a sicker population and picks out the patients with one condition, with their records, for testing a registry, a quality measure or analytics.")]
    public static string ConditionCohort(
        [Description("The condition key (default \"diabetes\"; describe_generator lists them).")] string? condition = null,
        [Description("The folder to write (default \"synthetic/cohort\").")] string? folder = null)
    {
        var c = Or(condition, "diabetes");
        var f = Or(folder, "synthetic/cohort");
        var r = new Recipe($"Make a cohort of patients with {c}.");
        r.Step("Make adults, sicker than usual so the cohort is big enough.", "generate", new { seed = 42, patients = 150, min_age = 30, max_age = 85, illness = 1.8, as_of = "2026-11-30" });
        r.Step("Who has it.", "list_patients", new { condition = c, limit = 100 });
        r.Step("One of them, to see how their results moved with treatment.", "get_patient", new { patient = 1 });
        r.Step("Write the records as FHIR and CSV.", "write_files", new { folder = f, formats = new[] { "fhir", "csv" } });
        return r.Text("Say how many have the condition, what one record shows (onset, treatment, how the key result has moved), and where the files are. To write only the cohort, give write_files their numbers as patients.");
    }

    [McpServerPrompt(Name = "pharmacy_test_cases", Title = "Pharmacy claims to test a PBM or pharmacy system")]
    [Description("Makes NCPDP D.0 pharmacy claims and responses (paid, rejected for refill too soon or prior authorization, Part D for people on Medicare), with a look at a patient's prescriptions.")]
    public static string PharmacyTestCases(
        [Description("How many patients (default 60).")] int? patients = null,
        [Description("The folder to write (default \"synthetic/pharmacy\").")] string? folder = null)
    {
        var n = patients ?? 60;
        var f = Or(folder, "synthetic/pharmacy");
        var r = new Recipe($"Make pharmacy claims from {n} patients.");
        r.Step("Make the patients, older ones, who take more drugs.", "generate", new { seed = 340, patients = n, min_age = 40, years = 3, as_of = "2026-11-30" });
        r.Step("People with diabetes fill metformin month after month.", "list_patients", new { condition = "diabetes", limit = 5 });
        r.Step("People on Medicare: their prescriptions go to the Part D plan.", "list_patients", new { insurance = "medicare", limit = 5 });
        r.Step("A patient's B1 requests and the plan's responses.", "get_patient_as", new { patient = 1, format = "ncpdp" });
        r.Step("Check every transmission (header, NPIs, NDCs, pricing).", "check_output", new { formats = new[] { "ncpdp" } });
        r.Step("Write the NCPDP files and the CSV tables (pharmacy_claims.csv has the expected answers).", "write_files", new { folder = f, formats = new[] { "ncpdp", "csv" } });
        return r.Text("Say where the files are (a requests and a responses file per drug plan, one transmission a line), how many fills were paid, rejected (and why: 79 refill too soon, 75 prior authorization required) or paid in cash, and that csv/pharmacy_claims.csv holds each claim's amounts.");
    }

    [McpServerPrompt(Name = "check_everything", Title = "Check what the generator writes")]
    [Description("Makes a population and checks every format it writes, reporting anything that isn't sound.")]
    public static string CheckEverything(
        [Description("How many patients (default 25).")] int? patients = null)
    {
        var r = new Recipe($"Check every format for {patients ?? 25} patients.");
        r.Step("Make them.", "generate", new { seed = 1, patients = patients ?? 25, as_of = "2026-11-30" });
        r.Step("Check FHIR (collection and transaction Bundles), HL7, X12, NCPDP and C-CDA.", "check_output", new { formats = new[] { "fhir", "fhir-transaction", "hl7", "x12", "ncpdp", "cda" } });
        r.Step("And the bulk NDJSON.", "check_output", new { formats = new[] { "ndjson" } });
        r.Step("Show one patient's record beside their FHIR.", "render_view", new { patient = 1, format = "fhir" });
        return r.Text("Say how many files were checked and whether every one was sound; if anything wasn't, list the findings.");
    }

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private sealed class Recipe(string intro)
    {
        private readonly StringBuilder _text = new(intro + "\n\nFollow these steps in order. A line starting with \"" + CallMarker.Trim() + "\" is one tool call, with its arguments as JSON. If a step fails, read the error, fix the cause and carry on. Change the seeds, counts and folders to suit.\n");
        private int _number;

        public void Step(string? says, string tool, object args)
        {
            _number++;
            _text.Append('\n').Append(_number).Append('.').Append(says != null ? " " : "");
            if (says != null) _text.Append(says);
            _text.Append("\n   ");
            _text.Append(CallMarker).Append(tool).Append(' ').Append(JsonSerializer.Serialize(args, Json.Options));
        }

        public string Text(string closing) => _text.Append("\n\n").Append(closing).ToString();
    }
}
