using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AVASyntheticPatients.Core;

namespace AVASyntheticPatients;

/// <summary>One test's results for a patient, oldest first, with its reference range.</summary>
public sealed record Series(string Code, string Name, string Unit, IReadOnlyList<SeriesPoint> Points, decimal? Low, decimal? High)
{
    public SeriesPoint Latest => Points[^1];

    /// <summary>A patient's numeric results as series: each lab test, and blood pressure's systolic and diastolic.</summary>
    public static List<Series> Of(PatientRecord p)
    {
        var list = p.Observations.Where(o => o.Value != null && o.Category is "laboratory" or "vital-signs" or "survey" && o.Code != Codes.Height.Code && o.Code != Codes.Temperature.Code
                && o.Code != Codes.RespiratoryRate.Code && o.Code != Codes.OxygenSaturation.Code)
            .GroupBy(o => o.Code.Value)
            .Where(g => g.Count() >= 2)
            .Select(g =>
            {
                var points = g.OrderBy(o => o.When).Select(o => new SeriesPoint(o.When, o.Value!.Value, o.Interpretation is "H" or "L", o)).ToList();
                var first = g.First();
                return new Series(first.Code.Value, first.Code.Display, first.Unit, points, first.Low, first.High);
            }).ToList();
        var bp = p.Observations.Where(o => o.Code == Codes.BloodPressure && o.Components.Count == 2).OrderBy(o => o.When).ToList();
        if (bp.Count >= 2)
            list.Insert(0, new Series(Codes.Systolic.Value, "Systolic blood pressure", "mmHg", bp.Select(o => new SeriesPoint(o.When, o.Components[0].Value, o.Components[0].Value >= 140, o)).ToList(), null, 139));
        var order = new[] { "4548-4", "8480-6", "13457-7", "2160-0", "98979-8", "39156-5", "29463-7", "44261-6" };
        return [.. list.OrderBy(x => Array.IndexOf(order, x.Code) is var i && i >= 0 ? i : 99).ThenBy(x => x.Name, StringComparer.Ordinal)];
    }
}

public sealed record SeriesPoint(DateTime When, decimal Value, bool Abnormal, Observation Item)
{
    public string Text => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// One test's results over time: the values as a line with a point each (out-of-range ones orange), the reference
/// range shaded behind, the test's name, unit and latest value above. Clicking a point raises <see cref="PointChosen"/>.
/// </summary>
public sealed class TrendChart : Control
{
    public Series? Series { get; set; }

    public event Action<SeriesPoint>? PointChosen;

    private readonly List<(Point At, SeriesPoint Point)> _drawn = [];
    private static readonly Typeface Face = new("Inter");
    private static readonly IPen Line = new Pen(Look.Accent, 2);
    private static readonly IPen Axis = new Pen(Look.Border, 1);

    public TrendChart()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerPressed += (_, e) =>
        {
            var p = e.GetPosition(this);
            var near = _drawn.OrderBy(d => Distance(d.At, p)).FirstOrDefault();
            if (near.Point != null && Distance(near.At, p) < 14) PointChosen?.Invoke(near.Point);
        };
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this);
            var near = _drawn.OrderBy(d => Distance(d.At, p)).FirstOrDefault();
            ToolTip.SetTip(this, near.Point != null && Distance(near.At, p) < 14 ? $"{near.Point.When:yyyy-MM-dd}  {near.Point.Text}{(near.Point.Abnormal ? "  (out of range)" : "")}" : null);
        };
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static FormattedText Text(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, weight), size, brush);

    public override void Render(DrawingContext g)
    {
        _drawn.Clear();
        var w = Bounds.Width;
        var h = Bounds.Height;
        g.FillRectangle(Look.Card, new Rect(0, 0, w, h), 6);
        if (Series is not { Points.Count: > 0 } s) return;
        var latest = s.Latest;
        g.DrawText(Text(s.Name.Length > 46 ? s.Name[..46] + "…" : s.Name, 12.5, Look.Text, FontWeight.Bold), new Point(10, 7));
        var latestText = Text($"{latest.Value.ToString(CultureInfo.InvariantCulture)} {s.Unit}", 13, latest.Abnormal ? Look.Warning : Look.Accent, FontWeight.Bold);
        g.DrawText(latestText, new Point(w - latestText.Width - 10, 6));
        var range = s.Low != null || s.High != null ? $"range {s.Low?.ToString(CultureInfo.InvariantCulture) ?? ""}–{s.High?.ToString(CultureInfo.InvariantCulture) ?? ""} {s.Unit}" : "no reference range";
        g.DrawText(Text($"{s.Code}  ·  {s.Points.Count} result{(s.Points.Count == 1 ? "" : "s")}  ·  {range}", 10.5, Look.Dim), new Point(10, 25));

        var plot = new Rect(44, 46, w - 58, h - 70);
        var values = s.Points.Select(p => (double)p.Value).ToList();
        if (s.Low is { } lo) values.Add((double)lo);
        if (s.High is { } hi) values.Add((double)hi);
        var min = values.Min();
        var max = values.Max();
        if (max - min < 1e-9) { min -= 1; max += 1; }
        var pad = (max - min) * 0.12;
        min -= pad;
        max += pad;
        var t0 = s.Points[0].When.Ticks;
        var t1 = s.Points[^1].When.Ticks;
        double X(DateTime t) => t1 == t0 ? plot.Center.X : plot.Left + (t.Ticks - t0) / (double)(t1 - t0) * plot.Width;
        double Y(double v) => plot.Bottom - (v - min) / (max - min) * plot.Height;

        if (s.Low != null || s.High != null)
        {
            var top = Y((double)(s.High ?? (decimal)max));
            var bottom = Y((double)(s.Low ?? (decimal)min));
            g.FillRectangle(Look.Band, new Rect(plot.Left, top, plot.Width, Math.Max(1, bottom - top)));
        }
        g.DrawLine(Axis, plot.BottomLeft, plot.BottomRight);
        g.DrawLine(Axis, plot.TopLeft, plot.BottomLeft);
        foreach (var v in new[] { min + pad, max - pad })
        {
            var label = Text(Round(v), 10, Look.Dim);
            g.DrawText(label, new Point(plot.Left - label.Width - 5, Y(v) - label.Height / 2));
        }
        var first = Text(s.Points[0].When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 10, Look.Dim);
        g.DrawText(first, new Point(plot.Left, plot.Bottom + 4));
        if (s.Points.Count > 1)
        {
            var last = Text(s.Points[^1].When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 10, Look.Dim);
            g.DrawText(last, new Point(plot.Right - last.Width, plot.Bottom + 4));
        }
        Point? before = null;
        foreach (var p in s.Points)
        {
            var at = new Point(X(p.When), Y((double)p.Value));
            if (before is { } b) g.DrawLine(Line, b, at);
            before = at;
        }
        foreach (var p in s.Points)
        {
            var at = new Point(X(p.When), Y((double)p.Value));
            g.DrawEllipse(p.Abnormal ? Look.Warning : Look.Accent, new Pen(Look.Card, 1.5), at, 4.5, 4.5);
            _drawn.Add((at, p));
        }
    }

    private static string Round(double v) => Math.Abs(v) >= 100 ? v.ToString("0", CultureInfo.InvariantCulture) : Math.Abs(v) >= 10 ? v.ToString("0.#", CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Horizontal bars: a label, a bar to scale and its value; an optional marker on each (a reference rate).</summary>
public sealed class BarChart : Control
{
    public string Title { get; set; } = "";

    public IReadOnlyList<(string Label, double Value, string Text, double? Marker)> Bars { get; set; } = [];

    private static readonly Typeface Face = new("Inter");

    private static FormattedText Text(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, weight), size, brush);

    public override void Render(DrawingContext g)
    {
        var w = Bounds.Width;
        g.FillRectangle(Look.Card, new Rect(Bounds.Size), 6);
        g.DrawText(Text(Title, 12.5, Look.Text, FontWeight.Bold), new Point(10, 7));
        if (Bars.Count == 0) return;
        var max = Math.Max(1e-9, Bars.Max(b => Math.Max(b.Value, b.Marker ?? 0)));
        var labelWidth = Math.Min(180, Bars.Max(b => Text(b.Label, 11, Look.Text).Width) + 14);
        var barLeft = 10 + labelWidth;
        var barSpace = Math.Max(20, w - barLeft - 90);
        var y = 30.0;
        foreach (var (label, value, text, marker) in Bars)
        {
            var name = Text(label, 11, Look.Text);
            name.MaxTextWidth = labelWidth - 10;
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            g.DrawText(name, new Point(10, y));
            var bw = Math.Max(1, value / max * barSpace);
            g.FillRectangle(Look.Accent, new Rect(barLeft, y + 2, bw, 12), 2);
            if (marker is { } m)
            {
                var x = barLeft + m / max * barSpace;
                g.DrawLine(new Pen(Look.Warning, 2), new Point(x, y - 1), new Point(x, y + 17));
            }
            g.DrawText(Text(text, 10.5, Look.Dim), new Point(barLeft + bw + 6, y));
            y += 19;
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(availableSize.Width is double.PositiveInfinity ? 380 : Math.Min(availableSize.Width, 380), 40 + Bars.Count * 19);
}
