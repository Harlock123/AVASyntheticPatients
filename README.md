# AVA Synthetic Patients

Makes realistic, made-up patients and writes them as the files healthcare software reads:

- **FHIR R4**: a Bundle per patient, transaction Bundles and bulk NDJSON, claiming the **US Core 6.1** and **CARIN Blue
  Button 2.0** profiles.
- **HL7 v2.5.1** feeds: ADT, ORU lab results, VXU vaccinations, SIU scheduling, ORM lab orders, DFT charges, RDE
  prescriptions and MDM notes.
- **X12 005010**: 837P and 837I claims, 277CA acknowledgments, 835 remittances, 270/271 eligibility, 276/277 claim
  status, 278 prior authorization and 834 enrollment.
- **NCPDP D.0** pharmacy claims and responses.
- **C-CDA R2.1** discharge summaries and progress notes.
- **CSV** tables.

The same patient lines up in every format: the visit in the ADT feed is the Encounter in the Bundle and the C-CDA
document's encounter, the lab results in the ORU are the Observations, the hospital stay's 837I is the one the 278
authorized and the 835 paid by its DRG, and the prescription in the RDE is filled in the NCPDP claim.

They aren't random rows. People live in **households**: singles, couples, families, single parents and older people
who share an address, a family name, their means and an employer's plan with a subscriber and dependents. A
household's children are born to its mother, so her delivery and the baby's newborn stay are the same day. Each person
is lived month by month:

- **Routine care**: wellness visits on the pediatric schedule then yearly, and the CDC childhood and adult vaccines,
  with a flu shot most seasons.
- **Chronic conditions** that start by age and risk (obesity, smoking, food insecurity) and are treated, with results
  that move with the treatment: HbA1c falls on metformin, blood pressure on lisinopril, LDL on atorvastatin.
- **The mind and substance use**: depression and anxiety with PHQ-9 and GAD-7 scores, alcohol use found by AUDIT-C
  screening with a brief intervention, opioid dependence treated with buprenorphine and drug screens, and counselling
  sessions.
- **Cancers** of the breast, colon and prostate, found by mammograms, colonoscopies and PSA tests (or by symptoms a year
  or two later) and treated with surgery, with oncology follow-up.
- **Alzheimer's disease**, with MoCA scores and donepezil.
- **Acute illness and injury**: colds, strep, ear infections, sprains and broken wrists.
- **Emergencies**: heart attacks, strokes and broken hips, each with an emergency visit and a hospital stay.
- **Pregnancies**, with prenatal visits and a delivery.
- **Social needs**: food, housing and transport, screened for with the AHC tool, recorded as Z-coded health concerns,
  and changing care (missed follow-ups, emergency visits, worse diabetes).
- **Death**, at rates that rise with age and illness, at home or at the end of a stay, after which nothing happens.

Insurance changes too: a new plan, a lapse, Medicare and a Part D plan at 65. It drives the claims:

- the practitioner's and the hospital's claims, stays paid by their DRG;
- prior authorizations, with denials when one is missing;
- copays, deductibles (Medicare Part A's for a stay), coinsurance and contractual adjustments, paid by check each week;
- denials, and claims still waiting for an answer;
- prescriptions filled at a pharmacy and billed to the drug plan, some rejected first.

**Every visit has a note**: a progress note, or a discharge summary for a stay. An AI agent can rewrite any note in its
own words, and the rewritten note then goes out in every format that carries notes.

**The same settings always make the same people**, and patient 7 is the same patient whether you make 10 or 10,000, so
test data can be made again from a seed instead of being kept. Everything the writers produce is **checked** (see
[Checks](#checks)).

It's the companion to AVA's explorers and claims tools ([FHIR Explorer](https://github.com/Harlock123/AVAFHIRExplorer),
[HL7 Explorer](https://github.com/Harlock123/AVAHL7Explorer), [X12 Explorer](https://github.com/Harlock123/X12_820Explorer),
[Claim Scrubber](https://github.com/Harlock123/AVAClaimScrubber), [Remittance](https://github.com/Harlock123/AVARemittance),
[Eligibility](https://github.com/Harlock123/AVAEligibility)): something safe to open in them. It has an **AI Chat** (F12)
and an **MCP server**, so Claude or a model on your own computer can make "50 diabetics on Medicare" or "claims denied
for every reason" and write them where you want.

![The Patient tab: a made-up patient's household, insurance, problems, medications, vaccines and claims, their visits, and their results over ten years](Screenshots/main-window.png)

## Download

Builds for Windows, macOS and Linux (Intel/AMD and ARM) are on the
[latest release](https://github.com/Harlock123/AVASyntheticPatients/releases/latest); nothing else needs installing.
Unzip or untar it, then:

- **Windows:** run `AVASyntheticPatients.exe`.
- **macOS:** open `AVASyntheticPatients.app` (drag it to Applications if you like). It opens as an app, with its icon in
  Finder and the Dock. It isn't signed with a developer certificate, so the first time, right-click it and choose
  **Open** (or run `xattr -dr com.apple.quarantine AVASyntheticPatients.app`).
- **Linux:** run `./AVASyntheticPatients`. To put it in the app launcher (Omarchy's included) with its icon, run
  `./AVASyntheticPatients install-desktop` once, and again if you move it; `./AVASyntheticPatients uninstall-desktop`
  takes it out. It writes `~/.local/share/applications/avasyntheticpatients.desktop` and the icon, and needs no root.

On macOS the command line (`--generate`, `--mcp`) is the program inside the bundle:
`AVASyntheticPatients.app/Contents/MacOS/AVASyntheticPatients`.

**The icon** (the generator's own): a made-up patient assembled from dots, with a sparkle. It is drawn in
`src/AVASyntheticPatients/Assets/Icon/AppIcon.svg` (and `AppIcon-small.svg`, pixel by pixel, for 16 to 24 px);
`make-icons.sh` beside them renders `AppIcon.ico` (the Windows .exe's icon, and every window's by a style in `App.cs`),
`AppIcon.png` (the Linux desktop entry's) and `AppIcon.icns` (the macOS app bundle's, with
`packaging/macos/Info.plist`). The bundle is made on Linux like every other build: the SDK has already signed the
program ad hoc, which is all Apple silicon asks.

The **[user guide (PDF)](https://github.com/Harlock123/AVASyntheticPatients/releases/latest/download/AVASyntheticPatients-User-Guide.pdf)**
covers every feature, with screenshots. It comes with every release, and a Word copy is in
[docs/manual](docs/manual), where `build.sh` retakes the screenshots and rebuilds both.

## Using it

Set who you want on the left and press **Generate** (Ctrl+G):

| Setting | What it does |
|---|---|
| Seed | The same seed and settings make the same people. **New** picks another. |
| Patients | 1 to 100,000 (1,000 take a second or two). |
| Youngest, Oldest | The ages. Patients are the members of households whose ages are in the range, so a family's children are patients only if children are wanted. |
| State | Where they live: OR, WA, CA, TX, NY, IL, FL, OH, GA or MA (their ZIP codes, area codes and time zone; towns and streets are made up). |
| As of, Years | The generator's "today" and how many years of visits, results and claims each record holds (problems and drugs from before are kept). |
| Illness | Long-term conditions at typical US rates (1×), or more or fewer. |
| Medicaid %, Uninsured %, Denied % | The insurance mix under 65 (everyone 65 and over has Medicare), and how often payers deny claims. |

Then:

- **Population**: everyone, found by name or MRN, by a condition, or by insurance.
- **Patient**: the record (who they are, their household, insurance over time and whose plan it is, problems and
  social needs, medications, allergies, vaccines, claims, prior authorizations and prescriptions filled), their visits
  with what each was billed and whether it was paid, and every test with two or more results as a trend graph
  (reference range shaded, out-of-range values in orange).
- **Output**: that patient in any format:
  - FHIR: `fhir`, `fhir-transaction`, `ndjson`;
  - HL7: `hl7-adt`, `hl7-oru`, `hl7-vxu`, `hl7-siu`, `hl7-orm`, `hl7-dft`, `hl7-rde`, `hl7-mdm`;
  - X12: `x12-837`, `x12-837i`, `x12-277ca`, `x12-835`, `x12-270`, `x12-271`, `x12-276`, `x12-277`, `x12-278`,
    `x12-834`;
  - pharmacy and documents: `ncpdp`, `cda`, `notes`;
  - `csv`.

  The view lays out only the lines on screen, so a patient's 3 MB Bundle shows at once.
- **Checks**: makes everything the ticked formats would write and checks it.
- **Statistics**: ages and households, each long-term condition's prevalence among adults, social needs found,
  insurance, visits, events (births, heart attacks, strokes, fractures, cancers, deaths), records, claims, denials by
  reason, prescriptions filled, and money charged, allowed, paid and left to patients.

**Choosing what to write.** All and None beside the WRITE heading tick or clear everything. A format with file types
inside it (HL7, X12, NCPDP, C-CDA, CSV) has an arrow that opens a checkbox for each: tick just the 834 and 837P to
write only those X12 files. The format's box shows a dash when some of its types are ticked, and a count such as
"2 of 11" shows the choice while it's closed. The choice is remembered from one run to the next.

**X12 files** come one per transaction and payer (`x12/834-SYNBP1.x12`), as trading partners exchange them: each is an
interchange whose envelope (ISA/GS) is addressed to that payer, so a plan only gets its own members and claims. The
name is the transaction and the payer's ID (SYNBP1 Bluepine, SYNHS1 Harborstone, SYNNV1 Northvale, SYNMC1 Medicaid,
SYNMB1 Medicare; "SYN" marks them made up). Tick **One file per transaction** under X12 for `x12/834.x12` instead,
holding every payer's interchange one after another, each still addressed to its own payer; the checks check each
interchange in it.

**Write Files…** (Ctrl+S) writes the ticked formats into a new folder (`synthetic-seed2026-250`) inside the one you
choose, with `manifest.json` holding the settings that make them again. It never writes into a folder that has
anything in it. File › Save Settings keeps the settings; Open Settings makes the same people again.

**Themes.** View › Theme has **System** (the default: light or dark as your computer is set, changing when it does,
and dark where the computer doesn't say), then Dark, Nord, Dracula, Solarized Dark, Monokai, Gruvbox Dark, One Dark,
Tokyo Night, Catppuccin Mocha and High Contrast Dark, then Light, Solarized Light, Gruvbox Light, Catppuccin Latte,
Sepia and High Contrast Light. The whole window follows, graphs, the Output view and the AI Chat included, and the
choice is remembered. Every palette's text is tested for contrast against its backgrounds (WCAG: 7:1 for text).

![The Population tab: 250 made-up patients with their ages, MRNs, insurance and active problems](Screenshots/population.png)

![The Statistics tab: ages, conditions among adults, social needs, insurance, visits, events, claims, denials, prescriptions and money](Screenshots/statistics.png)

## What it writes

```
synthetic-seed2026-250/
  fhir/               a collection Bundle per patient (Brown_Maria_3f2a9c1d.json), with the practitioners,
                      organizations, payers and family they refer to, so each stands alone
  fhir-transactions/  the same as transaction Bundles (PUT Type/id for each resource), ready to POST to a server
  ndjson/             bulk data: Patient.ndjson, ExplanationOfBenefit.ndjson… as $export writes it
  hl7/                adt, oru, vxu, siu, orm, dft, rde and mdm .hl7: each a feed in time order across everyone
  x12/                for each payer: 837P, 837I, 277CA, 835, 270, 271, 276, 277, 278-request, 278-response, 834
  ncpdp/              for each drug plan: <payer>-requests.ncpdp and <payer>-responses.ncpdp
  cda/                a folder per patient: a discharge summary for each stay, a progress note for each recent visit
  csv/                households, patients, coverages, encounters, conditions, observations, medications,
                      immunizations, allergies, procedures, claims, claim_lines, prior_authorizations,
                      pharmacy_claims, notes (every row carries the patient's id)
  manifest.json       the settings, the formats and the files
```

**FHIR R4**, with each resource's US Core 6.1 profile (and CARIN Blue Button 2.0's for claims data) in `meta.profile`:

- **People and organizations**: Patient (US Core race, ethnicity and birth sex; `deceasedDateTime`), RelatedPerson (the
  household: parents, spouse, children), Practitioner and Organization (with NPI and tax ID), and Coverage (subscriber,
  relationship, group and plan, Rx BIN and PCN).
- **Clinical**: Encounter (with admission and discharge), Condition (problem-list items, encounter diagnoses, and
  social needs as SDOH health concerns), Observation (vital signs, labs, smoking status, screening scores, and the AHC
  social-needs answers in LOINC), DiagnosticReport, MedicationRequest, MedicationDispense, Immunization,
  AllergyIntolerance, Procedure, and DocumentReference (each note).
- **Claims**: Claim, and ExplanationOfBenefit in the four CARIN kinds (professional, outpatient institutional,
  inpatient institutional with DRG and ICD-10-PCS procedures, and pharmacy), with adjudication amounts, network and
  payment status, and denial reasons as X12 CARCs.

![The Output tab: a patient as a FHIR collection Bundle](Screenshots/fhir.png)

**HL7 v2.5.1**:

- MSH and EVN.
- PID: MRN, name, birth date, sex, race, address, phone and e-mail, language, marital status, SSN, ethnicity, and death.
- NK1 for the household.
- PV1: patient class, location, attending doctor with NPI, visit number, financial class, admit and discharge times,
  and discharge disposition.
- DG1 and IN1 (with the subscriber).
- Results: ORC, OBR and OBX (LOINC, UCUM units, ranges, H/L/N flags).
- Vaccines: RXA and RXR (CVX, lot, administering provider).
- SCH, TQ1, RGS, AIS, AIG and AIL for bookings.
- FT1 charges: the practice's and hospital's charge codes, with CPT and diagnoses.
- RXE prescriptions in RxNorm.
- TXA and OBX for notes, a line to an OBX.

![The Output tab: a patient's lab results as HL7 ORU^R01 messages](Screenshots/hl7.png)

**X12 005010**, each interchange marked as test data (ISA15 `T`):

- **837P** (X222A1) and **837I** (X223A2) claims, a transaction set for each week's submissions. The 837I carries type
  of bill, statement dates, admission time, CL1 admission type, source and discharge status, principal and admitting
  diagnoses, ICD-10-PCS procedures, the DRG, the attending physician, the prior authorization number, and revenue-code
  service lines (SV2). A dependent's claim has the subscriber, then the patient (HL 23 and PAT).
- **277CA** (X214): the payer's acknowledgment of each week's claims, claim by claim, with accepted counts and amounts.
- **835** (X221A1): one transaction set for each payment (a payer's weekly check to one provider). Professional and
  outpatient claims are paid by line (SVC with CAS adjustments for contractual amounts, copay, deductible,
  coinsurance and denials). A stay is paid by its DRG at claim level (CLP11), with Medicare's Part A deductible.
- **270/271** (X279A1): eligibility for each member as of the generator's today. The answer is active (with the plan,
  copay, deductible and what's left of it from the claims, and coinsurance) or inactive. Dependents are asked about
  in their own loop.
- **276/277** (X212): the status of the claims still open (in process) or lately sent (paid with the amount and
  check, or denied).
- **278** (X217): prior authorization requests and responses: an admission review for each stay (emergency, urgent or
  elective) and a services review for outpatient surgery, certified with a number.
- **834** (X220A1): enrollment from each sponsor (the employer, or the state's Medicaid program), month by month.
  Additions say why (initial enrollment, a birth, re-enrollment), and so do terminations (end of benefits, death).

![The Output tab: a patient's 835 remittances, with contractual, deductible and copay adjustments](Screenshots/x12.png)

**NCPDP D.0**: B1 billing transmissions, one a line. Each has the 56-character transaction header (BIN, PCN, the
pharmacy's NPI, the date), then the insurance and patient segments, then the claim (Rx number, NDC, quantity, days'
supply, fill number, refills, prior authorization), prescriber and pricing (ingredient cost, dispensing fee, usual
charge, gross amount, in signed overpunch). Responses are paid (what the plan paid and the patient pays) or rejected
(79 refill too soon, 75 prior authorization required). People on Medicare fill theirs through a Part D plan; without
coverage, a prescription is paid in cash and not billed.

**C-CDA R2.1**: a Discharge Summary for every hospital stay and a Progress Note for each visit in the record's last
year. Each has the US Realm Header (patient with race, ethnicity, language and death; author; custodian; legal
authenticator; the encounter and, for a stay, its discharge disposition) and the sections its template needs:

- **Progress notes**: allergies, medications, subjective, objective, assessment and plan of treatment.
- **Discharge summaries**: allergies, hospital course, discharge diagnosis, procedures, discharge medications and plan
  of treatment.

### The codes

Real code systems, so the data exercises real lookups:

- **Conditions and procedures**: SNOMED CT and ICD-10-CM for conditions, social needs (Z59) and external causes, and
  ICD-10-PCS and MS-DRG v42.1 for hospital stays.
- **Results and notes**: LOINC for labs, vital signs, surveys (PHQ-9, GAD-7, AUDIT-C, MoCA, the AHC social-needs tool
  and its answers) and notes.
- **Drugs and vaccines**: RxNorm, with an active NDC for each drug, and CVX for vaccines.
- **Claims**: CPT and HCPCS numbers (the descriptions are the generator's own words), UB-04 revenue codes, X12 claim
  adjustment reason codes and NCPDP reject codes.
- **People and providers**: NUCC provider taxonomy, and CDC race and ethnicity codes.

Every SNOMED CT, LOINC and ICD-10-CM code and display was checked against HL7's terminology server, and every RxNorm
code and NDC against NLM's RxNav. eGFR is computed with the CKD-EPI 2021 equation.

### Made up, and safe to share

- **People**: names are common American first names and surnames; towns, streets and employers are invented; ZIP codes
  have the state's real first three digits.
- **Numbers**: phone numbers are in 555-0100 to 555-0199, the range kept for fiction; Social Security numbers start
  with 9, which is never issued; NPIs have valid check digits but belong to no one; Medicare numbers have the MBI's
  format; pharmacy BINs are 9999xx; e-mail addresses are at example.com; identifier systems are under HL7's OID root
  for examples.
- **Payers**: invented (Bluepine Health Plan, Harborstone Insurance, Northvale Mutual Health, Cascade Medicare Rx),
  apart from the programs' own names (Medicare, the state's Medicaid).

## Checks

![The Checks tab: every file checked, every one sound](Screenshots/checks.png)

**Checks** (or `--check` on the command line, or `check_output` for agents) makes every file and checks it:

- **FHIR**: each Bundle (and each NDJSON file) against the R4 definitions with AVA FHIR Explorer's validator: unknown
  elements, cardinality, value formats, required value sets, reference targets, Bundle rules, and the
  specification's invariants.
- **HL7 v2**:
  - MSH: encoding characters, version, time stamp, unique control IDs.
  - The segments each of the eight message types needs.
  - PID's MRN, name, birth date and sex, and a time of death when it says the patient died.
  - OBX after its OBR (in ORU), numeric values for NM, final status.
  - RXA's CVX code and completion status; RXE's RxNorm code.
  - FT1's dates, charge type and amount; TXA's document number and authentication; PV1's discharge disposition.
- **X12**:
  - The ISA's fixed width, GS/GE and ISA/IEA control numbers and counts, every SE's segment count, the HL hierarchy,
    and every NPI's check digit.
  - **837P and 837I**: every claim's total against its lines (SV1 or SV2), diagnosis pointers, four-digit revenue
    codes, and a CL1 on every inpatient claim.
  - **835**: each line's charge less payment equal to its adjustments, each claim's charge less payment equal to all
    its adjustments (claim-level for a stay paid by DRG), its patient responsibility, and the payment (BPR) against its
    claims.
  - **834**: every member has a subscriber identifier, a name and a coverage line.
  - **277CA**: the accepted total is the claims'.
  - **277**: every claim has a status.
- **NCPDP**: each request's 56-character header (BIN, version, transaction code, count, the pharmacy's NPI, the date),
  insurance, patient, claim, prescriber and pricing segments, an 11-digit NDC, quantity and days' supply, the
  prescriber's NPI, and pricing that adds up (gross amount = ingredient cost + dispensing fee). Each response says paid
  (with its amounts) or rejected (with a reason).
- **C-CDA**: well-formed; the US Realm Header's parts; the document template; the patient's name, sex and birth time;
  the encounter's times; every section's code, title and text; the sections the template requires; and valid NPIs.

The built-in FHIR check is against base R4. While building this release, samples of every kind of resource (all four
explanation-of-benefit kinds, a newborn, someone who died in hospital, an adult with social needs) were checked with
HL7's official validator against US Core 6.1.0 and CARIN Blue Button 2.0.0, and a discharge summary and a progress note
against C-CDA 3.0.0, with no errors.

## The command line

```bash
AVASyntheticPatients --seed 2026 --patients 500                  # the window, starting with these people
AVASyntheticPatients --generate out/ --seed 2026 --patients 500 --as-of 2026-11-30 --formats fhir,hl7,x12,ncpdp,cda --check
```

`--generate FOLDER` makes the population, checks it with `--check` (and writes nothing, exiting 1, if anything isn't
sound), writes the files into the new folder and exits: for build pipelines and test fixtures. It takes
`--seed --patients --min-age --max-age --as-of --years --state --medicaid-share --uninsured-share --denial-rate
--illness --formats`. A format can be narrowed to some of its file types: `--formats fhir,x12:834,837P` writes the FHIR
bundles and only the X12 834 and 837P files (`hl7:adt`, `ncpdp:requests`, `cda:progress-note`, `csv:patients+claims`…).
The agents' `write_files` and `check_output` take the same names. `--x12-one-file` (and `write_files`' `x12_one_file`)
writes X12 as one file per transaction.

## AI: the chat and agents

![The AI Chat on a local model: asked for Medicare claims denied of every kind, it makes 200 patients, lists the denied claims, checks the X12 and shows a remittance](Screenshots/ai-chat.png)

**The AI Chat** (F12, or AI › AI Chat) docks on the right. Ask it things like:

- "make 50 patients with diabetes on Medicare"
- "find me a hospital stay denied for no authorization"
- "write FHIR transaction Bundles for a test server"
- "rewrite patient 12's last discharge summary in a doctor's voice"
- "which of these patients had a stroke?"

The model uses the same tools outside agents get, shows you what it means by selecting patients and tabs in the window,
and says the seed that makes its patients again. Each tool call shows in the panel as it happens. The **Timeline**
lists each reply that changed the window or wrote files; **Undo this reply** puts the population and view back (files
it wrote are kept).

Setup… chooses the model: **Claude** with your Anthropic API key, a model server on your computer or network that
speaks the same API (**LM Studio**, **Ollama**), or any **OpenAI-compatible** server (LM Studio, Ollama, vLLM,
llama.cpp, OpenAI, a company gateway). For a small local model, tick **Core tools only** (12 tools in place of 22).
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

**The tools** (22). They make populations, read them, rewrite notes, select things in the window, and write new files
into new folders inside the working folder.

| Group | Tools |
|---|---|
| The generator | `describe_generator` (settings, conditions and their codes, formats), `generate`, `summarize_population` |
| Patients and claims | `list_patients` (by condition, insurance, age, sex, claim status, hospital stays, death), `get_patient` (with household, prior authorizations, prescriptions), `get_patient_as` (any format), `list_claims` (by status, denial reason, payer) |
| Notes | `get_note` (list a patient's notes, or read one), `write_note` (put an agent's own words in its place, in every format) |
| Files | `check_output`, `write_files` |
| The view | `render_view` (a picture of a patient beside a format), `get_view`, `show_in_view` |
| Working in steps | `batch`, `get_recording`, `save_steps` and `run_steps` (a session's calls kept with `${parameters}`), `checkpoint`, `diff`, `render_checkpoint`, `restore_checkpoint` (they remember the population as well as the view) |

**Recipes** (MCP prompts, 7). The tests run every one, call by call:

- test data for a FHIR server;
- HL7 feeds for an interface engine;
- claims to test billing (a case for each denial reason, hospital stays, prior authorization);
- eligibility test cases;
- pharmacy claims;
- a cohort with a condition;
- checking everything the generator writes.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build AVASyntheticPatients.slnx
dotnet run --project src/AVASyntheticPatients
dotnet run --project src/AVASyntheticPatients -- --generate /tmp/synthetic --patients 50 --check
dotnet run --project src/AVASyntheticPatients -- install-desktop   # Linux: the app launcher entry (uninstall-desktop)
dotnet test AVASyntheticPatients.slnx
```

## Testing

The tests make populations and check:

- **That they look like one**: prevalence of the common conditions among adults, ages, unique ids, nothing before
  birth or after today.
- **Households**: a shared home and plan, dependents pointing at their subscriber, every delivery a household child's
  birth and the newborn's stay that day.
- **Deaths**: nothing after one, and deaths in hospital ending the stay.
- **That lives hang together**:
  - metformin from the day diabetes is diagnosed, and HbA1c falling on it;
  - Medicare and Part D from the 65th birthday month;
  - a newborn's vaccines, a heart attack's stay and stent, and global obstetric billing;
  - no amoxicillin for the penicillin-allergic;
  - each new condition with its care (mammogram, biopsy and lumpectomy; colonoscopy and colectomy; PSA and biopsy;
    CT and stroke stay; hip X-ray and replacement; buprenorphine and drug screens; GAD-7, MoCA and AUDIT-C);
  - social needs found only where they are.
- **Claims**:
  - they add up by line, or by claim for a DRG-paid stay;
  - denials follow their rules;
  - a stay without prior authorization is denied for it, and one with it carries the number;
  - prescriptions' plan and patient shares add up to the gross.
- **The files**:
  - every FHIR Bundle validates against R4 and claims its profiles;
  - every HL7 feed, X12 transaction, NCPDP file and C-CDA document passes its checks, and the checks catch each
    broken on purpose (a wrong amount, count, NPI, NDC or status; a missing segment or section);
  - notes rewritten by an agent go out in HL7 and FHIR;
  - the same settings make the same files.

The window is tested headless; every MCP tool through a real MCP client; every recipe; the chat on scripted fakes of
both model APIs; and the pipe and network doors.

```bash
SYNTH_SHOTS=/tmp/shots dotnet test --filter Screenshots                            # the README's pictures
SYNTH_LIVE_SERVER=http://localhost:11434 SYNTH_LIVE_MODEL=qwen3:1.7b dotnet test --filter LiveModelTests
```

## Project structure

- `src/AVASyntheticPatients.Core`:
  - the generator: `Generator`, households in `Census`, and a patient's life in `Life` and `Life.Events`;
  - `Codes`, `Places`, `Settings`, `Population`, `Model`, and `Notes`;
  - the writers in `Writers/`: `FhirWriter`, `Hl7Writer`, `X12Writer`, `NcpdpWriter`, `CdaWriter`, `CsvWriter` and
    `Clock`;
  - `Output` (formats, files, the manifest), `Checks`, `Statistics`, `GenerateCommand`.
- `src/AVASyntheticPatients.Fhir`: AVA FHIR Explorer's R4 definitions, FHIRPath engine and validator, which the checks
  use.
- `src/AVASyntheticPatients.Mcp`: the MCP server: its tools (`PatientTools*.cs`), recipes, the working folder,
  hosting, the pipe and network doors and the `--mcp` command line.
- `src/AVASyntheticPatients`: the window (`MainWindow*.cs`), the output view (`CodeView`), the trend and bar charts
  (`Graphs`), the agents' pictures (`RawText`), and `Agents/`: the AI Chat and the doors.
- `tests/AVASyntheticPatients.Tests`: xUnit v3, with Avalonia.Headless for the window.

## Licence

MIT. See [LICENSE](LICENSE). The FHIR R4 definitions are HL7's, published under CC0. LOINC codes are from LOINC
(Regenstrief Institute); SNOMED CT codes are used as identifiers only. CPT numbers, UB-04 revenue codes and NCPDP and
X12 codes appear without their publishers' descriptions (the descriptions here are the generator's own words). NDCs
are the FDA's.
