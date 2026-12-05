using System.Globalization;
using AVASyntheticPatients.Fhir;

namespace AVASyntheticPatients.Core;

/// <summary>A problem a check found in something the generator wrote: which file, where in it, and what.</summary>
public sealed record Finding(string File, string Where, string Text);

/// <summary>
/// Checks on what the writers produce, so the files can be trusted as test data: FHIR against the R4 definitions and
/// invariants (AVA FHIR Explorer's validator), HL7 v2 messages' structure and values, and X12 envelopes, counts,
/// hierarchies, NPIs and money (each 837 claim adds up to its lines; each 835 balances, line, claim and payment).
/// </summary>
public static class Checks
{
    // ───────────────────────────── FHIR ─────────────────────────────

    public static IEnumerable<Finding> Fhir(string file, string text)
    {
        FhirFile f;
        try
        {
            f = FhirFile.Parse(text, file);
        }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException)
        {
            return [new Finding(file, "", e.Message)];
        }
        return Validator.Check(f, new FhirLibrary([f]))
            .Where(p => p.Severity != Severity.Information)
            .Select(p => new Finding(file, $"#{p.Resource} {p.Location}", $"{p.SeverityName}: {p.Text}"));
    }

    // ───────────────────────────── HL7 v2 ─────────────────────────────

    public static IEnumerable<Finding> Hl7(string file, string text)
    {
        var found = new List<Finding>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var messages = text.Replace("\r\n", "\r", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var n = 0;
        foreach (var m in messages)
        {
            n++;
            var segments = m.Split('\r', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('|')).ToList();
            void Bad(string where, string what) => found.Add(new Finding(file, $"message {n} {where}", what));
            if (segments.Count == 0 || segments[0][0] != "MSH") { Bad("", "doesn't start with MSH."); continue; }
            var msh = segments[0];
            string F(string[] seg, int i) => seg[0] == "MSH" ? (i == 1 ? "|" : i - 1 < seg.Length ? seg[i - 1] : "") : i < seg.Length ? seg[i] : "";
            if (F(msh, 2) != "^~\\&") Bad("MSH-2", "The encoding characters aren't ^~\\&.");
            if (F(msh, 12) != "2.5.1") Bad("MSH-12", $"Version is \"{F(msh, 12)}\", not 2.5.1.");
            if (!Ts(F(msh, 7))) Bad("MSH-7", $"\"{F(msh, 7)}\" isn't an HL7 time stamp.");
            var type = F(msh, 9);
            var id = F(msh, 10);
            if (id.Length == 0 || !ids.Add(id)) Bad("MSH-10", $"The control ID \"{id}\" is empty or used twice.");
            foreach (var s in segments)
                if (s[0].Length != 3 || !s[0].All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c))) Bad(s[0], "isn't a segment ID.");
            string[] need = type[..Math.Min(3, type.Length)] switch
            {
                "ADT" => ["EVN", "PID", "PV1"], "ORU" => ["PID", "ORC", "OBR", "OBX"], "VXU" => ["PID", "ORC", "RXA"],
                "SIU" => ["SCH", "PID", "RGS", "AIS"], "ORM" => ["PID", "ORC", "OBR"], "DFT" => ["EVN", "PID", "PV1", "FT1"],
                "RDE" => ["PID", "ORC", "RXE", "RXR"], "MDM" => ["EVN", "PID", "PV1", "TXA", "OBX"], _ => ["?"],
            };
            if (need is ["?"]) Bad("MSH-9", $"\"{type}\" isn't a message type the generator writes.");
            foreach (var x in need.Where(x => segments.All(s => s[0] != x))) Bad("", $"{type} has no {x}.");
            if (segments.FirstOrDefault(s => s[0] == "PID") is { } pid)
            {
                if (!F(pid, 3).Contains("^MR", StringComparison.Ordinal)) Bad("PID-3", "No medical record number.");
                if (F(pid, 5).Length == 0) Bad("PID-5", "No name.");
                if (!Ts(F(pid, 7))) Bad("PID-7", $"\"{F(pid, 7)}\" isn't a date.");
                if (F(pid, 8) is not ("F" or "M" or "U")) Bad("PID-8", $"\"{F(pid, 8)}\" isn't in table 0001.");
            }
            var obr = segments.FindIndex(s => s[0] == "OBR");
            var obx = 0;
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                if (s[0] == "OBX")
                {
                    obx++;
                    if (type.StartsWith("ORU", StringComparison.Ordinal) && (obr < 0 || i < obr)) Bad($"OBX[{obx}]", "comes before its OBR.");
                    if (F(s, 2) == "NM" && !decimal.TryParse(F(s, 5), NumberStyles.Number, CultureInfo.InvariantCulture, out _)) Bad($"OBX[{obx}]-5", $"\"{F(s, 5)}\" isn't a number, as OBX-2 NM says.");
                    if (F(s, 11) != "F") Bad($"OBX[{obx}]-11", "The result status isn't F.");
                    if (F(s, 8) is not ("" or "H" or "L" or "N")) Bad($"OBX[{obx}]-8", $"\"{F(s, 8)}\" isn't an abnormal flag.");
                }
                if (s[0] == "RXA")
                {
                    if (!F(s, 5).EndsWith("^CVX", StringComparison.Ordinal)) Bad("RXA-5", "The vaccine isn't coded in CVX.");
                    if (F(s, 20) != "CP") Bad("RXA-20", "Completion status isn't CP.");
                }
                if (s[0] == "PV1" && F(s, 44).Length > 0 && !Ts(F(s, 44))) Bad("PV1-44", $"\"{F(s, 44)}\" isn't a time stamp.");
                if (s[0] == "PV1" && F(s, 36) is { Length: > 0 } disposition && disposition is not ("01" or "03" or "06" or "20")) Bad("PV1-36", $"\"{disposition}\" isn't a discharge disposition the generator writes.");
                if (s[0] == "PID" && F(s, 30) == "Y" && !Ts(F(s, 29))) Bad("PID-29", "The patient died (PID-30 Y) but PID-29 has no time of death.");
                if (s[0] == "FT1")
                {
                    var period = F(s, 4).Split('^');
                    if (!Ts(period[0])) Bad("FT1-4", $"\"{F(s, 4)}\" doesn't start with a time stamp.");
                    if (F(s, 6) != "CG") Bad("FT1-6", "The transaction type isn't CG (charge).");
                    if (!decimal.TryParse(F(s, 11).Split('&')[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0) Bad("FT1-11", $"\"{F(s, 11)}\" isn't a positive amount.");
                }
                if (s[0] == "RXE" && !F(s, 2).EndsWith("^RXNORM", StringComparison.Ordinal)) Bad("RXE-2", "The drug isn't coded in RxNorm.");
                if (s[0] == "TXA" && (F(s, 12).Length == 0 || F(s, 17) != "AU")) Bad("TXA", "The document has no unique number (TXA-12) or isn't authenticated (TXA-17 AU).");
                if (s[0] == "SCH" && F(s, 1).Length == 0) Bad("SCH-1", "The appointment has no placer ID.");
            }
        }
        return found;
    }

    private static bool Ts(string v)
    {
        var digits = v.Split('-', '+')[0];
        return digits.Length is 8 or 12 or 14 && digits.All(char.IsAsciiDigit)
            && DateTime.TryParseExact(digits[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    // ───────────────────────────── X12 ─────────────────────────────

    public static IEnumerable<Finding> X12(string file, string text)
    {
        var found = new List<Finding>();
        void Bad(string where, string what) => found.Add(new Finding(file, where, what));
        if (text.Length < 106 || !text.StartsWith("ISA", StringComparison.Ordinal)) return [new Finding(file, "ISA", "The file doesn't start with a 106-character ISA.")];
        if (text[105] != '~') Bad("ISA", "The ISA isn't 106 characters to its terminator.");
        var segs = text.Split('~').Select(s => s.Trim()).Where(s => s.Length > 0).Select(s => s.Split('*')).ToList();
        string E(string[] s, int i) => i < s.Length ? s[i] : "";
        var isa = segs[0];
        if (isa.Length != 17) Bad("ISA", $"The ISA has {isa.Length - 1} elements, not 16.");
        var groups = 0;
        string[]? gs = null, st = null;
        var sets = 0;
        var inSet = 0;
        var hls = new HashSet<string>();
        var where = "";
        decimal? bpr = null;
        decimal paidTotal = 0;
        string[]? clp = null, svc = null, clm = null;
        decimal svcCharge = 0, svcPaid = 0, svcCas = 0, clpPr = 0, clmLines = 0, clpCas = 0;
        int hiCodes = 0, svcCount = 0;
        bool cl1 = false;
        // 834: what a member (INS) must have before the next.
        string[]? ins = null;
        bool insRef = false, insName = false, insHd = false;
        // 277CA: the accepted amount the receiver level states, and the claims' charges accepted under it.
        decimal? acceptedAmount = null;
        decimal acceptedClaims = 0;
        var level = "";
        // 277 (claim status): each claim's trace number needs a status.
        string? statusTrace = null;

        void EndMember()
        {
            if (ins == null) return;
            if (!insRef) Bad(where, $"A member (INS*{E(ins, 1)}*{E(ins, 2)}) has no subscriber identifier (REF*0F).");
            if (!insName) Bad(where, $"A member (INS*{E(ins, 1)}*{E(ins, 2)}) has no name (NM1*IL).");
            if (!insHd) Bad(where, $"A member (INS*{E(ins, 1)}*{E(ins, 2)}) has no health coverage (HD).");
            ins = null;
        }
        void EndStatus()
        {
            if (statusTrace != null) Bad(where, $"Claim status for {statusTrace} has no STC.");
            statusTrace = null;
        }

        void EndService()
        {
            if (svc == null) return;
            var charge = Num(E(svc, 2));
            var paid = Num(E(svc, 3));
            if (charge - paid != svcCas) Bad(where, $"Service {E(svc, 1)}: charged {charge} − paid {paid} isn't the {svcCas} its CAS adjust.");
            svcCharge += charge;
            svcPaid += paid;
            svc = null;
            svcCas = 0;
        }
        void EndClaim()
        {
            EndService();
            if (clp != null)
            {
                if (svcCount > 0)
                {
                    if (Num(E(clp, 3)) != svcCharge) Bad(where, $"Claim {E(clp, 1)}: CLP03 {E(clp, 3)} isn't its lines' charges, {svcCharge}.");
                    if (Num(E(clp, 4)) != svcPaid + 0 && clpCas == 0) Bad(where, $"Claim {E(clp, 1)}: CLP04 {E(clp, 4)} isn't its lines' payments, {svcPaid}.");
                }
                var adjusted = clpCas + (svcCount > 0 ? svcCharge - svcPaid : 0);
                if (Num(E(clp, 3)) - Num(E(clp, 4)) != adjusted)
                    Bad(where, $"Claim {E(clp, 1)}: charged {E(clp, 3)} − paid {E(clp, 4)} isn't the {adjusted} its adjustments (CAS) come to.");
                if (Num(E(clp, 5)) != clpPr) Bad(where, $"Claim {E(clp, 1)}: CLP05 {E(clp, 5)} isn't its patient-responsibility CAS, {clpPr}.");
                if (E(clp, 2) == "4" && Num(E(clp, 4)) != 0) Bad(where, $"Claim {E(clp, 1)} is denied (CLP02 4) but paid.");
                paidTotal += Num(E(clp, 4));
            }
            if (clm != null)
            {
                if (Num(E(clm, 2)) != clmLines) Bad(where, $"Claim {E(clm, 1)}: CLM02 {E(clm, 2)} isn't its lines' charges, {clmLines}.");
                if (E(clm, 5).EndsWith(":A:1", StringComparison.Ordinal) && E(clm, 5).StartsWith("11", StringComparison.Ordinal) && !cl1)
                    Bad(where, $"Claim {E(clm, 1)}: an inpatient claim (type of bill 11x) has no CL1.");
            }
            clp = null;
            clm = null;
            svcCharge = svcPaid = clpPr = clmLines = clpCas = 0;
            svcCount = 0;
            cl1 = false;
        }

        for (var i = 1; i < segs.Count; i++)
        {
            var s = segs[i];
            var id = s[0];
            if (st != null) inSet++;
            switch (id)
            {
                case "GS":
                    gs = s;
                    groups++;
                    sets = 0;
                    break;
                case "ST":
                    st = s;
                    inSet = 1;
                    sets++;
                    hls.Clear();
                    where = $"{E(s, 1)} {E(s, 2)}";
                    bpr = null;
                    paidTotal = 0;
                    if (gs != null && E(gs, 8) != E(s, 3)) Bad(where, $"ST03 {E(s, 3)} isn't the GS08 version {E(gs, 8)}.");
                    break;
                case "SE":
                    EndClaim();
                    EndMember();
                    EndStatus();
                    if (acceptedAmount is { } accepted && accepted != acceptedClaims) Bad(where, $"AMT*YU {accepted} isn't the {acceptedClaims} of the claims accepted (STC*…*WQ).");
                    acceptedAmount = null;
                    acceptedClaims = 0;
                    if (st == null) { Bad("SE", "An SE with no ST."); break; }
                    if (E(s, 1) != inSet.ToString(CultureInfo.InvariantCulture)) Bad(where, $"SE01 says {E(s, 1)} segments; there are {inSet}.");
                    if (E(s, 2) != E(st, 2)) Bad(where, $"SE02 {E(s, 2)} isn't ST02 {E(st, 2)}.");
                    if (bpr is { } b && b != paidTotal) Bad(where, $"BPR02 {b} isn't the claims' payments, {paidTotal}.");
                    st = null;
                    break;
                case "GE":
                    if (E(s, 1) != sets.ToString(CultureInfo.InvariantCulture)) Bad("GE", $"GE01 says {E(s, 1)} transaction sets; there are {sets}.");
                    if (gs != null && E(s, 2) != E(gs, 6)) Bad("GE", $"GE02 {E(s, 2)} isn't GS06 {E(gs, 6)}.");
                    break;
                case "IEA":
                    if (E(s, 1) != groups.ToString(CultureInfo.InvariantCulture)) Bad("IEA", $"IEA01 says {E(s, 1)} groups; there are {groups}.");
                    if (E(s, 2) != E(isa, 13)) Bad("IEA", $"IEA02 {E(s, 2)} isn't ISA13 {E(isa, 13)}.");
                    break;
                case "HL":
                    if (!hls.Add(E(s, 1))) Bad(where, $"HL {E(s, 1)} is used twice.");
                    if (E(s, 2).Length > 0 && !hls.Contains(E(s, 2))) Bad(where, $"HL {E(s, 1)}'s parent {E(s, 2)} doesn't come before it.");
                    EndClaim();
                    EndStatus();
                    level = E(s, 3);
                    break;
                case "INS" when E(st ?? [], 1) == "834":
                    EndMember();
                    ins = s;
                    insRef = insName = insHd = false;
                    if (E(s, 3) is not ("021" or "024" or "001" or "030")) Bad(where, $"INS03 \"{E(s, 3)}\" isn't a maintenance type the generator writes.");
                    break;
                case "REF" when ins != null && E(s, 1) == "0F":
                    insRef = true;
                    break;
                case "NM1" when ins != null && E(s, 1) == "IL":
                    insName = true;
                    break;
                case "HD":
                    insHd = true;
                    break;
                case "AMT" when E(s, 1) == "YU" && level == "21" && E(st ?? [], 3) == "005010X214":
                    acceptedAmount = Num(E(s, 2));
                    break;
                case "TRN" when E(s, 1) == "2" && E(st ?? [], 3) == "005010X212" && E(st ?? [], 1) == "277":
                    EndStatus();
                    statusTrace = E(s, 2);
                    break;
                case "STC":
                    statusTrace = null;
                    if (level == "PT" && E(s, 3) == "WQ") acceptedClaims += Num(E(s, 4));
                    break;
                case "CL1":
                    cl1 = true;
                    break;
                case "SV2":
                    clmLines += Num(E(s, 3));
                    if (E(s, 1).Length != 4 || !E(s, 1).All(char.IsAsciiDigit)) Bad(where, $"Claim {E(clm ?? [], 1)}: \"{E(s, 1)}\" isn't a four-digit revenue code.");
                    break;
                case "NM1" when E(s, 8) == "XX":
                    if (!Npi(E(s, 9))) Bad(where, $"NM1*{E(s, 1)}: \"{E(s, 9)}\" isn't a valid NPI (its check digit is wrong).");
                    break;
                case "N1" when E(s, 3) == "XX":
                    if (!Npi(E(s, 4))) Bad(where, $"N1*{E(s, 1)}: \"{E(s, 4)}\" isn't a valid NPI (its check digit is wrong).");
                    break;
                case "BPR":
                    bpr = Num(E(s, 2));
                    break;
                case "CLP":
                    EndClaim();
                    clp = s;
                    break;
                case "SVC":
                    EndService();
                    svc = s;
                    svcCount++;
                    break;
                case "CAS":
                    for (var k = 2; k + 1 < s.Length; k += 3)
                    {
                        var amount = Num(E(s, k + 1));
                        if (svc != null) svcCas += amount;
                        else clpCas += amount;
                        if (E(s, 1) == "PR") clpPr += amount;
                    }
                    break;
                case "CLM":
                    EndClaim();
                    clm = s;
                    hiCodes = 0;
                    break;
                case "HI":
                    hiCodes = s.Length - 1;
                    if (hiCodes > 12) Bad(where, "More than 12 diagnosis codes in HI.");
                    break;
                case "SV1":
                    clmLines += Num(E(s, 2));
                    foreach (var pointer in E(s, 7).Split(':', StringSplitOptions.RemoveEmptyEntries))
                        if (!int.TryParse(pointer, CultureInfo.InvariantCulture, out var ptr) || ptr < 1 || ptr > hiCodes)
                            Bad(where, $"Claim {E(clm ?? [], 1)}: SV1 points at diagnosis {pointer}, and there are {hiCodes}.");
                    break;
            }
        }
        return found;
    }

    // ───────────────────────────── NCPDP D.0 ─────────────────────────────

    /// <summary>
    /// NCPDP D.0 B1 transmissions, one a line: a request's 56-character header (BIN, version D0, B1, PCN, count,
    /// NPI qualifier and a valid NPI, date), its insurance and claim segments (an 11-digit NDC, a quantity, days'
    /// supply) and pricing that adds up (gross = ingredient cost + fee); a response's header and status (paid with
    /// amounts, or rejected with a reason).
    /// </summary>
    public static IEnumerable<Finding> Ncpdp(string file, string text)
    {
        var found = new List<Finding>();
        var responses = file.Contains("response", StringComparison.OrdinalIgnoreCase);
        var n = 0;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            n++;
            void Bad(string what) => found.Add(new Finding(file, $"transmission {n}", what));
            var parts = line.Split(Writers.NcpdpWriter.Segment);
            var header = parts[0].TrimEnd(Writers.NcpdpWriter.Group);
            var segments = parts.Skip(1).Select(x => x.TrimEnd(Writers.NcpdpWriter.Group).Split(Writers.NcpdpWriter.Field, StringSplitOptions.RemoveEmptyEntries))
                .Where(x => x.Length > 0).ToDictionary(x => x[0], x => x.Skip(1).GroupBy(f => f[..2]).ToDictionary(g => g.Key, g => g.First()[2..]));
            string? Get(string segment, string field) => segments.TryGetValue(segment, out var f) && f.TryGetValue(field, out var v) ? v : null;
            bool Date(string d) => DateTime.TryParseExact(d, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
            if (!responses)
            {
                if (header.Length != 56) { Bad($"The transaction header is {header.Length} characters, not 56."); continue; }
                if (!header[..6].All(char.IsAsciiDigit)) Bad($"BIN \"{header[..6]}\" isn't six digits.");
                if (header[6..8] != "D0") Bad($"Version \"{header[6..8]}\" isn't D0.");
                if (header[8..10] != "B1") Bad($"Transaction code \"{header[8..10]}\" isn't B1.");
                if (header[20] != '1') Bad("The transaction count isn't 1.");
                if (header[21..23] != "01" || !Npi(header[23..38].Trim())) Bad($"The pharmacy \"{header[23..38].Trim()}\" isn't a valid NPI.");
                if (!Date(header[38..46])) Bad($"Date of service \"{header[38..46]}\" isn't a date.");
                foreach (var seg in new[] { "AM04", "AM01", "AM07", "AM03", "AM11" }.Where(x => !segments.ContainsKey(x))) Bad($"There's no {seg} segment.");
                if (Get("AM04", "C2") is not { Length: > 0 }) Bad("No cardholder ID (302-C2).");
                if (Get("AM07", "D7") is not { Length: 11 } ndc || !ndc.All(char.IsAsciiDigit)) Bad($"\"{Get("AM07", "D7")}\" isn't an 11-digit NDC.");
                if (Get("AM07", "E1") != "03") Bad("The product ID qualifier (436-E1) isn't 03 (NDC).");
                if (!long.TryParse(Get("AM07", "E7"), CultureInfo.InvariantCulture, out var qty) || qty <= 0) Bad($"Quantity \"{Get("AM07", "E7")}\" isn't a positive number.");
                if (!int.TryParse(Get("AM07", "D5"), CultureInfo.InvariantCulture, out var days) || days is < 1 or > 365) Bad($"Days' supply \"{Get("AM07", "D5")}\" isn't from 1 to 365.");
                if (Get("AM03", "EZ") == "01" && !Npi(Get("AM03", "DB") ?? "")) Bad($"Prescriber \"{Get("AM03", "DB")}\" isn't a valid NPI.");
                var ingredient = Writers.NcpdpWriter.ReadMoney(Get("AM11", "D9") ?? "");
                var fee = Writers.NcpdpWriter.ReadMoney(Get("AM11", "DC") ?? "");
                var gross = Writers.NcpdpWriter.ReadMoney(Get("AM11", "DU") ?? "");
                if (ingredient == null || fee == null || gross == null) Bad("The pricing amounts (D9, DC, DU) aren't all signed overpunch.");
                else if (ingredient + fee != gross) Bad($"Gross amount due {gross} isn't ingredient cost {ingredient} + dispensing fee {fee}.");
            }
            else
            {
                if (header.Length != 31) { Bad($"The response header is {header.Length} characters, not 31."); continue; }
                if (header[..2] != "D0" || header[2..4] != "B1") Bad("The response header isn't D0 B1.");
                if (!Npi(header[8..23].Trim())) Bad($"The pharmacy \"{header[8..23].Trim()}\" isn't a valid NPI.");
                switch (Get("AM21", "AN"))
                {
                    case "P":
                        if (!segments.ContainsKey("AM23")) Bad("A paid response has no pricing (AM23).");
                        else if (new[] { "F5", "F6", "F7", "F9" }.Any(x => Writers.NcpdpWriter.ReadMoney(Get("AM23", x) ?? "") == null)) Bad("A paid response's amounts aren't all signed overpunch.");
                        break;
                    case "R":
                        if (Get("AM21", "FA") is not { } count || Get("AM21", "FB") is not { Length: > 0 }) Bad("A rejection has no reject count and code (FA, FB).");
                        break;
                    default:
                        Bad($"Transaction response status \"{Get("AM21", "AN")}\" isn't P or R.");
                        break;
                }
            }
        }
        return found;
    }

    // ───────────────────────────── C-CDA ─────────────────────────────

    private static readonly System.Xml.Linq.XNamespace V3 = "urn:hl7-org:v3";

    /// <summary>
    /// A C-CDA R2.1 document: well-formed, a ClinicalDocument with the US Realm Header's parts (realm, type, templates,
    /// id, code, title, time, confidentiality, language, the patient with name, sex and birth, an author, a custodian,
    /// the encounter), the document template's required sections (each with a code, title and text), and valid NPIs.
    /// </summary>
    public static IEnumerable<Finding> Cda(string file, string text)
    {
        System.Xml.Linq.XDocument doc;
        try
        {
            doc = System.Xml.Linq.XDocument.Parse(text);
        }
        catch (System.Xml.XmlException e)
        {
            return [new Finding(file, $"line {e.LineNumber}", $"Not well-formed XML: {e.Message}")];
        }
        var found = new List<Finding>();
        void Bad(string where, string what) => found.Add(new Finding(file, where, what));
        var root = doc.Root!;
        if (root.Name != V3 + "ClinicalDocument") return [new Finding(file, "/", "The root isn't an HL7 v3 ClinicalDocument.")];
        System.Xml.Linq.XElement? One(System.Xml.Linq.XElement from, params string[] path)
        {
            var e = from;
            foreach (var step in path) e = e?.Element(V3 + step);
            return e;
        }
        string? Attr(System.Xml.Linq.XElement? e, string name) => e?.Attribute(name)?.Value;
        if (Attr(One(root, "realmCode"), "code") != "US") Bad("realmCode", "The realm isn't US.");
        if (Attr(One(root, "typeId"), "extension") != "POCD_HD000040") Bad("typeId", "typeId isn't POCD_HD000040.");
        var templates = root.Elements(V3 + "templateId").Select(t => (Attr(t, "root"), Attr(t, "extension"))).ToList();
        if (!templates.Contains(("2.16.840.1.113883.10.20.22.1.1", "2015-08-01"))) Bad("templateId", "No US Realm Header (2.16.840.1.113883.10.20.22.1.1, 2015-08-01).");
        var discharge = templates.Contains(("2.16.840.1.113883.10.20.22.1.8", "2015-08-01"));
        var progress = templates.Contains(("2.16.840.1.113883.10.20.22.1.9", "2015-08-01"));
        if (!discharge && !progress) Bad("templateId", "Neither a Discharge Summary nor a Progress Note template.");
        foreach (var part in new[] { "id", "code", "title", "effectiveTime", "confidentialityCode", "languageCode", "recordTarget", "author", "custodian", "componentOf" })
            if (One(root, part) == null) Bad(part, $"The header has no {part}.");
        if (Attr(One(root, "effectiveTime"), "value") is { } time && !Ts(time)) Bad("effectiveTime", $"\"{time}\" isn't a time stamp.");
        var patient = One(root, "recordTarget", "patientRole", "patient");
        if (patient == null) Bad("recordTarget", "No patientRole/patient.");
        else
        {
            if (One(patient, "name", "family") == null) Bad("patient", "The patient has no family name.");
            if (Attr(One(patient, "administrativeGenderCode"), "code") is not ("F" or "M" or "UN")) Bad("patient", "The patient has no administrative gender.");
            if (Attr(One(patient, "birthTime"), "value") is not { } birth || !Ts(birth)) Bad("patient", "The patient has no birth time.");
        }
        if (One(root, "author", "assignedAuthor", "id") == null) Bad("author", "The author has no id.");
        if (One(root, "componentOf", "encompassingEncounter", "effectiveTime", "low") == null) Bad("componentOf", "The encounter has no start time.");
        if (discharge && One(root, "componentOf", "encompassingEncounter", "effectiveTime", "high") == null) Bad("componentOf", "A discharge summary's encounter has no end time.");
        foreach (var id in root.Descendants(V3 + "id").Where(i => Attr(i, "root") == "2.16.840.1.113883.4.6"))
            if (!Npi(Attr(id, "extension") ?? "")) Bad("id", $"\"{Attr(id, "extension")}\" isn't a valid NPI.");
        var sections = root.Descendants(V3 + "section").ToList();
        foreach (var section in sections)
        {
            if (One(section, "code") == null || One(section, "title") == null || One(section, "text") == null)
                Bad("section", $"A section ({Attr(One(section, "code"), "code")}) lacks a code, title or text.");
        }
        var present = sections.SelectMany(x => x.Elements(V3 + "templateId")).Select(t => Attr(t, "root")).ToHashSet();
        string[] required = discharge
            ? ["2.16.840.1.113883.10.20.22.2.6", "1.3.6.1.4.1.19376.1.5.3.1.3.5", "2.16.840.1.113883.10.20.22.2.24", "2.16.840.1.113883.10.20.22.2.11", "2.16.840.1.113883.10.20.22.2.10"]
            : [];
        foreach (var r in required.Where(r => !present.Contains(r))) Bad("structuredBody", $"A required section ({r}) is missing.");
        if (progress && !present.Contains("2.16.840.1.113883.10.20.22.2.9") && !(present.Contains("2.16.840.1.113883.10.20.22.2.8") && present.Contains("2.16.840.1.113883.10.20.22.2.10")))
            Bad("structuredBody", "A progress note has neither an Assessment and Plan section nor Assessment and Plan of Treatment sections.");
        return found;
    }

    private static decimal Num(string s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>Whether an NPI's tenth digit is the Luhn check digit of the other nine (with the 80840 prefix).</summary>
    public static bool Npi(string npi) => npi.Length == 10 && npi.All(char.IsAsciiDigit) && Places.NpiCheckDigit(npi[..9]) == npi[9] - '0';
}
