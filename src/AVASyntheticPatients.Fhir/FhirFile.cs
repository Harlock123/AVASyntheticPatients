using AVASyntheticPatients.Fhir;

namespace AVASyntheticPatients.Fhir;

/// <summary>A FHIR file or text (JSON, XML or bulk-data NDJSON), as the validator reads it.</summary>
public sealed class FhirFile
{
    private FhirFile(string path, string text, FhirDocument document)
    {
        Path = path;
        Text = text;
        Document = document;
    }

    /// <summary>The file's path, or a name for text that has none.</summary>
    public string Path { get; }

    public string Name => System.IO.Path.GetFileName(Path);

    public string Text { get; }

    public FhirDocument Document { get; }

    public IReadOnlyList<FhirResource> Resources => Document.Resources;

    public FhirFormat Format => Document.Format;

    public static FhirFile Load(string path) => Parse(File.ReadAllText(path), path);

    public static FhirFile Parse(string text, string path)
    {
        if (!FhirDocument.Looks(text)) throw new FormatException($"{System.IO.Path.GetFileName(path)} isn't FHIR: JSON with a resourceType, NDJSON (one resource a line) or FHIR XML.");
        return new FhirFile(path, text, FhirDocument.Parse(text));
    }

    /// <summary>Resource <paramref name="number"/> (from 1).</summary>
    public FhirResource Resource(int number)
    {
        if (number < 1 || number > Resources.Count) throw new ArgumentException($"{Name} has {Resources.Count} resource{(Resources.Count == 1 ? "" : "s")}; {number} isn't one of them (they count from 1).");
        return Resources[number - 1];
    }

    /// <summary>What it holds, in a line: "a FHIR searchset Bundle of 6 resources", "a Patient", "40 resources (NDJSON)".</summary>
    public string Summary
    {
        get
        {
            var d = Document;
            var of = $"{d.Resources.Count} resource{(d.Resources.Count == 1 ? "" : "s")}";
            if (d.Format == FhirFormat.Ndjson) return $"{of} (NDJSON)";
            if (d.IsBundle) return $"a {d.BundleType} Bundle of {of}{(d.Total is { } t && t != d.Resources.Count ? $" ({t} in all)" : "")}";
            return $"a {d.Resources[0].Type}{(d.FromXml ? " (XML)" : "")}";
        }
    }
}
