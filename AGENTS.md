# AGENTS.md

Notes for anyone, human or AI agent, changing this code. `README.md` covers what the program does; this file covers
how the code is put together and the rules that keep it working.

## What this is

A synthetic patient generator in C# on .NET 10 and Avalonia 11.3. It lives each made-up person month by month
(visits, vaccines, chronic and acute illness with treatment and results that respond to it, heart attacks,
pregnancies, insurance changes, claims and their adjudication) and writes them as FHIR R4, HL7 v2.5.1, X12 005010 and
CSV, checking what it writes. Its agent, chat and hosting code came from AVA FHIR Explorer
(`~/RiderProjects/AVAFHIRExplorer`), and so did its FHIR validator (`src/AVASyntheticPatients.Fhir`). It has an AI
Chat (F12) and an MCP server (in the open window with `--mcp --attach`, headless with `--mcp`, over the network with
`--http`, port 8782).

## Commands

```bash
dotnet build AVASyntheticPatients.slnx
dotnet test AVASyntheticPatients.slnx
dotnet run --project src/AVASyntheticPatients [--seed N --patients N …]
dotnet run --project src/AVASyntheticPatients -- --generate FOLDER --seed N --patients N [--formats fhir,hl7,x12] [--check]
dotnet run --project src/AVASyntheticPatients -- --mcp --root FOLDER [--seed N --patients N]   # the MCP server on stdio
dotnet run --project src/AVASyntheticPatients -- --mcp --attach                               # a bridge to the open window
SYNTH_SHOTS=/tmp/shots dotnet test --filter Screenshots                                       # the README's pictures
SYNTH_LIVE_SERVER=http://localhost:11434 SYNTH_LIVE_MODEL=qwen3:1.7b dotnet test --filter LiveModelTests
```

`dotnet test | head` stalls: write the output to a file and grep it.

## Layout

- `Directory.Build.props`: net10.0, nullable on. `Core` and `Fhir` also have warnings as errors.
- `src/AVASyntheticPatients.Core/`: no Avalonia.
  - `Settings.cs` (what to make; `Problem()` says what's wrong), `Population.cs` (`Population`, and `Providers`: the
    clinics, hospital, urgent care, practitioners and payers everyone shares), `Model.cs` (the record: `Person`,
    `Coverage`, `Encounter` with its diagnoses and `ClaimLine`s, `Condition`, `Observation`, `Report`, `Medication`,
    `Immunization`, `Allergy`, `Procedure`, `Claim`, `PatientRecord`).
  - `Codes.cs`: every code used (SNOMED CT, ICD-10-CM, LOINC with units and ranges, RxNorm, CVX with the product's
    CPT, the fee schedule, CARCs, race and ethnicity). `Places.cs`: names, made-up towns and streets, ZIP prefixes
    and area codes by state, NPIs with check digits, MBIs, and the seeded `Random` helpers (`Mix` derives a stream's
    seed).
  - `Generator.cs`: `Generator.Generate` (each patient in parallel, from `Mix(seed, number)`), `Life` (one patient:
    the person, insurance, allergies, what they already had, then `Month` by month; the body's numbers in "the body";
    `Bill` and `Adjudicate` at the end), and `Payments` (check numbers per payer, provider and Friday).
  - `Writers/`: `FhirWriter` (Bundles with urn:uuid references, transactions, bulk NDJSON with Type/id references),
    `Hl7Writer`, `X12Writer` (an `Interchange` of `Transaction`s that count their own segments), `CsvWriter`, `Clock`
    (local times with the state's UTC offset, and each format's date forms).
  - `Output.cs` (the formats, the files and their paths, a patient in one format, `Write` into a new folder with a
    manifest), `Checks.cs` (FHIR through the validator; HL7 and X12 checks), `Statistics.cs`, `GenerateCommand.cs`,
    `Export.cs` (CSV/XLSX).
- `src/AVASyntheticPatients.Fhir/`: AVA FHIR Explorer's `Definitions/R4` (with `r4.json.gz`), `Fhir/`, `FhirPath/`,
  `Validation.cs`, `FhirFile`, `FhirLibrary`, `References`, copied. Fix a validator bug in FHIR Explorer too.
- `src/AVASyntheticPatients.Mcp/`: `PatientTools.cs` (the tools), `PatientTools.Orchestration.cs` (batch, steps,
  checkpoints, which hold the population as well as the view), `Hosting.cs` (`ViewState` is patient, tab and format;
  `IExplorerSession` holds the `Population` and `Use`s a new one), `Recipes.cs` (6), `ExplorerServer.cs` (the
  instructions), and the doors (`LiveListener`, `LiveBridge`, `NetworkListener`, `McpCommandLine`), shared with the
  other AVA apps.
- `src/AVASyntheticPatients/`: `MainWindow.cs` (settings, generating, writing, the view for agents),
  `MainWindow.Pages.cs` (the tabs), `MainWindow.Agents.cs`, `Graphs.cs` (`Series`, `TrendChart`, `BarChart`),
  `CodeView.cs` (the Output tab's text: AvaloniaEdit, colouring only the lines on screen), `RawText.cs` (JSON
  colouring and `ViewPainter`), `Agents/` (the chat, the doors, `--mcp` headless).
- `tests/AVASyntheticPatients.Tests/`: `CoreTests` (sameness, a population's shape, lives, claims, every format and
  its checks, CSV, writing and the command line), `WindowTests` (and `LiveAgentTests`, `Screenshots`),
  `Agents/AgentTests` (every tool, every recipe, the chat). `Pop` in `TestSupport.cs` makes populations once per run
  with a fixed "today".

## Rules that keep it working

- **Same settings, same people.** Everything random comes from a seeded `Random`: a patient's from
  `Mix(seed, number)`, the providers' from `Mix(seed, 0, 1)`. Never use `Random.Shared`, the clock or a `Guid.NewGuid`
  in the generator, and draw a patient's numbers in the same order whatever else is made, so patient 7 doesn't change
  when there are more patients. `The_same_settings_make_the_same_people…` checks it.
- **A life is lived in time order.** `Life.Month` decides what happens in a month from what has happened before (a
  drug lowers the next blood pressure because it was prescribed earlier). Something that changes the body goes in
  "the body" functions, which read the record's state at the time asked about.
- **Codes are real; descriptions of CPT codes are ours.** New codes go in `Codes.cs` from the code system itself
  (LOINC with its units and ranges). CPT descriptions are never copied: `Codes.Services` has the generator's words.
- **Nothing real.** Names stay common, towns and streets invented, phones 555-01xx, SSNs 9xx, NPIs checked but made
  up, e-mail at example.com.
- **What's written is checked.** A new format or segment gets a check in `Checks` and a test that its output has no
  findings, and one that the check catches it broken. FHIR must validate with no findings: change the writer, not the
  validator.
- **Money adds up.** Every adjudicated line's charge is its payment plus its adjustments; 835s balance; the CSV's
  claims and lines agree with the 835. The checks and `Claims_are_paid…` hold it.
- **Agents never write over or delete.** `Output.Write` refuses a folder with anything in it; paths go through
  `Workspace`.
- **New tools** need `[Description]` on the tool and every parameter (snake_case), the right `ReadOnly` annotation, a
  place in `AgentTests.ToolNames`, a test, and a line in the README's tool table. Recipes are run call by call.
- **No real model, keys or user settings in tests.** `SettingsIsolation` points the settings at a temporary folder;
  chat tests answer from the fake servers.
- **Big text goes in a `CodeView`**, never a text block with a `Run` per token: Avalonia lays those out at a few
  thousand runs a second, and one patient's FHIR Bundle is 70,000 tokens.
- **Don't name a Window method `Show()`**: it hides `Window.Show` and breaks the headless tests (`ShowSettings`,
  `ShowView`).

## Making a change

- Run `dotnet test` after any change (about a minute).
- After a layout change, run with `SYNTH_SHOTS` and look at the pictures; refresh `Screenshots/` when they change.
- Pushes to `main` publish builds to the rolling `latest` pre-release; a `v*` tag makes a proper release.
