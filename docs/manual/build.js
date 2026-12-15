// The AVA Synthetic Patients user guide, as a Word document: node build.js VERSION OUT.docx
// Pictures come from images/ (made by build.sh through the tests' ManualShots).
const fs = require("fs");
const path = require("path");
const {
  Document, Packer, Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, ShadingType, BorderStyle,
  HeadingLevel, AlignmentType, LevelFormat, Footer, Header, PageNumber, PageBreak, Bookmark, InternalHyperlink,
  TabStopType, TabStopPosition,
} = require("docx");

const version = process.argv[2] || "1.1.0";
const out = process.argv[3] || "AVASyntheticPatients-User-Guide.docx";
const images = path.join(__dirname, "images");
const today = new Date().toLocaleDateString("en-US", { year: "numeric", month: "long", day: "numeric" });

const FONT = "Arial";
const MONO = "Courier New";
const ACCENT = "0F6E66";
const INK = "1D2330";
const MUTED = "5F6778";
const TEXT_WIDTH = 9360; // 6.5 in of US Letter between 1 in margins

// ───────────── inline text: **bold**, `code`, *italic* ─────────────
function runs(text, base = {}) {
  const parts = [];
  const re = /(\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*)/g;
  let at = 0, m;
  while ((m = re.exec(text))) {
    if (m.index > at) parts.push(new TextRun({ text: text.slice(at, m.index), ...base }));
    const t = m[0];
    if (t.startsWith("**")) parts.push(new TextRun({ text: t.slice(2, -2), bold: true, ...base }));
    else if (t.startsWith("`")) parts.push(new TextRun({ text: t.slice(1, -1), font: MONO, size: 19, color: "7A3E00", ...base }));
    else parts.push(new TextRun({ text: t.slice(1, -1), italics: true, ...base }));
    at = m.index + t.length;
  }
  if (at < text.length) parts.push(new TextRun({ text: text.slice(at), ...base }));
  return parts;
}

const body = [];
const contents = [];
let chapter = 0;

const P = (text, opts = {}) => body.push(new Paragraph({ children: runs(text), spacing: { after: 120, line: 276 }, ...opts }));
const Note = (text) => body.push(new Paragraph({
  children: runs(text, { color: INK }), spacing: { before: 60, after: 160, line: 276 },
  shading: { type: ShadingType.CLEAR, fill: "E8F4F2", color: "auto" },
  border: { left: { style: BorderStyle.SINGLE, size: 18, color: ACCENT, space: 8 } }, indent: { left: 160, right: 160 },
}));
function H1(text) {
  chapter++;
  const id = `ch${chapter}`;
  contents.push({ id, text: `${chapter}. ${text}` });
  body.push(new Paragraph({ children: [new PageBreak()] }));
  body.push(new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new Bookmark({ id, children: [new TextRun(`${chapter}. ${text}`)] })] }));
}
const H2 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun(text)] }));
const H3 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_3, children: [new TextRun(text)] }));
const Bullets = (items, level = 0) => items.forEach((t) => {
  if (Array.isArray(t)) return Bullets(t, level + 1);
  body.push(new Paragraph({ children: runs(t), numbering: { reference: "bullets", level }, spacing: { after: 60, line: 264 } }));
});
const Steps = (items) => {
  const ref = `steps${body.length}`;
  numberings.push({ reference: ref, levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 540, hanging: 360 } } } }] });
  items.forEach((t) => body.push(new Paragraph({ children: runs(t), numbering: { reference: ref, level: 0 }, spacing: { after: 60, line: 264 } })));
};
const Code = (lines) => {
  lines.forEach((l, i) => body.push(new Paragraph({
    children: [new TextRun({ text: l === "" ? " " : l, font: MONO, size: 18, color: INK })],
    shading: { type: ShadingType.CLEAR, fill: "F1F3F6", color: "auto" },
    spacing: { before: i === 0 ? 80 : 0, after: i === lines.length - 1 ? 160 : 0, line: 240 }, indent: { left: 160, right: 160 },
    keepNext: i < lines.length - 1, keepLines: true,
  })));
};

let figure = 0;
function Img(file, caption, widthIn = 6.5) {
  const full = path.join(images, file);
  const data = fs.readFileSync(full);
  const w = data.readUInt32BE(16), h = data.readUInt32BE(20); // PNG IHDR
  const width = Math.round(widthIn * 96);
  const height = Math.round(width * h / w);
  figure++;
  body.push(new Paragraph({
    alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120, after: 60 },
    children: [new ImageRun({ type: "png", data, transformation: { width, height }, altText: { title: caption, description: caption, name: file } })],
  }));
  body.push(new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 200 }, children: [new TextRun({ text: `Figure ${figure}. `, bold: true, size: 18, color: MUTED }), ...runs(caption, { size: 18, color: MUTED })] }));
}

function TableOf(headers, rows, widths) {
  const total = widths.reduce((a, b) => a + b, 0);
  const border = { style: BorderStyle.SINGLE, size: 4, color: "C9CED6" };
  const borders = { top: border, bottom: border, left: border, right: border };
  const cell = (text, i, head) => new TableCell({
    borders, width: { size: widths[i], type: WidthType.DXA },
    shading: head ? { type: ShadingType.CLEAR, fill: "DCEFEC", color: "auto" } : undefined,
    margins: { top: 60, bottom: 60, left: 100, right: 100 },
    children: [new Paragraph({ children: runs(text, head ? { bold: true, size: 19 } : { size: 19 }), spacing: { after: 0, line: 252 } })],
  });
  body.push(new Table({
    width: { size: total, type: WidthType.DXA }, columnWidths: widths,
    rows: [new TableRow({ tableHeader: true, children: headers.map((h, i) => cell(h, i, true)) }), ...rows.map((r) => new TableRow({ children: r.map((c, i) => cell(c, i, false)) }))],
  }));
  body.push(new Paragraph({ spacing: { after: 120 }, children: [] }));
}

const numberings = [{
  reference: "bullets",
  levels: [0, 1, 2].map((level) => ({
    level, format: LevelFormat.BULLET, text: ["•", "–", "·"][level], alignment: AlignmentType.LEFT,
    style: { paragraph: { indent: { left: 540 + level * 360, hanging: 300 } } },
  })),
}];

// ═════════════════════════════ the guide ═════════════════════════════

H1("About this guide");
P("This guide describes every feature of **AVA Synthetic Patients**, a desktop application that makes realistic but entirely made-up patients and writes them in the file formats healthcare software exchanges: FHIR R4, HL7 v2.5.1, X12 005010, NCPDP D.0, C-CDA R2.1 and CSV.");
P("It is written for the people who use the data: testers and quality engineers, interface and integration developers, claims and eligibility analysts, implementation teams, trainers, and anyone who needs health data that is safe to share. Chapters 2 to 12 follow the window from top to bottom; chapters 13 to 19 are reference material to dip into.");
P("Every picture in this guide was taken from the application itself, running the same code you download, with the population made from seed 2026. Every person, identifier and record shown is invented.");
TableOf(["Convention", "Meaning"], [
  ["**Generate**", "A button, tab, menu item or setting in the window."],
  ["File › Write Files…", "A menu, then the item in it."],
  ["Ctrl+G", "A keyboard shortcut (⌘ on a Mac where the system uses it)."],
  ["`--patients 500`", "Something you type: a command, an option, a file or a value."],
], [2600, 6760]);

H1("Introduction");
H2("What it does");
P("AVA Synthetic Patients generates a population of people and lives each of them, month by month, through ten years (or however many you choose) of health care: wellness visits and vaccines, chronic illness that starts and is treated, acute illness and emergencies, pregnancies and births, cancers found by screening, social needs, prescriptions filled, insurance that changes, and the claims, payments and denials that follow. It then writes the same people in every format at once, and checks every file it writes.");
Img("patient.png", "The main window on the Patient tab: a made-up patient's record, visits and results over time.");
H2("Who uses it, and for what");
TableOf(["Who", "What they use it for"], [
  ["Testers and QA engineers", "Repeatable test data for every release: the same seed makes the same files, so tests can regenerate their fixtures instead of storing them."],
  ["Interface and integration developers", "HL7 feeds (ADT, ORU, VXU, SIU, ORM, DFT, RDE, MDM) and FHIR Bundles to drive an interface engine, a FHIR server or an EHR import."],
  ["Payer and provider IT, claims teams", "837P and 837I claims, 835 remittances with every kind of adjustment and denial, 277CA, 276/277, 270/271, 278 and 834 enrollment, to test adjudication, posting, eligibility and enrollment systems."],
  ["Pharmacy and PBM systems", "NCPDP D.0 B1 claims and responses, paid and rejected, through Part D and commercial drug plans."],
  ["Analytics and data teams", "CSV tables of a whole population whose prevalence, ages and costs look like a real one, to build and demonstrate reports and dashboards."],
  ["Trainers, sales and demos", "Records that look real and are safe to show on screen, send by e-mail or put in a slide."],
  ["AI and automation work", "An MCP server and a built-in AI Chat, so Claude or a local model can make the data a test needs (\"50 diabetics on Medicare\") and write it where you want."],
], [2700, 6660]);
H2("Five ideas behind it");
Bullets([
  "**Made up, and safe to share.** No real person is in it. Names are common ones; towns, streets, employers and payers are invented; phone numbers are in 555-0100 to 555-0199; Social Security numbers start with 9, which is never issued; NPIs have valid check digits but belong to no one.",
  "**The same settings always make the same people.** A seed and a handful of settings make a population; patient 7 is the same patient whether you make 10 or 10,000. Keep the settings, not the files.",
  "**Lives, not rows.** People live in households that share an address and a health plan; a diabetic's HbA1c falls when metformin starts; a hospital stay has its emergency visit, its prior authorization, its 837I, its 835 paid by DRG and its discharge summary.",
  "**One patient, every format.** The visit in the ADT feed is the Encounter in the FHIR Bundle and the encounter in the C-CDA document; the lab results in the ORU are the Observations; the prescription in the RDE is the one filled in the NCPDP claim.",
  "**Everything is checked.** FHIR against the R4 specification, HL7 for structure and values, X12 down to the cent, NCPDP and C-CDA for what their standards require.",
]);

H1("Getting started");
H2("Downloading and running");
P("Builds for Windows, macOS and Linux, on Intel/AMD and ARM, are on the project's releases page: **github.com/Harlock123/AVASyntheticPatients/releases/latest**. Nothing else needs installing: the .NET runtime is included.");
TableOf(["System", "Download", "To run"], [
  ["Windows (x64, x86, ARM64)", "`AVASyntheticPatients-win-x64.zip` (or `-win-x86`, `-win-arm64`)", "Unzip and run `AVASyntheticPatients.exe`."],
  ["macOS (Apple silicon, Intel)", "`AVASyntheticPatients-osx-arm64.tar.gz` (or `-osx-x64`)", "Untar and open `AVASyntheticPatients.app`. It isn't signed with a developer certificate, so the first time, right-click it and choose Open (or allow it in System Settings › Privacy & Security)."],
  ["Linux (x64, ARM64, ARM)", "`AVASyntheticPatients-linux-x64.tar.gz` (or `-linux-arm64`, `-linux-arm`)", "Untar and run `./AVASyntheticPatients`. Run `./AVASyntheticPatients install-desktop` once to put it in the app launcher with its icon (`uninstall-desktop` takes it out)."],
], [2300, 3700, 3360]);
P("To build it yourself you need the .NET 10 SDK: `dotnet run --project src/AVASyntheticPatients` from a copy of the source.");
H2("The window");
P("The window opens with a population already made from the default settings, so there is something to look at straight away. It has five parts:");
Bullets([
  "**The menu bar**: File, View, AI and Help (chapter 18 lists every item).",
  "**The settings panel** on the left: who to make (PEOPLE), over what time (HISTORY), the insurance mix (INSURANCE AND CLAIMS), the **Generate** button, and what to write (WRITE) with **Write Files…** below it.",
  "**The tabs**: Population, Patient, Output, Checks and Statistics.",
  "**The status bar** along the bottom, which says what just happened (for example \"Made 60 patients (seed 2026) in 0.1 s, 1,755 visits, 1,769 claims.\").",
  "**The AI Chat**, which docks on the right when you press F12 (chapter 12).",
]);
Note("You can drag the divider between the settings panel and the tabs to make either wider. View › Bigger Text (Ctrl+=) and Smaller Text (Ctrl+−) change the size of the text in the tabs.");

H1("Making a population");
P("Set who you want in the settings panel and press **Generate** (or Ctrl+G). A thousand patients take a second or two.");
TableOf(["Setting", "What it does"], [
  ["Seed", "The number the population grows from. The same seed and settings always make the same people. **New** picks a different seed."],
  ["Patients", "How many patients: 1 to 100,000."],
  ["Youngest, Oldest", "The age range (0 to 110). Patients are the members of households whose ages are in the range, so a family's children are patients only when children are wanted."],
  ["State", "Where they live: OR, WA, CA, TX, NY, IL, FL, OH, GA or MA. It sets ZIP codes (the state's real first three digits), area codes and the time zone; towns and streets are invented."],
  ["As of", "The generator's \"today\", YYYY-MM-DD. Nothing happens after it."],
  ["Years", "How many years of visits, results and claims each record holds (1 to 30). Problems and drugs that started before are kept."],
  ["Illness", "How common long-term conditions are: 1× is typical US rates, 2× doubles every chronic condition, 0.5× halves them (0.25× to 3×)."],
  ["Medicaid %", "The share of people under 65 on Medicaid (children twice as likely). Everyone 65 and over has Medicare."],
  ["Uninsured %", "The share of people under 65 with no insurance."],
  ["Denied %", "How often payers deny claims, in whole or in part, beyond the claims denied because coverage had lapsed."],
], [1900, 7460]);
H2("Keeping and reusing settings");
Bullets([
  "**File › Save Settings As…** writes the settings to a small JSON file.",
  "**File › Open Settings…** reads one back and makes the same people again.",
  "Every folder of files the application writes has a `manifest.json` with the settings that made it (chapter 10).",
  "The application can also start with settings from the command line: `AVASyntheticPatients --seed 2026 --patients 500` (chapter 14).",
]);
Note("Because the same settings make the same people, a test suite can keep a one-line settings file and regenerate its data, rather than storing megabytes of fixtures.");

H1("The Population tab");
P("The Population tab lists everyone: their number, name, age and sex, MRN, insurance today, and their active problems. Click a patient to choose them; the Patient and Output tabs then show that person.");
Img("population.png", "The Population tab: 250 made-up patients.");
H2("Finding people");
P("Three filters along the top narrow the list, and the count beside them says how many match:");
Bullets([
  "**Name or MRN**: type part of a name or a medical record number.",
  "**Condition**: anyone who has (or had) one of the generator's conditions, from asthma to Alzheimer's disease.",
  "**Insurance**: Medicare, Medicaid, Commercial or Uninsured, as of today.",
]);
Img("population-filtered.png", "Filtered to people with type 2 diabetes on Medicare: 18 of 250.");

H1("The Patient tab");
P("The Patient tab is one person's whole record. On the left, from the top:");
Bullets([
  "**Who they are**: name, sex, age and birth date, MRN, SSN, address, phone and e-mail, race, ethnicity, language, smoking status, their primary care doctor and clinic, and the date of death if they died.",
  "**Household**: the kind of household (single, couple, family, single parent, older people), its income band, and the other members with their relationship and patient number.",
  "**Insurance** over time: each plan, member ID, whose plan it is (self, spouse, child), and the dates.",
  "**Problems**: conditions with their ICD-10-CM codes and when they started (and ended), including social needs found by screening.",
  "**Medications**, **allergies** and **immunizations**.",
  "**Claims**: how many, how many were paid, denied or are pending, and the money charged and paid.",
  "**Prior authorizations** and **prescriptions filled**.",
]);
P("Below the record, **Visits** lists every encounter, newest first: date, kind (wellness, office, urgent, emergency, inpatient, outpatient, prenatal, behavioral, immunization), why, the diagnoses, and whether its claim was paid. A visit whose claim was denied in whole or part is in orange.");
P("On the right, **Results over time** draws every test with two or more results as a graph: HbA1c, blood pressure, LDL cholesterol, creatinine, eGFR, BMI, weight, screening scores and more. The reference range is shaded; values outside it are orange; the latest value is at the top right.");
Img("patient-stay.png", "A patient with diabetes and high blood pressure: HbA1c, blood pressure and LDL respond to treatment over the years.");

H1("The Output tab");
P("The Output tab shows the chosen patient in any format, exactly as the files would have it. Choose the format from the list at the top. The note beside it says how big the text is, and that Write Files writes everyone (this is one patient's part).");
P("The view draws only the lines on screen, so even a 3 MB FHIR Bundle appears at once. Segment names, JSON keys and separators are coloured to make the structure easy to read. You can select and copy any of it.");
TableOf(["View", "What it shows"], [
  ["`fhir`", "A FHIR R4 collection Bundle: the patient and everything about them, with the practitioners, organizations, payers and family they refer to."],
  ["`fhir-transaction`", "The same as a transaction Bundle (a PUT for each resource), ready to POST to a FHIR server."],
  ["`ndjson`", "Bulk data: a line per resource, grouped by type, as a FHIR server's $export writes it."],
  ["`hl7-adt`, `hl7-oru`, `hl7-vxu`, `hl7-siu`, `hl7-orm`, `hl7-dft`, `hl7-rde`, `hl7-mdm`", "HL7 v2.5.1 messages: admissions and registrations, lab results, vaccinations, appointments, lab orders, charges, prescriptions and notes."],
  ["`x12-837`, `x12-837i`", "Professional and institutional (hospital) claims."],
  ["`x12-277ca`, `x12-835`", "The payer's acknowledgment of claims; remittances (payments and adjustments)."],
  ["`x12-270`, `x12-271`", "An eligibility inquiry and its answer."],
  ["`x12-276`, `x12-277`", "A claim status inquiry and its answer."],
  ["`x12-278`, `x12-834`", "Prior authorization requests and responses; enrollment from the employer or Medicaid."],
  ["`ncpdp`", "Pharmacy claims: each B1 request followed by its response."],
  ["`cda`", "C-CDA R2.1 documents: discharge summaries and progress notes."],
  ["`notes`", "The visit notes as plain text."],
  ["`csv`", "The patient's rows of every CSV table."],
], [3400, 5960]);
Img("output-fhir.png", "A FHIR R4 Bundle.");
Img("output-hl7-oru.png", "Lab results as HL7 ORU^R01 messages.");
Img("output-x12-837i.png", "A hospital stay's 837I claim: type of bill, admission, DRG, ICD-10-PCS procedures and revenue-code lines.");
Img("output-x12-835.png", "835 remittances: payments with contractual, deductible, copay and denial adjustments.");
Img("output-x12-834.png", "834 enrollment from an employer, with the subscriber and dependents.");
Img("output-x12-278.png", "278 prior authorization: an admission review, certified with a number.");
Img("output-ncpdp.png", "NCPDP D.0 pharmacy claims and the plan's responses.");
Img("output-cda.png", "A C-CDA discharge summary.");
Img("output-notes.png", "Visit notes as plain text.");
Img("output-csv.png", "The patient's rows in the CSV tables.");

H1("The Checks tab");
P("**Check Everything** makes every file the ticked formats would write (chapter 10), for the whole population, and checks each one. It runs in the background and counts as it goes; the verdict says how many files were checked and whether any has a problem. Each problem found is listed with its file, where in the file it is, and what is wrong.");
Img("checks.png", "271 files checked across FHIR, HL7, X12, NCPDP and C-CDA: every one is sound.");
P("CSV files have nothing to check. NDJSON is checked a resource type at a time and takes much longer on big populations, so leave it unticked unless you need it. Chapter 17 lists what each check looks at.");

H1("The Statistics tab");
P("The Statistics tab describes the population as a whole, as bar charts:");
Bullets([
  "**Ages**, households and the share of women.",
  "**Long-term conditions among adults**: each condition's prevalence today.",
  "**Social needs** found by screening: food insecurity, housing instability, lack of transport.",
  "**Insurance today**: patients by payer, and how many died.",
  "**Visits** by kind, and **events**: births, heart attacks, strokes, hip and wrist fractures, cancers found, deaths.",
  "**Records**: observations, medications, immunizations, notes and prior authorizations.",
  "**Claims** by status (with how many were the hospital's), **denials** by reason (X12 claim adjustment reason codes) and lines denied.",
  "**Prescriptions filled**: paid, cash and rejected.",
  "**Money**: charged, allowed, paid by payers, owed by patients, and paid by drug plans.",
]);
Img("statistics.png", "The Statistics tab.");
P("**File › Export Statistics…** saves the patients table as a CSV file or an Excel workbook (.xlsx).");

H1("Writing files");
H2("Choosing what to write");
P("The WRITE section at the bottom of the settings panel has a checkbox for each format. **All** and **None**, beside the heading, tick or clear everything at once.");
P("Five formats have file types inside them, and an arrow (▸) beside them opens a checkbox for each type:");
TableOf(["Format", "File types you can choose"], [
  ["`hl7`", "ADT, ORU, VXU, SIU, ORM, DFT, RDE, MDM"],
  ["`x12`", "837P, 837I, 277CA, 835, 270, 271, 276, 277, 278 request, 278 response, 834"],
  ["`ncpdp`", "requests, responses"],
  ["`cda`", "discharge summaries, progress notes"],
  ["`csv`", "households, patients, coverages, encounters, conditions, observations, medications, immunizations, allergies, procedures, claims, claim_lines, prior_authorizations, pharmacy_claims, notes"],
], [1600, 7760]);
P("A format's own box is ticked when all its types are, shows a dash when some are, and is clear when none are; clicking it ticks or clears the whole group. The count beside it (\"2 of 11\") shows the choice while the list is closed. Only the chosen types are made, so writing two X12 transactions is also quicker than writing eleven. The choice is remembered from one run to the next.");
Img("write-choices-panel.png", "Writing FHIR and only the X12 837P and 834 files. X12's list is open.", 2.6);
H2("X12: a file per payer, or one per transaction");
P("X12 files come one per transaction and payer, for example `x12/834-SYNBP1.x12`, because that is how they are exchanged: each file is an interchange whose envelope (ISA and GS segments) is addressed to one trading partner, so a health plan only receives its own members and claims. The name is the transaction and the payer's ID (the table in chapter 16 lists them).");
P("Tick **One file per transaction**, at the bottom of X12's list, to get `x12/834.x12` instead: every payer's interchange in one file, one after another, each still addressed to its own payer. The checks then check each interchange in the file separately.");
H2("Write Files");
Steps([
  "Choose the formats and file types.",
  "Press **Write Files…** (or Ctrl+S).",
  "Choose a folder. The application makes a new folder inside it, named for the seed and size (`synthetic-seed2026-250`, then `-2`, `-3`… if that exists), and writes everything there.",
]);
P("It never writes into a folder that has anything in it, so nothing is ever overwritten. The folder looks like this:");
Code([
  "synthetic-seed2026-250/",
  "  fhir/               a collection Bundle per patient (Brown_Maria_3f2a9c1d.json)",
  "  fhir-transactions/  the same as transaction Bundles, to POST to a server",
  "  ndjson/             bulk data: Patient.ndjson, ExplanationOfBenefit.ndjson…",
  "  hl7/                adt, oru, vxu, siu, orm, dft, rde, mdm: feeds in time order",
  "  x12/                for each payer: 837P, 837I, 277CA, 835, 270, 271,",
  "                      276, 277, 278-request, 278-response, 834",
  "  ncpdp/              for each drug plan: requests and responses",
  "  cda/                a folder per patient: discharge summaries, progress notes",
  "  csv/                the 15 tables (every row carries the patient's id)",
  "  manifest.json       the settings, the formats chosen, the files written",
]);
P("`manifest.json` records the settings that made the files, the formats and file types chosen (for example `\"x12:837P+834\"`), how the X12 files were laid out, and the list of files, so the same folder can be made again.");

H1("Themes");
P("**View › Theme** changes the colours of the whole window: the panels, buttons and boxes, the graphs, the Output view, the AI Chat and the About box. The choice is remembered.");
Bullets([
  "**System** (the default) follows the computer's light or dark setting, and changes when it does. Where the computer doesn't say, it is dark. On Windows and macOS it reads the system setting; on Linux it asks the desktop's settings portal (and GNOME's setting).",
  "**Dark themes**: Dark (the AVA applications' own), Nord, Dracula, Solarized Dark, Monokai, Gruvbox Dark, One Dark, Tokyo Night, Catppuccin Mocha and High Contrast Dark.",
  "**Light themes**: Light, Solarized Light, Gruvbox Light, Catppuccin Latte, Sepia and High Contrast Light.",
]);
P("Every theme is tested for readability: body text has a contrast of at least 7:1 against every background it appears on (the WCAG AAA level), headings 4.5:1, and coloured text 3:1.");
const grid = [["theme-light.png", "Light"], ["theme-nord.png", "Nord"], ["theme-solarized-light.png", "Solarized Light"], ["theme-dracula.png", "Dracula"], ["theme-gruvbox-dark.png", "Gruvbox Dark"], ["theme-high-contrast-light.png", "High Contrast Light"]];
{
  const half = Math.round(3.15 * 96);
  const cell = ([file, name]) => {
    const data = fs.readFileSync(path.join(images, file));
    const w = data.readUInt32BE(16), h = data.readUInt32BE(20);
    return new TableCell({
      width: { size: 4680, type: WidthType.DXA }, margins: { top: 60, bottom: 60, left: 60, right: 60 },
      borders: { top: { style: BorderStyle.NONE, size: 0, color: "FFFFFF" }, bottom: { style: BorderStyle.NONE, size: 0, color: "FFFFFF" }, left: { style: BorderStyle.NONE, size: 0, color: "FFFFFF" }, right: { style: BorderStyle.NONE, size: 0, color: "FFFFFF" } },
      children: [
        new Paragraph({ alignment: AlignmentType.CENTER, children: [new ImageRun({ type: "png", data, transformation: { width: half, height: Math.round(half * h / w) }, altText: { title: name, description: `The window in the ${name} theme`, name: file } })] }),
        new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 120 }, children: [new TextRun({ text: name, size: 18, color: MUTED, bold: true })] }),
      ],
    });
  };
  const rows = [];
  for (let i = 0; i < grid.length; i += 2) rows.push(new TableRow({ cantSplit: true, children: [cell(grid[i]), cell(grid[i + 1])] }));
  body.push(new Table({ width: { size: 9360, type: WidthType.DXA }, columnWidths: [4680, 4680], rows }));
  figure++;
  body.push(new Paragraph({ alignment: AlignmentType.CENTER, spacing: { before: 60, after: 200 }, children: [new TextRun({ text: `Figure ${figure}. `, bold: true, size: 18, color: MUTED }), new TextRun({ text: "Six of the sixteen themes.", size: 18, color: MUTED })] }));
}

H1("The AI Chat");
P("The AI Chat (F12, or AI › AI Chat) docks on the right of the window. Ask it, in plain words, for the data you need:");
Bullets([
  "\"make 50 patients with diabetes on Medicare\"",
  "\"find me a hospital stay denied for no authorization\"",
  "\"write FHIR transaction Bundles for a test server\"",
  "\"which of these patients had a stroke?\"",
  "\"rewrite patient 12's last discharge summary in a doctor's voice\"",
]);
P("The model works with the same tools agents outside the program get (chapter 13). Each tool call appears in the panel as it happens; the model shows you what it means by choosing patients and tabs in the window, and says the seed that makes its patients again. Everything in the application is made up, so there is nothing to keep from the model.");
Img("ai-chat.png", "Asked for denied Medicare claims, the chat makes 200 patients, lists the denials, checks the X12 and shows a remittance.");
H2("The chat's buttons");
TableOf(["Button", "What it does"], [
  ["**New Chat**", "Starts a new conversation; a kept one stays in History."],
  ["**History**", "Saved chats: reopen, export as Markdown or delete them, and choose whether to keep them. **Export This Chat…** writes the one on show as a Markdown file with its pictures."],
  ["**Timeline**", "Each reply that changed the window or wrote files: what it did, a **Preview** of the window before it, and **Go Back** to put the window back as it was. Files it wrote are kept."],
  ["**Setup…**", "Chooses the model and server (below)."],
  ["**Key…**", "Your Anthropic API key, or an OpenAI-compatible server's key. A server on your own computer needs none."],
  ["**Undo this reply**", "Under a reply that changed things: puts the population and view back as they were before it."],
  ["**Auto-continue**", "Lets the model carry on through several steps without waiting for you."],
], [2200, 7160]);
Img("ai-chat-timeline.png", "The Timeline: each reply that changed the window, with Preview and Go Back.");
H2("Choosing a model");
P("**Setup…** chooses the provider:");
Bullets([
  "**Anthropic API**: Claude with your Anthropic API key; or a server on your computer or network that speaks the same API, such as LM Studio or Ollama (leave the key empty).",
  "**OpenAI-compatible server**: LM Studio, Ollama, vLLM, llama.cpp, OpenAI, or a company's gateway. Give its base URL (for example `http://localhost:1234/v1`) and press **Refresh** to list its models.",
]);
P("For a small local model, tick **Core tools only**: it sees 12 tools instead of 22, which small models handle better. **Model sees pictures** lets a model that understands images look at the window. **Cost** sets a limit to stop a chat at, and the prices used to count what it costs; **Reset totals** forgets the day's and month's totals.");
Img("ai-chat-setup.png", "Setup: the provider, server, model, tools and cost limit.");

H1("Connecting AI agents (MCP)");
P("AVA Synthetic Patients is also a **Model Context Protocol (MCP) server**, so Claude Code, Claude Desktop or any MCP client can make populations, read them and write files.");
H2("Working with the open window");
Steps([
  "Turn on **AI › Allow AI Agents (MCP)**. It is off until you turn it on.",
  "Add the server to the agent. For Claude Code: `claude mcp add avasyntheticpatients -- /path/to/AVASyntheticPatients --mcp --attach`",
  "Ask the agent for data. It works with the population in the window, can choose patients and tabs to show you, and writes new files only in the working folder (**AI › Working Folder…** changes it; the default is your Documents folder).",
]);
H2("Without a window");
P("`AVASyntheticPatients --mcp --root FOLDER [--seed N --patients N]` runs the server with no window, writing into FOLDER. Add it to an agent the same way, without `--attach`.");
H2("Over the network");
P("**AI › Connect an Agent…** shows the commands for this computer and opens a network door: MCP over HTTP on port **8782** (or another), with an access token agents must send (`Authorization: Bearer <token>`). Tick **Let AI agents on other computers connect**, choose the port and the folder their files go in, and press **Apply**. **Show**, **Copy** and **New token** manage the token.");
Img("connect-agent.png", "Connect an Agent: the command for this computer, and the network door.", 5.2);
P("Plain HTTP sends the token and the data unencrypted: use it on a network you trust, or run `AVASyntheticPatients --mcp --http 8782 --cert FILE --key FILE` for HTTPS. Headless, the token comes from `--token` or the `AVASYNTHETICPATIENTS_MCP_TOKEN` environment variable. `AVASyntheticPatients --mcp --help` lists every option.");
H2("The tools");
TableOf(["Group", "Tools"], [
  ["The generator", "`describe_generator` (the settings, conditions and their codes, formats and file types), `generate`, `summarize_population`"],
  ["Patients and claims", "`list_patients` (by condition, insurance, age, sex, claim status, hospital stays, death), `get_patient`, `get_patient_as` (any format), `list_claims` (by status, denial reason, payer)"],
  ["Notes", "`get_note` (list a patient's notes or read one), `write_note` (replace a note with the agent's own words, in every format that carries notes)"],
  ["Files", "`check_output`, `write_files` (each takes formats whole or by file type, such as `x12:834,837P`; `write_files` takes `x12_one_file`)"],
  ["The view", "`render_view` (a picture of a patient beside a format), `get_view`, `show_in_view`"],
  ["Working in steps", "`batch`, `get_recording`, `save_steps`, `run_steps`, `checkpoint`, `diff`, `render_checkpoint`, `restore_checkpoint`"],
], [2200, 7160]);
H2("Recipes");
P("The server offers seven recipes (MCP prompts) that walk an agent through a common job: test data for a FHIR server; HL7 feeds for an interface engine; claims to test billing (a case for each denial reason, hospital stays and prior authorization); eligibility test cases; pharmacy test cases; a cohort with a condition; and checking everything the generator writes.");

H1("The command line");
P("The application can make files without opening a window, for build pipelines and test fixtures:");
Code([
  "AVASyntheticPatients --generate out/ --seed 2026 --patients 500 \\",
  "    --as-of 2026-11-30 --formats fhir,hl7,x12,ncpdp,cda --check",
]);
P("It makes the population, checks it if `--check` is given (writing nothing, and exiting with 1, if anything isn't sound), writes the files into the new folder, and exits with 0.");
TableOf(["Option", "Meaning"], [
  ["`--generate FOLDER`", "Write the files into FOLDER (new, or empty) and exit."],
  ["`--seed N`, `--patients N`", "The seed and how many patients."],
  ["`--min-age N`, `--max-age N`", "The age range."],
  ["`--as-of YYYY-MM-DD`, `--years N`", "The generator's today, and how many years of history."],
  ["`--state XX`", "OR, WA, CA, TX, NY, IL, FL, OH, GA or MA."],
  ["`--medicaid-share`, `--uninsured-share`, `--denial-rate`", "The insurance mix and denial rate, as fractions (0.18)."],
  ["`--illness X`", "How common long-term conditions are (1 is typical)."],
  ["`--formats LIST`", "The formats, comma-separated: `fhir`, `fhir-transaction`, `ndjson`, `hl7`, `x12`, `ncpdp`, `cda`, `csv`. A format can be narrowed to some of its file types: `x12:834,837P`, `hl7:adt`, `ncpdp:requests`, `cda:progress-note`, `csv:patients+claims`. Default: all."],
  ["`--x12-one-file`", "X12 as one file per transaction, every payer's interchange in it."],
  ["`--check`", "Check every file before writing; write nothing if any isn't sound."],
  ["`--mcp …`", "Run as an MCP server (chapter 13); `--mcp --help` lists its options."],
], [3300, 6060]);
P("Without `--generate`, the same settings options open the window with that population: `AVASyntheticPatients --seed 2026 --patients 500`.");

H1("What's in the data");
H2("Households");
P("People live in households: singles, couples, families, single parents and older people. A household shares an address, a phone, a family name, an income band and, through a working adult, an employer's health plan with a subscriber and dependents. A household's children are born to its mother, so her delivery and the baby's newborn stay fall on the baby's birthday.");
H2("A life, month by month");
Bullets([
  "**Routine care**: wellness visits on the pediatric schedule, then yearly; the CDC childhood and adult vaccines; a flu shot most seasons.",
  "**Chronic conditions** that start by age and risk (obesity, smoking, food insecurity) and are treated, with results that move with treatment: HbA1c falls on metformin, blood pressure on lisinopril, LDL on atorvastatin.",
  "**Mental health and substance use**: depression and anxiety with PHQ-9 and GAD-7 scores; alcohol use found by AUDIT-C with a brief intervention; opioid dependence treated with buprenorphine and drug screens; counselling sessions.",
  "**Cancers** of the breast, colon and prostate, found by mammograms, colonoscopies and PSA tests (or by symptoms later) and treated with surgery and oncology follow-up.",
  "**Alzheimer's disease**, with MoCA scores and donepezil.",
  "**Acute illness and injury**: colds, strep throat, ear infections, sprains, broken wrists.",
  "**Emergencies**: heart attacks, strokes and broken hips after falls, each with an emergency visit and a hospital stay.",
  "**Pregnancies**, with prenatal visits and a delivery.",
  "**Social needs**: food, housing and transport, screened for with the AHC tool, recorded as Z-coded health concerns, and changing care (missed follow-ups, more emergency visits, worse diabetes control).",
  "**Death**, at rates that rise with age and illness, at home or at the end of a hospital stay, after which nothing more happens.",
]);
H2("Insurance and claims");
Bullets([
  "Insurance changes: a new employer plan, a lapse, Medicaid, and Medicare with a Part D drug plan from the month someone turns 65.",
  "Every visit is billed: the practitioner's professional claim, and the hospital's institutional claim for a stay or outpatient procedure, stays paid by their MS-DRG.",
  "Hospital stays and outpatient surgery need prior authorization; without it, the claim is denied.",
  "Claims are adjudicated with copays, deductibles (Medicare Part A's for a stay), coinsurance and contractual adjustments, and paid by check each week. Some are denied (missing information, not medically necessary, no authorization, not covered, coverage lapsed, duplicates); some are still pending.",
  "Prescriptions are filled at a pharmacy and billed to the drug plan; some are rejected first (refill too soon, prior authorization required). Without coverage, a prescription is paid in cash.",
  "Every visit has a note: a progress note, or a discharge summary for a stay. An AI agent can rewrite any note, and the new words go out in every format that carries notes.",
]);
H2("Codes");
TableOf(["Kind", "Code systems"], [
  ["Conditions and procedures", "SNOMED CT and ICD-10-CM (conditions, social needs, external causes); ICD-10-PCS and MS-DRG v42.1 for hospital stays"],
  ["Results and notes", "LOINC for labs, vital signs, surveys (PHQ-9, GAD-7, AUDIT-C, MoCA, the AHC social-needs tool) and note types, with UCUM units"],
  ["Drugs and vaccines", "RxNorm, with an active NDC for each drug; CVX for vaccines"],
  ["Claims", "CPT and HCPCS numbers, UB-04 revenue codes, X12 claim adjustment reason codes, NCPDP reject codes"],
  ["People and providers", "NUCC provider taxonomy; CDC race and ethnicity codes"],
], [2600, 6760]);
P("Every SNOMED CT, LOINC and ICD-10-CM code and display was checked against HL7's terminology server, and every RxNorm code and NDC against the National Library of Medicine's RxNav. CPT, UB-04, NCPDP and X12 codes appear without their publishers' descriptions; the descriptions are the generator's own words.");

H1("File formats");
H2("FHIR R4");
P("Each resource claims its US Core 6.1 profile, and claims data its CARIN Blue Button 2.0 profile, in `meta.profile`:");
Bullets([
  "**People and organizations**: Patient (US Core race, ethnicity and birth sex; date of death), RelatedPerson (the household), Practitioner and Organization (with NPI and tax ID), Coverage (subscriber, relationship, group and plan, Rx BIN and PCN).",
  "**Clinical**: Encounter, Condition (problem list, encounter diagnoses, social needs as health concerns), Observation (vital signs, labs, smoking status, screening scores, social-needs answers), DiagnosticReport, MedicationRequest, MedicationDispense, Immunization, AllergyIntolerance, Procedure, DocumentReference (each note).",
  "**Claims**: Claim, and ExplanationOfBenefit in CARIN's four kinds (professional, outpatient institutional, inpatient institutional with DRG and ICD-10-PCS, pharmacy), with adjudication amounts, network and payment status, and denial reasons.",
]);
H2("HL7 v2.5.1");
TableOf(["Message", "What it carries"], [
  ["ADT^A01, A03, A04", "Admissions, discharges and registrations: PID, NK1 (household), PV1 (class, location, attending NPI, visit number, admit and discharge, disposition), DG1, IN1 with the subscriber."],
  ["ORU^R01", "Lab results: ORC, OBR and OBX with LOINC codes, UCUM units, reference ranges and H/L/N flags."],
  ["VXU^V04", "Vaccinations: RXA and RXR with CVX codes, lots and the administering provider."],
  ["SIU^S12", "Appointments: SCH, TQ1, RGS, AIS, AIG and AIL."],
  ["ORM^O01", "Lab orders."],
  ["DFT^P03", "Charges: FT1 with the charge codes, CPT and diagnoses."],
  ["RDE^O11", "Prescriptions: RXE in RxNorm."],
  ["MDM^T02", "Notes: TXA and the note's lines in OBX."],
], [2200, 7160]);
H2("X12 005010");
P("Every interchange is marked as test data (ISA15 `T`).");
TableOf(["Transaction", "What it carries"], [
  ["837P (X222A1)", "Professional claims, a transaction set for each week's submissions. A dependent's claim has the subscriber, then the patient."],
  ["837I (X223A2)", "Institutional claims: type of bill, statement dates, admission, CL1, principal and admitting diagnoses, ICD-10-PCS procedures, the DRG, the attending physician, the prior authorization number and revenue-code lines."],
  ["277CA (X214)", "The payer's acknowledgment of each week's claims, with accepted counts and amounts."],
  ["835 (X221A1)", "A transaction set per payment. Professional and outpatient claims are paid by line with CAS adjustments; a stay is paid by its DRG at claim level, with Medicare's Part A deductible."],
  ["270/271 (X279A1)", "Eligibility as of today: active (plan, copay, deductible and what's left of it, coinsurance) or inactive."],
  ["276/277 (X212)", "The status of open and recently paid or denied claims."],
  ["278 (X217)", "Prior authorization requests and responses: admission reviews and outpatient surgery, certified with a number."],
  ["834 (X220A1)", "Enrollment from each sponsor (the employer, or the state's Medicaid), with the reason for each addition and termination."],
], [2000, 7360]);
P("Files are named for the transaction and the payer's ID:");
TableOf(["Payer ID", "Payer", "Kind"], [
  ["SYNBP1", "Bluepine Health Plan", "Commercial"],
  ["SYNHS1", "Harborstone Insurance", "Commercial"],
  ["SYNNV1", "Northvale Mutual Health", "Commercial"],
  ["SYNMC1", "The state's Medicaid", "Medicaid"],
  ["SYNMB1", "Medicare", "Medicare (no 834: Medicare enrollment doesn't come by 834)"],
  ["SYNPD1", "Cascade Medicare Rx (PDP)", "Part D drug plan (NCPDP only)"],
], [1600, 3200, 4560]);
P("\"SYN\" marks every ID as made up. The submitter is the AVA Synthetic Clearinghouse (`AVASYNTH`).");
H2("NCPDP D.0");
P("B1 billing transmissions, one per line: the 56-character transaction header (BIN, PCN, the pharmacy's NPI, the date), then the insurance, patient, claim (Rx number, NDC, quantity, days' supply, fill and refills, prior authorization), prescriber and pricing segments, with amounts in signed overpunch. Responses are paid (what the plan paid and the patient pays) or rejected (79, refill too soon; 75, prior authorization required).");
H2("C-CDA R2.1");
P("A Discharge Summary for every hospital stay and a Progress Note for each visit in the record's last year, each with the US Realm Header and the sections its template needs: for progress notes, allergies, medications, subjective, objective, assessment and plan of treatment; for discharge summaries, allergies, hospital course, discharge diagnosis, procedures, discharge medications and plan of treatment.");
H2("CSV");
P("Fifteen tables, every row carrying the patient's id: households, patients, coverages, encounters, conditions, observations, medications, immunizations, allergies, procedures, claims, claim_lines, prior_authorizations, pharmacy_claims and notes.");

H1("What the checks look at");
TableOf(["Format", "Checks"], [
  ["FHIR", "Each Bundle (and each NDJSON file) against the R4 definitions with AVA FHIR Explorer's validator: unknown elements, cardinality, value formats, required value sets, reference targets, Bundle rules and the specification's invariants."],
  ["HL7 v2", "MSH encoding characters, version, time stamp and unique control IDs; the segments each message type needs; PID's MRN, name, birth date and sex, and time of death; OBX after OBR and numeric values for NM; RXA's CVX and completion status; RXE's RxNorm code; FT1's dates, type and amount; TXA's document number and authentication; PV1's discharge disposition."],
  ["X12", "The ISA's fixed width; GS/GE and ISA/IEA control numbers and counts; every SE's segment count; the HL hierarchy; every NPI's check digit. 837P/837I: claim totals against their lines, diagnosis pointers, revenue codes, CL1 on inpatient claims. 835: each line's and claim's charge less payment equal to its adjustments, patient responsibility, and the payment against its claims. 834: every member's identifier, name and coverage. 277CA: accepted totals. 277: every claim has a status. A file with several interchanges is checked one interchange at a time."],
  ["NCPDP", "The 56-character header; the insurance, patient, claim, prescriber and pricing segments; 11-digit NDCs, quantity and days' supply; NPIs; gross amount = ingredient cost + dispensing fee; each response paid with amounts, or rejected with a reason."],
  ["C-CDA", "Well-formed XML; the US Realm Header; the document template; the patient's name, sex and birth time; the encounter's times; every section's code, title and text; the sections the template requires; valid NPIs."],
], [1500, 7860]);
P("The built-in FHIR check is against base R4. During development, samples of every kind of resource were also validated with HL7's official validator against US Core 6.1.0 and CARIN Blue Button 2.0.0, and C-CDA documents against C-CDA, with no errors.");

H1("Menus and keyboard shortcuts");
TableOf(["Menu", "Item", "Shortcut", "What it does"], [
  ["File", "Generate", "Ctrl+G", "Make a population from the settings."],
  ["File", "Write Files…", "Ctrl+S", "Write the chosen formats into a new folder."],
  ["File", "Open Settings…", "Ctrl+O", "Read saved settings and make that population."],
  ["File", "Save Settings As…", "", "Save the settings to a file."],
  ["File", "Export Statistics…", "", "Save the patients table as .csv or .xlsx."],
  ["File", "Exit", "", "Close the application."],
  ["View", "Bigger Text / Smaller Text", "Ctrl+= / Ctrl+−", "Change the text size in the tabs."],
  ["View", "Theme", "", "System, or one of sixteen palettes (chapter 11)."],
  ["AI", "AI Chat", "F12", "Show or hide the AI Chat."],
  ["AI", "Working Folder…", "", "Where the chat and agents write new files."],
  ["AI", "Allow AI Agents (MCP)", "", "Let MCP agents on this computer work with the window."],
  ["AI", "Connect an Agent…", "", "Commands for agents, and the network door."],
  ["Help", "About", "", "The version, what the application is for, and a link to this guide."],
], [900, 2600, 1700, 4160]);
Img("about.png", "Help › About.", 4.2);

H1("Questions and answers");
H3("Why does writing the 834 make several files?");
P("Because X12 is exchanged per trading partner: each file is one interchange addressed to one payer (chapter 10). Tick **One file per transaction** under X12 for a single file holding every payer's interchange.");
H3("Why is there no 834 for Medicare?");
P("Medicare enrollment doesn't arrive by 834 from an employer or a state, so the generator writes 834s for the commercial plans and Medicaid only.");
H3("Write Files says the folder isn't empty.");
P("The application never writes into a folder with anything in it, so nothing is overwritten. Choose the parent folder: it makes a new, numbered folder inside it.");
H3("Will I get the same data tomorrow?");
P("Yes, with the same settings, including **As of**. If As of is left at today's date, the population moves with the calendar; set it to a fixed date to make exactly the same files every time.");
H3("Checking is slow.");
P("Untick `ndjson` (it is checked a resource type at a time) or check a smaller population: the checks look at every file the ticked formats would write.");
H3("The theme doesn't follow my Linux desktop.");
P("System reads the desktop's settings portal (`org.freedesktop.appearance color-scheme`), then GNOME's setting. Where neither says, it is dark. Choose Light or Dark in View › Theme to set it yourself.");
H3("A small local model gets confused in the AI Chat.");
P("Tick **Core tools only** in Setup…: the model then sees 12 tools instead of 22, which small models handle better.");
H3("Is any of this real?");
P("No. Every person, identifier, address and record is invented. NPIs pass their check digit but belong to no one; SSNs start with 9; phone numbers are in the range kept for fiction; e-mail addresses are at example.com; pharmacy BINs are 9999xx; identifier systems use HL7's OID root for examples.");

H1("Licence and acknowledgements");
P("AVA Synthetic Patients is open source under the MIT licence, by Lonnie Watson. The source is at **github.com/Harlock123/AVASyntheticPatients**.");
Bullets([
  "The FHIR R4 definitions are HL7's, published under CC0.",
  "LOINC codes are from LOINC (Regenstrief Institute). SNOMED CT codes are used as identifiers only.",
  "CPT numbers, UB-04 revenue codes and NCPDP and X12 codes appear without their publishers' descriptions.",
  "NDCs are the FDA's. RxNorm is from the National Library of Medicine.",
  "Theme palettes are after Nord, Dracula, Solarized, Monokai, Gruvbox, One Dark, Tokyo Night and Catppuccin, whose authors publish them for anyone to use.",
]);

// ───────────── the title page and contents ─────────────
const titlePage = [
  new Paragraph({ spacing: { before: 2400 }, children: [new TextRun({ text: "AVA Synthetic Patients", font: FONT, size: 64, bold: true, color: INK })] }),
  new Paragraph({ spacing: { after: 240 }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: ACCENT, space: 8 } }, children: [new TextRun({ text: "User Guide", font: FONT, size: 40, color: ACCENT })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "Realistic patients who never existed, in every format healthcare software reads.", size: 26, color: MUTED, italics: true })] }),
  new Paragraph({ spacing: { before: 600 }, alignment: AlignmentType.CENTER, children: [new ImageRun({ type: "png", data: fs.readFileSync(path.join(images, "about-art.png")), transformation: { width: 592, height: 236 }, altText: { title: "Families lived, every format checked, your software tested", description: "A household, six file formats each checked, and a system under test", name: "about-art" } })] }),
  new Paragraph({ spacing: { before: 1200 }, children: [new TextRun({ text: `Version ${version}`, size: 24, bold: true, color: INK })] }),
  new Paragraph({ children: [new TextRun({ text: today, size: 22, color: MUTED })] }),
  new Paragraph({ spacing: { before: 120 }, children: [new TextRun({ text: "github.com/Harlock123/AVASyntheticPatients", size: 22, color: ACCENT })] }),
  new Paragraph({ children: [new PageBreak()] }),
  new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun("Contents")] }),
  ...contents.map((c) => new Paragraph({
    spacing: { after: 80 },
    children: [new InternalHyperlink({ anchor: c.id, children: [new TextRun({ text: c.text, color: INK, size: 23 })] })],
  })),
];

const doc = new Document({
  creator: "AVA Synthetic Patients",
  title: "AVA Synthetic Patients User Guide",
  description: `User guide for AVA Synthetic Patients ${version}`,
  styles: {
    default: { document: { run: { font: FONT, size: 22, color: INK } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 36, bold: true, color: ACCENT }, paragraph: { spacing: { before: 120, after: 200 }, keepNext: true, outlineLevel: 0 } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 28, bold: true, color: INK }, paragraph: { spacing: { before: 280, after: 120 }, keepNext: true, outlineLevel: 1 } },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 23, bold: true, color: INK }, paragraph: { spacing: { before: 200, after: 80 }, keepNext: true, outlineLevel: 2 } },
    ],
  },
  numbering: { config: numberings },
  sections: [{
    properties: { page: { size: { width: 12240, height: 15840 }, margin: { top: 1440, right: 1440, bottom: 1440, left: 1440 } }, titlePage: true },
    headers: {
      default: new Header({ children: [new Paragraph({ alignment: AlignmentType.RIGHT, children: [new TextRun({ text: "AVA Synthetic Patients · User Guide", size: 16, color: MUTED })] })] }),
      first: new Header({ children: [new Paragraph({ children: [] })] }),
    },
    footers: {
      default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [new TextRun({ children: ["Page ", PageNumber.CURRENT, " of ", PageNumber.TOTAL_PAGES], size: 16, color: MUTED })] })] }),
      first: new Footer({ children: [new Paragraph({ children: [] })] }),
    },
    children: [...titlePage, ...body],
  }],
});

Packer.toBuffer(doc).then((buf) => {
  fs.writeFileSync(out, buf);
  console.log(`Wrote ${out}: ${chapter} chapters, ${figure} figures.`);
});
