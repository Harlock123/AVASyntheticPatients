namespace AVASyntheticPatients.Core;

/// <summary>A state: its name, the first three digits of its ZIP codes, and its area codes.</summary>
public sealed record StateInfo(string Code, string Name, IReadOnlyList<int> ZipPrefixes, IReadOnlyList<string> AreaCodes);

/// <summary>
/// Names and places. First names and surnames are common American ones (so no one is identifiable by them); towns and
/// streets are made up; ZIP codes have the state's real first three digits; phone numbers are in 555-0100 to
/// 555-0199, the range kept for fiction; Social Security numbers start with 9, which is never issued.
/// </summary>
public static class Places
{
    public static readonly IReadOnlyDictionary<string, StateInfo> States = new Dictionary<string, StateInfo>
    {
        ["OR"] = new("OR", "Oregon", [970, 971, 972, 973, 974, 975, 977], ["503", "541", "971"]),
        ["WA"] = new("WA", "Washington", [980, 981, 983, 984, 985, 986, 988, 989, 990, 991, 992, 993, 994], ["206", "253", "360", "425", "509"]),
        ["CA"] = new("CA", "California", [900, 902, 906, 910, 913, 917, 920, 925, 930, 935, 940, 945, 950, 955, 956, 958], ["213", "310", "415", "510", "619", "714", "916"]),
        ["TX"] = new("TX", "Texas", [750, 752, 760, 761, 770, 773, 775, 778, 780, 782, 786, 790, 794, 797, 799], ["214", "512", "713", "817", "915"]),
        ["NY"] = new("NY", "New York", [100, 104, 105, 110, 112, 117, 120, 122, 130, 132, 140, 142, 146], ["212", "315", "518", "585", "716", "914"]),
        ["IL"] = new("IL", "Illinois", [600, 601, 604, 606, 610, 613, 617, 620, 625, 627], ["217", "309", "312", "618", "630", "815"]),
        ["FL"] = new("FL", "Florida", [320, 322, 325, 327, 328, 330, 331, 334, 336, 337, 339, 342], ["305", "407", "561", "727", "813", "904"]),
        ["OH"] = new("OH", "Ohio", [430, 432, 437, 440, 441, 443, 445, 450, 452, 454, 456], ["216", "330", "419", "513", "614", "937"]),
        ["GA"] = new("GA", "Georgia", [300, 301, 303, 305, 307, 310, 312, 314, 316, 318], ["404", "478", "706", "770", "912"]),
        ["MA"] = new("MA", "Massachusetts", [010, 011, 013, 014, 015, 017, 018, 019, 020, 021, 023, 024, 026], ["413", "508", "617", "781", "978"]),
    };

    public static readonly IReadOnlyList<string> FemaleNames =
    [
        "Mary", "Patricia", "Jennifer", "Linda", "Elizabeth", "Barbara", "Susan", "Jessica", "Sarah", "Karen", "Lisa", "Nancy",
        "Betty", "Margaret", "Sandra", "Ashley", "Kimberly", "Emily", "Donna", "Michelle", "Carol", "Amanda", "Melissa",
        "Deborah", "Stephanie", "Rebecca", "Sharon", "Laura", "Cynthia", "Amy", "Angela", "Anna", "Brenda", "Emma", "Olivia",
        "Ava", "Sophia", "Isabella", "Mia", "Charlotte", "Harper", "Evelyn", "Abigail", "Ella", "Grace", "Chloe", "Camila",
        "Lucia", "Maria", "Rosa", "Ana", "Mei", "Priya", "Aisha", "Fatima", "Keisha", "Tamika", "Naomi", "Ruth", "Joan",
    ];

    public static readonly IReadOnlyList<string> MaleNames =
    [
        "James", "Robert", "John", "Michael", "David", "William", "Richard", "Joseph", "Thomas", "Charles", "Christopher",
        "Daniel", "Matthew", "Anthony", "Mark", "Donald", "Steven", "Paul", "Andrew", "Joshua", "Kenneth", "Kevin", "Brian",
        "George", "Timothy", "Ronald", "Edward", "Jason", "Jeffrey", "Ryan", "Jacob", "Gary", "Nicholas", "Eric", "Liam",
        "Noah", "Oliver", "Elijah", "Lucas", "Mason", "Logan", "Ethan", "Aiden", "Carlos", "Jose", "Luis", "Miguel", "Juan",
        "Wei", "Hiroshi", "Rahul", "Omar", "Ahmed", "DeShawn", "Marcus", "Tyrone", "Samuel", "Henry", "Walter", "Frank",
    ];

    public static readonly IReadOnlyList<string> Surnames =
    [
        "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez", "Hernandez",
        "Lopez", "Gonzalez", "Wilson", "Anderson", "Thomas", "Taylor", "Moore", "Jackson", "Martin", "Lee", "Perez",
        "Thompson", "White", "Harris", "Sanchez", "Clark", "Ramirez", "Lewis", "Robinson", "Walker", "Young", "Allen",
        "King", "Wright", "Scott", "Torres", "Nguyen", "Hill", "Flores", "Green", "Adams", "Nelson", "Baker", "Hall",
        "Rivera", "Campbell", "Mitchell", "Carter", "Roberts", "Gomez", "Phillips", "Evans", "Turner", "Diaz", "Parker",
        "Cruz", "Edwards", "Collins", "Reyes", "Stewart", "Morris", "Morales", "Murphy", "Cook", "Rogers", "Gutierrez",
        "Ortiz", "Morgan", "Cooper", "Peterson", "Bailey", "Reed", "Kelly", "Howard", "Ramos", "Kim", "Cox", "Ward",
        "Richardson", "Watson", "Brooks", "Chavez", "Wood", "James", "Bennett", "Gray", "Mendoza", "Ruiz", "Hughes",
        "Price", "Alvarez", "Castillo", "Sanders", "Patel", "Myers", "Long", "Ross", "Foster", "Jimenez", "Chen", "Wang",
    ];

    private static readonly string[] TownFirst = ["Cedar", "Maple", "Willow", "Fern", "Ash", "Birch", "Elk", "Fox", "Heron", "Juniper", "Laurel", "Linden", "Marsh", "Oak", "Pine", "Quail", "Raven", "Sage", "Spruce", "Thistle", "Wren", "Alder", "Clover", "Hazel"];
    private static readonly string[] TownLast = ["brook", "dale", "field", "ford", "haven", "hollow", "mere", "mont", "ridge", "ton", "vale", "wood", "crest", "port", "view", "glen"];
    private static readonly string[] StreetFirst = ["Amber", "Beacon", "Bramble", "Briar", "Copper", "Crescent", "Elder", "Falcon", "Garnet", "Harbor", "Hickory", "Ivy", "Kestrel", "Lantern", "Larkspur", "Meadow", "Mossy", "Orchard", "Pebble", "Quarry", "Ridge", "Saddle", "Silver", "Starling", "Summit", "Tamarack", "Timber", "Valley", "Whistle", "Yarrow"];
    private static readonly string[] StreetLast = ["Road", "Lane", "Street", "Avenue", "Drive", "Court", "Way", "Place", "Loop", "Terrace"];

    public static string Town(Random r) => r.Pick(TownFirst) + r.Pick(TownLast);

    private static readonly string[] Trades = ["Manufacturing", "Logistics", "Builders", "Foods", "Software", "Health Services", "Credit Union", "School District", "Hardware", "Engineering"];

    /// <summary>A made-up employer: a made-up town's name and a trade.</summary>
    public static string Employer(Random r) => $"{Town(r)} {r.Pick(Trades)}";

    public static string Street(Random r) => $"{r.Next(10, 9900)} {r.Pick(StreetFirst)} {r.Pick(StreetLast)}";

    public static string Zip(Random r, StateInfo s) => $"{r.Pick(s.ZipPrefixes):000}{r.Next(1, 99):00}";

    public static string Phone(Random r, StateInfo s) => $"({r.Pick(s.AreaCodes)}) 555-01{r.Next(0, 100):00}";

    public static string Ssn(Random r) => $"9{r.Next(0, 100):00}-{r.Next(1, 100):00}-{r.Next(1, 10000):0000}";

    /// <summary>A ten-digit NPI with its Luhn check digit, as CMS computes it (with the 80840 prefix).</summary>
    public static string Npi(Random r)
    {
        var body = "1" + r.Next(0, 100_000_000).ToString("00000000", System.Globalization.CultureInfo.InvariantCulture);
        return body + NpiCheckDigit(body);
    }

    public static int NpiCheckDigit(string nineDigits)
    {
        var digits = "80840" + nineDigits;
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 0) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return (10 - sum % 10) % 10;
    }

    /// <summary>A Medicare Beneficiary Identifier in CMS's format: 11 characters, no S, L, O, I, B or Z.</summary>
    public static string Mbi(Random r)
    {
        const string letters = "ACDEFGHJKMNPQRTUVWXY";
        const string both = "0123456789" + letters;
        char D(bool zero = true) => (char)('0' + r.Next(zero ? 0 : 1, 10));
        char A() => letters[r.Next(letters.Length)];
        char N() => both[r.Next(both.Length)];
        return new string([D(false), A(), N(), D(), A(), N(), D(), A(), A(), D(), D()]);
    }
}

/// <summary>Seeded randomness the generator draws on.</summary>
public static class RandomExtensions
{
    public static T Pick<T>(this Random r, IReadOnlyList<T> items) => items[r.Next(items.Count)];

    public static bool Chance(this Random r, double p) => r.NextDouble() < p;

    /// <summary>A normally distributed value (Box–Muller).</summary>
    public static double Normal(this Random r, double mean, double sd)
    {
        var u1 = 1.0 - r.NextDouble();
        var u2 = r.NextDouble();
        return mean + sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    /// <summary>A version-4-shaped UUID from the seeded stream, so ids are the same every run.</summary>
    public static string Uuid(this Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        b[7] = (byte)((b[7] & 0x0F) | 0x40);
        b[8] = (byte)((b[8] & 0x3F) | 0x80);
        return new Guid(b).ToString();
    }

    public static string Digits(this Random r, int n) => string.Concat(Enumerable.Range(0, n).Select(i => (char)('0' + r.Next(i == 0 ? 1 : 0, 10))));

    /// <summary>A stable seed for one part of the population (a patient, the providers) from the settings' seed.</summary>
    public static int Mix(int seed, int part, int salt = 0)
    {
        unchecked
        {
            var h = (uint)seed * 2654435761u ^ (uint)part * 2246822519u ^ (uint)salt * 3266489917u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (int)(h & 0x7FFFFFFF);
        }
    }
}
