# AVA Synthetic Patients

Makes realistic, made-up patients and writes them as the files healthcare software reads: **FHIR R4** (a Bundle per
patient, transaction Bundles, bulk NDJSON), **HL7 v2.5.1** feeds (ADT, ORU lab results, VXU vaccinations), **X12
005010** (837P claims, 835 remittances, 270/271 eligibility) and **CSV** tables. The same patient lines up in every
format: the visit in the ADT feed is the Encounter in the Bundle, the lab results in the ORU are the Observations, and
the claim in the 837 is paid (or denied) in the 835.

They aren't random rows. Each person is lived month by month: wellness visits on the pediatric schedule and then
yearly, the CDC childhood and adult vaccines and a flu shot most seasons, chronic conditions that start by age and risk
(obesity and smoking matter) and are treated, with results that move with the treatment (HbA1c falls on metformin,
blood pressure on lisinopril, LDL on atorvastatin), colds, strep, ear infections and sprains, heart attacks with an
emergency visit, a catheterization and a stent, pregnancies with prenatal visits and a delivery. Insurance changes too
(a new plan, a lapse, Medicare at 65), and it drives the claims: copays, deductibles, coinsurance, contractual
adjustments, payments by check each week, denials (missing information, not medically necessary, bundled services, no
authorization, billed after coverage ended) and claims still waiting for an answer.

**The same settings always make the same people**, and patient 7 is the same patient whether you make 10 or 10,000, so
test data can be made again from a seed instead of being kept. Everything the writers produce is **checked**: FHIR
against the official R4 definitions and invariants, HL7 messages' structure and values, and X12 envelopes, counts,
hierarchies, NPI check digits and money (every 837 claim adds up to its lines; every 835 balances to the cent).

It's the companion to AVA's explorers and claims tools ([FHIR Explorer](https://github.com/Harlock123/AVAFHIRExplorer),
[HL7 Explorer](https://github.com/Harlock123/AVAHL7Explorer), [X12 Explorer](https://github.com/Harlock123/X12_820Explorer),
[Claim Scrubber](https://github.com/Harlock123/AVAClaimScrubber), [Remittance](https://github.com/Harlock123/AVARemittance),
[Eligibility](https://github.com/Harlock123/AVAEligibility)): something safe to open in them. It has an **AI Chat** (F12)
and an **MCP server**, so Claude or a model on your own computer can make "50 diabetics on Medicare" or "claims denied
for every reason" and write them where you want.

![The Patient tab: a made-up patient's insurance, problems, medications, vaccines and claims, their visits, and their HbA1c, blood pressure, creatinine and eGFR over ten years](Screenshots/main-window.png)

## Download

Builds for Windows, macOS and Linux (Intel/AMD and ARM) are on the
[latest release](https://github.com/Harlock123/AVASyntheticPatients/releases/tag/latest). Unzip or untar and run
`AVASyntheticPatients` (`AVASyntheticPatients.exe` on Windows); nothing else needs installing.

## Using it

Set who you want on the left and press **Generate** (Ctrl+G):

| Setting | What it does |
|---|---|
| Seed | The same seed and settings make the same people. **New** picks another. |
| Patients | 1 to 100,000 (100 take a moment; 10,000 a few seconds). |
| Youngest, Oldest | The ages, spread as a population's are: as many young as middle-aged, fewer old. |
| State | Where they live: OR, WA, CA, TX, NY, IL, FL, OH, GA or MA (their ZIP codes, area codes and time zone; towns and streets are made up). |
| As of, Years | The generator's "today" and how many years of visits, results and claims each record holds (problems and drugs from before are kept). |
| Illness | Chronic conditions at typical US rates (1×), or more or fewer. |
| Medicaid %, Uninsured %, Denied % | The insurance mix under 65 (everyone 65 and over has Medicare), and how often payers deny claims. |

Then:

- **Population**: everyone, found by name or MRN, by a condition, or by insurance.
- **Patient**: the record (who they are, insurance over time, problems, medications, allergies, vaccines, claims), their
  visits with what each was billed and whether it was paid, and every test with two or more results as a trend graph
  (reference range shaded, out-of-range values in orange).
- **Output**: that patient as any format: `fhir`, `fhir-transaction`, `ndjson`, `hl7-adt`, `hl7-oru`, `hl7-vxu`,
  `x12-837`, `x12-835`, `x12-270`, `x12-271` or `csv`.
- **Checks**: makes everything the ticked formats would write and checks it.
- **Statistics**: ages, each chronic condition's prevalence among adults, insurance, visits, records, claims, denials
  by reason, and money charged, allowed, paid and left to patients.

**Write Files…** (Ctrl+S) writes the ticked formats into a new folder (`synthetic-seed2026-250`) inside the one you
choose, with `manifest.json` holding the settings that make them again. It never writes into a folder that has
anything in it. File › Save Settings keeps the settings; Open Settings makes the same people again.

![The Population tab: 250 made-up patients with their ages, MRNs, insurance and active problems](Screenshots/population.png)

![The Statistics tab: ages, chronic conditions among adults, insurance, visits, records, claims, denials by reason and money](Screenshots/statistics.png)

## What it writes

```
synthetic-seed2026-250/
  fhir/               a collection Bundle per patient (Brown_Maria_3f2a9c1d.json), with the practitioners,
                      organizations and payers they refer to, so each stands alone
  fhir-transactions/  the same as transaction Bundles (PUT Type/id for each resource), ready to POST to a server
  ndjson/             bulk data: Patient.ndjson, Encounter.ndjson, Observation.ndjson… as $export writes it
  hl7/                adt.hl7 (A04 visits, A01/A03 hospital stays), oru.hl7 (lab panels), vxu.hl7 (vaccines),
                      each a feed in time order across everyone, segments ending in CR
  x12/                837P-<payer>.x12, 835-<payer>.x12, 270-<payer>.x12, 271-<payer>.x12 for each payer
  csv/                patients, coverages, encounters, conditions, observations, medications, immunizations,
                      allergies, procedures, claims, claim_lines (every row carries the patient's id)
  manifest.json       the settings, the formats and the files
```

**FHIR R4**: Patient (with US Core race, ethnicity and birth sex), Practitioner, Organization (providers and payers),
Coverage, Encounter, Condition (problem-list items and encounter diagnoses, with SNOMED CT and ICD-10-CM),
Observation (vital signs with blood pressure as components, labs with reference ranges and interpretations, smoking
status, PHQ-9), DiagnosticReport, MedicationRequest (RxNorm), Immunization (CVX, with lot numbers), AllergyIntolerance,
Procedure, Claim and ExplanationOfBenefit (with adjudication, and denial reasons as X12 CARCs).

![The Output tab: a patient as a FHIR collection Bundle](Screenshots/fhir.png)

**HL7 v2.5.1**: MSH, EVN, PID (MRN, name, birth date, sex, race, address, phone and e-mail, language, marital status,
SSN, ethnicity), PV1 (patient class, location, attending doctor with NPI, visit number, financial class, admit and
discharge times), DG1, IN1; ORC, OBR and OBX (LOINC, UCUM units, ranges, H/L/N flags); RXA and RXR (CVX, lot,
administering provider).

![The Output tab: a patient's lab results as HL7 ORU^R01 messages](Screenshots/hl7.png)

**X12 005010**: 837P (005010X222A1) with billing and rendering providers, subscribers, diagnoses (HI), service lines
and pointers; 835 (005010X221A1), one transaction set for each payment (a payer's weekly check to one provider), with
CLP, SVC, CAS (contractual, copay, deductible, coinsurance and denials), AMT allowed amounts and MA130 remarks;
270/271 (005010X279A1) eligibility for each member as of the generator's today: active with the plan, copay,
deductible (and what's left of it, from the claims), coinsurance, or inactive when coverage ended. The interchange is
marked as test data (ISA15 `T`).

![The Output tab: a patient's 835 remittances, with contractual, deductible and copay adjustments](Screenshots/x12.png)

### The codes

Real code systems, so the data exercises real lookups: SNOMED CT and ICD-10-CM for conditions, LOINC for labs, vital
signs and surveys, RxNorm for drugs, CVX for vaccines, CPT/HCPCS numbers on claims (the descriptions are the
generator's own words), X12 claim adjustment reason codes, NUCC provider taxonomy, and CDC race and ethnicity codes.
eGFR is computed with the CKD-EPI 2021 equation.

### Made up, and safe to share

Names are common American first names and surnames; towns and streets are invented; ZIP codes have the state's real
first three digits; phone numbers are in 555-0100 to 555-0199, the range kept for fiction; Social Security numbers
start with 9, which is never issued; NPIs have valid check digits but belong to no one; Medicare numbers have the
MBI's format; e-mail addresses are at example.com. Payers are invented (Bluepine Health Plan, Harborstone
Insurance, Northvale Mutual Health), apart from the programs' own names (Medicare Part B, the state's Medicaid).

## Checks

![The Checks tab: 143 files checked, every one sound](Screenshots/checks.png)

**Checks** (or `--check` on the command line, or `check_output` for agents) makes every file and checks it:

- **FHIR**: each Bundle (and each NDJSON file) against the R4 definitions with AVA FHIR Explorer's validator: unknown
  elements, cardinality, value formats, required value sets, reference targets, Bundle rules, and the
  specification's invariants.
- **HL7 v2**: MSH (encoding characters, version, time stamp, unique control IDs), the segments each message type needs,
  PID's MRN, name, birth date and sex, OBX after its OBR with numeric values for NM and final status, RXA's CVX code
  and completion status.
- **X12**: the ISA's fixed width, GS/GE and ISA/IEA control numbers and counts, every SE's segment count, the HL
  hierarchy, every NPI's check digit, every 837 claim's total against its lines and diagnosis pointers, and every 835:
  each line's charge less payment equal to its adjustments, each claim's totals against its lines and its patient
  responsibility, and the payment (BPR) against its claims.

## The command line

```bash
AVASyntheticPatients --seed 2026 --patients 500                  # the window, starting with these people
AVASyntheticPatients --generate out/ --seed 2026 --patients 500 --as-of 2026-11-30 --formats fhir,hl7,x12 --check
```

`--generate FOLDER` makes the population, checks it with `--check` (and writes nothing, exiting 1, if anything isn't
sound), writes the files into the new folder and exits: for build pipelines and test fixtures. It takes
`--seed --patients --min-age --max-age --as-of --years --state --medicaid-share --uninsured-share --denial-rate
--illness --formats`.

## AI: the chat and agents

![The AI Chat on a local model: asked for Medicare claims denied of every kind, it makes 200 patients, lists the denied claims, checks the X12 and shows a remittance](Screenshots/ai-chat.png)

**The AI Chat** (F12, or AI › AI Chat) docks on the right: "make 50 patients with diabetes on Medicare", "find me a
claim denied for no authorization", "write FHIR transaction Bundles for a test server", "which of these patients had a
heart attack?". The model uses the same tools outside agents get, shows you what it means by selecting patients and
tabs in the window, and says the seed that makes its patients again. Each tool call shows in the panel as it happens.
The **Timeline** lists each reply that changed the window or wrote files; **Undo this reply** puts the population and
view back (files it wrote are kept).

Setup… chooses the model: **Claude** with your Anthropic API key, a model server on your computer or network that
speaks the same API (**LM Studio**, **Ollama**), or any **OpenAI-compatible** server (LM Studio, Ollama, vLLM,
llama.cpp, OpenAI, a company gateway). For a small local model, tick **Core tools only** (10 tools in place of 20).
Everything here is made up, so there's nothing to keep from the model.

![Setup: the chat's model and server](Screenshots/ai-chat-setup.png)

**Agents outside the program.** Claude Code, Claude Desktop or any MCP client can work with the open window: turn on
AI › Allow AI Agents (MCP), then, for Claude Code:

```bash
claude mcp add avasyntheticpatients -- /path/to/AVASyntheticPatients --mcp --attach
```

Without `--attach`, `AVASyntheticPatients --mcp --root FOLDER [--seed N --patients N]` is a server with no window that
writes into that folder. AI › Connect an Agent also opens a network door (MCP over HTTP, port **8782**, with an access
token; or `AVASyntheticPatients --mcp --http 8782` headless, the token from `--token` or
`AVASYNTHETICPATIENTS_MCP_TOKEN`). `AVASyntheticPatients --mcp --help` lists the options.

**The tools** (20). They only make populations, read them, select things in the window, and write new files into new
folders inside the working folder.

| Group | Tools |
|---|---|
| The generator | `describe_generator` (settings, conditions and their codes, formats), `generate`, `summarize_population` |
| Patients and claims | `list_patients` (by condition, insurance, age, sex, claim status, hospital stays), `get_patient`, `get_patient_as` (any format), `list_claims` (by status, denial reason, payer) |
| Files | `check_output`, `write_files` |
| The view | `render_view` (a picture of a patient beside a format), `get_view`, `show_in_view` |
| Working in steps | `batch`, `get_recording`, `save_steps` and `run_steps` (a session's calls kept with `${parameters}`), `checkpoint`, `diff`, `render_checkpoint`, `restore_checkpoint` (they remember the population as well as the view) |

**Recipes** (MCP prompts, 6): test data for a FHIR server, an HL7 feed for an interface engine, claims and remittances
to test billing (a case for each denial reason), eligibility test cases, a cohort with a condition, and checking
everything the generator writes. The tests run every one, call by call.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build AVASyntheticPatients.slnx
dotnet run --project src/AVASyntheticPatients
dotnet run --project src/AVASyntheticPatients -- --generate /tmp/synthetic --patients 50 --check
dotnet test AVASyntheticPatients.slnx
```

## Testing

The tests make populations and check that they look like one (prevalence of the common conditions among adults, ages,
unique ids, nothing before birth or after today), that lives hang together (metformin from the day diabetes is
diagnosed, HbA1c falling on it, Medicare from the 65th birthday month, a newborn's vaccines, a heart attack's stay and
stent, global obstetric billing, no amoxicillin for the penicillin-allergic), that claims add up line by line and
denials follow their rules, that every FHIR Bundle validates against R4, every HL7 feed and X12 file passes its checks
(and that the checks catch a broken 835, a wrong count and a bad NPI), that the same settings make the same files;
the window, headless; every MCP tool through a real MCP client; every recipe; the chat on scripted fakes of both model
APIs; and the pipe and network doors.

```bash
SYNTH_SHOTS=/tmp/shots dotnet test --filter Screenshots                            # the README's pictures
SYNTH_LIVE_SERVER=http://localhost:11434 SYNTH_LIVE_MODEL=qwen3:1.7b dotnet test --filter LiveModelTests
```

## Project structure

- `src/AVASyntheticPatients.Core`: the generator (`Generator`, a patient's life in `Life`; `Codes`, `Places`,
  `Settings`, `Population`, `Model`), the writers (`Writers/`: `FhirWriter`, `Hl7Writer`, `X12Writer`, `CsvWriter`,
  `Clock`), `Output` (formats, files, the manifest), `Checks`, `Statistics`, `GenerateCommand`.
- `src/AVASyntheticPatients.Fhir`: AVA FHIR Explorer's R4 definitions, FHIRPath engine and validator, which the checks
  use.
- `src/AVASyntheticPatients.Mcp`: the MCP server: its tools (`PatientTools*.cs`), recipes, the working folder,
  hosting, the pipe and network doors and the `--mcp` command line.
- `src/AVASyntheticPatients`: the window (`MainWindow*.cs`), the trend and bar charts (`Graphs`), the output view and
  the agents' pictures (`RawText`), and `Agents/`: the AI Chat and the doors.
- `tests/AVASyntheticPatients.Tests`: xUnit v3, with Avalonia.Headless for the window.

## Licence

MIT. See [LICENSE](LICENSE). The FHIR R4 definitions are HL7's, published under CC0. LOINC codes are from LOINC
(Regenstrief Institute); SNOMED CT codes are used as identifiers only; CPT numbers appear on claims without their
descriptions.
