namespace AVASyntheticPatients.Core;

/// <summary>A condition the generator gives people: its SNOMED CT and ICD-10-CM codes.</summary>
public sealed record ConditionKind(string Key, Code Snomed, Code Icd10, bool Chronic);

/// <summary>A lab test or vital sign: LOINC code, unit (and its UCUM code), reference range and decimals shown.</summary>
public sealed record Test(Code Code, string Unit, string Ucum, decimal? Low, decimal? High, int Decimals);

/// <summary>A vaccine: its CVX code and the CPT code for the product on a claim.</summary>
public sealed record Vaccine(Code Cvx, string Cpt);

/// <summary>
/// A drug as a pharmacy dispenses it: a real NDC for the RxNorm product, the NCPDP unit (EA, GM, ML), how much is a
/// 30-day supply, the generator's price per unit, and whether it's a brand (a higher copay).
/// </summary>
public sealed record DrugProduct(string Ndc, string Unit, decimal PerMonth, decimal UnitCost, bool Brand);

/// <summary>An MS-DRG (v42.1) and the generator's relative weight for it (near CMS's, rounded).</summary>
public sealed record DrgInfo(Code Code, decimal Weight);

/// <summary>
/// The codes the generator uses, from the published code systems: SNOMED CT and ICD-10-CM for conditions, LOINC for
/// tests and vital signs, RxNorm for drugs, CVX for vaccines, CPT/HCPCS on claims (the numbers only: the descriptions
/// here are the generator's own short words), and X12's claim adjustment reason codes on remittances.
/// </summary>
public static class Codes
{
    private static Code S(string code, string display) => new(Code.Snomed, code, display);
    private static Code I(string code, string display) => new(Code.Icd10, code, display);
    private static Code L(string code, string display) => new(Code.Loinc, code, display);
    private static Code R(string code, string display) => new(Code.RxNorm, code, display);
    private static Code V(string code, string display) => new(Code.Cvx, code, display);
    /// <summary>A procedure code on a claim: CPT for five digits, HCPCS Level II for a letter and four digits.</summary>
    public static Code Cpt(string code, string display) => new(char.IsAsciiLetter(code[0]) ? Code.Hcpcs : Code.Cpt, code, display);

    // ───────────────────────────── conditions ─────────────────────────────

    public static readonly ConditionKind Hypertension = new("hypertension", S("59621000", "Essential hypertension"), I("I10", "Essential (primary) hypertension"), true);
    public static readonly ConditionKind Diabetes = new("diabetes", S("44054006", "Diabetes mellitus type 2"), I("E11.9", "Type 2 diabetes mellitus without complications"), true);
    public static readonly ConditionKind Hyperlipidemia = new("hyperlipidemia", S("55822004", "Hyperlipidemia"), I("E78.5", "Hyperlipidemia, unspecified"), true);
    public static readonly ConditionKind Asthma = new("asthma", S("195967001", "Asthma"), I("J45.909", "Unspecified asthma, uncomplicated"), true);
    public static readonly ConditionKind Copd = new("copd", S("13645005", "Chronic obstructive pulmonary disease"), I("J44.9", "Chronic obstructive pulmonary disease, unspecified"), true);
    public static readonly ConditionKind Ckd = new("ckd", S("433144002", "Chronic kidney disease stage 3"), I("N18.30", "Chronic kidney disease, stage 3 unspecified"), true);
    public static readonly ConditionKind Depression = new("depression", S("36923009", "Major depression, single episode"), I("F32.9", "Major depressive disorder, single episode, unspecified"), true);
    public static readonly ConditionKind Obesity = new("obesity", S("414916001", "Obesity"), I("E66.9", "Obesity, unspecified"), true);
    public static readonly ConditionKind HeartAttack = new("nstemi", S("401314000", "Acute non-ST segment elevation myocardial infarction"), I("I21.4", "Non-ST elevation (NSTEMI) myocardial infarction"), false);
    public static readonly ConditionKind Sinusitis = new("sinusitis", S("444814009", "Viral sinusitis"), I("J01.90", "Acute sinusitis, unspecified"), false);
    public static readonly ConditionKind Bronchitis = new("bronchitis", S("10509002", "Acute bronchitis"), I("J20.9", "Acute bronchitis, unspecified"), false);
    public static readonly ConditionKind Strep = new("strep", S("43878008", "Streptococcal sore throat"), I("J02.0", "Streptococcal pharyngitis"), false);
    public static readonly ConditionKind OtitisMedia = new("otitis", S("65363002", "Otitis media"), I("H66.90", "Otitis media, unspecified, unspecified ear"), false);
    public static readonly ConditionKind AnkleSprain = new("sprain", S("44465007", "Sprain of ankle"), I("S93.401A", "Sprain of unspecified ligament of right ankle, initial encounter"), false);
    public static readonly ConditionKind Pregnancy = new("pregnancy", S("72892002", "Normal pregnancy"), I("Z34.90", "Encounter for supervision of normal pregnancy, unspecified, unspecified trimester"), false);
    public static readonly ConditionKind Anxiety = new("anxiety", S("21897009", "Generalized anxiety disorder"), I("F41.1", "Generalized anxiety disorder"), true);
    public static readonly ConditionKind AlcoholUse = new("alcohol", S("7200002", "Alcoholism"), I("F10.20", "Alcohol dependence, uncomplicated"), true);
    public static readonly ConditionKind OpioidUse = new("opioid", S("75544000", "Opioid dependence"), I("F11.20", "Opioid dependence, uncomplicated"), true);
    public static readonly ConditionKind BreastCancer = new("breast-cancer", S("254837009", "Malignant neoplasm of breast"), I("C50.911", "Malignant neoplasm of unspecified site of right female breast"), true);
    public static readonly ConditionKind ColonCancer = new("colon-cancer", S("363406005", "Malignant neoplasm of colon"), I("C18.9", "Malignant neoplasm of colon, unspecified"), true);
    public static readonly ConditionKind ProstateCancer = new("prostate-cancer", S("399068003", "Malignant neoplasm of prostate"), I("C61", "Malignant neoplasm of prostate"), true);
    public static readonly ConditionKind Alzheimers = new("alzheimers", S("26929004", "Alzheimer's disease"), I("G30.9", "Alzheimer's disease, unspecified"), true);
    public static readonly ConditionKind Stroke = new("stroke", S("422504002", "Ischemic stroke"), I("I63.9", "Cerebral infarction, unspecified"), false);
    public static readonly ConditionKind HipFracture = new("hip-fracture", S("5913000", "Fracture of neck of femur"), I("S72.001A", "Fracture of unspecified part of neck of right femur, initial encounter for closed fracture"), false);
    public static readonly ConditionKind WristFracture = new("wrist-fracture", S("263199001", "Fracture of distal end of radius"), I("S52.501A", "Unspecified fracture of the lower end of right radius, initial encounter for closed fracture"), false);
    // Social needs, found by screening (health concerns).
    public static readonly ConditionKind FoodInsecurity = new("food-insecurity", S("733423003", "Food insecurity"), I("Z59.41", "Food insecurity"), true);
    public static readonly ConditionKind HousingInstability = new("housing-instability", S("1156191002", "Housing instability"), I("Z59.811", "Housing instability, housed, with risk of homelessness"), true);
    public static readonly ConditionKind TransportInsecurity = new("transportation-insecurity", S("713458007", "Lack of access to transportation"), I("Z59.82", "Transportation insecurity"), true);

    /// <summary>The long-term conditions people get (and the statistics count), by key.</summary>
    public static readonly IReadOnlyList<ConditionKind> Chronic = [Hypertension, Diabetes, Hyperlipidemia, Asthma, Copd, Ckd, Depression, Obesity, Anxiety, AlcoholUse, OpioidUse, BreastCancer, ColonCancer, ProstateCancer, Alzheimers];

    /// <summary>The social needs a screening can find.</summary>
    public static readonly IReadOnlyList<ConditionKind> SocialNeeds = [FoodInsecurity, HousingInstability, TransportInsecurity];

    public static readonly IReadOnlyList<ConditionKind> All = [.. Chronic, .. SocialNeeds, HeartAttack, Stroke, HipFracture, WristFracture, Sinusitis, Bronchitis, Strep, OtitisMedia, AnkleSprain, Pregnancy];

    public static ConditionKind? Kind(Code snomed) => All.FirstOrDefault(k => k.Snomed == snomed);

    // Diagnoses on visits that aren't for a problem.
    public static readonly Code WellAdult = I("Z00.00", "Encounter for general adult medical examination without abnormal findings");
    public static readonly Code WellAdultAbnormal = I("Z00.01", "Encounter for general adult medical examination with abnormal findings");
    public static readonly Code WellChild = I("Z00.129", "Encounter for routine child health examination without abnormal findings");
    public static readonly Code NeedsVaccine = I("Z23", "Encounter for immunization");
    public static readonly Code Delivery = I("O80", "Encounter for full-term uncomplicated delivery");
    public static readonly Code LiveBirth = I("Z37.0", "Single live birth");
    public static readonly Code Newborn = I("Z38.00", "Single liveborn infant, delivered vaginally");
    public static readonly Code Fall = I("W19.XXXA", "Unspecified fall, initial encounter");
    public static readonly Code MammogramScreen = I("Z12.31", "Encounter for screening mammogram for malignant neoplasm of breast");
    public static readonly Code ColonScreen = I("Z12.11", "Encounter for screening for malignant neoplasm of colon");
    public static readonly Code ProstateScreen = I("Z12.5", "Encounter for screening for malignant neoplasm of prostate");
    public static readonly Code AbnormalMammogram = I("R92.8", "Other abnormal and inconclusive findings on diagnostic imaging of breast");
    public static readonly Code HighPsa = I("R97.20", "Elevated prostate specific antigen [PSA]");
    public static readonly Code ColonPolyp = I("K63.5", "Polyp of colon");
    public static readonly Code AlcoholCounselling = I("Z71.41", "Alcohol abuse counseling and surveillance of alcoholic");
    public static readonly Code SocialScreen = I("Z13.89", "Encounter for screening for other disorder");
    public static readonly Code BreastLump = I("N63.0", "Unspecified lump in unspecified breast");
    public static readonly Code Anemia = I("D64.9", "Anemia, unspecified");

    // Encounter types (SNOMED CT).
    public static readonly Code WellVisit = S("410620009", "Well child visit");
    public static readonly Code CheckUp = S("185349003", "Encounter for check up");
    public static readonly Code OfficeVisit = S("185345009", "Encounter for symptom");
    public static readonly Code FollowUp = S("390906007", "Follow-up encounter");
    public static readonly Code EmergencyVisit = S("50849002", "Emergency room admission");
    public static readonly Code UrgentVisit = S("702927004", "Urgent care clinic");
    public static readonly Code Admission = S("32485007", "Hospital admission");
    public static readonly Code PrenatalVisit = S("424441002", "Prenatal initial visit");
    public static readonly Code VaccineVisit = S("33879002", "Administration of vaccine to produce active immunity");
    public static readonly Code NewbornCare = S("8390008", "Routine care of newborn");

    // ───────────────────────────── vital signs and social history ─────────────────────────────

    public static readonly Code BloodPressure = L("85354-9", "Blood pressure panel with all children optional");
    public static readonly Code Systolic = L("8480-6", "Systolic blood pressure");
    public static readonly Code Diastolic = L("8462-4", "Diastolic blood pressure");
    public static readonly Test HeartRate = new(L("8867-4", "Heart rate"), "/min", "/min", 60, 100, 0);
    public static readonly Test RespiratoryRate = new(L("9279-1", "Respiratory rate"), "/min", "/min", 12, 20, 0);
    public static readonly Test Temperature = new(L("8310-5", "Body temperature"), "Cel", "Cel", null, null, 1);
    public static readonly Test OxygenSaturation = new(L("2708-6", "Oxygen saturation in Arterial blood"), "%", "%", 95, 100, 0);
    public static readonly Test Height = new(L("8302-2", "Body height"), "cm", "cm", null, null, 1);
    public static readonly Test Weight = new(L("29463-7", "Body weight"), "kg", "kg", null, null, 1);
    public static readonly Test Bmi = new(L("39156-5", "Body mass index (BMI) [Ratio]"), "kg/m2", "kg/m2", 18.5m, 24.9m, 1);
    public static readonly Code Smoking = L("72166-2", "Tobacco smoking status");
    public static readonly Code NeverSmoker = S("266919005", "Never smoked tobacco");
    public static readonly Code CurrentSmoker = S("449868002", "Smokes tobacco daily");
    public static readonly Code FormerSmoker = S("8517006", "Ex-smoker");
    public static readonly Test Phq9 = new(L("44261-6", "Patient Health Questionnaire 9 item (PHQ-9) total score [Reported]"), "{score}", "{score}", 0, 4, 0);
    public static readonly Test Gad7 = new(L("70274-6", "Generalized anxiety disorder 7 item (GAD-7) total score [Reported.PHQ]"), "{score}", "{score}", 0, 4, 0);
    public static readonly Test AuditC = new(L("75626-2", "Total score [AUDIT-C]"), "{score}", "{score}", 0, 2, 0);
    public static readonly Test Moca = new(L("72172-0", "Total score [MoCA]"), "{score}", "{score}", 26, 30, 0);

    // Social needs screening: the AHC health-related social needs tool, its questions and LOINC's answers.
    public static readonly Code SocialNeedsTool = L("96777-8", "Accountable health communities (AHC) health-related social needs screening (HRSN) tool");
    public static readonly Code FoodWorry = L("88122-7", "Within the past 12 months we worried whether our food would run out before we got money to buy more");
    public static readonly Code FoodDidntLast = L("88123-5", "Within the past 12 months the food we bought just didn't last and we didn't have money to get more");
    public static readonly Code FoodRisk = L("88124-3", "Food insecurity risk [HVS]");
    public static readonly Code HousingStatus = L("71802-3", "Housing status");
    public static readonly Code TransportBarrier = L("93030-5", "Has lack of transportation kept you from medical appointments, meetings, work, or from getting things needed for daily living");
    public static readonly Code OftenTrue = L("LA28397-0", "Often true");
    public static readonly Code SometimesTrue = L("LA6729-3", "Sometimes true");
    public static readonly Code NeverTrue = L("LA28398-8", "Never true");
    public static readonly Code AtRisk = L("LA19952-3", "At risk");
    public static readonly Code NoRisk = L("LA19983-8", "No risk");
    public static readonly Code SteadyHome = L("LA31993-1", "I have a steady place to live");
    public static readonly Code WorriedHome = L("LA31994-9", "I have a place to live today, but I am worried about losing it in the future");
    public static readonly Code Yes = L("LA33-6", "Yes");
    public static readonly Code No = L("LA32-8", "No");

    // Notes (document types).
    public static readonly Code ProgressNote = L("11506-3", "Progress note");
    public static readonly Code DischargeSummary = L("18842-5", "Discharge summary");

    // ───────────────────────────── labs ─────────────────────────────

    public static readonly Test A1c = new(L("4548-4", "Hemoglobin A1c/Hemoglobin.total in Blood"), "%", "%", 4.0m, 5.6m, 1);
    public static readonly Test Glucose = new(L("2345-7", "Glucose [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", 70, 99, 0);
    public static readonly Test Urea = new(L("3094-0", "Urea nitrogen [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", 7, 20, 0);
    public static readonly Test Creatinine = new(L("2160-0", "Creatinine [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", 0.6m, 1.3m, 2);
    public static readonly Test Egfr = new(L("98979-8", "Glomerular filtration rate [Volume Rate/Area] in Serum, Plasma or Blood by Creatinine-based formula (CKD-EPI 2021)/1.73 sq M"), "mL/min/{1.73_m2}", "mL/min/{1.73_m2}", 60, null, 0);
    public static readonly Test Sodium = new(L("2951-2", "Sodium [Moles/volume] in Serum or Plasma"), "mmol/L", "mmol/L", 135, 145, 0);
    public static readonly Test Potassium = new(L("2823-3", "Potassium [Moles/volume] in Serum or Plasma"), "mmol/L", "mmol/L", 3.5m, 5.1m, 1);
    public static readonly Test Chloride = new(L("2075-0", "Chloride [Moles/volume] in Serum or Plasma"), "mmol/L", "mmol/L", 98, 107, 0);
    public static readonly Test Bicarbonate = new(L("2028-9", "Carbon dioxide, total [Moles/volume] in Serum or Plasma"), "mmol/L", "mmol/L", 22, 29, 0);
    public static readonly Test Calcium = new(L("17861-6", "Calcium [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", 8.6m, 10.3m, 1);
    public static readonly Test Cholesterol = new(L("2093-3", "Cholesterol [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", null, 200, 0);
    public static readonly Test Triglycerides = new(L("2571-8", "Triglyceride [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", null, 150, 0);
    public static readonly Test Hdl = new(L("2085-9", "Cholesterol in HDL [Mass/volume] in Serum or Plasma"), "mg/dL", "mg/dL", 40, null, 0);
    public static readonly Test Ldl = new(L("13457-7", "Cholesterol in LDL [Mass/volume] in Serum or Plasma by calculation"), "mg/dL", "mg/dL", null, 100, 0);
    public static readonly Test Wbc = new(L("6690-2", "Leukocytes [#/volume] in Blood by Automated count"), "10*3/uL", "10*3/uL", 4.5m, 11.0m, 1);
    public static readonly Test HemoglobinF = new(L("718-7", "Hemoglobin [Mass/volume] in Blood"), "g/dL", "g/dL", 12.0m, 15.5m, 1);
    public static readonly Test HemoglobinM = HemoglobinF with { Low = 13.5m, High = 17.5m };
    public static readonly Test HematocritF = new(L("4544-3", "Hematocrit [Volume Fraction] of Blood by Automated count"), "%", "%", 36, 46, 1);
    public static readonly Test HematocritM = HematocritF with { Low = 41, High = 53 };
    public static readonly Test Platelets = new(L("777-3", "Platelets [#/volume] in Blood by Automated count"), "10*3/uL", "10*3/uL", 150, 400, 0);
    public static readonly Test Troponin = new(L("10839-9", "Troponin I.cardiac [Mass/volume] in Serum or Plasma"), "ng/mL", "ng/mL", null, 0.04m, 2);
    public static readonly Test Microalbumin = new(L("9318-7", "Albumin/Creatinine [Mass Ratio] in Urine"), "mg/g", "mg/g", null, 30, 0);
    public static readonly Test Psa = new(L("2857-1", "Prostate specific Ag [Mass/volume] in Serum or Plasma"), "ng/mL", "ng/mL", null, 4.0m, 2);
    public static readonly Test Cea = new(L("2039-6", "Carcinoembryonic Ag [Mass/volume] in Serum or Plasma"), "ng/mL", "ng/mL", null, 3.0m, 1);

    public static readonly Code MetabolicPanel = L("51990-0", "Basic metabolic panel - Blood");
    public static readonly Code LipidPanel = L("24331-1", "Lipid 1996 panel - Serum or Plasma");
    public static readonly Code BloodCount = L("58410-2", "CBC panel - Blood by Automated count");
    public static readonly Code A1cPanel = L("4548-4", "Hemoglobin A1c/Hemoglobin.total in Blood");
    public static readonly Code TroponinPanel = L("10839-9", "Troponin I.cardiac [Mass/volume] in Serum or Plasma");
    public static readonly Code MicroalbuminPanel = L("9318-7", "Albumin/Creatinine [Mass Ratio] in Urine");
    public static readonly Code PsaPanel = L("2857-1", "Prostate specific Ag [Mass/volume] in Serum or Plasma");
    public static readonly Code CeaPanel = L("2039-6", "Carcinoembryonic Ag [Mass/volume] in Serum or Plasma");

    // ───────────────────────────── drugs (RxNorm) ─────────────────────────────

    public static readonly Code Metformin = R("861007", "metformin hydrochloride 500 MG Oral Tablet");
    public static readonly Code Lisinopril = R("314076", "lisinopril 10 MG Oral Tablet");
    public static readonly Code Amlodipine = R("197361", "amlodipine 5 MG Oral Tablet");
    public static readonly Code Atorvastatin = R("617310", "atorvastatin 20 MG Oral Tablet");
    public static readonly Code Albuterol = R("2123111", "NDA020503 200 ACTUAT albuterol 0.09 MG/ACTUAT Metered Dose Inhaler");
    public static readonly Code Sertraline = R("312941", "sertraline 50 MG Oral Tablet");
    public static readonly Code Aspirin = R("243670", "aspirin 81 MG Oral Tablet");
    public static readonly Code Clopidogrel = R("309362", "clopidogrel 75 MG Oral Tablet");
    public static readonly Code Metoprolol = R("866412", "24 HR metoprolol succinate 100 MG Extended Release Oral Tablet");
    public static readonly Code Amoxicillin = R("308191", "amoxicillin 500 MG Oral Capsule");
    public static readonly Code Azithromycin = R("308460", "azithromycin 250 MG Oral Tablet");
    public static readonly Code Ibuprofen = R("310965", "ibuprofen 200 MG Oral Tablet");
    public static readonly Code Acetaminophen = R("313782", "acetaminophen 325 MG Oral Tablet");
    public static readonly Code Anastrozole = R("199224", "anastrozole 1 MG Oral Tablet");
    public static readonly Code Naltrexone = R("1483744", "naltrexone hydrochloride 50 MG Oral Tablet");
    public static readonly Code Buprenorphine = R("1010604", "buprenorphine 8 MG / naloxone 2 MG Sublingual Film");
    public static readonly Code Donepezil = R("997223", "donepezil hydrochloride 10 MG Oral Tablet");
    public static readonly Code Oxycodone = R("1049621", "oxycodone hydrochloride 5 MG Oral Tablet");

    /// <summary>How each drug is dispensed: an active NDC for the RxNorm product (from RxNav), unit, a month's quantity, price per unit, brand.</summary>
    public static readonly IReadOnlyDictionary<string, DrugProduct> Products = new Dictionary<string, DrugProduct>
    {
        ["861007"] = new("00093104801", "EA", 60, 0.06m, false), ["314076"] = new("00093111310", "EA", 30, 0.05m, false),
        ["197361"] = new("00378520905", "EA", 30, 0.05m, false), ["617310"] = new("00093505910", "EA", 30, 0.09m, false),
        ["2123111"] = new("00054074287", "GM", 6.7m, 4.10m, true), ["312941"] = new("00378418701", "EA", 30, 0.08m, false),
        ["243670"] = new("21130048112", "EA", 30, 0.02m, false), ["309362"] = new("00093731405", "EA", 30, 0.10m, false),
        ["866412"] = new("00185028301", "EA", 30, 0.18m, false), ["308191"] = new("00093310901", "EA", 20, 0.12m, false),
        ["308460"] = new("00378153356", "EA", 6, 0.60m, false), ["310965"] = new("00113007471", "EA", 60, 0.03m, false),
        ["313782"] = new("00113040378", "EA", 60, 0.02m, false), ["199224"] = new("00054016413", "EA", 30, 0.15m, false),
        ["1483744"] = new("16729008110", "EA", 30, 1.20m, false), ["1010604"] = new("00378876716", "EA", 60, 4.80m, true),
        ["997223"] = new("00378514505", "EA", 30, 0.10m, false), ["1049621"] = new("00378611201", "EA", 28, 0.25m, false),
    };

    // ───────────────────────────── allergies ─────────────────────────────

    public static readonly Code Penicillin = R("70618", "penicillin");
    public static readonly Code Peanut = S("762952008", "Peanut");
    public static readonly Code Shellfish = S("44027008", "Seafood (substance)");
    public static readonly Code Latex = S("111088007", "Latex (substance)");
    public static readonly Code Rash = S("271807003", "Eruption of skin");
    public static readonly Code Hives = S("247472004", "Wheal");
    public static readonly Code Anaphylaxis = S("39579001", "Anaphylaxis");

    // ───────────────────────────── procedures (SNOMED CT) ─────────────────────────────

    public static readonly Code CardiacCatheterization = S("41976001", "Cardiac catheterization");
    public static readonly Code CoronaryStent = S("36969009", "Placement of stent in coronary artery");
    public static readonly Code Electrocardiogram = S("29303009", "Electrocardiographic procedure");
    public static readonly Code Spirometry = S("127783003", "Spirometry");
    public static readonly Code AnkleXray = S("1290459008", "Plain X-ray of ankle region");
    public static readonly Code DepressionScreening = S("171207006", "Depression screening");
    public static readonly Code Delivered = S("236973005", "Delivery procedure");
    public static readonly Code Mammogram = S("24623002", "Screening mammography");
    public static readonly Code Colonoscopy = S("73761001", "Colonoscopy");
    public static readonly Code Polypectomy = S("311774002", "Colonoscopic polypectomy");
    public static readonly Code BreastBiopsy = S("122548005", "Biopsy of breast");
    public static readonly Code Lumpectomy = S("392021009", "Lumpectomy of breast");
    public static readonly Code Colectomy = S("43075005", "Partial resection of colon");
    public static readonly Code ProstateBiopsy = S("65575008", "Biopsy of prostate");
    public static readonly Code Prostatectomy = S("26294005", "Radical prostatectomy");
    public static readonly Code HipReplacement = S("386649003", "Partial hip replacement by prosthesis");
    public static readonly Code HipXray = S("783628002", "Plain X-ray of hip");
    public static readonly Code WristXray = S("713024005", "Plain X-ray of wrist region");
    public static readonly Code HeadCt = S("303653007", "CT of head");
    public static readonly Code CognitiveTesting = S("113024001", "Assessment and interpretation of higher cerebral function, cognitive testing");
    public static readonly Code DrugScreen = S("314077000", "Drugs of abuse urine screening test");
    public static readonly Code AlcoholScreening = S("713107002", "Screening for harmful pattern of alcohol use");
    public static readonly Code Psychotherapy = S("75516001", "Psychotherapy");
    public static readonly Code Died = S("419099009", "Dead");

    // ICD-10-PCS, for a hospital's inpatient claim.
    private static Code P(string code, string display) => new(Code.Pcs, code, display);
    public static readonly Code PcsStent = P("027034Z", "Dilation of Coronary Artery, One Artery with Drug-eluting Intraluminal Device, Percutaneous Approach");
    public static readonly Code PcsCath = P("4A023N7", "Measurement of Cardiac Sampling and Pressure, Left Heart, Percutaneous Approach");
    public static readonly Code PcsDelivery = P("10E0XZZ", "Delivery of Products of Conception, External Approach");
    public static readonly Code PcsHip = P("0SRR0J9", "Replacement of Right Hip Joint, Femoral Surface with Synthetic Substitute, Cemented, Open Approach");
    public static readonly Code PcsColon = P("0DTN0ZZ", "Resection of Sigmoid Colon, Open Approach");
    public static readonly Code PcsProstate = P("0VT04ZZ", "Resection of Prostate, Percutaneous Endoscopic Approach");
    public static readonly Code PcsHeadCt = P("B020ZZZ", "Computerized Tomography (CT Scan) of Brain");

    // MS-DRGs (v42.1).
    private static DrgInfo G(string code, string display, decimal weight) => new(new(Code.Drg, code, display), weight);
    public static readonly DrgInfo DrgStroke = G("066", "Intracranial Hemorrhage or Cerebral Infarction without CC/MCC", 0.72m);
    public static readonly DrgInfo DrgStent = G("322", "Percutaneous Cardiovascular Procedures with Intraluminal Device without MCC", 2.08m);
    public static readonly DrgInfo DrgBowel = G("331", "Major Small and Large Bowel Procedures without CC/MCC", 1.78m);
    public static readonly DrgInfo DrgHip = G("522", "Hip Replacement with Principal Diagnosis of Hip Fracture without MCC", 1.92m);
    public static readonly DrgInfo DrgProstate = G("708", "Major Male Pelvic Procedures without CC/MCC", 1.41m);
    public static readonly DrgInfo DrgNewborn = G("795", "Normal Newborn", 0.18m);
    public static readonly DrgInfo DrgDelivery = G("807", "Vaginal Delivery without Sterilization or D&C without CC/MCC", 0.62m);
    public static readonly IReadOnlyList<DrgInfo> Drgs = [DrgStroke, DrgStent, DrgBowel, DrgHip, DrgProstate, DrgNewborn, DrgDelivery];

    // ───────────────────────────── vaccines (CVX, with the product's CPT) ─────────────────────────────

    public static readonly Vaccine HepB = new(V("08", "Hep B, adolescent or pediatric"), "90744");
    public static readonly Vaccine Rotavirus = new(V("119", "rotavirus, monovalent"), "90681");
    public static readonly Vaccine Dtap = new(V("20", "DTaP"), "90700");
    public static readonly Vaccine Hib = new(V("49", "Hib (PRP-OMP)"), "90647");
    public static readonly Vaccine Pcv13 = new(V("133", "Pneumococcal conjugate PCV 13"), "90670");
    public static readonly Vaccine Ipv = new(V("10", "IPV"), "90713");
    public static readonly Vaccine Mmr = new(V("03", "MMR"), "90707");
    public static readonly Vaccine Varicella = new(V("21", "varicella"), "90716");
    public static readonly Vaccine HepA = new(V("83", "Hep A, ped/adol, 2 dose"), "90633");
    public static readonly Vaccine Tdap = new(V("115", "Tdap"), "90715");
    public static readonly Vaccine Td = new(V("113", "Td (adult), 5 Lf tetanus toxoid, preservative free, adsorbed"), "90714");
    public static readonly Vaccine Hpv = new(V("165", "HPV9"), "90651");
    public static readonly Vaccine MenAcwy = new(V("114", "meningococcal MCV4P"), "90734");
    public static readonly Vaccine Flu = new(V("150", "Influenza, split virus, quadrivalent, PF"), "90686");
    public static readonly Vaccine Zoster = new(V("187", "zoster recombinant"), "90750");
    public static readonly Vaccine Pcv20 = new(V("216", "Pneumococcal conjugate PCV20, polysaccharide CRM197 conjugate, adjuvant, PF"), "90677");

    // ───────────────────────────── services on claims (CPT/HCPCS numbers, the generator's words) ─────────────────────────────

    /// <summary>What each service is charged, in dollars: one fee schedule for every patient.</summary>
    public static readonly IReadOnlyDictionary<string, (string Words, decimal Fee)> Services = new Dictionary<string, (string, decimal)>
    {
        ["99202"] = ("New patient office visit, straightforward", 110), ["99203"] = ("New patient office visit, low complexity", 165),
        ["99212"] = ("Office visit, straightforward", 85), ["99213"] = ("Office visit, low complexity", 135),
        ["99214"] = ("Office visit, moderate complexity", 195), ["99215"] = ("Office visit, high complexity", 265),
        ["99381"] = ("Preventive visit, new, infant", 190), ["99391"] = ("Preventive visit, infant", 170),
        ["99392"] = ("Preventive visit, age 1 to 4", 180), ["99393"] = ("Preventive visit, age 5 to 11", 180),
        ["99394"] = ("Preventive visit, age 12 to 17", 195), ["99395"] = ("Preventive visit, age 18 to 39", 210),
        ["99396"] = ("Preventive visit, age 40 to 64", 225), ["99397"] = ("Preventive visit, age 65 and over", 240),
        ["99283"] = ("Emergency department visit, moderate", 310), ["99284"] = ("Emergency department visit, moderately high", 480),
        ["99223"] = ("Initial hospital care, high", 390), ["99232"] = ("Subsequent hospital care, moderate", 160),
        ["99238"] = ("Hospital discharge day", 150), ["59400"] = ("Routine obstetric care with vaginal delivery", 4200),
        ["90471"] = ("Vaccine administration, first", 30), ["90472"] = ("Vaccine administration, each additional", 20),
        ["36415"] = ("Venipuncture", 15), ["83036"] = ("Hemoglobin A1c", 40), ["80048"] = ("Basic metabolic panel", 45),
        ["80061"] = ("Lipid panel", 55), ["85025"] = ("Complete blood count", 35), ["84484"] = ("Troponin", 60),
        ["82043"] = ("Urine albumin", 30), ["87880"] = ("Rapid strep test", 35), ["93000"] = ("Electrocardiogram", 75),
        ["94010"] = ("Spirometry", 95), ["73610"] = ("Ankle X-ray, three views", 140), ["96127"] = ("Brief emotional or behavioural assessment", 25),
        ["93458"] = ("Left heart catheterization with coronary angiography", 1850), ["92928"] = ("Coronary stent, one artery", 3600),
        ["90744"] = ("Hepatitis B vaccine, pediatric", 45), ["90681"] = ("Rotavirus vaccine", 120), ["90700"] = ("DTaP vaccine", 40),
        ["90647"] = ("Hib vaccine", 35), ["90670"] = ("Pneumococcal conjugate vaccine, 13-valent", 230), ["90713"] = ("Polio vaccine", 45),
        ["90707"] = ("MMR vaccine", 95), ["90716"] = ("Varicella vaccine", 160), ["90633"] = ("Hepatitis A vaccine, pediatric", 50),
        ["90715"] = ("Tdap vaccine", 55), ["90714"] = ("Td vaccine", 45), ["90651"] = ("HPV vaccine, 9-valent", 290),
        ["90734"] = ("Meningococcal conjugate vaccine", 150), ["90686"] = ("Influenza vaccine, quadrivalent", 35),
        ["90750"] = ("Zoster vaccine, recombinant", 210), ["90677"] = ("Pneumococcal conjugate vaccine, 20-valent", 270),
        ["99204"] = ("New patient office visit, moderate complexity", 230), ["99285"] = ("Emergency department visit, high", 690),
        ["99460"] = ("Normal newborn care, first day", 210), ["93005"] = ("Electrocardiogram, tracing only", 40),
        ["77067"] = ("Screening mammogram, both breasts", 240), ["19083"] = ("Breast biopsy with ultrasound guidance", 980),
        ["19301"] = ("Partial mastectomy", 1600), ["45378"] = ("Colonoscopy, diagnostic", 820), ["45380"] = ("Colonoscopy with biopsy", 920),
        ["45385"] = ("Colonoscopy with polyp removal by snare", 1010), ["88305"] = ("Surgical pathology, tissue examination", 110),
        ["44140"] = ("Partial colectomy with anastomosis", 2900), ["84153"] = ("Prostate specific antigen", 45), ["82378"] = ("Carcinoembryonic antigen", 50),
        ["55700"] = ("Prostate needle biopsy", 640), ["55866"] = ("Laparoscopic radical prostatectomy", 3300),
        ["73502"] = ("Hip X-ray, two or three views", 120), ["27236"] = ("Open treatment of hip fracture with prosthetic replacement", 2400),
        ["73110"] = ("Wrist X-ray, three views", 105), ["25600"] = ("Closed treatment of distal radius fracture", 520),
        ["70450"] = ("CT head, without contrast", 420), ["99483"] = ("Cognitive assessment and care planning", 290),
        ["90834"] = ("Psychotherapy, 45 minutes", 150), ["99408"] = ("Alcohol or substance screening and brief intervention, 15 to 30 minutes", 70),
        ["80305"] = ("Drug test, presumptive, read by direct optical observation", 30), ["G0136"] = ("Social needs risk assessment, 5 to 15 minutes", 25),
    };

    /// <summary>UB-04 revenue codes a hospital bills (the numbers only: the words are the generator's), and what a unit is charged when the line has no CPT code.</summary>
    public static readonly IReadOnlyDictionary<string, (string Words, decimal Fee)> Revenue = new Dictionary<string, (string, decimal)>
    {
        ["0120"] = ("Room and board, semi-private", 3400), ["0171"] = ("Nursery, newborn", 1600), ["0200"] = ("Intensive care", 7800),
        ["0250"] = ("Pharmacy", 380), ["0270"] = ("Medical and surgical supplies", 520), ["0278"] = ("Implants", 9800),
        ["0300"] = ("Laboratory", 0), ["0320"] = ("Diagnostic X-ray", 0), ["0350"] = ("CT scan", 0), ["0360"] = ("Operating room services", 9500),
        ["0370"] = ("Anesthesia", 2100), ["0403"] = ("Screening mammography", 0), ["0450"] = ("Emergency room", 0), ["0481"] = ("Cardiac catheterization laboratory", 0),
        ["0710"] = ("Recovery room", 1400), ["0720"] = ("Labor and delivery room", 4800), ["0730"] = ("EKG/ECG", 0), ["0750"] = ("Gastrointestinal services", 0),
    };

    /// <summary>A hospital's line: a revenue code with a CPT code (charged at the hospital's markup of the fee schedule) or with none (charged by the unit).</summary>
    public static ClaimLine Facility(string revenue, string? cpt = null, int units = 1, decimal? charge = null)
    {
        var words = Revenue[revenue].Words;
        var service = cpt == null ? new Code(Code.Revenue, revenue, words) : Cpt(cpt, Services[cpt].Words);
        var each = charge ?? (cpt == null ? Revenue[revenue].Fee : Services[cpt].Fee * (cpt.StartsWith("99", StringComparison.Ordinal) ? 4.5m : 3.2m));
        return new() { Service = service, Revenue = revenue, Charge = Math.Round(each * units, 2), Units = units, Pointers = [1] };
    }

    public static ClaimLine Line(string cpt, IReadOnlyList<int> pointers, bool preventive = false, int units = 1) =>
        new() { Service = Cpt(cpt, Services[cpt].Words), Charge = Services[cpt].Fee * units, Units = units, Pointers = pointers, Preventive = preventive };

    // ───────────────────────────── remittances (X12 claim adjustment reason codes) ─────────────────────────────

    public const string Contractual = "45";      // Charge exceeds fee schedule/maximum allowable
    public const string Deductible = "1";
    public const string Coinsurance = "2";
    public const string Copay = "3";

    /// <summary>Why a claim or line is denied, with the CARC's meaning in short.</summary>
    public static readonly IReadOnlyDictionary<string, string> Denials = new Dictionary<string, string>
    {
        ["16"] = "Claim lacks information needed for adjudication",
        ["27"] = "Expenses incurred after coverage terminated",
        ["50"] = "Not deemed a medical necessity by the payer",
        ["97"] = "Included in the allowance for another service",
        ["197"] = "Precertification/authorization absent",
        ["18"] = "Exact duplicate claim/service",
    };

    /// <summary>NCPDP reject codes the generator's pharmacy claims meet.</summary>
    public static readonly IReadOnlyDictionary<string, string> RxRejects = new Dictionary<string, string>
    {
        ["75"] = "Prior authorization required",
        ["79"] = "Refill too soon",
    };

    // ───────────────────────────── people ─────────────────────────────

    public static readonly IReadOnlyList<(Code Race, double Share)> Races =
    [
        (new("urn:oid:2.16.840.1.113883.6.238", "2106-3", "White"), 0.60),
        (new("urn:oid:2.16.840.1.113883.6.238", "2054-5", "Black or African American"), 0.13),
        (new("urn:oid:2.16.840.1.113883.6.238", "2028-9", "Asian"), 0.06),
        (new("urn:oid:2.16.840.1.113883.6.238", "1002-5", "American Indian or Alaska Native"), 0.01),
        (new("urn:oid:2.16.840.1.113883.6.238", "2076-8", "Native Hawaiian or Other Pacific Islander"), 0.01),
        (new("urn:oid:2.16.840.1.113883.6.238", "2131-1", "Other Race"), 0.19),
    ];

    public static readonly Code Hispanic = new("urn:oid:2.16.840.1.113883.6.238", "2135-2", "Hispanic or Latino");
    public static readonly Code NotHispanic = new("urn:oid:2.16.840.1.113883.6.238", "2186-5", "Not Hispanic or Latino");
}
