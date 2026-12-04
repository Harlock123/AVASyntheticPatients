using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace AVASyntheticPatients;

/// <summary>
/// The Output tab's text: a read-only AvaloniaEdit view, which lays out and colours only the lines on screen, so a
/// patient's 3 MB FHIR Bundle shows at once (a text block with a run per token took seconds). Selectable, copyable,
/// with line numbers.
/// </summary>
public sealed class CodeView : TextEditor
{
    private readonly Colorizer _colorizer = new();

    // Take TextEditor's look from its theme.
    protected override Type StyleKeyOverride => typeof(TextEditor);

    public CodeView()
    {
        IsReadOnly = true;
        WordWrap = false;
        ShowLineNumbers = true;
        FontFamily = Look.Mono;
        FontSize = Look.FontSize;
        Foreground = Look.Text;
        Background = Look.Sheet;
        LineNumbersForeground = Look.Dim;
        Padding = new Thickness(6, 6);
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.AllowScrollBelowDocument = false;
        TextArea.SelectionBrush = Look.Highlight;
        TextArea.TextView.LineTransformers.Add(_colorizer);
    }

    /// <summary>Shows <paramref name="text"/> coloured as <paramref name="format"/> (an Output view name), from the top.</summary>
    public void Display(string text, string format)
    {
        _colorizer.Kind = format switch
        {
            "fhir" or "fhir-transaction" or "ndjson" => Kind.Json,
            _ when format.StartsWith("hl7", StringComparison.Ordinal) => Kind.Hl7,
            _ when format.StartsWith("x12", StringComparison.Ordinal) => Kind.X12,
            "csv" => Kind.Csv,
            _ => Kind.None,
        };
        Document = new TextDocument(text);
        ScrollToHome();
    }

    private enum Kind { None, Json, Hl7, X12, Csv }

    /// <summary>Colours one line at a time, as AvaloniaEdit draws it: JSON as the raw view does; HL7, X12 and CSV with segment IDs (or headings) in the accent colour and separators dimmed.</summary>
    private sealed class Colorizer : DocumentColorizingTransformer
    {
        public Kind Kind { get; set; }

        protected override void ColorizeLine(DocumentLine line)
        {
            if (Kind == Kind.None || line.Length == 0) return;
            var text = CurrentContext.Document.GetText(line);
            var at = line.Offset;
            if (Kind == Kind.Json)
            {
                foreach (System.Text.RegularExpressions.Match m in RawText.Tokens.Matches(text))
                {
                    var t = m.Value;
                    var colour = t[0] == '"' && RawText.NextIsColon(text, m.Index + t.Length) ? Look.Accent
                        : t[0] == '"' ? Look.Value
                        : t.Length == 1 && "{}[],:".Contains(t[0]) ? Look.Separator
                        : Look.Link;
                    Paint(at + m.Index, at + m.Index + t.Length, colour);
                }
                return;
            }
            if (Kind == Kind.Csv && text.StartsWith('#'))
            {
                Paint(at, at + text.Length, Look.Accent, bold: true);
                return;
            }
            var separators = Kind switch { Kind.Hl7 => "|^~&", Kind.X12 => "*:~", _ => "," };
            var i = 0;
            if (Kind is Kind.Hl7 or Kind.X12)
            {
                var end = text.IndexOf(Kind == Kind.Hl7 ? '|' : '*');
                if (end > 0)
                {
                    Paint(at, at + end, Look.Accent, bold: true);
                    i = end;
                }
            }
            for (; i < text.Length; i++)
                if (separators.Contains(text[i])) Paint(at + i, at + i + 1, Look.Separator);
        }

        private void Paint(int from, int to, IBrush colour, bool bold = false) =>
            ChangeLinePart(from, to, e =>
            {
                e.TextRunProperties.SetForegroundBrush(colour);
                if (bold) e.TextRunProperties.SetTypeface(new Typeface(e.TextRunProperties.Typeface.FontFamily, FontStyle.Normal, FontWeight.Bold));
            });
    }
}
