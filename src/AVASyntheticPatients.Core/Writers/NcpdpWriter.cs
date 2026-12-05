using System.Globalization;
using System.Text;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>An NCPDP file: the payer's BIN, requests or responses, and the text (one transmission a line).</summary>
public sealed record NcpdpFile(Payer Payer, bool Responses, string Text);

/// <summary>
/// Pharmacy claims as NCPDP Telecommunication Standard D.0 B1 (billing) transmissions, a file of requests and a file
/// of responses for each drug plan (by BIN), one transmission a line, in time order. A request is the fixed 56-character
/// transaction header, the insurance and patient segments, then (after the group separator) the claim, prescriber and
/// pricing segments; each segment starts with the segment and field separators, each field with its two-character ID.
/// Amounts are signed overpunch (12.34 is 123D). A response says paid (P, with what the plan paid and the patient pays)
/// or rejected (R, with NCPDP reject codes). Prescriptions paid in cash are not billed.
/// </summary>
public sealed class NcpdpWriter(Population population)
{
    public const char Segment = '\u001e';
    public const char Field = '\u001c';
    public const char Group = '\u001d';
    private const string Vendor = "AVASYNTH01";

    public IEnumerable<NcpdpFile> All(IEnumerable<PatientRecord>? patients = null)
    {
        var fills = (patients ?? population.Patients).SelectMany(p => p.Fills.Where(f => f.Coverage != null).Select(f => (p, f))).ToList();
        foreach (var byPayer in fills.GroupBy(x => x.f.Coverage!.Payer).OrderBy(g => g.Key.RxBin))
        {
            var ordered = byPayer.OrderBy(x => x.f.When).ThenBy(x => x.f.Claim).ToList();
            yield return new NcpdpFile(byPayer.Key, false, string.Concat(ordered.Select(x => Request(x.p, x.f) + "\n")));
            yield return new NcpdpFile(byPayer.Key, true, string.Concat(ordered.Select(x => Response(x.f) + "\n")));
        }
    }

    /// <summary>A patient's transmissions: each request followed by its response.</summary>
    public string ForPatient(PatientRecord p) =>
        string.Concat(p.Fills.Where(f => f.Coverage != null).OrderBy(f => f.When).Select(f => Request(p, f) + "\n" + Response(f) + "\n"));

    public static string Request(PatientRecord rec, Fill f)
    {
        var c = f.Coverage!;
        var p = rec.Person;
        var sb = new StringBuilder();
        sb.Append(c.Payer.RxBin.PadRight(6)[..6]).Append("D0").Append("B1").Append(c.Payer.RxPcn.PadRight(10)[..10]).Append('1')
          .Append("01").Append(f.Pharmacy.Npi.PadRight(15)).Append(Clock.X12Date(f.When)).Append(Vendor);
        // Insurance and patient (the transmission's header level).
        var (person, relationship) = c.Relationship switch { "spouse" => ("02", "2"), "child" => ("03", "3"), _ => ("01", "1") };
        var cardholder = c.Subscriber is { } s ? (s.Given, s.Family) : (p.Given, p.Family);
        Seg(sb, "04", ("C2", c.SubscriberId), ("CC", Up(cardholder.Item1)), ("CD", Up(cardholder.Item2)), ("C1", c.Group ?? c.Payer.RxPcn), ("C3", person), ("C6", relationship));
        Seg(sb, "01", ("C4", Clock.X12Date(p.BirthDate)), ("C5", p.Sex == Sex.Male ? "1" : "2"), ("CA", Up(p.Given)), ("CB", Up(p.Family)),
            ("CM", Up(p.Address.Line)), ("CN", Up(p.Address.City)), ("CO", p.Address.State), ("CP", p.Address.Zip));
        sb.Append(Group);
        // The claim, prescriber and pricing (the transaction level).
        var written = DateOnly.FromDateTime(f.Medication.Start) > f.When ? f.When : DateOnly.FromDateTime(f.Medication.Start);
        var unit = Codes.Products[f.Medication.Drug.Value].Unit;
        var claim = new List<(string, string)>
        {
            ("EM", "1"), ("D2", f.RxNumber), ("E1", "03"), ("D7", f.Ndc), ("E7", Quantity(f.Quantity)), ("D3", N(f.FillNumber)), ("D5", N(f.DaysSupply)),
            ("D6", "1"), ("D8", "0"), ("DE", Clock.X12Date(written)), ("DF", N(f.RefillsAuthorized)), ("DJ", "1"), ("28", unit),
        };
        if (f.AuthNumber != null) claim.AddRange([("EU", "1"), ("EV", f.AuthNumber)]);
        Seg(sb, "07", [.. claim]);
        Seg(sb, "03", ("EZ", "01"), ("DB", f.Prescriber.Npi), ("DR", Up(f.Prescriber.Family)));
        Seg(sb, "11", ("D9", Money(f.IngredientCost)), ("DC", Money(f.DispensingFee)), ("DQ", Money(f.UsualCharge)), ("DU", Money(f.GrossDue)), ("DN", "01"));
        return sb.ToString();
    }

    public static string Response(Fill f)
    {
        var sb = new StringBuilder();
        sb.Append("D0").Append("B1").Append('1').Append('A').Append("01").Append(f.Pharmacy.Npi.PadRight(15)).Append(Clock.X12Date(f.When));
        sb.Append(Group);
        if (f.Status == "rejected")
        {
            Seg(sb, "21", ("AN", "R"), ("FA", "1"), ("FB", f.RejectCode!));
            Seg(sb, "22", ("EM", "1"), ("D2", f.RxNumber));
            return sb.ToString();
        }
        Seg(sb, "21", ("AN", "P"), ("F3", $"{f.Claim}"));
        Seg(sb, "22", ("EM", "1"), ("D2", f.RxNumber));
        Seg(sb, "23", ("F5", Money(f.PatientPay)), ("F6", Money(f.IngredientCost)), ("F7", Money(f.DispensingFee)), ("F9", Money(f.PlanPaid)), ("FI", Money(f.PatientPay)));
        return sb.ToString();
    }

    private static void Seg(StringBuilder sb, string id, params (string Id, string Value)[] fields)
    {
        sb.Append(Segment).Append(Field).Append("AM").Append(id);
        foreach (var (fid, value) in fields) sb.Append(Field).Append(fid).Append(value);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>A quantity as NCPDP writes it, with three implied decimals: 30 is 30000.</summary>
    public static string Quantity(decimal q) => ((long)Math.Round(q * 1000)).ToString(CultureInfo.InvariantCulture);

    /// <summary>An amount in signed overpunch: cents, with the last digit's sign in its letter ({ A–I positive, } J–R negative).</summary>
    public static string Money(decimal d)
    {
        var cents = (long)Math.Round(Math.Abs(d) * 100);
        var digits = cents.ToString(CultureInfo.InvariantCulture);
        var last = digits[^1] - '0';
        var sign = d < 0 ? "}JKLMNOPQR"[last] : "{ABCDEFGHI"[last];
        return digits[..^1] + sign;
    }

    /// <summary>An overpunch amount read back, or null if it isn't one.</summary>
    public static decimal? ReadMoney(string s)
    {
        if (s.Length == 0) return null;
        var last = s[^1];
        var positive = "{ABCDEFGHI".IndexOf(last);
        var negative = "}JKLMNOPQR".IndexOf(last);
        var digit = positive >= 0 ? positive : negative;
        if (digit < 0 || !s[..^1].All(char.IsAsciiDigit)) return null;
        var cents = decimal.Parse((s[..^1].Length == 0 ? "0" : s[..^1]) + digit.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return (negative >= 0 ? -cents : cents) / 100;
    }

    private static string Up(string s) => new(s.ToUpperInvariant().Where(c => c is not (Segment or Field or Group)).ToArray());
}
