using AVASyntheticPatients.Core;
using AVASyntheticPatients.Core.Writers;

namespace AVASyntheticPatients.Tests;

/// <summary>Households, births, deaths, the new conditions and their care, social needs, prescriptions and notes.</summary>
public sealed class LifeTests
{
    /// <summary>A big, sick population, so the rarer things (cancers, strokes, broken hips) are in it.</summary>
    private static readonly Lazy<Population> Many = new(() => Generator.Generate(Pop.Settings(1500, seed: 4) with { Illness = 2 }));

    /// <summary>Older and sicker still, for the cancers (a colon cancer is a few in a thousand people over ten years).</summary>
    private static readonly Lazy<Population> Older = new(() => Generator.Generate(Pop.Settings(1200, seed: 4) with { Illness = 5, MinAge = 50 }));

    [Fact]
    public void Households_share_a_home_and_a_plan_and_a_mother_delivers_her_baby_on_its_birthday()
    {
        var pop = Many.Value;
        var byHousehold = pop.Patients.GroupBy(p => p.Person.Household).Where(g => g.Count() > 1).ToList();
        Assert.NotEmpty(byHousehold);
        foreach (var g in byHousehold)
        {
            Assert.Single(g.Select(p => p.Person.Address).Distinct());
            Assert.Single(g.Select(p => p.Person.Phone).Distinct());
        }
        // A dependent on an employer plan points at the subscriber, whose member ID is the family's.
        var dependents = pop.Patients.SelectMany(p => p.Coverages.Where(c => c.Subscriber != null).Select(c => (p, c))).ToList();
        Assert.NotEmpty(dependents);
        Assert.All(dependents, d =>
        {
            Assert.NotEqual(d.c.MemberId, d.c.SubscriberId);
            Assert.Equal(d.c.MemberId[..^2], d.c.SubscriberId[..^2]);
            Assert.Contains(d.c.Relationship, new[] { "spouse", "child" });
        });
        // Each baby born in the record: a newborn stay (DRG 795) the day the mother (if she's a patient) delivered.
        var babies = pop.Patients.Where(p => p.Encounters.Any(e => e.Drg == Codes.DrgNewborn.Code)).ToList();
        Assert.NotEmpty(babies);
        var matched = 0;
        foreach (var baby in babies)
        {
            var stay = baby.Encounters.First(e => e.Drg == Codes.DrgNewborn.Code);
            Assert.Equal(baby.Person.BirthDate, DateOnly.FromDateTime(stay.Start));
            Assert.Contains(Codes.Newborn, stay.Diagnoses);
            if (baby.Person.Household.Mother is { Number: { } n } && n <= pop.Patients.Count)
            {
                var mother = pop.Patient(n);
                Assert.Contains(mother.Encounters, e => e.Drg == Codes.DrgDelivery.Code && DateOnly.FromDateTime(e.Start) == baby.Person.BirthDate);
                matched++;
            }
        }
        Assert.True(matched > 0, "Some mother and baby should both be patients.");
        // Every delivery is a household child's birth.
        foreach (var mother in pop.Patients.Where(p => p.Encounters.Any(e => e.Drg == Codes.DrgDelivery.Code)))
            Assert.All(mother.Encounters.Where(e => e.Drg == Codes.DrgDelivery.Code),
                e => Assert.Contains(mother.Person.Household.Members, m => m.IsChild && m.BirthDate == DateOnly.FromDateTime(e.Start)));
    }

    [Fact]
    public void Nothing_happens_after_someone_dies()
    {
        var pop = Many.Value;
        var dead = pop.Patients.Where(p => p.Person.Deceased != null).ToList();
        Assert.NotEmpty(dead);
        Assert.InRange(dead.Count / (double)pop.Patients.Count, 0.01, 0.2);
        foreach (var p in dead)
        {
            var died = p.Person.Deceased!.Value;
            Assert.All(p.Encounters, e => Assert.True(e.Start < died, $"{p.Person.Name}: a visit after death"));
            Assert.All(p.Medications, m => Assert.True(m.Stopped != null && m.Stopped <= died));
            Assert.All(p.Coverages, c => Assert.True(c.End != null && c.End <= DateOnly.FromDateTime(died)));
            Assert.All(p.Fills, f => Assert.True(f.When <= DateOnly.FromDateTime(died)));
        }
        // Someone who died in hospital: the stay ends with the death (discharge status 20), and the discharge says so.
        var inHospital = dead.First(p => p.Encounters.Any(e => e.DischargeStatus == "20"));
        Assert.Equal(inHospital.Person.Deceased, inHospital.Encounters.First(e => e.DischargeStatus == "20").End);
        Assert.Contains("\"deceasedDateTime\"", FhirWriter.Json(new FhirWriter(pop).Bundle(inHospital)));
        var discharge = new Hl7Writer(pop).Adt([inHospital]).First(m => m.Type == "ADT^A03" && m.When == inHospital.Person.Deceased);
        Assert.Contains(discharge.Text.Split('\r'), s => s.StartsWith("PID", StringComparison.Ordinal) && s.EndsWith("|Y", StringComparison.Ordinal));
        Assert.Contains(discharge.Text.Split('\r'), s => s.StartsWith("PV1", StringComparison.Ordinal) && s.Split('|')[36] == "20");
    }

    [Fact]
    public void New_conditions_come_with_their_care()
    {
        var pop = Older.Value;
        PatientRecord With(ConditionKind k) => pop.Patients.First(p => p.Conditions.Any(c => c.Snomed == k.Snomed && c.Encounter != null));
        bool Billed(PatientRecord p, string cpt) => p.Encounters.Any(e => e.Lines.Any(l => l.Service.Value == cpt));
        // A breast cancer found by a mammogram, a biopsy, then a lumpectomy.
        var breast = With(Codes.BreastCancer);
        Assert.True(Billed(breast, "77067") && Billed(breast, "19083") && Billed(breast, "19301"));
        // A colon cancer found at colonoscopy, then a colectomy (DRG 331).
        var colon = With(Codes.ColonCancer);
        Assert.True(Billed(colon, "45380"));
        Assert.Contains(colon.Encounters, e => e.Drg == Codes.DrgBowel.Code && e.Pcs.Contains(Codes.PcsColon));
        // A prostate cancer after a high PSA and a biopsy.
        var prostate = With(Codes.ProstateCancer);
        Assert.Contains(prostate.Observations, o => o.Code == Codes.Psa.Code && o.Value > 4);
        Assert.True(Billed(prostate, "55700"));
        // A stroke: a CT in the emergency room, a stay (DRG 066).
        var stroke = With(Codes.Stroke);
        Assert.True(Billed(stroke, "70450"));
        Assert.Contains(stroke.Encounters, e => e.Drg == Codes.DrgStroke.Code);
        // A broken hip after a fall: an X-ray, then a hip replacement (DRG 522).
        var hip = With(Codes.HipFracture);
        Assert.Contains(hip.Encounters, e => e.Diagnoses.Contains(Codes.Fall));
        Assert.Contains(hip.Encounters, e => e.Drg == Codes.DrgHip.Code && e.Lines.Any(l => l.Service.Value == "27236"));
        // Opioid dependence treated with buprenorphine, with drug screens.
        var oud = With(Codes.OpioidUse);
        Assert.Contains(oud.Medications, m => m.Drug == Codes.Buprenorphine);
        Assert.True(Billed(oud, "80305"));
        // Anxiety with GAD-7 scores; Alzheimer's with MoCA and donepezil; alcohol use found by AUDIT-C.
        Assert.Contains(With(Codes.Anxiety).Observations, o => o.Code == Codes.Gad7.Code);
        var memory = With(Codes.Alzheimers);
        Assert.Contains(memory.Observations, o => o.Code == Codes.Moca.Code);
        Assert.Contains(memory.Medications, m => m.Drug == Codes.Donepezil);
        Assert.Contains(With(Codes.AlcoholUse).Observations, o => o.Code == Codes.AuditC.Code && o.Value >= 3);
        // Counselling sessions are billed 90834.
        Assert.Contains(pop.Patients.SelectMany(p => p.Encounters), e => e.Kind == EncounterKind.Behavioral && e.Lines.Any(l => l.Service.Value == "90834"));
    }

    [Fact]
    public void Social_needs_are_screened_for_and_found()
    {
        var pop = Many.Value;
        var hungry = pop.Patients.Where(p => p.Person.Household.FoodInsecure && p.Observations.Any(o => o.Code == Codes.FoodRisk)).ToList();
        Assert.NotEmpty(hungry);
        Assert.All(hungry, p =>
        {
            Assert.Contains(p.Observations, o => o.Code == Codes.FoodRisk && o.Answer == Codes.AtRisk);
            Assert.Contains(p.Conditions, c => c.Snomed == Codes.FoodInsecurity.Snomed && c.Category == "health-concern");
        });
        var fed = pop.Patients.Where(p => !p.Person.Household.FoodInsecure).SelectMany(p => p.Observations).Where(o => o.Code == Codes.FoodRisk).ToList();
        Assert.All(fed, o => Assert.Equal(Codes.NoRisk, o.Answer));
        Assert.Contains(pop.Patients.SelectMany(p => p.Encounters).SelectMany(e => e.Lines), l => l.Service.Value == "G0136" && l.Service.System == Code.Hcpcs);
    }

    [Fact]
    public void Prescriptions_are_filled_and_their_claims_add_up()
    {
        var pop = Many.Value;
        var fills = pop.Patients.SelectMany(p => p.Fills).ToList();
        Assert.Contains(fills, f => f.Status == "paid");
        Assert.Contains(fills, f => f.Status == "cash");
        Assert.Contains(fills, f => f.Status == "rejected" && f.RejectCode == "79");
        Assert.All(fills.Where(f => f.Status == "paid"), f => Assert.Equal(f.GrossDue, f.PlanPaid + f.PatientPay));
        Assert.All(fills, f => Assert.Matches("^[0-9]{11}$", f.Ndc));
        // Someone on Medicare fills theirs through Part D, never Medicare itself.
        Assert.DoesNotContain(fills, f => f.Coverage?.Payer.Kind == PayerKind.Medicare);
        Assert.Contains(fills, f => f.Coverage?.Payer.Kind == PayerKind.PartD);
        // A long-term drug is filled again and again.
        Assert.Contains(pop.Patients, p => p.Fills.Count(f => f.Medication.Drug == Codes.Metformin) >= 6);
    }

    [Fact]
    public void Every_visit_has_a_note_and_a_rewritten_note_goes_out_everywhere()
    {
        var pop = Generator.Generate(Pop.Settings(30, seed: 6));
        var p = pop.Patients.First(x => x.Encounters.Any(e => e.IsInpatient));
        var notes = Notes.For(p, pop.AsOf).ToList();
        Assert.Equal(p.Encounters.Count(e => e.Kind != EncounterKind.Immunization), notes.Count);
        Assert.All(notes.Where(n => n.Encounter.IsInpatient), n => Assert.Equal(Codes.DischargeSummary, n.Type));
        Assert.Equal(notes.Select(n => n.Id), Notes.For(p, pop.AsOf).Select(n => n.Id));
        var visit = notes.First(n => !n.IsDischargeSummary);
        Assert.Contains("ASSESSMENT", visit.Text);
        p.NoteTexts[visit.Encounter.VisitNumber] = "A note in an agent's own words.";
        Assert.Contains("A note in an agent's own words.", Hl7Writer.File(new Hl7Writer(pop).Mdm([p])));
        Assert.Contains(Convert.ToBase64String("A note in an agent's own words."u8.ToArray()), FhirWriter.Json(new FhirWriter(pop).Bundle(p)));
        Assert.True(Notes.Of(p, visit.Encounter.VisitNumber, pop.AsOf)!.Rewritten);
    }
}
