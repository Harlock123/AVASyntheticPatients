using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AVASyntheticPatients;

/// <summary>Help › About: what the application is for in a few lines, under a picture of it, with one OK button.</summary>
public sealed class AboutDialog : Window
{
    /// <summary>The user guide on the newest full release, so the link never goes stale.</summary>
    public const string GuideUrl = "https://github.com/Harlock123/AVASyntheticPatients/releases/latest/download/AVASyntheticPatients-User-Guide.pdf";

    public Button Ok { get; }

    /// <summary>Opens the user guide (PDF) in the browser.</summary>
    public HyperlinkButton Guide { get; }

    public AboutDialog()
    {
        Title = "About AVA Synthetic Patients";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var version = typeof(AboutDialog).Assembly.GetName().Version?.ToString(3) ?? "";
        Ok = new Button { Content = "OK", MinWidth = 96, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center };
        Ok.Click += (_, _) => Close();
        Guide = new HyperlinkButton
        {
            Content = "User guide (PDF)", NavigateUri = new Uri(GuideUrl), Foreground = Look.Link, Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(Guide, "Every feature, with screenshots: opens in your browser");

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 20),
            Spacing = 10,
            Children =
            {
                new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = new AboutArt(), HorizontalAlignment = HorizontalAlignment.Center },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 6, 0, 0),
                    Children =
                    {
                        new TextBlock { Text = "AVA Synthetic Patients", FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = Look.Text },
                        new TextBlock { Text = version, FontSize = 14, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) },
                    },
                },
                new TextBlock { Text = "Patients who look real, and never were.", FontSize = 15, Foreground = Look.Accent },
                new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Look.Text, LineHeight = 19,
                    Text = "Whole families lived month by month (visits, illnesses, prescriptions, hospital stays, claims), "
                         + "then written out as FHIR, HL7 v2, X12, NCPDP, C-CDA and CSV, with every file checked. "
                         + "Feed them to the software you're building and test it without touching a real record. "
                         + "The same seed always makes the same people.",
                },
                new TextBlock { Text = "Every name, number and record is invented.  ·  MIT licence  ·  Lonnie Watson", FontSize = 11, Foreground = Look.Dim, Margin = new Thickness(0, 4, 0, 4) },
                new DockPanel { Children = { Guide, Ok } },
            },
        };
    }
}

/// <summary>
/// The picture: a seed becomes a household lived along a timeline, which becomes files in every format, which go
/// into the system under test and come out checked. Drawn, so it is sharp at any scale and in the window's colours.
/// </summary>
public sealed class AboutArt : Control
{
    private static readonly Typeface Face = new("Inter");
    private static readonly Typeface Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface MonoFace = new(Look.Mono);

    private static readonly IBrush Teal = Look.Accent, Gold = Look.Value, Blue = Look.Link, Violet = Look.Server, Green = Look.Good, Orange = Look.Warning;

    public AboutArt()
    {
        Width = 592;
        Height = 236;
    }

    public override void Render(DrawingContext g)
    {
        // The backdrop: a dark sheet with a faint dotted grid, like graph paper.
        g.DrawRectangle(Look.Sheet, null, new Rect(Bounds.Size));
        using (g.PushOpacity(0.55))
            for (var x = 8.0; x < Width; x += 16)
                for (var y = 8.0; y < Height; y += 16)
                    g.DrawEllipse(Look.Border, null, new Point(x, y), 1, 1);

        Household(g);
        Arrow(g, new Point(162, 118), new Point(200, 118));
        Files(g);
        Arrow(g, new Point(386, 118), new Point(422, 118));
        System(g);

        Caption(g, "families, lived", 90);
        Caption(g, "every format, checked", 293);
        Caption(g, "your software, tested", 506);
    }

    /// <summary>A seed, a house with a family in it, and the timeline of their visits below.</summary>
    private void Household(DrawingContext g)
    {
        Text(g, "seed 42", MonoFace, 10.5, Look.Dim, new Point(22, 16));
        var line = new Pen(Look.Heading, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        g.DrawGeometry(Look.Bar, line, Path("M 28,92 L 90,40 L 152,92 Z"));
        g.DrawRectangle(Look.Bar, line, new Rect(38, 92, 104, 82), 3, 3);
        g.DrawRectangle(Look.Highlight, null, new Rect(83, 60, 14, 14), 2, 2);

        Person(g, 64, 116, 1.0, Teal);
        Person(g, 116, 116, 1.0, Gold);
        Person(g, 90, 132, 0.72, Blue);

        // Their life: a line of months with visits on it, one of them a hospital stay.
        var rule = new Pen(Look.Border, 2, lineCap: PenLineCap.Round);
        g.DrawLine(rule, new Point(30, 194), new Point(150, 194));
        (double X, IBrush B, double R)[] visits = [(38, Teal, 3), (55, Gold, 3), (70, Teal, 3), (88, Orange, 5), (106, Blue, 3), (122, Teal, 3), (142, Gold, 3)];
        foreach (var (x, b, r) in visits) g.DrawEllipse(b, null, new Point(x, 194), r, r);
    }

    private static void Person(DrawingContext g, double x, double top, double s, IBrush colour)
    {
        g.DrawEllipse(colour, null, new Point(x, top + 9 * s), 8 * s, 8 * s);
        var body = Path(FormattableString.Invariant($"M {x - 14 * s},{top + 44 * s} C {x - 14 * s},{top + 22 * s} {x + 14 * s},{top + 22 * s} {x + 14 * s},{top + 44 * s} Z"));
        g.DrawGeometry(colour, null, body);
    }

    /// <summary>Six documents, one per format, each with its coloured band, a label and a few lines of content.</summary>
    private void Files(DrawingContext g)
    {
        (string Name, IBrush Colour)[] formats = [("FHIR", Orange), ("HL7 v2", Teal), ("X12", Gold), ("NCPDP", Violet), ("C-CDA", Blue), ("CSV", Green)];
        for (var i = 0; i < formats.Length; i++)
        {
            var (name, colour) = formats[i];
            var x = 208 + i % 2 * 90;
            var y = 30 + i / 2 * 60;
            var card = new Rect(x, y, 80, 50);
            g.DrawRectangle(Look.Card, new Pen(Look.Border, 1), card, 5, 5);
            using (g.PushClip(new RoundedRect(card, 5)))
                g.DrawRectangle(colour, null, new Rect(x, y, 5, 50));
            Text(g, name, Bold, 11, Look.Text, new Point(x + 12, y + 7));
            var faint = new Pen(Look.Border, 2, lineCap: PenLineCap.Round);
            g.DrawLine(faint, new Point(x + 12, y + 30), new Point(x + 68, y + 30));
            g.DrawLine(faint, new Point(x + 12, y + 39), new Point(x + 52 - i * 3, y + 39));
            // Each one checked as it is written.
            g.DrawEllipse(Green, null, new Point(x + 70, y + 12), 5.5, 5.5);
            g.DrawGeometry(null, new Pen(Look.Sheet, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round),
                Path(FormattableString.Invariant($"M {x + 67.5},{y + 12} L {x + 69.5},{y + 14} L {x + 72.8},{y + 10}")));
        }
    }

    /// <summary>The system under test: a screen, its test runs passing one after another.</summary>
    private void System(DrawingContext g)
    {
        var frame = new Pen(Look.Heading, 1.6, lineJoin: PenLineJoin.Round);
        var screen = new Rect(430, 44, 152, 112);
        g.DrawRectangle(Look.Card, frame, screen, 7, 7);
        g.DrawRectangle(Look.Bar, null, new Rect(431, 45, 150, 16), 6, 6);
        foreach (var (dx, b) in new[] { (0, Look.Error), (9, Orange), (18, Green) })
            g.DrawEllipse(b, null, new Point(442 + dx, 53), 2.6, 2.6);
        Text(g, "EHR · claims · pharmacy", Face, 8.5, Look.Dim, new Point(470, 47.5));
        g.DrawGeometry(null, frame, Path("M 494,156 L 490,176 L 522,176 L 518,156"));
        g.DrawLine(new Pen(Look.Heading, 2, lineCap: PenLineCap.Round), new Point(478, 177), new Point(534, 177));

        var tick = new Pen(Green, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var bar = new Pen(Look.Border, 4, lineCap: PenLineCap.Round);
        string[] tests = ["admit", "adjudicate", "fill", "send"];
        for (var i = 0; i < tests.Length; i++)
        {
            var y = 76 + i * 20;
            g.DrawGeometry(null, tick, Path(FormattableString.Invariant($"M 444,{y} L 448,{y + 4} L 455,{y - 4}")));
            Text(g, tests[i], MonoFace, 9.5, Look.Text, new Point(462, y - 7));
            g.DrawLine(bar, new Point(554, y), new Point(572 - i * 4, y));
        }
    }

    private static void Arrow(DrawingContext g, Point from, Point to)
    {
        var pen = new Pen(Look.Accent, 2, dashStyle: new DashStyle([2, 2.5], 0), lineCap: PenLineCap.Round);
        g.DrawLine(pen, from, new Point(to.X - 6, to.Y));
        g.DrawGeometry(Look.Accent, null, Path(FormattableString.Invariant($"M {to.X - 8},{to.Y - 6} L {to.X},{to.Y} L {to.X - 8},{to.Y + 6} Z")));
    }

    private void Caption(DrawingContext g, string text, double centre)
    {
        var t = Format(text, Face, 11.5, Look.Heading);
        g.DrawText(t, new Point(centre - t.Width / 2, Height - 26));
    }

    private static void Text(DrawingContext g, string text, Typeface face, double size, IBrush brush, Point at) =>
        g.DrawText(Format(text, face, size, brush), at);

    private static FormattedText Format(string text, Typeface face, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush);

    private static Geometry Path(string data) => StreamGeometry.Parse(data);
}
