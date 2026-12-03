using System.Globalization;

namespace AVASyntheticPatients.Core;

/// <summary>
/// <c>AVASyntheticPatients --generate FOLDER [settings] [--formats …] [--check]</c>: makes a population, writes its
/// files into a new folder and exits, for scripts and build pipelines. With --check it checks the files first and
/// exits 1 if anything isn't sound.
/// </summary>
public static class GenerateCommand
{
    public static bool Wanted(IReadOnlyList<string> args) => args.Contains("--generate", StringComparer.OrdinalIgnoreCase);

    /// <summary>The settings the window and --generate take from a command line (--seed, --patients, …); the rest are defaults.</summary>
    public static Settings Parse(IReadOnlyList<string> args, out List<string> formats, out bool check, out string? folder)
    {
        var s = new Settings();
        formats = [.. Output.Formats.Keys];
        check = false;
        folder = null;
        for (var i = 0; i < args.Count; i++)
        {
            string Next() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            int Int() => int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new ArgumentException($"{args[i - 1]} needs a whole number.");
            double Real() => double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new ArgumentException($"{args[i - 1]} needs a number.");
            switch (args[i].ToLowerInvariant())
            {
                case "--generate": folder = Next(); break;
                case "--seed": s = s with { Seed = Int() }; break;
                case "--patients": s = s with { Patients = Int() }; break;
                case "--min-age": s = s with { MinAge = Int() }; break;
                case "--max-age": s = s with { MaxAge = Int() }; break;
                case "--years": s = s with { Years = Int() }; break;
                case "--state": s = s with { State = Next().ToUpperInvariant() }; break;
                case "--as-of": s = s with { AsOf = DateOnly.TryParseExact(Next(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ArgumentException("--as-of needs a date, YYYY-MM-DD.") }; break;
                case "--medicaid-share": s = s with { MedicaidShare = Real() }; break;
                case "--uninsured-share": s = s with { UninsuredShare = Real() }; break;
                case "--denial-rate": s = s with { DenialRate = Real() }; break;
                case "--illness": s = s with { Illness = Real() }; break;
                case "--formats": formats = [.. Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]; break;
                case "--check": check = true; break;
            }
        }
        if (s.Problem() is { } problem) throw new ArgumentException(problem);
        return s;
    }

    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        Settings s;
        List<string> formats;
        bool check;
        string? folder;
        try
        {
            s = Parse(args, out formats, out check, out folder);
            if (folder == null) throw new ArgumentException("--generate needs the folder to write.");
            foreach (var f in formats.Where(f => !Output.Formats.ContainsKey(f))) throw new ArgumentException($"\"{f}\" isn't a format: {string.Join(", ", Output.Formats.Keys)}.");
        }
        catch (ArgumentException e)
        {
            errors.WriteLine(e.Message);
            return 2;
        }
        var population = Generator.Generate(s);
        output.WriteLine($"Made {s.Patients:N0} patients (seed {s.Seed}, as of {s.AsOf:yyyy-MM-dd}).");
        if (check)
        {
            var findings = Output.Files(population, formats.Where(f => f != "csv")).SelectMany(Output.Check).ToList();
            foreach (var f in findings.Take(50)) errors.WriteLine($"{f.File} {f.Where}: {f.Text}");
            if (findings.Count > 0)
            {
                errors.WriteLine($"{findings.Count} findings: nothing was written.");
                return 1;
            }
            output.WriteLine("Checked: every file is sound.");
        }
        try
        {
            var written = Output.Write(population, Path.GetFullPath(folder), formats);
            output.WriteLine($"Wrote {written.Count} files to {Path.GetFullPath(folder)}.");
            return 0;
        }
        catch (IOException e)
        {
            errors.WriteLine(e.Message);
            return 1;
        }
    }
}
