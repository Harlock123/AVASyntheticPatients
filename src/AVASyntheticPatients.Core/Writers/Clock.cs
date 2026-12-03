using System.Globalization;

namespace AVASyntheticPatients.Core.Writers;

/// <summary>
/// The generator's times are clock times where the patients live; the writers add the state's offset from UTC (with
/// daylight saving where the state keeps it) for FHIR, and write HL7 and X12 dates their own ways.
/// </summary>
public sealed class Clock
{
    private static readonly IReadOnlyDictionary<string, (string Zone, int Standard)> Zones = new Dictionary<string, (string, int)>
    {
        ["OR"] = ("America/Los_Angeles", -8), ["WA"] = ("America/Los_Angeles", -8), ["CA"] = ("America/Los_Angeles", -8),
        ["TX"] = ("America/Chicago", -6), ["IL"] = ("America/Chicago", -6), ["NY"] = ("America/New_York", -5),
        ["FL"] = ("America/New_York", -5), ["OH"] = ("America/New_York", -5), ["GA"] = ("America/New_York", -5),
        ["MA"] = ("America/New_York", -5),
    };

    private readonly TimeZoneInfo? _zone;
    private readonly TimeSpan _standard;

    public Clock(string state)
    {
        var (zone, standard) = Zones.GetValueOrDefault(state.ToUpperInvariant(), ("America/New_York", -5));
        _standard = TimeSpan.FromHours(standard);
        try
        {
            _zone = TimeZoneInfo.FindSystemTimeZoneById(zone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            _zone = null;
        }
    }

    public TimeSpan Offset(DateTime local) => _zone?.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)) ?? _standard;

    /// <summary>A FHIR dateTime or instant: 2026-03-04T09:15:00-08:00.</summary>
    public string Fhir(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Offset(local)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    public static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Date(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>An HL7 v2 time stamp with its offset: 20260304091500-0800.</summary>
    public string Hl7(DateTime local)
    {
        var o = Offset(local);
        return local.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + (o < TimeSpan.Zero ? "-" : "+") + o.Duration().ToString("hhmm", CultureInfo.InvariantCulture);
    }

    public static string Hl7Date(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    public static string X12Date(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    public static string X12Date(DateTime d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
