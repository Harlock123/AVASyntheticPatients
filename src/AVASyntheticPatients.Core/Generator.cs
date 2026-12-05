using System.Globalization;

namespace AVASyntheticPatients.Core;

/// <summary>
/// Makes a population. Each patient is drawn from a random stream of their own (from the seed and their number), so a
/// patient doesn't change when more or fewer are made, and the whole population is the same every run.
/// </summary>
public static class Generator
{
    public static Population Generate(Settings settings, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        if (settings.Problem() is { } problem) throw new ArgumentException(problem);
        var providers = Providers.Make(settings);
        var census = Census.Patients(settings, providers, settings.Patients);
        var patients = new PatientRecord[settings.Patients];
        var done = 0;
        Parallel.For(0, settings.Patients, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            patients[i] = new Life(settings, providers, i + 1, census[i].Household, census[i].Member).Live();
            progress?.Report(Interlocked.Increment(ref done));
        });
        var population = new Population { Settings = settings, Patients = patients, Providers = providers };
        Payments.Assign(population);
        return population;
    }
}

/// <summary>One patient's life: who they are, their insurance, and month by month their visits, illnesses, results, drugs and claims.</summary>
internal sealed partial class Life
{
    private readonly Random r;
    private readonly Settings s;
    private readonly Providers pv;
    private readonly StateInfo state;
    private readonly PatientRecord rec;
    private readonly Person p;
    private readonly DateTime asOf;
    private readonly DateTime start;
    private int _visits;
    private int _orders;

    // Who they are, physically.
    private readonly double _height;
    private readonly double _bmi;
    private readonly double _a1cOffset;
    private readonly double _bpOffset;
    private readonly double _ldlOffset;
    private bool _smoker;

    // What's going on.
    private readonly Dictionary<string, Condition> _chronic = [];
    private readonly Dictionary<string, Medication> _drugs = [];
    private readonly Dictionary<string, DateTime> _lastFollowUp = [];
    private readonly Dictionary<string, int> _doses = [];
    private DateTime _lastLipids = DateTime.MinValue, _lastA1cScreen = DateTime.MinValue, _lastBloodCount = DateTime.MinValue, _lastTd = DateTime.MinValue;
    private DateTime? _pregnantSince;
    private DateTime _lastBirth = DateTime.MinValue;
    private DateTime? _heartAttack;
    private DateTime? _dueDate;
    private Coverage? _lapsed;
    private DateTime? _died;
    private readonly Practitioner _pediatrician;
    private readonly Practitioner _familyDoctor;

    public Life(Settings settings, Providers providers, int number, Household household, int member)
    {
        s = settings;
        pv = providers;
        r = new Random(RandomExtensions.Mix(settings.Seed, number));
        state = Places.States[settings.State.ToUpperInvariant()];
        asOf = settings.AsOf.ToDateTime(new TimeOnly(17, 0));
        p = MakePerson(number, household, household.Members[member]);
        _pediatrician = r.Pick(pv.Pediatricians);
        _familyDoctor = r.Pick(pv.FamilyDoctors);
        var clinic = r.Pick(pv.Clinics);
        rec = new PatientRecord { Number = number, Person = p, Pcp = p.AgeOn(s.AsOf) < 18 ? _pediatrician : _familyDoctor, Clinic = clinic };
        var windowStart = asOf.AddYears(-settings.Years);
        var born = p.BirthDate.ToDateTime(new TimeOnly(8, 0));
        start = born > windowStart ? born : windowStart;
        _height = p.Sex == Sex.Female ? r.Normal(162, 6.5) : r.Normal(176, 7);
        _bmi = Math.Clamp(r.Normal(28.3, 5.5), 17.5, 49);
        _a1cOffset = r.Normal(0, 0.45);
        _bpOffset = r.Normal(0, 7);
        _ldlOffset = r.Normal(0, 22);
    }

    // ───────────────────────────── the person ─────────────────────────────

    /// <summary>The person, as their household made them: name, sex, birth, address, race and language; the rest is theirs.</summary>
    private Person MakePerson(int number, Household h, HouseholdMember m)
    {
        var age = m.BirthDate is var b ? s.AsOf.Year - b.Year - (s.AsOf < b.AddYears(s.AsOf.Year - b.Year) ? 1 : 0) : 0;
        var couple = h.Members.Count(x => !x.IsChild) == 2;
        var id = r.Uuid();
        var mrn = (10_000_000 + number * 7 + r.Next(0, 7)).ToString(CultureInfo.InvariantCulture);
        var emailNumber = r.Next(1, 99);
        return new Person
        {
            Id = id, Mrn = mrn,
            Given = m.Given, Middle = m.Middle, Family = m.Family, Sex = m.Sex, BirthDate = m.BirthDate,
            Address = h.Address, Phone = h.Phone,
            Email = age >= 16 ? $"{m.Given.ToLowerInvariant()}.{m.Family.ToLowerInvariant()}{emailNumber}@example.com" : "",
            Ssn = Places.Ssn(r),
            Race = h.Race, Ethnicity = h.Hispanic ? Codes.Hispanic : Codes.NotHispanic,
            MaritalStatus = m.IsChild || age < 18 ? "S" : couple ? "M" : age > 70 && r.Chance(0.45) ? "W" : r.Pick(["S", "S", "D"]),
            Language = h.Spanish ? "es" : "en",
            Household = h, MemberIndex = m.Index,
        };
    }

    private double AgeAt(DateTime t) => (t - p.BirthDate.ToDateTime(TimeOnly.MinValue)).TotalDays / 365.25;

    // ───────────────────────────── the life ─────────────────────────────

    public PatientRecord Live()
    {
        Insure();
        Allergies();
        Schedule();
        _smoker = false;
        var adultAtStart = AgeAt(start) >= 18;
        if (p.AgeOn(s.AsOf) >= 18)
        {
            var roll = r.NextDouble();
            rec.SmokingStatus = roll < 0.13 ? Codes.CurrentSmoker : roll < 0.33 ? Codes.FormerSmoker : Codes.NeverSmoker;
            _smoker = rec.SmokingStatus == Codes.CurrentSmoker;
        }
        if (adultAtStart || AgeAt(start) >= 4) AlreadyHad();
        Latent();
        if (p.BirthDate.ToDateTime(new TimeOnly(8, 0)) >= start) Born();

        for (var month = new DateTime(start.Year, start.Month, 1); month <= asOf; month = month.AddMonths(1))
        {
            Month(month);
            if (_died != null) break;
            if (MightDie(month) is { } died) Die(died, null);
            if (_died != null) break;
        }
        rec.Encounters.Sort((a, b) => a.Start.CompareTo(b.Start));
        Authorize();
        Bill();
        Fills();
        return rec;
    }

    /// <summary>A time in <paramref name="month"/> on a clinic day (a weekday, in office hours), inside the record's span.</summary>
    private DateTime Day(DateTime month, int? day = null)
    {
        var d = month.AddDays(day ?? r.Next(0, DateTime.DaysInMonth(month.Year, month.Month)));
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        d = d.Date.AddHours(r.Next(8, 16)).AddMinutes(r.Next(0, 4) * 15);
        if (d < start) d = start.Date.AddDays(r.Next(1, 20)).AddHours(r.Next(8, 16));
        return d;
    }

    /// <summary>Whether something can still happen at <paramref name="t"/>: not after "today", nor after they died.</summary>
    private bool Alive(DateTime t) => t <= asOf && (_died == null || t < _died);

    private void Month(DateTime month)
    {
        var age = AgeAt(month);
        Encounter? visit = null;

        // A wellness visit when one is due.
        if (WellnessDue(month) is { } wellDay && wellDay >= start && Alive(wellDay)) visit = Wellness(wellDay);

        // New long-term problems, found at the wellness visit or at a visit for them.
        var onsets = Codes.Chronic.Where(c => !_chronic.ContainsKey(c.Key) && c != Codes.Obesity && r.Chance(Incidence(c, age) / 12)).ToList();
        // (Incidence is nothing for the cancers and substance use: Latent and Events bring them.)
        foreach (var kind in onsets)
        {
            var day = visit?.Start ?? Day(month);
            if (!Alive(day)) continue;
            var at = visit ?? Office(day, kind.Icd10, Codes.OfficeVisit);
            visit = at;
            Diagnose(kind, at);
        }

        // Follow-ups for what they have.
        // (When one problem is due, the others due within two months are seen to at the same visit.)
        var due = _chronic.Values.Where(c => c.ActiveOn(month) && FollowUpDue(c, month, 0)).ToList();
        if (due.Count > 0) due = _chronic.Values.Where(c => c.ActiveOn(month) && (due.Contains(c) || FollowUpDue(c, month, 2))).ToList();
        if (due.Count > 0)
        {
            var day = visit?.Start ?? Day(month);
            if (Alive(day))
            {
                var at = visit ?? Office(day, due[0].Icd10, Codes.FollowUp);
                visit = at;
                foreach (var c in due) FollowUp(c, at);
            }
        }

        // Something acute.
        if (Acute(age) is { } acute)
        {
            var when = Day(month);
            if (Alive(when)) Sick(acute, when);
        }

        // A heart attack.
        if (_heartAttack == null && age >= 40 && r.Chance(HeartAttackRisk(age) / 12))
        {
            var when = Day(month).AddHours(r.Next(-6, 6));
            if (Alive(when.AddDays(4)) && when >= start) HeartAttack(when);
        }

        // A pregnancy, from its start to the birth of one of the household's children.
        if (_pregnantSince == null && _births.FirstOrDefault(b => b.Since.Year == month.Year && b.Since.Month == month.Month) is { Due: var due0 } birth && due0 != default)
        {
            _pregnantSince = birth.Since;
            _dueDate = birth.Due;
        }
        if (_pregnantSince is { } since) Pregnancy(since, month);

        // Screening, cancers, the mind, falls, strokes and memory.
        Events(month, age, visit);

        // The season's flu shot.
        if (month.Month is 10 or 11 && age >= 0.5 && !HadFluShot(month) && r.Chance(FluUptake(age) / (month.Month == 10 ? 2 : 1)))
        {
            var at = visit ?? (Day(month) is var when && Alive(when) ? ShotVisit(when) : null);
            if (at != null) Give(Codes.Flu, at, preventive: true);
        }
    }

    // ───────────────────────────── insurance ─────────────────────────────

    private void Insure()
    {
        var h = p.Household;
        var m = p.Member;
        var sixtyFive = p.BirthDate.AddYears(65);
        var medicareStart = new DateOnly(sixtyFive.Year, sixtyFive.Month, 1);
        var end = DateOnly.FromDateTime(asOf);
        var first = DateOnly.FromDateTime(start).AddYears(-r.Next(0, 4)).AddDays(-r.Next(0, 300));
        if (first < p.BirthDate) first = p.BirthDate;
        if (h.Plan is { } plan)
        {
            // The family's employer plan, the subscriber and their dependents, until Medicare.
            var subscriber = h.Members[plan.Subscriber];
            Coverage? before = null;
            foreach (var period in plan.Periods)
            {
                var from = period.Start < p.BirthDate ? p.BirthDate : period.Start;
                var to = period.End is { } e && e < medicareStart ? e : medicareStart.AddDays(-1);
                if (from >= medicareStart || to < from) continue;
                var self = m.Index == plan.Subscriber;
                var c = new Coverage
                {
                    Id = r.Uuid(), Payer = period.Payer, MemberId = period.MemberBase + (m.Index + 1).ToString("00", CultureInfo.InvariantCulture),
                    SubscriberId = period.MemberBase + (plan.Subscriber + 1).ToString("00", CultureInfo.InvariantCulture),
                    Relationship = self ? "self" : m.IsChild ? "child" : "spouse", Subscriber = self ? null : subscriber,
                    Plan = period.Plan, Group = period.Group, Start = from, End = period.End == null && to == medicareStart.AddDays(-1) && medicareStart > end ? null : to,
                    Copay = period.HighDeductible ? 0 : 25, Deductible = period.HighDeductible ? 2000 : 500, Coinsurance = period.HighDeductible ? 0.25m : 0.2m,
                    HighDeductible = period.HighDeductible, Sponsor = period.Sponsor, SponsorTin = period.SponsorTin,
                    StartReason = p.BirthDate > period.Start ? "02" : period.StartReason, EndReason = period.End != null ? period.EndReason : to < end ? "07" : null,
                };
                if (before != null && before.Payer == c.Payer && before.End is { } gapStart && c.Start > gapStart.AddDays(1)) _lapsed = before;
                rec.Coverages.Add(c);
                before = c;
            }
        }
        else if (first < medicareStart && (h.Medicaid || (m.IsChild && r.Chance(0.7))))
        {
            // Medicaid (or CHIP for a child of a family with no insurance), each member on their own.
            var c = new Coverage
            {
                Id = r.Uuid(), Payer = pv.Medicaid, MemberId = state.Code + r.Digits(9), Plan = pv.Medicaid.Name, Start = first,
                End = medicareStart <= end ? medicareStart.AddDays(-1) : null, Sponsor = $"{state.Name} Health Authority", SponsorTin = r.Digits(9),
                StartReason = p.BirthDate > DateOnly.FromDateTime(start) ? "02" : "28", EndReason = medicareStart <= end ? "07" : null,
            };
            rec.Coverages.Add(c);
            // Some lose Medicaid for a few months at a renewal and come back.
            if (r.Chance(h.HousingUnstable ? 0.1 : 0.05))
            {
                var gapStart = DateOnly.FromDateTime(start).AddDays(r.Next(60, Math.Max(61, (int)(asOf - start).TotalDays - 200)));
                if (gapStart > c.Start.AddDays(60) && gapStart < medicareStart && gapStart < end.AddDays(-150))
                {
                    var openEnd = c.End;
                    c.End = gapStart;
                    c.EndReason = "07";
                    _lapsed = c;
                    var again = new Coverage
                    {
                        Id = r.Uuid(), Payer = pv.Medicaid, MemberId = c.MemberId, Plan = c.Plan, Start = gapStart.AddMonths(r.Next(2, 6)), End = openEnd,
                        Sponsor = c.Sponsor, SponsorTin = c.SponsorTin, StartReason = "41", EndReason = openEnd != null ? "07" : null,
                    };
                    rec.Coverages.Add(again);
                }
            }
        }
        if (medicareStart <= end)
        {
            rec.Coverages.Add(new Coverage
            {
                Id = r.Uuid(), Payer = pv.Medicare, MemberId = Places.Mbi(r), Plan = "Original Medicare", Start = medicareStart,
                Deductible = 240, Coinsurance = 0.2m, StartReason = "28",
            });
            if (r.Chance(0.85))
                rec.Coverages.Add(new Coverage
                {
                    Id = r.Uuid(), Payer = pv.PartD, MemberId = "PD" + r.Digits(9), Plan = "Cascade Medicare Rx Standard (PDP)", Group = "RX" + r.Digits(5),
                    Start = medicareStart.AddMonths(r.Chance(0.8) ? 0 : 1), StartReason = "28",
                });
        }
    }

    // ───────────────────────────── allergies and history ─────────────────────────────

    private void Allergies()
    {
        void Add(Code substance, string category, double chance, Code reaction, string criticality)
        {
            if (!r.Chance(chance)) return;
            var recorded = p.BirthDate.ToDateTime(new TimeOnly(10, 0)).AddDays(r.Next(200, Math.Max(201, (int)(asOf - p.BirthDate.ToDateTime(TimeOnly.MinValue)).TotalDays)));
            if (recorded > asOf) return;
            rec.Allergies.Add(new Allergy { Id = r.Uuid(), Substance = substance, Category = category, Reaction = reaction, Criticality = criticality, Recorded = recorded });
        }
        var bad = r.Chance(0.1);
        Add(Codes.Penicillin, "medication", 0.09, bad ? Codes.Anaphylaxis : r.Chance(0.7) ? Codes.Rash : Codes.Hives, bad ? "high" : "low");
        Add(Codes.Peanut, "food", 0.02, r.Chance(0.3) ? Codes.Anaphylaxis : Codes.Hives, "high");
        Add(Codes.Shellfish, "food", 0.02, Codes.Hives, "low");
        Add(Codes.Latex, "environment", 0.01, Codes.Rash, "low");
    }

    private bool AllergicTo(Code substance) => rec.Allergies.Any(a => a.Substance == substance);

    /// <summary>The long-term problems someone already has when their record starts, with the drugs they take for them.</summary>
    private void AlreadyHad()
    {
        var age = AgeAt(start);
        foreach (var kind in Codes.Chronic.Where(k => k.Key is not ("obesity" or "ckd") && Prevalence(k, 0) >= 0 && k.Key is not ("alcohol" or "opioid" or "breast-cancer" or "colon-cancer" or "prostate-cancer" or "alzheimers")))
        {
            if (!r.Chance(Prevalence(kind, age))) continue;
            var yearsAgo = kind == Codes.Asthma ? Math.Max(0.5, age - r.Next(3, 11)) : r.NextDouble() * Math.Min(15, Math.Max(0.5, age - 18));
            var onset = start.AddDays(-Math.Max(30, yearsAgo * 365));
            if (onset < p.BirthDate.ToDateTime(TimeOnly.MinValue).AddYears(2)) continue;
            Diagnose(kind, null, onset);
        }
        if (age >= 55 && (_chronic.ContainsKey(Codes.Diabetes.Key) || _chronic.ContainsKey(Codes.Hypertension.Key)) && r.Chance(0.15 * s.Illness))
            Diagnose(Codes.Ckd, null, start.AddDays(-r.Next(60, 1500)));
    }

    // ───────────────────────────── rates ─────────────────────────────

    private bool Obese(DateTime t) => AgeAt(t) >= 18 && Bmi(t) >= 30;

    /// <summary>How many in a hundred of this age have the condition already (US figures, rounded).</summary>
    private double Prevalence(ConditionKind k, double age)
    {
        double rate = k.Key switch
        {
            "hypertension" => age < 30 ? 0.03 : age < 45 ? 0.12 : age < 60 ? 0.30 : 0.50,
            "diabetes" => age < 30 ? 0.005 : age < 45 ? 0.04 : age < 65 ? 0.12 : 0.20,
            "hyperlipidemia" => age < 30 ? 0.02 : age < 45 ? 0.10 : age < 65 ? 0.25 : 0.35,
            "asthma" => 0.08,
            "copd" => age < 45 ? 0 : _smoker ? 0.15 : rec.SmokingStatus == Codes.FormerSmoker ? 0.07 : 0.01,
            "depression" => age < 13 ? 0 : 0.06,
            "anxiety" => age < 13 ? 0 : 0.05,
            _ => 0,
        };
        if (age < 18 && k.Key is "hypertension" or "diabetes" or "hyperlipidemia") rate = 0;
        if (Obese(start) && k.Key is "hypertension" or "diabetes") rate *= 1.6;
        return Math.Min(0.9, rate * s.Illness);
    }

    /// <summary>How many in a hundred of this age get the condition in a year.</summary>
    private double Incidence(ConditionKind k, double age)
    {
        double rate = k.Key switch
        {
            "hypertension" => age < 18 ? 0 : age < 40 ? 0.006 : age < 60 ? 0.025 : 0.04,
            "diabetes" => age < 18 ? 0 : age < 45 ? 0.003 : age < 65 ? 0.01 : 0.012,
            "hyperlipidemia" => age < 30 ? 0 : age < 50 ? 0.015 : 0.03,
            "asthma" => age is >= 3 and < 11 ? 0.008 : 0.001,
            "copd" => age < 45 ? 0 : _smoker ? 0.015 : rec.SmokingStatus == Codes.FormerSmoker ? 0.006 : 0.0005,
            "ckd" => age >= 50 && (_chronic.ContainsKey("diabetes") || _chronic.ContainsKey("hypertension")) ? 0.015 : 0,
            "depression" => age < 13 ? 0 : 0.015,
            "anxiety" => age < 13 ? 0 : (p.Sex == Sex.Female ? 0.016 : 0.01),
            "alzheimers" => age < 70 ? 0 : age < 75 ? 0.006 : age < 80 ? 0.012 : age < 85 ? 0.025 : 0.045,
            _ => 0,
        };
        if (Obese(start) && k.Key is "hypertension" or "diabetes") rate *= k.Key == "diabetes" ? 2.5 : 1.6;
        if (p.Household.FoodInsecure && k.Key == "diabetes") rate *= 1.3;
        return Math.Min(0.5, rate * s.Illness);
    }

    private double HeartAttackRisk(double age)
    {
        var risks = new[] { "hypertension", "diabetes", "hyperlipidemia" }.Count(_chronic.ContainsKey) + (_smoker ? 1 : 0);
        return (age < 55 ? 0.0008 : 0.002) * (1 + risks * 1.2) * (p.Sex == Sex.Male ? 1.5 : 0.8) * s.Illness;
    }

    private double FluUptake(double age) => age < 18 ? 0.55 : age < 65 ? 0.4 : 0.7;

    // ───────────────────────────── visits ─────────────────────────────

    private Practitioner Doctor(DateTime t) => AgeAt(t) < 18 ? _pediatrician : _familyDoctor;

    private Encounter Visit(EncounterKind kind, DateTime when, Code type, Code? reason, Practitioner who, Organization where, TimeSpan length, string? pos = null)
    {
        var e = new Encounter
        {
            Id = r.Uuid(), VisitNumber = $"V{rec.Number:D6}{++_visits:D4}", Kind = kind, Start = when, End = when + length, Type = type, Reason = reason,
            Practitioner = who, Organization = where, Coverage = rec.CoverageOn(DateOnly.FromDateTime(when)), Pos = pos,
        };
        rec.Encounters.Add(e);
        return e;
    }

    private Encounter Office(DateTime when, Code reason, Code type)
    {
        var e = Visit(EncounterKind.Office, when, type, reason, Doctor(when), rec.Clinic, TimeSpan.FromMinutes(25));
        Vitals(e);
        return e;
    }

    private Encounter ShotVisit(DateTime when)
    {
        var e = Visit(EncounterKind.Immunization, when, Codes.VaccineVisit, Codes.NeedsVaccine, Doctor(when), rec.Clinic, TimeSpan.FromMinutes(15));
        Dx(e, Codes.NeedsVaccine);
        return e;
    }

    /// <summary>A diagnosis on the visit's claim, by its place in the list (from 1); added if it isn't there.</summary>
    private static int Dx(Encounter e, Code icd)
    {
        var i = e.Diagnoses.IndexOf(icd);
        if (i >= 0) return i + 1;
        if (e.Diagnoses.Count == 12) return 1;
        e.Diagnoses.Add(icd);
        return e.Diagnoses.Count;
    }

    /// <summary>The evaluation-and-management line for a visit, pointing at its first diagnoses.</summary>
    private static void Bill(Encounter e, string cpt, bool preventive = false) =>
        e.Lines.Insert(0, Codes.Line(cpt, Enumerable.Range(1, Math.Min(4, Math.Max(1, e.Diagnoses.Count))).ToList(), preventive));

    // ───────────────────────────── wellness ─────────────────────────────

    private static readonly int[] ChildMonths = [0, 1, 2, 4, 6, 9, 12, 15, 18, 24, 30];

    /// <summary>When this month's wellness visit is, if one is due: the newborn and infant schedule, then yearly in the birthday month.</summary>
    private DateTime? WellnessDue(DateTime month)
    {
        var birth = p.BirthDate.ToDateTime(new TimeOnly(9, 0));
        var months = (month.Year - birth.Year) * 12 + month.Month - birth.Month;
        if (months < 36)
            return ChildMonths.Contains(months) ? Day(month, Math.Min(birth.Day - 1 + (months == 0 ? 4 : 0), DateTime.DaysInMonth(month.Year, month.Month) - 1)) : null;
        if (month.Month != birth.Month) return null;
        var age = AgeAt(month);
        var cover = rec.CoverageOn(DateOnly.FromDateTime(month));
        var chance = (age < 18 ? 0.85 : cover == null ? 0.3 : cover.Payer.Kind == PayerKind.Medicare ? 0.85 : 0.7) * (p.Household.NoTransport ? 0.75 : 1);
        return r.Chance(chance) ? Day(month) : null;
    }

    private Encounter Wellness(DateTime when)
    {
        var age = AgeAt(when);
        var child = age < 18;
        var e = Visit(EncounterKind.Wellness, when, child ? Codes.WellVisit : Codes.CheckUp, null, Doctor(when), rec.Clinic, TimeSpan.FromMinutes(40));
        Vitals(e);
        var findings = _chronic.Values.Any(c => c.ActiveOn(when));
        e.Reason = child ? Codes.WellChild : findings ? Codes.WellAdultAbnormal : Codes.WellAdult;
        Dx(e, e.Reason);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(e, c.Icd10);
        var months = (int)Math.Round(age * 12);
        var cpt = age < 1 ? (rec.Encounters.Count(x => x.Kind == EncounterKind.Wellness) == 1 && months < 1 ? "99381" : "99391")
            : age < 5 ? "99392" : age < 12 ? "99393" : age < 18 ? "99394" : age < 40 ? "99395" : age < 65 ? "99396" : "99397";
        Bill(e, cpt, preventive: true);

        if (child) ChildVaccines(e, age);
        else AdultVaccines(e, age);

        if (!child)
        {
            Observe(e, "social-history", Codes.Smoking, answer: rec.SmokingStatus);
            // Depression screening every year.
            var phq = Observe(e, "survey", Codes.Phq9, Phq9(when));
            Procedure(e, Codes.DepressionScreening, when);
            e.Lines.Add(Codes.Line("96127", [1], preventive: true));
            if (phq.Value >= 10 && !_chronic.ContainsKey(Codes.Depression.Key) && r.Chance(0.6)) Diagnose(Codes.Depression, e);
            // Obesity, found by the scale.
            if (Bmi(when) >= 30 && !_chronic.ContainsKey(Codes.Obesity.Key)) Diagnose(Codes.Obesity, e);
            // Screening labs.
            if (age >= 40 && when - _lastLipids > TimeSpan.FromDays(365 * 5 - 30)) Lipids(e);
            if (age >= 35 && Bmi(when) >= 25 && !_chronic.ContainsKey(Codes.Diabetes.Key) && when - _lastA1cScreen > TimeSpan.FromDays(365 * 3 - 30))
            {
                _lastA1cScreen = when;
                var a1c = A1c(e, Codes.WellAdult);
                if (a1c >= 6.5m && r.Chance(0.8)) Diagnose(Codes.Diabetes, e);
            }
            if (when - _lastBloodCount > TimeSpan.FromDays(365 * 3) && r.Chance(0.5)) BloodCount(e, e.Reason!);
            Screen(e, age);
        }
        return e;
    }

    private void ChildVaccines(Encounter e, double age)
    {
        var months = (int)Math.Round(age * 12);
        var due = months switch
        {
            0 => new[] { Codes.HepB },
            >= 1 and < 3 => [Codes.Dtap, Codes.Ipv, Codes.Hib, Codes.Pcv13, Codes.Rotavirus, Codes.HepB],
            >= 3 and < 5 => [Codes.Dtap, Codes.Ipv, Codes.Hib, Codes.Pcv13, Codes.Rotavirus],
            >= 5 and < 8 => [Codes.Dtap, Codes.Pcv13, Codes.HepB],
            >= 11 and < 14 => [Codes.Mmr, Codes.Varicella, Codes.HepA, Codes.Hib, Codes.Pcv13],
            >= 14 and < 17 => [Codes.Dtap],
            >= 17 and < 21 => [Codes.HepA],
            _ => [],
        };
        var years = (int)age;
        if (years == 4 && months >= 48) due = [Codes.Dtap, Codes.Ipv, Codes.Mmr, Codes.Varicella];
        if (years == 11) due = [Codes.Tdap, Codes.Hpv, Codes.MenAcwy];
        if (years == 12 && _doses.GetValueOrDefault(Codes.Hpv.Cvx.Value) == 1) due = [Codes.Hpv];
        if (years == 16) due = [Codes.MenAcwy];
        if (due.Length > 0) Dx(e, Codes.NeedsVaccine);
        foreach (var v in due) Give(v, e, preventive: true);
    }

    private void AdultVaccines(Encounter e, double age)
    {
        if (e.Start - _lastTd > TimeSpan.FromDays(3650) && r.Chance(0.12))
        {
            _lastTd = e.Start;
            Give(r.Chance(0.6) ? Codes.Tdap : Codes.Td, e, preventive: true);
        }
        var zoster = _doses.GetValueOrDefault(Codes.Zoster.Cvx.Value);
        if (age >= 50 && zoster < 2 && (zoster == 1 || r.Chance(0.3))) Give(Codes.Zoster, e, preventive: true);
        if (age >= 65 && _doses.GetValueOrDefault(Codes.Pcv20.Cvx.Value) == 0 && r.Chance(0.6)) Give(Codes.Pcv20, e, preventive: true);
    }

    private bool HadFluShot(DateTime month)
    {
        var season = month.Month >= 8 ? month.Year : month.Year - 1;
        var from = new DateTime(season, 8, 1);
        return rec.Immunizations.Any(i => i.Vaccine == Codes.Flu.Cvx && i.When >= from);
    }

    private void Give(Vaccine v, Encounter e, bool preventive)
    {
        if (rec.Immunizations.Any(i => i.Encounter == e && i.Vaccine == v.Cvx)) return;
        _doses[v.Cvx.Value] = _doses.GetValueOrDefault(v.Cvx.Value) + 1;
        rec.Immunizations.Add(new Immunization
        {
            Id = r.Uuid(), Vaccine = v.Cvx, When = e.Start.AddMinutes(20),
            Lot = $"{(char)('A' + r.Next(26))}{(char)('A' + r.Next(26))}{r.Digits(4)}", Encounter = e,
        });
        var pointer = Dx(e, Codes.NeedsVaccine);
        e.Lines.Add(Codes.Line(v.Cpt, [pointer], preventive));
        var admin = e.Lines.FirstOrDefault(l => l.Service.Value is "90471");
        if (admin == null) e.Lines.Add(Codes.Line("90471", [pointer], preventive));
        else if (e.Lines.FirstOrDefault(l => l.Service.Value is "90472") is { } more)
        {
            var i = e.Lines.IndexOf(more);
            e.Lines[i] = Codes.Line("90472", [pointer], preventive, more.Units + 1);
        }
        else e.Lines.Add(Codes.Line("90472", [pointer], preventive));
    }

    // ───────────────────────────── long-term problems ─────────────────────────────

    private void Diagnose(ConditionKind kind, Encounter? at, DateTime? onset = null)
    {
        var when = onset ?? at!.Start;
        var c = new Condition { Id = r.Uuid(), Snomed = kind.Snomed, Icd10 = kind.Icd10, Onset = when, Encounter = at, Chronic = true };
        rec.Conditions.Add(c);
        _chronic[kind.Key] = c;
        _lastFollowUp[kind.Key] = when;
        if (at != null)
        {
            Dx(at, kind.Icd10);
            if (at.Kind == EncounterKind.Office && at.Lines.Count == 0) Bill(at, "99214");
        }
        // Treatment starts at diagnosis.
        switch (kind.Key)
        {
            case "hypertension":
                Prescribe(Codes.Lisinopril, "Take 1 tablet by mouth once a day", c, at, when);
                if (at != null) MetabolicPanel(at, kind.Icd10);
                break;
            case "diabetes":
                Prescribe(Codes.Metformin, "Take 1 tablet by mouth twice a day with meals", c, at, when);
                if (at != null)
                {
                    if (!at.Lines.Any(l => l.Service.Value == "83036")) A1c(at, kind.Icd10);
                    MetabolicPanel(at, kind.Icd10);
                }
                break;
            case "hyperlipidemia":
                Prescribe(Codes.Atorvastatin, "Take 1 tablet by mouth once a day at bedtime", c, at, when);
                if (at != null && !at.Lines.Any(l => l.Service.Value == "80061")) Lipids(at, kind.Icd10);
                break;
            case "asthma":
                Prescribe(Codes.Albuterol, "Inhale 2 puffs every 4 to 6 hours as needed for wheezing", c, at, when);
                if (at != null && AgeAt(when) >= 6) Spirometry(at, kind.Icd10);
                break;
            case "copd":
                Prescribe(Codes.Albuterol, "Inhale 2 puffs every 4 to 6 hours as needed for shortness of breath", c, at, when);
                if (at != null) Spirometry(at, kind.Icd10);
                break;
            case "ckd":
                if (at != null) MetabolicPanel(at, kind.Icd10);
                break;
            case "anxiety":
                if (at != null) Observe(at, "survey", Codes.Gad7, Gad7(at.Start));
                if (!_drugs.ContainsKey(Codes.Sertraline.Value) && r.Chance(0.5)) Prescribe(Codes.Sertraline, "Take 1 tablet by mouth once a day", c, at, when);
                else if (at != null) Counselling(c, at.Start, r.Next(6, 11));
                if (r.Chance(0.5))
                {
                    c.Resolved = when.AddDays(r.Next(240, 720));
                    if (c.Resolved > asOf) c.Resolved = null;
                }
                break;
            case "alzheimers":
                if (at != null)
                {
                    Observe(at, "survey", Codes.Moca, MocaScore(at.Start));
                    Procedure(at, Codes.CognitiveTesting, at.Start.AddMinutes(10), c);
                    at.Lines.Add(Codes.Line("99483", [Dx(at, c.Icd10)]));
                }
                Prescribe(Codes.Donepezil, "Take 1 tablet by mouth once a day at bedtime", c, at, when);
                break;
            case "depression":
                if (AgeAt(when) >= 18 || r.Chance(0.5)) Prescribe(Codes.Sertraline, "Take 1 tablet by mouth once a day", c, at, when);
                if (at != null && !rec.Observations.Any(o => o.Encounter == at && o.Code == Codes.Phq9.Code)) Observe(at, "survey", Codes.Phq9, Phq9(at.Start));
                // About half recover within two years.
                if (r.Chance(0.5))
                {
                    c.Resolved = when.AddDays(r.Next(240, 720));
                    if (c.Resolved > asOf) c.Resolved = null;
                    else if (_drugs.TryGetValue(Codes.Sertraline.Value, out var ssri)) ssri.Stopped = c.Resolved;
                }
                break;
        }
    }

    private bool FollowUpDue(Condition c, DateTime month, int early)
    {
        var key = Codes.Chronic.First(k => k.Snomed == c.Snomed).Key;
        // Cancers and substance use are seen by their own schedules (Events); obesity isn't followed up on its own.
        if (key is "obesity" or "breast-cancer" or "colon-cancer" or "prostate-cancer" or "opioid") return false;
        var every = key switch { "diabetes" => 3, "hypertension" or "ckd" or "alzheimers" => 6, "depression" or "anxiety" or "alcohol" => 3, _ => 12 };
        var last = _lastFollowUp.GetValueOrDefault(key, c.Onset);
        if (month < last.AddMonths(every - early).AddDays(-20)) return false;
        if (early > 0) return true;
        if (rec.CoverageOn(DateOnly.FromDateTime(month)) == null && r.Chance(0.5)) return false;
        // No way to get there: a quarter of visits are missed.
        return r.Chance(p.Household.NoTransport ? 0.62 : 0.85);
    }

    private void FollowUp(Condition c, Encounter e)
    {
        var key = Codes.Chronic.First(k => k.Snomed == c.Snomed).Key;
        _lastFollowUp[key] = e.Start;
        Dx(e, c.Icd10);
        if (e.Lines.Count == 0) Bill(e, _chronic.Values.Count(x => x.ActiveOn(e.Start)) >= 2 || key == "diabetes" ? "99214" : "99213");
        switch (key)
        {
            case "diabetes":
                A1c(e, c.Icd10);
                if (!rec.Reports.Any(x => x.Panel == Codes.MetabolicPanel && x.When > e.Start.AddDays(-330))) MetabolicPanel(e, c.Icd10);
                if (!rec.Reports.Any(x => x.Panel == Codes.MicroalbuminPanel && x.When > e.Start.AddDays(-330))) Microalbumin(e, c.Icd10);
                break;
            case "hypertension":
                if (!rec.Reports.Any(x => x.Panel == Codes.MetabolicPanel && x.When > e.Start.AddDays(-330))) MetabolicPanel(e, c.Icd10);
                // Still high on one drug: add a second.
                if (Systolic(e.Start, steady: true) > 140 && !_drugs.ContainsKey(Codes.Amlodipine.Value) && _drugs.ContainsKey(Codes.Lisinopril.Value)
                    && e.Start - _drugs[Codes.Lisinopril.Value].Start > TimeSpan.FromDays(150))
                    Prescribe(Codes.Amlodipine, "Take 1 tablet by mouth once a day", c, e, e.Start);
                break;
            case "ckd":
                MetabolicPanel(e, c.Icd10);
                break;
            case "hyperlipidemia":
                Lipids(e, c.Icd10);
                break;
            case "copd" or "asthma":
                if (r.Chance(0.3)) Spirometry(e, c.Icd10);
                break;
            case "depression":
                Observe(e, "survey", Codes.Phq9, Phq9(e.Start));
                break;
            case "anxiety":
                Observe(e, "survey", Codes.Gad7, Gad7(e.Start));
                break;
            case "alcohol":
                Observe(e, "survey", Codes.AuditC, AuditCScore(e.Start));
                break;
            case "alzheimers":
                Observe(e, "survey", Codes.Moca, MocaScore(e.Start));
                break;
        }
    }

    private void Prescribe(Code drug, string dosage, Condition? reason, Encounter? at, DateTime when, int? days = null)
    {
        var m = new Medication
        {
            Id = r.Uuid(), Drug = drug, Start = at?.Start ?? when, Dosage = dosage, Reason = reason, Encounter = at,
            Course = days != null, Stopped = days is { } d ? (at?.Start ?? when).AddDays(d) : null,
        };
        rec.Medications.Add(m);
        if (days == null) _drugs[drug.Value] = m;
    }

    // ───────────────────────────── acute illness ─────────────────────────────

    private ConditionKind? Acute(double age)
    {
        var roll = r.NextDouble() * 12;
        if (age < 6 && roll < 0.35) return Codes.OtitisMedia;
        roll -= age < 6 ? 0.35 : 0;
        var strep = age is >= 5 and < 16 ? 0.15 : 0.03;
        if (roll < strep) return Codes.Strep;
        roll -= strep;
        if (roll < 0.12) return Codes.Sinusitis;
        roll -= 0.12;
        if (roll < (_smoker ? 0.1 : 0.04)) return Codes.Bronchitis;
        roll -= _smoker ? 0.1 : 0.04;
        if (age >= 8 && roll < 0.025) return Codes.AnkleSprain;
        return null;
    }

    private void Sick(ConditionKind kind, DateTime when)
    {
        var urgent = kind == Codes.AnkleSprain || r.Chance(0.25);
        var e = (kind == Codes.AnkleSprain && r.Chance(0.3)) || r.Chance(p.Household.HousingUnstable ? 0.25 : 0.07)
            ? Visit(EncounterKind.Emergency, when.AddHours(r.Next(2, 6)), Codes.EmergencyVisit, kind.Icd10, r.Pick(pv.EmergencyDoctors), pv.Hospital, TimeSpan.FromMinutes(150))
            : urgent
            ? Visit(EncounterKind.Urgent, when.AddHours(r.Next(0, 3)), Codes.UrgentVisit, kind.Icd10, r.Pick(pv.FamilyDoctors), pv.UrgentCare, TimeSpan.FromMinutes(50))
            : Visit(EncounterKind.Office, when, Codes.OfficeVisit, kind.Icd10, Doctor(when), rec.Clinic, TimeSpan.FromMinutes(25));
        var c = new Condition { Id = r.Uuid(), Snomed = kind.Snomed, Icd10 = kind.Icd10, Onset = e.Start.AddDays(-r.Next(1, 5)), Encounter = e, Chronic = false };
        c.Resolved = c.Onset.AddDays(kind == Codes.AnkleSprain ? 28 : r.Next(7, 15));
        if (c.Resolved > asOf) c.Resolved = null;
        rec.Conditions.Add(c);
        _fever = kind != Codes.AnkleSprain;
        Vitals(e);
        _fever = false;
        Dx(e, kind.Icd10);
        Bill(e, e.Kind == EncounterKind.Emergency ? "99283" : urgent && kind == Codes.AnkleSprain ? "99214" : "99213");
        if (e.Kind == EncounterKind.Emergency)
        {
            if (kind == Codes.AnkleSprain) Emergency(e, "99283", ("0320", "73610"));
            else Emergency(e, "99283");
        }
        switch (kind.Key)
        {
            case "strep":
                e.Lines.Add(Codes.Line("87880", [1]));
                Prescribe(AllergicTo(Codes.Penicillin) ? Codes.Azithromycin : Codes.Amoxicillin,
                    AllergicTo(Codes.Penicillin) ? "Take 2 tablets on day 1, then 1 tablet daily for 4 days" : "Take 1 capsule by mouth twice a day for 10 days", c, e, e.Start, 10);
                break;
            case "otitis":
                Prescribe(AllergicTo(Codes.Penicillin) ? Codes.Azithromycin : Codes.Amoxicillin,
                    AllergicTo(Codes.Penicillin) ? "Take as directed for 5 days" : "Take by mouth twice a day for 10 days", c, e, e.Start, 10);
                break;
            case "sprain":
                Procedure(e, Codes.AnkleXray, e.Start.AddMinutes(20), c);
                e.Lines.Add(Codes.Line("73610", [1]));
                Prescribe(Codes.Ibuprofen, "Take 2 tablets by mouth every 6 hours as needed for pain", c, e, e.Start, 14);
                break;
            case "sinusitis" or "bronchitis":
                Prescribe(Codes.Acetaminophen, "Take 2 tablets by mouth every 6 hours as needed", c, e, e.Start, 10);
                break;
        }
    }

    private bool _fever;

    private void HeartAttack(DateTime when)
    {
        _heartAttack = when;
        var ed = Visit(EncounterKind.Emergency, when, Codes.EmergencyVisit, Codes.HeartAttack.Icd10, r.Pick(pv.EmergencyDoctors), pv.Hospital, TimeSpan.FromHours(r.Next(3, 6)));
        var mi = new Condition { Id = r.Uuid(), Snomed = Codes.HeartAttack.Snomed, Icd10 = Codes.HeartAttack.Icd10, Onset = when.AddHours(-2), Encounter = ed, Chronic = false };
        rec.Conditions.Add(mi);
        Vitals(ed);
        Dx(ed, mi.Icd10);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(ed, c.Icd10);
        Bill(ed, "99284");
        Procedure(ed, Codes.Electrocardiogram, when.AddMinutes(10), mi);
        ed.Lines.Add(Codes.Line("93000", [1]));
        Emergency(ed, "99284", ("0730", "93005"), ("0300", "84484"), ("0300", "85025"), ("0300", "80048"));
        Panel(ed, Codes.TroponinPanel, mi.Icd10, [(Codes.Troponin, Math.Max(0.3m, (decimal)Math.Round(r.Normal(3.2, 1.2), 2)))]);
        BloodCount(ed, mi.Icd10);
        MetabolicPanel(ed, mi.Icd10);

        var days = r.Next(2, 5);
        var stay = Visit(EncounterKind.Inpatient, ed.End, Codes.Admission, mi.Icd10, pv.Cardiologist, pv.Hospital, TimeSpan.FromDays(days));
        stay.End = stay.Start.Date.AddDays(days).AddHours(11);
        Vitals(stay);
        Dx(stay, mi.Icd10);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(stay, c.Icd10);
        Bill(stay, "99223");
        if (days > 2) stay.Lines.Add(Codes.Line("99232", [1], units: days - 2));
        Procedure(stay, Codes.CardiacCatheterization, stay.Start.AddHours(r.Next(4, 20)), mi);
        stay.Lines.Add(Codes.Line("93458", [1]));
        Procedure(stay, Codes.CoronaryStent, rec.Procedures[^1].When.AddMinutes(40), mi);
        stay.Lines.Add(Codes.Line("92928", [1]));
        stay.Lines.Add(Codes.Line("99238", [1]));
        Stay(stay, Codes.DrgStent, "1", "1", [Codes.PcsStent, Codes.PcsCath], ("0200", null, 1), ("0120", null, Math.Max(1, days - 1)), ("0481", "93458", 1), ("0278", null, 1), ("0250", null, 1));
        if (r.Chance(0.04))
        {
            Die(stay.End, stay);
            return;
        }
        mi.Resolved = when.AddDays(28) <= asOf ? when.AddDays(28) : null;
        Prescribe(Codes.Aspirin, "Take 1 tablet by mouth once a day", mi, stay, stay.End);
        Prescribe(Codes.Clopidogrel, "Take 1 tablet by mouth once a day for 12 months", mi, stay, stay.End, 365);
        Prescribe(Codes.Metoprolol, "Take 1 tablet by mouth once a day", mi, stay, stay.End);
        if (!_drugs.ContainsKey(Codes.Atorvastatin.Value)) Prescribe(Codes.Atorvastatin, "Take 1 tablet by mouth once a day at bedtime", mi, stay, stay.End);
        if (!_chronic.ContainsKey(Codes.Hyperlipidemia.Key) && r.Chance(0.5)) Diagnose(Codes.Hyperlipidemia, stay);
    }

    private void Pregnancy(DateTime since, DateTime month)
    {
        var weeks = (month.AddDays(14) - since).TotalDays / 7;
        int[] visits = [8, 12, 16, 20, 24, 28, 32, 34, 36, 38];
        foreach (var w in visits.Where(w => Math.Abs(weeks - w) < 2.2))
        {
            var when = Day(since.AddDays(w * 7 - 3), 0);
            if (!Alive(when) || when >= _dueDate || rec.Encounters.Any(x => x.Kind == EncounterKind.Prenatal && Math.Abs((x.Start - when).TotalDays) < 10)) continue;
            var e = Visit(EncounterKind.Prenatal, when, Codes.PrenatalVisit, Codes.Pregnancy.Icd10, pv.Obstetrician, rec.Clinic, TimeSpan.FromMinutes(30));
            Vitals(e);
            Dx(e, Codes.Pregnancy.Icd10);
            if (w == 8)
            {
                rec.Conditions.Add(new Condition { Id = r.Uuid(), Snomed = Codes.Pregnancy.Snomed, Icd10 = Codes.Pregnancy.Icd10, Onset = since, Encounter = e, Chronic = false });
                BloodCount(e, Codes.Pregnancy.Icd10);
            }
            // Prenatal visits are part of the global obstetric fee, billed with the delivery; labs are billed on their own.
        }
        var due = _dueDate!.Value;
        if (due.Year != month.Year || due.Month != month.Month) return;
        _pregnantSince = null;
        _dueDate = null;
        _lastBirth = due;
        if (due > asOf.AddDays(-2)) return;
        var delivery = Visit(EncounterKind.Inpatient, due, Codes.Admission, Codes.Delivery, pv.Obstetrician, pv.Hospital, TimeSpan.FromDays(2));
        Vitals(delivery);
        Dx(delivery, Codes.Delivery);
        Dx(delivery, Codes.LiveBirth);
        var pregnancy = rec.Conditions.LastOrDefault(c => c.Snomed == Codes.Pregnancy.Snomed);
        if (pregnancy != null) pregnancy.Resolved = delivery.Start.AddHours(6);
        Procedure(delivery, Codes.Delivered, delivery.Start.AddHours(6), pregnancy);
        delivery.Lines.Add(Codes.Line("59400", [1, 2]));
        Prescribe(Codes.Ibuprofen, "Take 2 tablets by mouth every 6 hours as needed for pain", pregnancy, delivery, delivery.End, 10);
        Stay(delivery, Codes.DrgDelivery, "1", "1", [Codes.PcsDelivery], ("0720", null, 1), ("0250", null, 1));
    }

    private void Procedure(Encounter e, Code code, DateTime when, Condition? reason = null) =>
        rec.Procedures.Add(new Procedure { Id = r.Uuid(), Code = code, When = when, Encounter = e, Reason = reason });

    private void Spirometry(Encounter e, Code dx)
    {
        Procedure(e, Codes.Spirometry, e.Start.AddMinutes(10));
        e.Lines.Add(Codes.Line("94010", [Dx(e, dx)]));
    }

    // ───────────────────────────── results ─────────────────────────────

    private Observation Observe(Encounter e, string category, Test test, double value) => Observe(e, category, test.Code, test, value);

    private Observation Observe(Encounter e, string category, Code code, Test? test = null, double? value = null, Code? answer = null)
    {
        var o = new Observation
        {
            Id = r.Uuid(), Code = code, Category = category, When = e.Start.AddMinutes(5), Encounter = e, Answer = answer,
            Value = value is { } v && test != null ? Math.Round((decimal)v, test.Decimals, MidpointRounding.AwayFromZero) : null,
            Unit = test?.Unit ?? "", Ucum = test?.Ucum ?? "", Low = test?.Low, High = test?.High,
        };
        rec.Observations.Add(o);
        return o;
    }

    private void Vitals(Encounter e)
    {
        var t = e.Start;
        var age = AgeAt(t);
        var height = Height(t);
        Observe(e, "vital-signs", Codes.Height, height);
        var weight = Bmi(t) * Math.Pow(height / 100, 2);
        Observe(e, "vital-signs", Codes.Weight, weight);
        if (age >= 2) Observe(e, "vital-signs", Codes.Bmi, weight / Math.Pow(height / 100, 2));
        if (age >= 3)
        {
            var o = Observe(e, "vital-signs", Codes.BloodPressure);
            var sys = Math.Round((decimal)Systolic(t));
            var dia = Math.Round((decimal)Diastolic(t, (double)sys));
            o.Components.Add(new Component(Codes.Systolic, sys, "mm[Hg]", "mm[Hg]"));
            o.Components.Add(new Component(Codes.Diastolic, dia, "mm[Hg]", "mm[Hg]"));
        }
        var hr = (age < 1 ? 130 : age < 3 ? 110 : age < 12 ? 90 : 72) - (_drugs.ContainsKey(Codes.Metoprolol.Value) ? 8 : 0) + (_fever ? 12 : 0);
        Observe(e, "vital-signs", age < 12 ? Codes.HeartRate with { Low = null, High = null } : Codes.HeartRate, r.Normal(hr, 7));
        Observe(e, "vital-signs", age < 12 ? Codes.RespiratoryRate with { Low = null, High = null } : Codes.RespiratoryRate, r.Normal(age < 1 ? 36 : age < 6 ? 26 : age < 12 ? 20 : 16, 2));
        Observe(e, "vital-signs", Codes.Temperature, _fever ? r.Normal(38.3, 0.4) : r.Normal(36.8, 0.25));
        Observe(e, "vital-signs", Codes.OxygenSaturation, Math.Min(100, r.Normal(_chronic.ContainsKey(Codes.Copd.Key) ? 93 : 98, 1)));
    }

    private void Panel(Encounter e, Code panel, Code dx, IReadOnlyList<(Test Test, decimal Value)> results)
    {
        var report = new Report { Id = r.Uuid(), OrderNumber = $"L{rec.Number:D6}{++_orders:D4}", Panel = panel, When = e.Start.AddMinutes(r.Next(20, 90)), Encounter = e };
        foreach (var (test, value) in results)
        {
            var o = new Observation
            {
                Id = r.Uuid(), Code = test.Code, Category = "laboratory", When = report.When, Encounter = e,
                Value = Math.Round(value, test.Decimals, MidpointRounding.AwayFromZero), Unit = test.Unit, Ucum = test.Ucum, Low = test.Low, High = test.High,
            };
            rec.Observations.Add(o);
            report.Results.Add(o);
        }
        rec.Reports.Add(report);
        var pointer = Dx(e, dx);
        var cpt = panel.Value switch
        {
            "4548-4" => "83036", "51990-0" => "80048", "24331-1" => "80061", "58410-2" => "85025", "10839-9" => "84484", "9318-7" => "82043",
            "2857-1" => "84153", "2039-6" => "82378", _ => null,
        };
        if (panel != Codes.MicroalbuminPanel && !e.Lines.Any(l => l.Service.Value == "36415")) e.Lines.Add(Codes.Line("36415", [pointer]));
        if (cpt != null) e.Lines.Add(Codes.Line(cpt, [pointer]));
    }

    private decimal A1c(Encounter e, Code dx)
    {
        var a1c = Math.Round((decimal)A1cAt(e.Start), 1);
        Panel(e, Codes.A1cPanel, dx, [(Codes.A1c, a1c)]);
        if (_chronic.ContainsKey(Codes.Diabetes.Key) || a1c >= 5.7m)
            rec.Observations.Add(new Observation
            {
                Id = r.Uuid(), Code = Codes.Glucose.Code, Category = "laboratory", When = e.Start.AddMinutes(30), Encounter = e,
                Value = Math.Round((decimal)Math.Max(60, 28.7 * (double)a1c - 46.7 + r.Normal(0, 9))), Unit = "mg/dL", Ucum = "mg/dL", Low = Codes.Glucose.Low, High = Codes.Glucose.High,
            });
        return a1c;
    }

    private void Lipids(Encounter e, Code? dx = null)
    {
        _lastLipids = e.Start;
        var t = e.Start;
        var age = AgeAt(t);
        var ldl = 95 + 0.5 * (age - 20) + _ldlOffset + (_chronic.ContainsKey(Codes.Hyperlipidemia.Key) ? 55 : 0);
        if (_drugs.TryGetValue(Codes.Atorvastatin.Value, out var statin) && statin.ActiveOn(t)) ldl *= 0.58;
        ldl = Math.Max(40, ldl + r.Normal(0, 8));
        var hdl = Math.Max(25, (p.Sex == Sex.Female ? 60 : 49) - (Bmi(t) - 25) * 0.6 + r.Normal(0, 5));
        var tg = Math.Max(40, 105 + (Bmi(t) - 25) * 4 + (_chronic.ContainsKey(Codes.Diabetes.Key) ? 45 : 0) + r.Normal(0, 25));
        var total = ldl + hdl + tg / 5;
        Panel(e, Codes.LipidPanel, dx ?? Codes.WellAdult,
            [(Codes.Cholesterol, (decimal)total), (Codes.Triglycerides, (decimal)tg), (Codes.Hdl, (decimal)hdl), (Codes.Ldl, (decimal)ldl)]);
    }

    private void MetabolicPanel(Encounter e, Code dx)
    {
        if (rec.Reports.Any(x => x.Encounter == e && x.Panel == Codes.MetabolicPanel)) return;
        var t = e.Start;
        var ckd = _chronic.TryGetValue(Codes.Ckd.Key, out var k) && k.ActiveOn(t);
        var acei = _drugs.TryGetValue(Codes.Lisinopril.Value, out var lis) && lis.ActiveOn(t);
        var creat = Creatinine(t);
        var glucose = 28.7 * A1cAt(t) - 46.7 + r.Normal(0, 9);
        Panel(e, Codes.MetabolicPanel, dx,
        [
            (Codes.Glucose, (decimal)Math.Max(60, glucose)),
            (Codes.Urea, (decimal)Math.Max(5, r.Normal(ckd ? 30 : 14, 3))),
            (Codes.Creatinine, (decimal)creat),
            (Codes.Egfr, (decimal)Math.Min(120, Egfr(creat, t))),
            (Codes.Sodium, (decimal)r.Normal(140, 2)),
            (Codes.Potassium, (decimal)r.Normal(4.2 + (ckd ? 0.4 : 0) + (acei ? 0.2 : 0), 0.25)),
            (Codes.Chloride, (decimal)r.Normal(103, 2)),
            (Codes.Bicarbonate, (decimal)r.Normal(ckd ? 22 : 25, 1.5)),
            (Codes.Calcium, (decimal)r.Normal(9.4, 0.3)),
        ]);
    }

    private void BloodCount(Encounter e, Code dx)
    {
        _lastBloodCount = e.Start;
        var t = e.Start;
        var ckd = _chronic.TryGetValue(Codes.Ckd.Key, out var k) && k.ActiveOn(t);
        var hgb = r.Normal(p.Sex == Sex.Female ? 13.4 : 15.0, 0.8) - (ckd ? 1.5 : 0) - (_pregnantSince != null ? 1.0 : 0);
        var female = p.Sex == Sex.Female;
        Panel(e, Codes.BloodCount, dx,
        [
            (Codes.Wbc, (decimal)Math.Max(2.5, r.Normal(_fever ? 11.5 : 7, 1.5))),
            (female ? Codes.HemoglobinF : Codes.HemoglobinM, (decimal)hgb),
            (female ? Codes.HematocritF : Codes.HematocritM, (decimal)(hgb * 2.95 + r.Normal(0, 0.8))),
            (Codes.Platelets, (decimal)Math.Max(90, r.Normal(250, 45))),
        ]);
    }

    private void Microalbumin(Encounter e, Code dx)
    {
        var ckd = _chronic.ContainsKey(Codes.Ckd.Key);
        Panel(e, Codes.MicroalbuminPanel, dx, [(Codes.Microalbumin, (decimal)Math.Max(3, r.Normal(ckd ? 90 : 16, ckd ? 30 : 9)))]);
    }

    // ───────────────────────────── the body ─────────────────────────────

    private double Height(DateTime t)
    {
        var a = AgeAt(t);
        var adult = _height;
        var scale = adult / (p.Sex == Sex.Female ? 162 : 176);
        double h = a < 1 ? 50 + 25 * a : a < 2 ? 75 + 12 * (a - 1) : a < 12 ? 87 + 6 * (a - 2) : 0;
        if (a >= 12)
        {
            var grownBy = p.Sex == Sex.Female ? 15.0 : 17.0;
            h = a >= grownBy ? adult : 147 * scale + (adult - 147 * scale) * (a - 12) / (grownBy - 12);
            if (a > 60) h -= (a - 60) * 0.1;
            return h + r.Normal(0, 0.3);
        }
        return h * scale + r.Normal(0, 0.6);
    }

    private double Bmi(DateTime t)
    {
        var a = AgeAt(t);
        var z = (_bmi - 28.3) / 5.5;
        if (a < 18)
        {
            var median = a < 1 ? 16.5 : a < 2 ? 17 : a < 6 ? 15.8 : a < 10 ? 16.6 : a < 14 ? 18.5 : 20.5;
            return median + z * 1.9;
        }
        var drift = Math.Clamp(a - 18, 0, 40) * 0.06;
        var metformin = _drugs.TryGetValue(Codes.Metformin.Value, out var m) && m.ActiveOn(t) ? 0.8 : 0;
        return Math.Clamp(_bmi - 1.5 + drift - metformin, 16, 55);
    }

    private double Systolic(DateTime t, bool steady = false)
    {
        var a = AgeAt(t);
        var sys = a < 18 ? 92 + 1.4 * a : 108 + 0.45 * (a - 18) + _bpOffset;
        if (_chronic.TryGetValue(Codes.Hypertension.Key, out var h) && h.ActiveOn(t)) sys += 26;
        if (_drugs.TryGetValue(Codes.Lisinopril.Value, out var l) && l.ActiveOn(t)) sys -= 13;
        if (_drugs.TryGetValue(Codes.Amlodipine.Value, out var am) && am.ActiveOn(t)) sys -= 9;
        if (_drugs.TryGetValue(Codes.Metoprolol.Value, out var mt) && mt.ActiveOn(t)) sys -= 5;
        if (_pregnantSince != null) sys -= 4;
        return steady ? sys : sys + r.Normal(0, 6);
    }

    private double Diastolic(DateTime t, double systolic) =>
        0.52 * systolic + 12 + (_chronic.ContainsKey(Codes.Hypertension.Key) ? 4 : 0) + r.Normal(0, 4) - (AgeAt(t) < 18 ? 8 : 0);

    private double A1cAt(DateTime t)
    {
        if (!_chronic.TryGetValue(Codes.Diabetes.Key, out var dm) || !dm.ActiveOn(t))
            return 5.0 + 0.008 * AgeAt(t) + (Bmi(t) - 25) * 0.02 + _a1cOffset * 0.3 + r.Normal(0, 0.12);
        var untreated = 8.4 + _a1cOffset + (p.Household.FoodInsecure ? 0.4 : 0);
        if (!_drugs.TryGetValue(Codes.Metformin.Value, out var met) || !met.ActiveOn(t)) return untreated + r.Normal(0, 0.2);
        var target = 7.0 + _a1cOffset * 0.6;
        var months = (t - met.Start).TotalDays / 30.4;
        return target + (untreated - target) * Math.Exp(-months / 3) + 0.04 * months / 12 + r.Normal(0, 0.18);
    }

    private double Creatinine(DateTime t)
    {
        var baseline = (p.Sex == Sex.Female ? 0.78 : 0.98) + Math.Max(0, AgeAt(t) - 60) * 0.004;
        if (_chronic.TryGetValue(Codes.Ckd.Key, out var ckd) && ckd.ActiveOn(t)) baseline = 1.55 + (t - ckd.Onset).TotalDays / 365 * 0.04;
        return Math.Max(0.4, baseline + r.Normal(0, 0.07));
    }

    /// <summary>eGFR by the CKD-EPI 2021 equation (no race term).</summary>
    private double Egfr(double creatinine, DateTime t)
    {
        var female = p.Sex == Sex.Female;
        var k = female ? 0.7 : 0.9;
        var alpha = female ? -0.241 : -0.302;
        var ratio = creatinine / k;
        return 142 * Math.Pow(Math.Min(ratio, 1), alpha) * Math.Pow(Math.Max(ratio, 1), -1.2) * Math.Pow(0.9938, AgeAt(t)) * (female ? 1.012 : 1);
    }

    private double Phq9(DateTime t)
    {
        if (!_chronic.TryGetValue(Codes.Depression.Key, out var d) || !d.ActiveOn(t)) return Math.Clamp(r.Normal(2.5, 2.5), 0, 9);
        var untreated = 15.5;
        if (!_drugs.TryGetValue(Codes.Sertraline.Value, out var ssri) || !ssri.ActiveOn(t)) return Math.Clamp(r.Normal(untreated, 2.5), 10, 27);
        var months = (t - ssri.Start).TotalDays / 30.4;
        return Math.Clamp(5 + (untreated - 5) * Math.Exp(-months / 2.5) + r.Normal(0, 2), 0, 27);
    }

    // ───────────────────────────── claims ─────────────────────────────

    private void Bill()
    {
        var deductibles = new Dictionary<(Coverage, int), decimal>();
        var number = 0;
        foreach (var e in rec.Encounters.Where(e => e.Lines.Count > 0 || e.FacilityLines.Count > 0))
        {
            var coverage = e.Coverage;
            var lapsed = false;
            if (coverage == null)
            {
                // A visit while uninsured: self-pay, or billed by mistake to the plan that lapsed.
                if (_lapsed == null || DateOnly.FromDateTime(e.Start) <= _lapsed.End || !r.Chance(0.4)) continue;
                coverage = _lapsed;
                lapsed = true;
            }
            // The practitioner's claim (837P), then the hospital's (837I), which takes a little longer to send.
            foreach (var institutional in new[] { false, true })
            {
                if ((institutional ? e.FacilityLines : e.Lines).Count == 0) continue;
                var submitted = DateOnly.FromDateTime(e.End).AddDays(r.Next(1, 6) + (institutional ? r.Next(2, 9) : 0));
                if (submitted > s.AsOf) continue;
                var claim = new Claim
                {
                    Id = r.Uuid(), Number = $"{rec.Number:D6}{++number:D4}", Encounter = e, Coverage = coverage, Submitted = submitted,
                    PayerClaimNumber = r.Digits(13), Institutional = institutional,
                };
                rec.Claims.Add(claim);
                // When the payer decides; the payment goes out on the Friday after (Payments.Assign groups the checks).
                var decided = submitted.AddDays(r.Next(9, 24) + (institutional && e.IsInpatient ? r.Next(5, 15) : 0));
                var friday = decided.AddDays(((int)DayOfWeek.Friday - (int)decided.DayOfWeek + 7) % 7);
                if (friday > s.AsOf)
                {
                    claim.Status = ClaimStatus.Pending;
                    continue;
                }
                claim.Paid = friday;
                Adjudicate(claim, lapsed, deductibles, institutional && _noAuth.Contains(e));
            }
        }
    }

    /// <summary>Medicare Part A's deductible for a hospital stay (one benefit period).</summary>
    private const decimal PartADeductible = 1676m;

    private void Adjudicate(Claim claim, bool lapsed, Dictionary<(Coverage, int), decimal> deductibles, bool noAuth)
    {
        var lines = claim.Lines;
        var e = claim.Encounter;
        var drg = claim.Institutional && e.IsInpatient && e.Drg != null ? Codes.Drgs.First(d => d.Code == e.Drg) : null;
        void Deny(string carc)
        {
            claim.Status = ClaimStatus.Denied;
            claim.DenialReason = carc;
            if (drg != null)
            {
                claim.ClaimAdjustments.Add(new Adjustment("CO", carc, claim.Charge));
                return;
            }
            foreach (var l in lines)
            {
                l.Allowed = 0;
                l.Paid = 0;
                l.Adjustments.Add(new Adjustment("CO", carc, l.Charge));
            }
        }
        if (lapsed)
        {
            Deny("27");
            return;
        }
        if (noAuth)
        {
            Deny("197");
            return;
        }
        if (r.Chance(s.DenialRate * 0.45))
        {
            Deny(r.Chance(0.6) ? "16" : "50");
            return;
        }
        var c = claim.Coverage;
        var year = claim.Encounter.Start.Year;
        var left = deductibles.TryGetValue((c, year), out var d) ? d : c.Deductible;
        if (drg != null)
        {
            // A stay is paid by its DRG: a rate for the payer times the DRG's weight, whatever was charged.
            var rate = c.Payer.Kind switch { PayerKind.Medicare => 6800m, PayerKind.Medicaid => 5600m, _ => 11500m };
            var allowed = Math.Min(claim.Charge, Math.Round(drg.Weight * rate, 2));
            claim.ClaimAllowed = allowed;
            if (claim.Charge > allowed) claim.ClaimAdjustments.Add(new Adjustment("CO", Codes.Contractual, claim.Charge - allowed));
            var owed = allowed;
            if (c.Payer.Kind == PayerKind.Medicare)
            {
                var ded = Math.Min(PartADeductible, owed);
                if (ded > 0) claim.ClaimAdjustments.Add(new Adjustment("PR", Codes.Deductible, ded));
                owed -= ded;
            }
            else if (c.Payer.Kind == PayerKind.Commercial)
            {
                if (left > 0 && owed > 0)
                {
                    var ded = Math.Min(left, owed);
                    claim.ClaimAdjustments.Add(new Adjustment("PR", Codes.Deductible, ded));
                    owed -= ded;
                    left -= ded;
                }
                var coins = Math.Min(Math.Round(owed * c.Coinsurance, 2), 3000m);
                if (coins > 0) claim.ClaimAdjustments.Add(new Adjustment("PR", Codes.Coinsurance, coins));
                owed -= coins;
                deductibles[(c, year)] = left;
            }
            claim.ClaimPaid = owed;
            claim.Status = ClaimStatus.Paid;
            return;
        }
        ClaimLine? deniedLine = null;
        string? lineReason = null;
        if (r.Chance(s.DenialRate * 0.55))
        {
            deniedLine = lines.FirstOrDefault(l => l.Service.Value is "73610" or "93458" or "94010");
            lineReason = "197";
            if (deniedLine == null && lines.Any(l => l.Service.Value == "36415") && lines.Count(l => l.Service.Value is "83036" or "80048" or "80061" or "85025" or "84484") > 0)
                (deniedLine, lineReason) = (lines.First(l => l.Service.Value == "36415"), "97");
            if (deniedLine == null && lines.FirstOrDefault(l => l.Service.Value is "83036" or "80061" or "85025") is { } lab)
                (deniedLine, lineReason) = (lab, "50");
        }
        var ratio = (c.Payer.Kind, claim.Institutional) switch
        {
            (PayerKind.Medicare, false) => 0.42m, (PayerKind.Medicaid, false) => 0.36m, (_, false) => 0.62m,
            (PayerKind.Medicare, true) => 0.33m, (PayerKind.Medicaid, true) => 0.28m, _ => 0.52m,
        };
        // A commercial plan's copay: the ER's on the hospital's claim, the rest on the practitioner's.
        var copayDue = c.Payer.Kind == PayerKind.Commercial
            ? (claim.Encounter.Kind, claim.Institutional) switch
            {
                (EncounterKind.Emergency, true) => 250m, (EncounterKind.Emergency, false) => 0m, (_, true) => 0m,
                (EncounterKind.Urgent, _) => 75m, (EncounterKind.Inpatient or EncounterKind.Outpatient, _) => 0m, _ => c.Copay,
            }
            : 0m;
        foreach (var l in lines)
        {
            if (l == deniedLine)
            {
                l.Adjustments.Add(new Adjustment("CO", lineReason!, l.Charge));
                continue;
            }
            l.Allowed = Math.Round(l.Charge * ratio, 2);
            if (l.Charge > l.Allowed) l.Adjustments.Add(new Adjustment("CO", Codes.Contractual, l.Charge - l.Allowed));
            var owed = l.Allowed;
            if (!l.Preventive && owed > 0)
            {
                if (copayDue > 0 && l.Service.Value.StartsWith("992", StringComparison.Ordinal))
                {
                    var copay = Math.Min(copayDue, owed);
                    l.Adjustments.Add(new Adjustment("PR", Codes.Copay, copay));
                    owed -= copay;
                    copayDue = 0;
                }
                if (left > 0 && owed > 0)
                {
                    var ded = Math.Min(left, owed);
                    l.Adjustments.Add(new Adjustment("PR", Codes.Deductible, ded));
                    owed -= ded;
                    left -= ded;
                }
                if (c.Coinsurance > 0 && owed > 0)
                {
                    var coins = Math.Round(owed * c.Coinsurance, 2);
                    if (coins > 0) l.Adjustments.Add(new Adjustment("PR", Codes.Coinsurance, coins));
                    owed -= coins;
                }
            }
            l.Paid = owed;
        }
        deductibles[(c, year)] = left;
        claim.Status = ClaimStatus.Paid;
    }
}

/// <summary>Payments: each payer sends each provider one payment a week for the claims it decided, with a check number of its own.</summary>
public static class Payments
{
    public static void Assign(Population population)
    {
        var payers = population.Providers.Payers.ToList();
        var organizations = population.Providers.Organizations.ToList();
        var groups = population.Claims.Where(c => c.Paid != null && c.Status != ClaimStatus.Pending).GroupBy(c => (c.Coverage.Payer, c.Paid!.Value, c.Encounter.Organization));
        foreach (var g in groups)
        {
            var salt = payers.IndexOf(g.Key.Payer) * 16 + organizations.IndexOf(g.Key.Organization) + 7;
            var trace = (1_000_000_000L + RandomExtensions.Mix(population.Settings.Seed, g.Key.Item2.DayNumber, salt) % 999_999_999L).ToString(CultureInfo.InvariantCulture);
            foreach (var c in g) c.Check = trace;
        }
    }
}
