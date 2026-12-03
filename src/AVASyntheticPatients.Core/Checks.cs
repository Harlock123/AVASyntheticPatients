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
            string[] need = type.StartsWith("ADT", StringComparison.Ordinal) ? ["EVN", "PID", "PV1"]
                : type.StartsWith("ORU", StringComparison.Ordinal) ? ["PID", "ORC", "OBR", "OBX"]
                : type.StartsWith("VXU", StringComparison.Ordinal) ? ["PID", "ORC", "RXA"] : [];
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
                    if (obr < 0 || i < obr) Bad($"OBX[{obx}]", "comes before its OBR.");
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
        decimal svcCharge = 0, svcPaid = 0, svcCas = 0, clpPr = 0, clmLines = 0;
        int hiCodes = 0;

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
                if (Num(E(clp, 3)) != svcCharge) Bad(where, $"Claim {E(clp, 1)}: CLP03 {E(clp, 3)} isn't its lines' charges, {svcCharge}.");
                if (Num(E(clp, 4)) != svcPaid) Bad(where, $"Claim {E(clp, 1)}: CLP04 {E(clp, 4)} isn't its lines' payments, {svcPaid}.");
                if (Num(E(clp, 5)) != clpPr) Bad(where, $"Claim {E(clp, 1)}: CLP05 {E(clp, 5)} isn't its patient-responsibility CAS, {clpPr}.");
                if (E(clp, 2) == "4" && Num(E(clp, 4)) != 0) Bad(where, $"Claim {E(clp, 1)} is denied (CLP02 4) but paid.");
                paidTotal += Num(E(clp, 4));
            }
            if (clm != null && Num(E(clm, 2)) != clmLines) Bad(where, $"Claim {E(clm, 1)}: CLM02 {E(clm, 2)} isn't its lines' charges, {clmLines}.");
            clp = null;
            clm = null;
            svcCharge = svcPaid = clpPr = clmLines = 0;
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
                    break;
                case "CAS":
                    for (var k = 2; k + 1 < s.Length; k += 3)
                    {
                        var amount = Num(E(s, k + 1));
                        if (svc != null) svcCas += amount;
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

    private static decimal Num(string s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>Whether an NPI's tenth digit is the Luhn check digit of the other nine (with the 80840 prefix).</summary>
    public static bool Npi(string npi) => npi.Length == 10 && npi.All(char.IsAsciiDigit) && Places.NpiCheckDigit(npi[..9]) == npi[9] - '0';
}
