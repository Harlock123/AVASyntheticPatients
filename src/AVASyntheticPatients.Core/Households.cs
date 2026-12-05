namespace AVASyntheticPatients.Core;

/// <summary>
/// Who the patients are: households made in order, each from a random stream of its own (from the seed and its
/// number), and the patients are the members whose age on "today" is in the settings' range, in that order. A
/// household never depends on how many patients are asked for, so patient 7 is the same in 10 or in 10,000.
/// </summary>
public static class Census
{
    private sealed record Kind(string Name, double Weight, int Low, int High);

    // The kinds of household, how common each is, and the ages their members can be.
    private static readonly Kind[] Kinds =
    [
        new("single", 0.22, 18, 64), new("couple", 0.17, 22, 64), new("family", 0.24, 0, 58), new("single-parent", 0.09, 0, 52),
        new("older-single", 0.15, 65, 105), new("older-couple", 0.13, 63, 100),
    ];

    /// <summary>The first <paramref name="count"/> patients: their household and which member each is.</summary>
    public static IReadOnlyList<(Household Household, int Member)> Patients(Settings s, Providers pv, int count)
    {
        var list = new List<(Household, int)>(count);
        var next = 1;
        for (var k = 1; list.Count < count; k++)
        {
            var h = Make(s, pv, k);
            foreach (var m in h.Members)
            {
                var age = Age(m.BirthDate, s.AsOf);
                if (age < s.MinAge || age > s.MaxAge) continue;
                m.Number = next++;
                if (list.Count < count) list.Add((h, m.Index));
            }
        }
        return list;
    }

    private static int Age(DateOnly birth, DateOnly day) => day.Year - birth.Year - (day < birth.AddYears(day.Year - birth.Year) ? 1 : 0);

    public static Household Make(Settings s, Providers pv, int number)
    {
        var r = new Random(RandomExtensions.Mix(s.Seed, number, 3));
        var state = Places.States[s.State.ToUpperInvariant()];
        var kinds = Kinds.Where(k => k.High >= s.MinAge && k.Low <= s.MaxAge).ToList();
        var x = r.NextDouble() * kinds.Sum(k => k.Weight);
        var kind = kinds[^1];
        foreach (var k in kinds)
        {
            if (x < k.Weight) { kind = k; break; }
            x -= k.Weight;
        }

        // Ages: a person's age in [low, high], kept in the settings' range when it can be, fewer of the very old.
        int AgeIn(int low, int high)
        {
            var lo = Math.Max(low, s.MinAge);
            var hi = Math.Min(high, s.MaxAge);
            if (lo > hi) (lo, hi) = (low, high);
            while (true)
            {
                var a = r.Next(lo, hi + 1);
                var weight = a < 60 ? 1.0 : Math.Max(0.08, 1 - (a - 60) / 34.0);
                if (r.NextDouble() < weight) return a;
            }
        }
        DateOnly Born(int age) => s.AsOf.AddYears(-age).AddDays(-r.Next(1, 365));

        var family = r.Pick(Places.Surnames);
        var used = new HashSet<string>();
        string Given(Sex sex)
        {
            var names = sex == Sex.Female ? Places.FemaleNames : Places.MaleNames;
            while (true)
            {
                var n = r.Pick(names);
                if (used.Add(n)) return n;
            }
        }
        var members = new List<HouseholdMember>();
        void Add(string role, Sex sex, DateOnly birth, string? surname = null)
        {
            var given = Given(sex);
            var names = sex == Sex.Female ? Places.FemaleNames : Places.MaleNames;
            var middle = r.Pick(names.Where(n => n != given).ToList());
            members.Add(new HouseholdMember(members.Count, role, given, middle, surname ?? family, sex, birth));
        }

        switch (kind.Name)
        {
            case "single":
            case "older-single":
                Add("head", r.Chance(kind.Name == "older-single" ? 0.58 : 0.5) ? Sex.Female : Sex.Male, Born(AgeIn(kind.Low, kind.High)));
                break;
            case "couple":
            case "older-couple":
            {
                var age = AgeIn(kind.Low, kind.High);
                var headSex = r.Chance(0.5) ? Sex.Female : Sex.Male;
                var partnerSex = r.Chance(0.95) ? (headSex == Sex.Female ? Sex.Male : Sex.Female) : headSex;
                Add("head", headSex, Born(age));
                Add("partner", partnerSex, Born(Math.Clamp(age + (int)Math.Round(r.Normal(0, 3)), kind.Low, kind.High)), r.Chance(0.8) ? null : r.Pick(Places.Surnames));
                break;
            }
            default:
            {
                // Children first when the settings want children, the parents from the eldest; else the parent first.
                var two = kind.Name == "family";
                var wantKids = s.MinAge <= 20;
                var eldest = wantKids ? AgeIn(0, 20) : -1;
                var motherAge = wantKids ? eldest + r.Next(22, 37) : AgeIn(24, two ? 58 : 52);
                if (!wantKids) eldest = Math.Max(0, Math.Min(20, motherAge - r.Next(22, 37)));
                var mother = Born(motherAge);
                var single = !two;
                var parentSex = single && r.Chance(0.2) ? Sex.Male : Sex.Female;
                Add("head", parentSex, mother);
                if (two) Add("partner", Sex.Male, Born(Math.Max(18, motherAge + (int)Math.Round(r.Normal(2, 3)))), r.Chance(0.85) ? null : r.Pick(Places.Surnames));
                var kids = r.Next(1, two ? 4 : 3);
                var birth = s.AsOf.AddYears(-eldest).AddDays(-r.Next(1, 365));
                for (var i = 0; i < kids; i++)
                {
                    if (birth > s.AsOf) break;
                    // A child is born when their mother (if she's the parent here) is 18 to 43.
                    if (parentSex == Sex.Female && (birth.DayNumber - mother.DayNumber) / 365.25 is < 18 or > 43) break;
                    Add("child", r.Chance(0.5) ? Sex.Female : Sex.Male, birth);
                    birth = birth.AddDays(r.Next(460, 2900));
                }
                break;
            }
        }

        // Insurance and means: Medicaid, uninsured, or an employer's plan for the family.
        var kidsHere = members.Any(m => m.IsChild);
        var older = kind.Name.StartsWith("older", StringComparison.Ordinal);
        var roll = r.NextDouble();
        var medicaidShare = Math.Min(0.6, s.MedicaidShare * (kidsHere ? 1.4 : 0.8));
        var medicaid = !older && roll < medicaidShare;
        var uninsured = !older && !medicaid && roll < medicaidShare + s.UninsuredShare;
        var income = medicaid ? Income.Low : uninsured ? (r.Chance(0.6) ? Income.Low : Income.Middle)
            : older ? (r.NextDouble() is var o && o < 0.25 ? Income.Low : o < 0.75 ? Income.Middle : Income.High)
            : r.Chance(0.6) ? Income.Middle : Income.High;
        var (food, housing, transport) = income switch { Income.Low => (0.35, 0.18, 0.22), Income.Middle => (0.08, 0.04, 0.05), _ => (0.01, 0.0, 0.01) };
        var foodInsecure = r.Chance(food);
        var housingUnstable = r.Chance(housing);
        var noTransport = r.Chance(transport + (older ? 0.05 : 0));
        FamilyPlan? plan = null;
        if (!medicaid && !uninsured)
            plan = Plan(r, s, pv, members, housingUnstable);

        var race = Race(r);
        var hispanic = r.Chance(0.19);
        return new Household
        {
            Number = number, Id = r.Uuid(), Kind = kind.Name,
            Address = new Address(Places.Street(r), Places.Town(r), state.Code, Places.Zip(r, state)), Phone = Places.Phone(r, state),
            Income = income, Members = members, FoodInsecure = foodInsecure, HousingUnstable = housingUnstable, NoTransport = noTransport,
            Plan = plan, Medicaid = medicaid, Race = race, Hispanic = hispanic, Spanish = hispanic && r.Chance(0.45),
        };
    }

    /// <summary>A family's employer plan over the years: its start, perhaps a change of carrier at a new year, perhaps a lapse of a few months.</summary>
    private static FamilyPlan Plan(Random r, Settings s, Providers pv, List<HouseholdMember> members, bool unstable)
    {
        var adults = members.Where(m => !m.IsChild).ToList();
        var subscriber = adults.Count > 1 && r.Chance(0.3) ? adults[1].Index : adults[0].Index;
        var windowStart = s.AsOf.AddYears(-s.Years);
        var first = windowStart.AddYears(-r.Next(0, 4)).AddDays(-r.Next(0, 300));
        PlanPeriod Period(Payer payer, DateOnly from, string reason, string? employer = null, string? tin = null)
        {
            var high = r.Chance(0.3);
            var initials = string.Concat(payer.Name.Split(' ').Take(2).Select(w => w[0]));
            return new PlanPeriod(payer, $"{payer.Name.Split(' ')[0]} {(high ? "High Deductible" : "PPO")} Plan", "G" + r.Digits(6), employer ?? Places.Employer(r), tin ?? r.Digits(9),
                initials + "X" + r.Digits(8), from, null, high, reason, null);
        }
        var periods = new List<PlanPeriod> { Period(r.Pick(pv.Commercial), first, "28") };
        if (r.Chance(0.12))
        {
            var year = r.Next(windowStart.Year + 1, s.AsOf.Year + 1);
            var day = new DateOnly(year, 1, 1);
            if (day > periods[^1].Start && day <= s.AsOf)
            {
                periods[^1] = periods[^1] with { End = day.AddDays(-1), EndReason = "07" };
                var keepJob = r.Chance(0.5);
                periods.Add(Period(r.Pick(pv.Commercial.Where(x => x != periods[^1].Payer).ToList()), day, "28",
                    keepJob ? periods[^1].Sponsor : null, keepJob ? periods[^1].SponsorTin : null));
            }
        }
        if (r.Chance(unstable ? 0.1 : 0.05))
        {
            var last = periods[^1];
            var span = s.AsOf.DayNumber - Math.Max(windowStart.DayNumber, last.Start.DayNumber);
            if (span > 400)
            {
                var gap = DateOnly.FromDayNumber(Math.Max(windowStart.DayNumber, last.Start.DayNumber) + r.Next(60, span - 200));
                periods[^1] = last with { End = gap, EndReason = "07" };
                periods.Add(last with { Start = gap.AddMonths(r.Next(2, 6)), End = null, StartReason = "41", EndReason = null });
            }
        }
        return new FamilyPlan(subscriber, periods);
    }

    private static Code Race(Random r)
    {
        var x = r.NextDouble() * Codes.Races.Sum(i => i.Share);
        foreach (var (code, share) in Codes.Races)
        {
            if (x < share) return code;
            x -= share;
        }
        return Codes.Races[^1].Race;
    }
}
