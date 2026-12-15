# AGENTS.md

Notes for anyone, human or AI agent, changing this code. `README.md` covers what the program does; this file covers
how the code is put together and the rules that keep it working.

## What this is

A synthetic patient generator in C# on .NET 10 and Avalonia 11.3. It makes households and lives each member month by
month (visits, vaccines, chronic and acute illness with treatment and results that respond to it, cancers found by
screening, the mind and substance use, falls, strokes, heart attacks, pregnancies that are the household's births,
social needs, death; insurance changes, the practitioner's and the hospital's claims and their adjudication, prior
authorizations, prescriptions filled; a note for every visit) and writes them as FHIR R4 (US Core 6.1 and CARIN Blue
Button 2.0 profiles), HL7 v2.5.1, X12 005010, NCPDP D.0, C-CDA R2.1 and CSV, checking what it writes. Its agent, chat and hosting code came from AVA FHIR Explorer
(`~/RiderProjects/AVAFHIRExplorer`), and so did its FHIR validator (`src/AVASyntheticPatients.Fhir`). It has an AI
Chat (F12) and an MCP server (in the open window with `--mcp --attach`, headless with `--mcp`, over the network with
`--http`, port 8782).

## Commands

```bash
dotnet build AVASyntheticPatients.slnx
dotnet test AVASyntheticPatients.slnx
dotnet run --project src/AVASyntheticPatients [--seed N --patients N …]
dotnet run --project src/AVASyntheticPatients -- --generate FOLDER --seed N --patients N [--formats fhir,hl7,x12:834,837P] [--check]
dotnet run --project src/AVASyntheticPatients -- --mcp --root FOLDER [--seed N --patients N]   # the MCP server on stdio
dotnet run --project src/AVASyntheticPatients -- --mcp --attach                               # a bridge to the open window
dotnet run --project src/AVASyntheticPatients -- install-desktop                              # Linux: the app launcher entry (uninstall-desktop)
SYNTH_SHOTS=/tmp/shots dotnet test --filter Screenshots                                       # the README's pictures
SYNTH_LIVE_SERVER=http://localhost:11434 SYNTH_LIVE_MODEL=qwen3:1.7b dotnet test --filter LiveModelTests
```

`dotnet test | head` stalls: write the output to a file and grep it.

## Layout

- `Directory.Build.props`: net10.0, nullable on. `Core` and `Fhir` also have warnings as errors.
- `src/AVASyntheticPatients.Core/`: no Avalonia.
  - `Settings.cs` (what to make; `Problem()` says what's wrong), `Population.cs` (`Population`, and `Providers`: the
    clinics, hospital, urgent care, imaging centre, pharmacies, practitioners and payers everyone shares; new ones are
    made after the old so the old keep their numbers), `Model.cs` (the record: `Household` and `HouseholdMember`,
    `Person`, `Coverage` with its subscriber and relationship, `Encounter` with its diagnoses, practitioner's `Lines`
    and hospital's `FacilityLines`, DRG and ICD-10-PCS codes, `Condition`, `Observation`, `Report`, `Medication`,
    `Immunization`, `Allergy`, `Procedure`, `Claim` (professional or institutional; claim-level adjustments for a
    DRG-paid stay), `Authorization`, `Fill`, `PatientRecord`).
  - `Codes.cs`: every code used (SNOMED CT, ICD-10-CM, LOINC with units and ranges, RxNorm, CVX with the product's
    CPT, the fee schedule, CARCs, race and ethnicity). `Places.cs`: names, made-up towns and streets, ZIP prefixes
    and area codes by state, NPIs with check digits, MBIs, and the seeded `Random` helpers (`Mix` derives a stream's
    seed).
  - `Households.cs`: `Census` makes households in order, each from `Mix(seed, k, 3)` (members, means, social needs,
    the family's employer plan over time); the patients are the members whose ages are in range, numbered in order.
  - `Generator.cs`: `Generator.Generate` (each patient in parallel, from `Mix(seed, number)`), `Life` (one patient:
    the person from their household, insurance, allergies, what they already had, then `Month` by month; the body's
    numbers in "the body"; `Bill` and `Adjudicate` at the end, a stay paid by its DRG), and `Payments` (check numbers
    per payer, provider and Friday). `Life.Events.cs`: births and pregnancies matched to the household's children,
    cancers (latent, then found by screening or symptoms), the mind and substance use, falls, strokes, social-needs
    screening, dying (`Die` removes anything arranged for later), the hospital's side (`Stay`, `Emergency`,
    `Outpatient`), prior authorizations and prescriptions filled.
  - `Notes.cs`: a note for each visit from templates (no randomness), or an agent's rewrite from `NoteTexts`.
  - `Writers/`: `FhirWriter` (Bundles with urn:uuid references, transactions, bulk NDJSON with Type/id references;
    `FhirWriter.Carin.cs` the explanations of benefit, dispenses and notes), `Hl7Writer` (+ `.More`: SIU, ORM, DFT, RDE,
    MDM), `X12Writer` (an `Interchange` of `Transaction`s that count their own segments; `.More`: 837I, 277CA, 276/277,
    278, 834), `NcpdpWriter`, `CdaWriter`, `CsvWriter`, `Clock` (local times with the state's UTC offset, and each
    format's date forms).
  - `Output.cs` (the formats, their file types (`Parts`) and the choice of them (`Parse`: "x12:834+837P"), the files and their paths, a patient in one format, `Write` into a new folder with a
    manifest), `Checks.cs` (FHIR through the validator; HL7 and X12 checks), `Statistics.cs`, `GenerateCommand.cs`,
    `Export.cs` (CSV/XLSX).
- `src/AVASyntheticPatients.Fhir/`: AVA FHIR Explorer's `Definitions/R4` (with `r4.json.gz`), `Fhir/`, `FhirPath/`,
  `Validation.cs`, `FhirFile`, `FhirLibrary`, `References`, copied. Fix a validator bug in FHIR Explorer too.
- `src/AVASyntheticPatients.Mcp/`: `PatientTools.cs` (the tools), `PatientTools.Orchestration.cs` (batch, steps,
  checkpoints, which hold the population as well as the view), `Hosting.cs` (`ViewState` is patient, tab and format;
  `IExplorerSession` holds the `Population` and `Use`s a new one), `Recipes.cs` (7), `ExplorerServer.cs` (the
  instructions), and the doors (`LiveListener`, `LiveBridge`, `NetworkListener`, `McpCommandLine`), shared with the
  other AVA apps.
- `src/AVASyntheticPatients/`: `MainWindow.cs` (settings, generating, writing, the view for agents),
  `MainWindow.Pages.cs` (the tabs), `MainWindow.Formats.cs` (the WRITE choices), `MainWindow.Theme.cs` and `Theme.cs` (View › Theme: `Palette`s, `AppTheme`; `Look`'s brushes are recoloured in place), `AboutDialog.cs`, `MainWindow.Agents.cs`, `Graphs.cs` (`Series`, `TrendChart`, `BarChart`),
  `CodeView.cs` (the Output tab's text: AvaloniaEdit, colouring only the lines on screen), `RawText.cs` (JSON
  colouring and `ViewPainter`), `Agents/` (the chat, the doors, `--mcp` headless).
- `tests/AVASyntheticPatients.Tests/`: `CoreTests` (sameness, a population's shape, lives, claims, every format and
  its checks, CSV, writing and the command line), `LifeTests` (households, births, deaths, the new conditions, social
  needs, prescriptions, notes), `FormatTests` (hospital claims and prior authorization, every X12 transaction, NCPDP,
  the new HL7 messages, C-CDA, FHIR profiles; each check catching its format broken), `WindowTests` (and
  `LiveAgentTests`, `Screenshots`),
  `Agents/AgentTests` (every tool, every recipe, the chat). `Pop` in `TestSupport.cs` makes populations once per run
  with a fixed "today".

## Rules that keep it working

- **Same settings, same people.** Everything random comes from a seeded `Random`: a patient's from
  `Mix(seed, number)`, a household's from `Mix(seed, k, 3)`, the providers' from `Mix(seed, 0, 1)`. Never use
  `Random.Shared`, the clock or a `Guid.NewGuid` in the generator, and draw a patient's numbers in the same order
  whatever else is made, so patient 7 doesn't change when there are more patients. A life may read its household
  (the mother's pregnancies come from its children's birthdays) but never another patient's record. Anything written
  without a `Random` (notes, booking times, RelatedPerson ids) is computed from ids. `The_same_settings_make_the_same_people…`
  checks it.
- **A life is lived in time order.** `Life.Month` decides what happens in a month from what has happened before (a
  drug lowers the next blood pressure because it was prescribed earlier). Something that changes the body goes in
  "the body" functions, which read the record's state at the time asked about.
- **Codes are real; descriptions of CPT codes are ours.** New codes go in `Codes.cs` from the code system itself
  (LOINC with its units and ranges), checked before use: SNOMED CT, LOINC and LA answers with tx.fhir.org's
  `CodeSystem/$lookup` (and `$validate-code` for the display), ICD-10-CM with NLM's clinical tables, RxNorm and NDCs
  with RxNav (an NDC also active on tx.fhir.org), ICD-10-PCS on tx.fhir.org, MS-DRGs from CMS's definitions manual.
  CPT, revenue-code, NCPDP and X12 descriptions are never copied: `Codes.Services` and `Codes.Revenue` have the
  generator's words, and FHIR codings in those systems carry no display.
- **Nothing real.** Names stay common, towns and streets invented, phones 555-01xx, SSNs 9xx, NPIs checked but made
  up, e-mail at example.com.
- **What's written is checked.** A new format or segment gets a check in `Checks` and a test that its output has no
  findings, and one that the check catches it broken. FHIR must validate with no findings: change the writer, not the
  validator. The built-in validator is base R4; after changing a FHIR or C-CDA writer, validate a sample with HL7's
  validator (POST to https://validator.fhir.org/validate with `igs` `hl7.fhir.us.core#6.1.0` and
  `hl7.fhir.us.carin-bb#2.0.0`, or `hl7.cda.us.ccda#3.0.0` for C-CDA) and keep it at no errors.
- **Money adds up.** Every adjudicated line's charge is its payment plus its adjustments (a DRG-paid stay's, at claim
  level); 835s balance; the CSV's claims and lines agree with the 835; a fill's plan and patient shares make its gross.
  The checks, `Claims_are_paid…` and `Prescriptions_are_filled…` hold it.
- **Nothing after death.** `Life.Die` ends coverage and drugs and removes anything already arranged for later; a
  mother can't die before a household child she carries is born.
- **Agents never write over or delete.** `Output.Write` refuses a folder with anything in it; paths go through
  `Workspace`.
- **New tools** need `[Description]` on the tool and every parameter (snake_case), the right `ReadOnly` annotation, a
  place in `AgentTests.ToolNames`, a test, and a line in the README's tool table. Recipes are run call by call.
- **No real model, keys or user settings in tests.** `SettingsIsolation` points the settings at a temporary folder;
  chat tests answer from the fake servers.
- **Big text goes in a `CodeView`**, never a text block with a `Run` per token: Avalonia lays those out at a few
  thousand runs a second, and one patient's FHIR Bundle is 70,000 tokens.
- **The icon** is drawn in `src/AVASyntheticPatients/Assets/Icon/AppIcon.svg` (and `AppIcon-small.svg` for 16 to 24
  px); run `Assets/Icon/make-icons.sh` after changing either and commit the `.ico`, `.png` and `.icns` it writes.
  Every window gets the icon from a style in `App.cs`, so new windows (and dialogs made with `new Window`) need
  nothing. On macOS the build (`build.yml`, on Linux, no codesign: the SDK signs ad hoc) puts everything published in
  `AVASyntheticPatients.app/Contents/MacOS` with `AppIcon.icns` and `packaging/macos/Info.plist`. On Linux,
  `AVASyntheticPatients install-desktop` (`DesktopEntry.cs`, run by `Program` before anything else) writes a desktop
  entry whose `StartupWMClass` is the window's X11 class, the assembly name `AVASyntheticPatients`.
- **Don't name a Window method `Show()`**: it hides `Window.Show` and breaks the headless tests (`ShowSettings`,
  `ShowView`).

## Making a change

- Run `dotnet test` after any change (about a minute).
- After a layout change, run with `SYNTH_SHOTS` and look at the pictures; refresh `Screenshots/` when they change.
- Pushes to `main` publish builds to the rolling `latest` pre-release; a `v*` tag makes a proper release.
