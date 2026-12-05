using System.Globalization;

namespace AVASyntheticPatients.Core;

/// <summary>
/// The rest of a life: being born, cancers that screening finds (or symptoms do, later), the mind and substance use,
/// falls, strokes, social needs, dying; the hospital's side of a stay; prior authorizations; and prescriptions filled.
/// </summary>
internal sealed partial class Life
{
    private readonly record struct Birth(DateTime Since, DateTime Due);

    private readonly List<Birth> _births = [];
    private DateTime? _breastOnset, _colonOnset, _prostateOnset;
    private DateTime _lastMammogram = DateTime.MinValue, _lastColonoscopy = DateTime.MinValue, _lastPsa = DateTime.MinValue;
    private DateTime _lastAuditC = DateTime.MinValue, _lastSocial = DateTime.MinValue, _lastOncology = DateTime.MinValue;
    private DateTime? _mammogramDue, _colonoscopyDue, _hipFracture, _stroke, _oudSince;
    private bool _heavyDrinker, _opioidProne;
    private int _matVisits;
    private readonly HashSet<Encounter> _noAuth = [];

    /// <summary>When a household child is born: the same time in the mother's record and the child's.</summary>
    private static DateTime BirthTime(Household h, HouseholdMember child) =>
        child.BirthDate.ToDateTime(new TimeOnly((h.Number * 7 + child.Index * 5) % 24, (h.Number + child.Index) % 4 * 15));

    /// <summary>A mother's pregnancies: one for each of the household's children born while her record runs.</summary>
    private void Schedule()
    {
        var h = p.Household;
        if (h.Mother is not { } mother || mother.Index != p.MemberIndex) return;
        foreach (var child in h.Members.Where(m => m.IsChild))
        {
            var due = BirthTime(h, child);
            var since = due.AddDays(-r.Next(266, 281));
            if (due < start || due > asOf) continue;
            if (since < start)
            {
                _pregnantSince = since;
                _dueDate = due;
            }
            else _births.Add(new Birth(since, due));
        }
    }

    /// <summary>Who drinks heavily, and who is prone to opioid dependence: found (or not) later by screening and visits.</summary>
    private void Latent()
    {
        _heavyDrinker = r.Chance(p.Sex == Sex.Male ? 0.08 : 0.045);
        _opioidProne = r.Chance(0.06);
    }

    /// <summary>A newborn's first stay: born in the hospital, two days in the nursery.</summary>
    private void Born()
    {
        var h = p.Household;
        var when = BirthTime(h, p.Member);
        if (when > asOf.AddDays(-2)) return;
        var stay = Visit(EncounterKind.Inpatient, when, Codes.Admission, Codes.Newborn, _pediatrician, pv.Hospital, TimeSpan.FromDays(2));
        stay.End = when.Date.AddDays(2).AddHours(11);
        Vitals(stay);
        Dx(stay, Codes.Newborn);
        Procedure(stay, Codes.NewbornCare, stay.Start.AddHours(1));
        Bill(stay, "99460");
        stay.Lines.Add(Codes.Line("99238", [1]));
        Stay(stay, Codes.DrgNewborn, "4", "5", [], ("0171", null, 2));
    }

    // ───────────────────────────── each month ─────────────────────────────

    private void Events(DateTime month, double age, Encounter? visit)
    {
        var female = p.Sex == Sex.Female;

        // Cancers start unseen; screening finds them, or symptoms do a year or two on.
        if (_breastOnset == null && female && age >= 40 && r.Chance(BreastRate(age) * s.Illness / 12)) _breastOnset = Day(month);
        if (_colonOnset == null && age >= 45 && r.Chance((age < 60 ? 0.0004 : age < 70 ? 0.0008 : 0.0012) * s.Illness / 12)) _colonOnset = Day(month);
        if (_prostateOnset == null && !female && age >= 50 && r.Chance((age < 60 ? 0.002 : age < 70 ? 0.005 : 0.007) * s.Illness / 12)) _prostateOnset = Day(month);

        if (_mammogramDue is { } md && md.Year == month.Year && md.Month == month.Month) { _mammogramDue = null; Mammogram(md, diagnostic: false); }
        if (_colonoscopyDue is { } cd && cd.Year == month.Year && cd.Month == month.Month) { _colonoscopyDue = null; Colonoscopy(cd, screening: true); }
        if (_breastOnset is { } bo && !Has(Codes.BreastCancer) && month > bo.AddMonths(18) && r.Chance(0.25))
        {
            var t = Day(month);
            if (Alive(t)) Symptom(t, Codes.BreastLump, () => Mammogram(t.AddDays(r.Next(7, 15)), diagnostic: true));
        }
        if (_colonOnset is { } co && !Has(Codes.ColonCancer) && month > co.AddMonths(24) && r.Chance(0.2))
        {
            var t = Day(month);
            if (Alive(t)) Symptom(t, Codes.Anemia, () => Colonoscopy(t.AddDays(r.Next(14, 30)), screening: false));
        }
        Oncology(month);

        // Opioid dependence: rare, likelier for the prone and after an opioid for pain.
        if (_oudSince == null && age is >= 18 and < 65)
        {
            var recentOpioid = rec.Medications.Any(m => m.Drug == Codes.Oxycodone && m.Start > month.AddYears(-1));
            if (r.Chance(0.0012 * (_opioidProne ? 8 : 1) * (recentOpioid ? 3 : 1) * s.Illness / 12))
            {
                var t = Day(month);
                if (Alive(t)) OpioidDependence(t);
            }
        }
        if (_oudSince != null && _chronic.TryGetValue(Codes.OpioidUse.Key, out var oud) && oud.ActiveOn(month)) Treatment(month);

        // Falls: a broken hip for the old, a broken wrist for anyone.
        if (_hipFracture == null && age >= 65)
        {
            var rate = 0.002 * Math.Pow(2, (age - 65) / 5) * (female ? 1.8 : 1) * (Has(Codes.Alzheimers) ? 2 : 1);
            if (r.Chance(Math.Min(0.1, rate) / 12))
            {
                var t = Day(month).AddHours(r.Next(-6, 6));
                if (Alive(t.AddDays(6)) && t >= start) HipFracture(t);
            }
        }
        if (_died == null && age >= 8 && r.Chance((female && age >= 50 ? 0.004 : 0.0015) / 12))
        {
            var t = Day(month);
            if (Alive(t)) WristFracture(t);
        }

        // A stroke, once.
        if (_died == null && _stroke == null && age >= 45)
        {
            var risks = 1 + (Has(Codes.Hypertension) ? 0.8 : 0) + (Has(Codes.Diabetes) ? 0.6 : 0) + (_smoker ? 0.8 : 0);
            if (r.Chance(Math.Min(0.1, 0.0006 * Math.Pow(2, (age - 45) / 8) * risks * s.Illness) / 12))
            {
                var t = Day(month).AddHours(r.Next(-8, 8));
                if (Alive(t.AddDays(5)) && t >= start) Stroke(t);
            }
        }
    }

    private static double BreastRate(double age) => age < 50 ? 0.0012 : age < 60 ? 0.0024 : age < 70 ? 0.0035 : 0.0042;

    private bool Has(ConditionKind k) => _chronic.TryGetValue(k.Key, out var c) && c.Resolved == null;

    /// <summary>A visit for a symptom that leads to a test.</summary>
    private void Symptom(DateTime t, Code reason, Action next)
    {
        var e = Office(t, reason, Codes.OfficeVisit);
        Dx(e, reason);
        Bill(e, "99213");
        if (reason == Codes.Anemia) BloodCount(e, reason);
        next();
    }

    // ───────────────────────────── screening at a wellness visit ─────────────────────────────

    /// <summary>An adult's screenings at their wellness visit: alcohol, social needs, PSA; and referrals for a mammogram or a colonoscopy.</summary>
    private void Screen(Encounter e, double age)
    {
        var when = e.Start;
        var female = p.Sex == Sex.Female;
        var cover = e.Coverage;
        // Alcohol, most years.
        if (when - _lastAuditC > TimeSpan.FromDays(330) && r.Chance(0.7))
        {
            _lastAuditC = when;
            var score = AuditCScore(when);
            Observe(e, "survey", Codes.AuditC, score);
            Procedure(e, Codes.AlcoholScreening, when.AddMinutes(8));
            if (score >= (female ? 3 : 4))
            {
                e.Lines.Add(Codes.Line("99408", [Dx(e, Codes.AlcoholCounselling)], preventive: true));
                if (!_chronic.ContainsKey(Codes.AlcoholUse.Key) && r.Chance(0.4))
                {
                    Diagnose(Codes.AlcoholUse, e);
                    var c = _chronic[Codes.AlcoholUse.Key];
                    if (r.Chance(0.4)) Prescribe(Codes.Naltrexone, "Take 1 tablet by mouth once a day", c, e, when);
                    Counselling(c, when, r.Next(4, 9));
                    if (r.Chance(0.3))
                    {
                        c.Resolved = when.AddDays(r.Next(300, 900));
                        if (c.Resolved > asOf) c.Resolved = null;
                        else _heavyDrinker = false;
                    }
                }
            }
        }
        // Social needs: food, housing, transport.
        var payerChance = cover == null ? 0.5 : cover.Payer.Kind switch { PayerKind.Medicaid => 0.9, PayerKind.Medicare => 0.6, _ => 0.35 };
        if (when - _lastSocial > TimeSpan.FromDays(330) && r.Chance(payerChance)) SocialScreen(e);
        // Prostate: PSA every other year from 55 to 69, for half.
        if (!female && age is >= 55 and < 70 && when - _lastPsa > TimeSpan.FromDays(700) && r.Chance(0.5))
        {
            _lastPsa = when;
            Psa(e, Codes.ProstateScreen);
        }
        // Breast: a mammogram every other year from 50 to 74 (some from 40).
        if (female && age >= 40 && age < 75 && when - _lastMammogram > TimeSpan.FromDays(700) && _mammogramDue == null && r.Chance(age < 50 ? 0.25 : 0.6))
            _mammogramDue = when.AddDays(r.Next(10, 45));
        // Colon: a colonoscopy every ten years from 45 to 75.
        if (age >= 45 && age < 76 && when - _lastColonoscopy > TimeSpan.FromDays(3600) && _colonoscopyDue == null && r.Chance(0.3))
            _colonoscopyDue = when.AddDays(r.Next(20, 75));
    }

    private void SocialScreen(Encounter e)
    {
        var h = p.Household;
        _lastSocial = e.Start;
        Observe(e, "survey", Codes.FoodWorry, answer: h.FoodInsecure ? (r.Chance(0.5) ? Codes.OftenTrue : Codes.SometimesTrue) : Codes.NeverTrue);
        Observe(e, "survey", Codes.FoodDidntLast, answer: h.FoodInsecure ? (r.Chance(0.4) ? Codes.OftenTrue : Codes.SometimesTrue) : Codes.NeverTrue);
        Observe(e, "survey", Codes.FoodRisk, answer: h.FoodInsecure ? Codes.AtRisk : Codes.NoRisk);
        Observe(e, "survey", Codes.HousingStatus, answer: h.HousingUnstable ? Codes.WorriedHome : Codes.SteadyHome);
        Observe(e, "survey", Codes.TransportBarrier, answer: h.NoTransport ? Codes.Yes : Codes.No);
        e.Lines.Add(Codes.Line("G0136", [Dx(e, Codes.SocialScreen)], preventive: true));
        foreach (var (need, has) in new[] { (Codes.FoodInsecurity, h.FoodInsecure), (Codes.HousingInstability, h.HousingUnstable), (Codes.TransportInsecurity, h.NoTransport) })
        {
            if (!has) continue;
            Dx(e, need.Icd10);
            if (rec.Conditions.Any(c => c.Snomed == need.Snomed)) continue;
            rec.Conditions.Add(new Condition { Id = r.Uuid(), Snomed = need.Snomed, Icd10 = need.Icd10, Onset = e.Start, Encounter = e, Chronic = true, Category = "health-concern" });
        }
    }

    // ───────────────────────────── breast ─────────────────────────────

    private void Mammogram(DateTime when, bool diagnostic)
    {
        when = Weekday(when);
        if (!Alive(when) || when < start) return;
        _lastMammogram = when;
        var e = Visit(EncounterKind.Outpatient, when, Codes.Mammogram, diagnostic ? Codes.AbnormalMammogram : Codes.MammogramScreen, pv.Radiologist, pv.ImagingCenter, TimeSpan.FromMinutes(30));
        Dx(e, diagnostic ? Codes.AbnormalMammogram : Codes.MammogramScreen);
        Procedure(e, Codes.Mammogram, when.AddMinutes(10));
        e.Lines.Add(Codes.Line("77067", [1], preventive: !diagnostic));
        var cancer = _breastOnset is { } onset && onset <= when && !Has(Codes.BreastCancer);
        if (!cancer && !r.Chance(0.07)) return;
        // Something to look at: a biopsy.
        var biopsy = Visit(EncounterKind.Outpatient, Weekday(when.AddDays(r.Next(10, 20))), Codes.BreastBiopsy, Codes.AbnormalMammogram, pv.Radiologist, pv.ImagingCenter, TimeSpan.FromMinutes(60));
        if (!Alive(biopsy.Start)) { rec.Encounters.Remove(biopsy); return; }
        Dx(biopsy, Codes.AbnormalMammogram);
        Procedure(biopsy, Codes.BreastBiopsy, biopsy.Start.AddMinutes(20));
        biopsy.Lines.Add(Codes.Line("19083", [1]));
        biopsy.Lines.Add(Codes.Line("88305", [1]));
        if (!cancer) return;
        var consult = Visit(EncounterKind.Office, Weekday(biopsy.Start.AddDays(r.Next(5, 10))), Codes.OfficeVisit, Codes.BreastCancer.Icd10, pv.Surgeon, rec.Clinic, TimeSpan.FromMinutes(40));
        if (!Alive(consult.Start)) { rec.Encounters.Remove(consult); return; }
        Vitals(consult);
        Diagnose(Codes.BreastCancer, consult);
        Bill(consult, "99204");
        var c = _chronic[Codes.BreastCancer.Key];
        var surgery = Outpatient(Weekday(consult.Start.AddDays(r.Next(18, 35))), Codes.Lumpectomy, c, pv.Surgeon, "19301", ("0360", null, 1), ("0370", null, 1), ("0710", null, 1), ("0250", null, 1));
        if (surgery == null) return;
        if (AgeAt(surgery.Start) >= 50) Prescribe(Codes.Anastrozole, "Take 1 tablet by mouth once a day", c, surgery, surgery.Start.AddDays(r.Next(30, 50)));
        _lastOncology = surgery.Start;
    }

    // ───────────────────────────── colon ─────────────────────────────

    private void Colonoscopy(DateTime when, bool screening)
    {
        when = Weekday(when);
        if (!Alive(when) || when < start) return;
        _lastColonoscopy = when;
        var cancer = _colonOnset is { } onset && onset <= when && !Has(Codes.ColonCancer);
        var polyp = !cancer && r.Chance(0.25);
        var reason = cancer ? Codes.ColonCancer.Icd10 : polyp ? Codes.ColonPolyp : Codes.ColonScreen;
        var e = Visit(EncounterKind.Outpatient, when, Codes.Colonoscopy, screening ? Codes.ColonScreen : reason, pv.Gastroenterologist, pv.Hospital, TimeSpan.FromMinutes(90), pos: "22");
        if (screening) Dx(e, Codes.ColonScreen);
        Procedure(e, polyp ? Codes.Polypectomy : Codes.Colonoscopy, when.AddMinutes(25));
        var cpt = cancer ? "45380" : polyp ? "45385" : "45378";
        var pointer = Dx(e, reason);
        e.Lines.Add(Codes.Line(cpt, [pointer], preventive: screening && !cancer && !polyp));
        if (cancer || polyp) e.Lines.Add(Codes.Line("88305", [pointer]));
        e.FacilityLines.Add(Codes.Facility("0750", cpt));
        e.FacilityLines.Add(Codes.Facility("0370", units: 1, charge: 900));
        e.FacilityLines.Add(Codes.Facility("0710", units: 1, charge: 650));
        e.AdmitType = "3";
        if (!cancer) return;
        Diagnose(Codes.ColonCancer, e);
        var c = _chronic[Codes.ColonCancer.Key];
        var days = r.Next(3, 6);
        var admit = Weekday(when.AddDays(r.Next(21, 40))).Date.AddHours(7);
        if (!Alive(admit.AddDays(days))) return;
        var stay = Visit(EncounterKind.Inpatient, admit, Codes.Admission, c.Icd10, pv.Surgeon, pv.Hospital, TimeSpan.FromDays(days));
        stay.End = admit.Date.AddDays(days).AddHours(11);
        Vitals(stay);
        Dx(stay, c.Icd10);
        Procedure(stay, Codes.Colectomy, admit.AddHours(2), c);
        Bill(stay, "44140");
        stay.Lines.Add(Codes.Line("99238", [1]));
        Stay(stay, Codes.DrgBowel, "3", "1", [Codes.PcsColon], ("0120", null, days), ("0360", null, 1), ("0370", null, 1), ("0710", null, 1), ("0250", null, 1), ("0270", null, 1));
        Prescribe(Codes.Oxycodone, "Take 1 tablet by mouth every 6 hours as needed for pain", c, stay, stay.End, 7);
        _lastOncology = stay.End;
    }

    // ───────────────────────────── prostate ─────────────────────────────

    private decimal PsaValue(DateTime t)
    {
        var age = AgeAt(t);
        var cancer = _prostateOnset is { } o && o <= t && !(Has(Codes.ProstateCancer) && rec.Procedures.Any(x => x.Code == Codes.Prostatectomy && x.When < t));
        var v = cancer ? r.Normal(7.5, 2.5) : r.Normal(0.6 + 0.035 * (age - 40), 0.5);
        if (rec.Procedures.Any(x => x.Code == Codes.Prostatectomy && x.When < t)) v = Math.Abs(r.Normal(0.02, 0.02));
        return (decimal)Math.Round(Math.Max(cancer ? 4.2 : 0.1, v), 2);
    }

    private void Psa(Encounter e, Code dx)
    {
        var value = PsaValue(e.Start);
        Panel(e, Codes.PsaPanel, dx, [(Codes.Psa, value)]);
        if (value <= 4.0m || Has(Codes.ProstateCancer)) return;
        // High: a urologist, and a biopsy.
        var visit = Visit(EncounterKind.Office, Weekday(e.Start.AddDays(r.Next(20, 40))), Codes.OfficeVisit, Codes.HighPsa, pv.Urologist, rec.Clinic, TimeSpan.FromMinutes(40));
        if (!Alive(visit.Start)) { rec.Encounters.Remove(visit); return; }
        Vitals(visit);
        Dx(visit, Codes.HighPsa);
        Bill(visit, "99204");
        Procedure(visit, Codes.ProstateBiopsy, visit.Start.AddMinutes(20));
        visit.Lines.Add(Codes.Line("55700", [1]));
        visit.Lines.Add(Codes.Line("88305", [1]));
        if (_prostateOnset is not { } onset || onset > visit.Start) return;
        Diagnose(Codes.ProstateCancer, visit);
        var c = _chronic[Codes.ProstateCancer.Key];
        _lastOncology = visit.Start;
        if (!r.Chance(0.6)) return;   // the rest are watched (Oncology)
        var admit = Weekday(visit.Start.AddDays(r.Next(30, 60))).Date.AddHours(7);
        if (!Alive(admit.AddDays(2))) return;
        var stay = Visit(EncounterKind.Inpatient, admit, Codes.Admission, c.Icd10, pv.Urologist, pv.Hospital, TimeSpan.FromDays(1));
        stay.End = admit.Date.AddDays(1).AddHours(12);
        Vitals(stay);
        Dx(stay, c.Icd10);
        Procedure(stay, Codes.Prostatectomy, admit.AddHours(2), c);
        Bill(stay, "55866");
        Stay(stay, Codes.DrgProstate, "3", "1", [Codes.PcsProstate], ("0120", null, 1), ("0360", null, 1), ("0370", null, 1), ("0710", null, 1), ("0250", null, 1));
        Prescribe(Codes.Oxycodone, "Take 1 tablet by mouth every 6 hours as needed for pain", c, stay, stay.End, 5);
    }

    /// <summary>A cancer's follow-up every six months for five years (with CEA for colon, PSA for prostate), then remission.</summary>
    private void Oncology(DateTime month)
    {
        var cancers = new[] { Codes.BreastCancer, Codes.ColonCancer, Codes.ProstateCancer }.Where(Has).Select(k => _chronic[k.Key]).ToList();
        if (cancers.Count == 0 || month < _lastOncology.AddMonths(6).AddDays(-20)) return;
        var c = cancers[0];
        var t = Day(month);
        if (!Alive(t)) return;
        if (t - c.Onset > TimeSpan.FromDays(365 * 5))
        {
            c.Resolved = t;
            if (_drugs.TryGetValue(Codes.Anastrozole.Value, out var ai) && ai.Stopped == null) ai.Stopped = t;
            return;
        }
        _lastOncology = t;
        var who = c.Snomed == Codes.ProstateCancer.Snomed ? pv.Urologist : pv.Oncologist;
        var e = Visit(EncounterKind.Office, t, Codes.FollowUp, c.Icd10, who, rec.Clinic, TimeSpan.FromMinutes(30));
        Vitals(e);
        Dx(e, c.Icd10);
        Bill(e, "99214");
        if (c.Snomed == Codes.ColonCancer.Snomed)
            Panel(e, Codes.CeaPanel, c.Icd10, [(Codes.Cea, (decimal)Math.Round(Math.Max(0.5, r.Normal(1.8, 0.6)), 1))]);
        if (c.Snomed == Codes.ProstateCancer.Snomed) Panel(e, Codes.PsaPanel, c.Icd10, [(Codes.Psa, PsaValue(t))]);
    }

    // ───────────────────────────── the mind and substance use ─────────────────────────────

    /// <summary>Weekly counselling sessions for a condition.</summary>
    private void Counselling(Condition c, DateTime from, int sessions)
    {
        for (var i = 1; i <= sessions; i++)
        {
            var t = Weekday(from.AddDays(7 * i)).Date.AddHours(r.Next(9, 17));
            if (!Alive(t) || t < start) continue;
            var e = Visit(EncounterKind.Behavioral, t, Codes.Psychotherapy, c.Icd10, pv.Counselor, rec.Clinic, TimeSpan.FromMinutes(45));
            Dx(e, c.Icd10);
            Procedure(e, Codes.Psychotherapy, t, c);
            e.Lines.Add(Codes.Line("90834", [1]));
        }
    }

    private void OpioidDependence(DateTime t)
    {
        _oudSince = t;
        var e = Office(t, Codes.OpioidUse.Icd10, Codes.OfficeVisit);
        Diagnose(Codes.OpioidUse, e);
        Bill(e, "99214");
        var c = _chronic[Codes.OpioidUse.Key];
        Procedure(e, Codes.DrugScreen, t.AddMinutes(15), c);
        e.Lines.Add(Codes.Line("80305", [1]));
        Prescribe(Codes.Buprenorphine, "Dissolve 1 film under the tongue once a day", c, e, t);
        Counselling(c, t, r.Next(6, 11));
        _matVisits = 1;
    }

    /// <summary>Treatment for opioid dependence: monthly visits with a drug screen for six months, then every three; a third stop within a year or two.</summary>
    private void Treatment(DateTime month)
    {
        var every = _matVisits < 6 ? 1 : 3;
        var c = _chronic[Codes.OpioidUse.Key];
        var last = _lastFollowUp.GetValueOrDefault(Codes.OpioidUse.Key, c.Onset);
        if (month < last.AddMonths(every).AddDays(-20)) return;
        if (!_drugs.TryGetValue(Codes.Buprenorphine.Value, out var bup) || !bup.ActiveOn(month)) return;
        var t = Day(month);
        if (!Alive(t)) return;
        _lastFollowUp[Codes.OpioidUse.Key] = t;
        _matVisits++;
        var e = Office(t, c.Icd10, Codes.FollowUp);
        Dx(e, c.Icd10);
        Bill(e, "99213");
        Procedure(e, Codes.DrugScreen, t.AddMinutes(10), c);
        e.Lines.Add(Codes.Line("80305", [1]));
        if (_matVisits > 8 && r.Chance(0.06)) bup.Stopped = t;
    }

    private double Gad7(DateTime t)
    {
        if (!_chronic.TryGetValue(Codes.Anxiety.Key, out var a) || !a.ActiveOn(t)) return Math.Clamp(r.Normal(2.5, 2), 0, 9);
        var months = (t - a.Onset).TotalDays / 30.4;
        return Math.Clamp(5 + 9.5 * Math.Exp(-months / 4) + r.Normal(0, 2), 0, 21);
    }

    private double AuditCScore(DateTime t) =>
        _heavyDrinker || (_chronic.TryGetValue(Codes.AlcoholUse.Key, out var a) && a.ActiveOn(t)) ? Math.Clamp(r.Normal(6.5, 1.6), 4, 12) : Math.Clamp(r.Normal(1.2, 1), 0, 3);

    private double MocaScore(DateTime t)
    {
        if (!_chronic.TryGetValue(Codes.Alzheimers.Key, out var d) || !d.ActiveOn(t)) return Math.Clamp(r.Normal(27.5, 1.3), 24, 30);
        var years = (t - d.Onset).TotalDays / 365.25;
        return Math.Clamp(21 - 2.2 * years + r.Normal(0, 1.2), 3, 25);
    }

    // ───────────────────────────── falls and strokes ─────────────────────────────

    private void HipFracture(DateTime when)
    {
        _hipFracture = when;
        var ed = Visit(EncounterKind.Emergency, when, Codes.EmergencyVisit, Codes.HipFracture.Icd10, r.Pick(pv.EmergencyDoctors), pv.Hospital, TimeSpan.FromHours(4));
        var fx = new Condition { Id = r.Uuid(), Snomed = Codes.HipFracture.Snomed, Icd10 = Codes.HipFracture.Icd10, Onset = when.AddHours(-1), Encounter = ed, Chronic = false };
        rec.Conditions.Add(fx);
        Vitals(ed);
        Dx(ed, fx.Icd10);
        Dx(ed, Codes.Fall);
        Bill(ed, "99284");
        Procedure(ed, Codes.HipXray, when.AddMinutes(40), fx);
        ed.Lines.Add(Codes.Line("73502", [1]));
        Emergency(ed, "99284", ("0320", "73502"));
        BloodCount(ed, fx.Icd10);
        MetabolicPanel(ed, fx.Icd10);

        var days = r.Next(3, 6);
        var stay = Visit(EncounterKind.Inpatient, ed.End, Codes.Admission, fx.Icd10, pv.OrthopedicSurgeon, pv.Hospital, TimeSpan.FromDays(days));
        stay.End = stay.Start.Date.AddDays(days).AddHours(11);
        Vitals(stay);
        Dx(stay, fx.Icd10);
        Dx(stay, Codes.Fall);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(stay, c.Icd10);
        Bill(stay, "27236");
        stay.Lines.Add(Codes.Line("99238", [1]));
        Procedure(stay, Codes.HipReplacement, stay.Start.AddHours(r.Next(10, 26)), fx);
        Stay(stay, Codes.DrgHip, "1", "1", [Codes.PcsHip], ("0120", null, days, null), ("0360", null, 1, null), ("0370", null, 1, null), ("0710", null, 1, null), ("0278", null, 1, 14000m), ("0250", null, 1, null));
        if (r.Chance(0.03))
        {
            Die(stay.End, stay);
            return;
        }
        stay.DischargeStatus = r.Chance(0.5) ? "03" : "06";
        fx.Resolved = when.AddDays(90) <= asOf ? when.AddDays(90) : null;
        Prescribe(Codes.Oxycodone, "Take 1 tablet by mouth every 6 hours as needed for pain", fx, stay, stay.End, 7);
    }

    private void WristFracture(DateTime when)
    {
        var ed = r.Chance(0.4);
        var e = ed
            ? Visit(EncounterKind.Emergency, when.AddHours(r.Next(1, 5)), Codes.EmergencyVisit, Codes.WristFracture.Icd10, r.Pick(pv.EmergencyDoctors), pv.Hospital, TimeSpan.FromMinutes(180))
            : Visit(EncounterKind.Urgent, when.AddHours(r.Next(0, 3)), Codes.UrgentVisit, Codes.WristFracture.Icd10, r.Pick(pv.FamilyDoctors), pv.UrgentCare, TimeSpan.FromMinutes(70));
        var fx = new Condition { Id = r.Uuid(), Snomed = Codes.WristFracture.Snomed, Icd10 = Codes.WristFracture.Icd10, Onset = when.AddHours(-1), Encounter = e, Chronic = false };
        fx.Resolved = when.AddDays(60) <= asOf ? when.AddDays(60) : null;
        rec.Conditions.Add(fx);
        Vitals(e);
        Dx(e, fx.Icd10);
        Dx(e, Codes.Fall);
        Bill(e, ed ? "99283" : "99214");
        Procedure(e, Codes.WristXray, e.Start.AddMinutes(30), fx);
        e.Lines.Add(Codes.Line("73110", [1]));
        e.Lines.Add(Codes.Line("25600", [1]));
        if (ed) Emergency(e, "99283", ("0320", "73110"));
        Prescribe(Codes.Ibuprofen, "Take 2 tablets by mouth every 6 hours as needed for pain", fx, e, e.Start, 14);
    }

    private void Stroke(DateTime when)
    {
        _stroke = when;
        var ed = Visit(EncounterKind.Emergency, when, Codes.EmergencyVisit, Codes.Stroke.Icd10, r.Pick(pv.EmergencyDoctors), pv.Hospital, TimeSpan.FromHours(4));
        var st = new Condition { Id = r.Uuid(), Snomed = Codes.Stroke.Snomed, Icd10 = Codes.Stroke.Icd10, Onset = when.AddHours(-1), Encounter = ed, Chronic = false };
        rec.Conditions.Add(st);
        Vitals(ed);
        Dx(ed, st.Icd10);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(ed, c.Icd10);
        Bill(ed, "99285");
        Procedure(ed, Codes.HeadCt, when.AddMinutes(25), st);
        ed.Lines.Add(Codes.Line("70450", [1]));
        Emergency(ed, "99285", ("0350", "70450"), ("0300", "85025"), ("0300", "80048"));
        BloodCount(ed, st.Icd10);
        MetabolicPanel(ed, st.Icd10);

        var days = r.Next(3, 5);
        var stay = Visit(EncounterKind.Inpatient, ed.End, Codes.Admission, st.Icd10, pv.Neurologist, pv.Hospital, TimeSpan.FromDays(days));
        stay.End = stay.Start.Date.AddDays(days).AddHours(11);
        Vitals(stay);
        Dx(stay, st.Icd10);
        foreach (var c in _chronic.Values.Where(c => c.ActiveOn(when))) Dx(stay, c.Icd10);
        Bill(stay, "99223");
        if (days > 2) stay.Lines.Add(Codes.Line("99232", [1], units: days - 2));
        stay.Lines.Add(Codes.Line("99238", [1]));
        Stay(stay, Codes.DrgStroke, "1", "1", [Codes.PcsHeadCt], ("0120", null, days), ("0250", null, 1));
        if (r.Chance(0.1))
        {
            Die(stay.End, stay);
            return;
        }
        stay.DischargeStatus = r.Chance(0.2) ? "03" : r.Chance(0.35) ? "06" : "01";
        st.Resolved = when.AddDays(30) <= asOf ? when.AddDays(30) : null;
        Prescribe(Codes.Aspirin, "Take 1 tablet by mouth once a day", st, stay, stay.End);
        Prescribe(Codes.Clopidogrel, "Take 1 tablet by mouth once a day for 21 days", st, stay, stay.End, 21);
        if (!_drugs.ContainsKey(Codes.Atorvastatin.Value)) Prescribe(Codes.Atorvastatin, "Take 1 tablet by mouth once a day at bedtime", st, stay, stay.End);
        var follow = Weekday(stay.End.AddDays(r.Next(25, 40)));
        if (Alive(follow))
        {
            var e = Visit(EncounterKind.Office, follow, Codes.FollowUp, st.Icd10, pv.Neurologist, rec.Clinic, TimeSpan.FromMinutes(30));
            Vitals(e);
            Dx(e, st.Icd10);
            Bill(e, "99214");
        }
    }

    // ───────────────────────────── dying ─────────────────────────────

    /// <summary>Whether they die this month: a mortality rate that doubles every seven or so years of age, raised by what they have.</summary>
    private DateTime? MightDie(DateTime month)
    {
        var age = AgeAt(month);
        if (age < 1 || _births.Any(b => b.Due >= month) || _dueDate != null) return null;
        var q = Math.Exp(-10.6 + 0.094 * age);
        if (Has(Codes.ColonCancer)) q *= 3;
        if (Has(Codes.BreastCancer) || Has(Codes.ProstateCancer)) q *= 1.5;
        if (Has(Codes.Alzheimers)) q *= 2.5;
        if (Has(Codes.Copd)) q *= 1.8;
        if (Has(Codes.Ckd)) q *= 1.5;
        if (Has(Codes.Diabetes)) q *= 1.3;
        if (Has(Codes.OpioidUse)) q *= 5;
        if (_heartAttack != null) q *= 1.5;
        if (_stroke != null) q *= 2;
        if (_hipFracture is { } hf && month - hf < TimeSpan.FromDays(365)) q *= 3;
        if (_smoker) q *= 2;
        if (!r.Chance(Math.Min(0.5, q) / 12)) return null;
        var when = month.AddDays(r.Next(0, DateTime.DaysInMonth(month.Year, month.Month))).AddHours(r.Next(0, 24));
        return when < start || !Alive(when) ? null : when;
    }

    /// <summary>Dying: at home, or at the end of a hospital stay. Nothing happens after; drugs and coverage stop.</summary>
    private void Die(DateTime when, Encounter? stay)
    {
        _died = when;
        p.Deceased = when;
        if (stay != null)
        {
            stay.End = when;
            stay.DischargeStatus = "20";
        }
        // Anything already arranged for later doesn't happen.
        var gone = rec.Encounters.Where(e => e.Start >= when).ToHashSet();
        rec.Encounters.RemoveAll(gone.Contains);
        rec.Observations.RemoveAll(o => gone.Contains(o.Encounter));
        rec.Reports.RemoveAll(x => gone.Contains(x.Encounter));
        rec.Procedures.RemoveAll(x => gone.Contains(x.Encounter));
        rec.Immunizations.RemoveAll(x => gone.Contains(x.Encounter));
        rec.Medications.RemoveAll(m => m.Encounter != null && gone.Contains(m.Encounter) || m.Start >= when);
        rec.Conditions.RemoveAll(c => c.Encounter != null && gone.Contains(c.Encounter) || c.Onset >= when);
        foreach (var m in rec.Medications.Where(m => m.Stopped == null || m.Stopped > when)) m.Stopped = when;
        var day = DateOnly.FromDateTime(when);
        foreach (var c in rec.Coverages.Where(c => c.Start <= day && (c.End == null || c.End > day)))
        {
            c.End = day;
            c.EndReason = "03";
        }
        rec.Coverages.RemoveAll(c => c.Start > day);
    }

    // ───────────────────────────── the hospital's side ─────────────────────────────

    private static DateTime Weekday(DateTime t)
    {
        while (t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) t = t.AddDays(1);
        return t.Hour is < 7 or > 17 ? t.Date.AddHours(9) : t;
    }

    /// <summary>The hospital's lines for an emergency visit: the ER at the visit's level, and what was done there.</summary>
    private static void Emergency(Encounter e, string level, params (string Revenue, string Cpt)[] services)
    {
        e.FacilityLines.Add(Codes.Facility("0450", level));
        foreach (var (rev, cpt) in services) e.FacilityLines.Add(Codes.Facility(rev, cpt));
    }

    /// <summary>
    /// A hospital stay's DRG, procedures, admission and lines. A stay admitted from the emergency room takes the ER's
    /// lines onto its own claim (the three-day window), and the ER visit has no hospital claim of its own.
    /// </summary>
    private void Stay(Encounter stay, DrgInfo drg, string admitType, string source, IReadOnlyList<Code> pcs, params (string Revenue, string? Cpt, int Units)[] lines) =>
        Stay(stay, drg, admitType, source, pcs, lines.Select(l => (l.Revenue, l.Cpt, l.Units, (decimal?)null)).ToArray());

    private void Stay(Encounter stay, DrgInfo drg, string admitType, string source, IReadOnlyList<Code> pcs, params (string Revenue, string? Cpt, int Units, decimal? Charge)[] lines)
    {
        stay.Drg = drg.Code;
        stay.AdmitType = admitType;
        stay.AdmitSource = source;
        stay.Pcs.AddRange(pcs);
        if (rec.Encounters.LastOrDefault(x => x.Kind == EncounterKind.Emergency && x.Organization == stay.Organization && x.End <= stay.Start && stay.Start - x.End < TimeSpan.FromHours(2)) is { } ed)
        {
            stay.FacilityLines.AddRange(ed.FacilityLines);
            ed.FacilityLines.Clear();
        }
        foreach (var (rev, cpt, units, charge) in lines)
            stay.FacilityLines.Add(Codes.Facility(rev, cpt, units, charge == null ? null : charge / units));
    }

    /// <summary>A hospital outpatient procedure: the surgeon's line and the hospital's.</summary>
    private Encounter? Outpatient(DateTime when, Code procedure, Condition reason, Practitioner who, string cpt, params (string Revenue, string? Cpt, int Units)[] lines)
    {
        when = when.Date.AddHours(r.Next(7, 12));
        if (!Alive(when.AddHours(6))) return null;
        var e = Visit(EncounterKind.Outpatient, when, procedure, reason.Icd10, who, pv.Hospital, TimeSpan.FromHours(5), pos: "22");
        Vitals(e);
        Dx(e, reason.Icd10);
        Procedure(e, procedure, when.AddHours(1), reason);
        e.Lines.Add(Codes.Line(cpt, [1]));
        e.AdmitType = "3";
        foreach (var (rev, c, units) in lines) e.FacilityLines.Add(Codes.Facility(rev, c, units));
        return e;
    }

    // ───────────────────────────── prior authorizations ─────────────────────────────

    /// <summary>
    /// Prior authorization (278) for hospital stays and outpatient surgery under Medicaid and commercial plans (traditional
    /// Medicare asks for none): an emergency admission is reviewed after it starts, a planned one before. A few never
    /// were, and their hospital claim is denied (CO-197).
    /// </summary>
    private void Authorize()
    {
        var n = 0;
        foreach (var e in rec.Encounters.Where(e => e.FacilityLines.Count > 0 && e.Kind is EncounterKind.Inpatient or EncounterKind.Outpatient && e.AdmitType != "4"))
        {
            if (e.Coverage is not { } c || c.Payer.Kind is PayerKind.Medicare or PayerKind.PartD) continue;
            if (e.Kind == EncounterKind.Outpatient && e.Lines.All(l => l.Service.Value is "45378" or "45380" or "45385" or "88305")) continue;
            if (r.Chance(0.04))
            {
                _noAuth.Add(e);
                continue;
            }
            var emergency = e.AdmitType == "1";
            var delivery = e.Drg == Codes.DrgDelivery.Code;
            rec.Authorizations.Add(new Authorization
            {
                Id = r.Uuid(), Number = $"A{rec.Number:D6}{++n:D3}", Encounter = e, Coverage = c,
                Requested = emergency || delivery ? e.Start.AddHours(r.Next(2, 20)) : e.Start.AddDays(-r.Next(7, 15)).Date.AddHours(r.Next(9, 16)),
                Category = e.IsInpatient ? "AR" : "HS", Service = e.Lines.FirstOrDefault()?.Hcpcs, Diagnosis = e.Diagnoses[0],
                Decision = "A1", Level = emergency ? "03" : delivery ? "U" : "E",
            });
        }
    }

    // ───────────────────────────── prescriptions filled ─────────────────────────────

    /// <summary>
    /// Each prescription filled at the patient's pharmacy while the record runs: a course once; a long-term drug every
    /// 30 or 90 days (some fills missed, some late), a new prescription each year. Billed to the drug plan (Part D for
    /// someone on Medicare), or paid in cash without one; a few are rejected first (refill too soon, prior
    /// authorization needed) and filled after.
    /// </summary>
    private void Fills()
    {
        var pharmacy = r.Pick(pv.Pharmacies);
        var claim = 0;
        var rxBase = 1_000_000 + rec.Number % 9000 * 100;
        var rxCount = 0;
        var end = _died is { } d && d < asOf ? d : asOf;
        foreach (var m in rec.Medications.OrderBy(m => m.Start))
        {
            if (!Codes.Products.TryGetValue(m.Drug.Value, out var product)) continue;
            var stop = m.Stopped is { } st && st < end ? st : end;
            var from = m.Start < start ? start : m.Start;
            if (from > stop) continue;
            var prescriber = m.Encounter?.Practitioner ?? rec.Pcp;
            if (m.Course && (m.Stopped!.Value - m.Start).TotalDays <= 35)
            {
                var days = Math.Max(1, (int)Math.Round((m.Stopped!.Value - m.Start).TotalDays));
                var qty = Math.Max(1, Math.Ceiling(product.PerMonth * days / 30));
                if (m.Start >= start) Dispense(m, product, DateOnly.FromDateTime(m.Start), qty, Math.Min(days, 30), 0, 0, $"{rxBase + ++rxCount}");
                continue;
            }
            var ninety = !m.Course && r.Chance(0.4);
            var day = DateOnly.FromDateTime(from);
            var last = DateOnly.FromDateTime(stop);
            var fill = 0;
            var rx = $"{rxBase + ++rxCount}";
            var perRx = ninety ? 4 : 12;
            var firstOfAll = true;
            while (day <= last)
            {
                var supply = ninety && fill > 0 ? 90 : 30;
                var qty = product.PerMonth * supply / 30;
                if (r.Chance(0.92) || firstOfAll)
                {
                    Dispense(m, product, day, qty, supply, fill % perRx, perRx - 1, rx, firstOfAll);
                    firstOfAll = false;
                }
                fill++;
                if (fill % perRx == 0) rx = $"{rxBase + ++rxCount}";
                day = day.AddDays(supply + r.Next(-2, 6));
            }
        }

        void Dispense(Medication m, DrugProduct product, DateOnly day, decimal qty, int supply, int fillNumber, int refills, string rx, bool first = false)
        {
            var cover = rec.RxCoverageOn(day);
            var kind = cover?.Payer.Kind;
            var ingredient = Math.Round(product.UnitCost * qty * (kind == PayerKind.Medicaid ? 0.95m : 1m), 2);
            var fee = kind switch { PayerKind.Medicaid => 10.50m, PayerKind.PartD => 2.00m, null => 0m, _ => 1.75m };
            var usual = Math.Round((ingredient + 1.75m) * 1.45m + 4, 2);
            var who = m.Encounter?.Practitioner ?? rec.Pcp;
            Fill Make(DateOnly when, string status, string? reject = null, string? auth = null)
            {
                var f = new Fill
                {
                    Id = r.Uuid(), Medication = m, When = when, RxNumber = rx, FillNumber = fillNumber, RefillsAuthorized = refills, Quantity = qty, DaysSupply = supply,
                    Ndc = product.Ndc, Pharmacy = pharmacy, Prescriber = who, Coverage = status == "cash" ? null : cover, Claim = $"{rec.Number:D6}R{++claim:D5}",
                    IngredientCost = ingredient, DispensingFee = status == "cash" ? 0 : fee, UsualCharge = usual, Status = status, RejectCode = reject, AuthNumber = auth,
                };
                rec.Fills.Add(f);
                return f;
            }
            if (cover == null)
            {
                var cash = Make(day, "cash");
                cash.PatientPay = usual;
                return;
            }
            string? auth = null;
            if (first && product.Brand && kind is PayerKind.Commercial or PayerKind.Medicaid && r.Chance(0.3))
            {
                Make(day, "rejected", "75");
                day = day.AddDays(r.Next(1, 4));
                auth = "PA" + r.Digits(8);
            }
            else if (!first && r.Chance(0.02))
            {
                Make(day.AddDays(-r.Next(5, 9)), "rejected", "79");
            }
            var paid = Make(day, "paid", null, auth);
            var gross = paid.GrossDue;
            var copay = kind switch
            {
                PayerKind.Medicaid => product.Brand ? 4m : 1m,
                PayerKind.PartD => product.Brand ? 45m : 5m,
                _ => cover!.HighDeductible ? 20m : product.Brand ? 35m : 10m,
            };
            paid.PatientPay = Math.Min(copay, gross);
            paid.PlanPaid = gross - paid.PatientPay;
        }
    }
}
