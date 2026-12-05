using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;

namespace AVASyntheticPatients.Tests;

/// <summary>View › Theme: the palettes are readable, System follows the computer (dark when it doesn't say), and the window recolours.</summary>
public sealed class ThemeTests
{
    [Fact]
    public void Every_palette_is_readable()
    {
        Assert.Equal(Palette.All.Count, Palette.All.Select(p => p.Name).Distinct().Count());
        Assert.True(Palette.All.Count(p => p.IsDark) >= 8 && Palette.All.Count(p => !p.IsDark) >= 6);
        var unreadable = new List<string>();
        foreach (var p in Palette.All)
        {
            void Readable(string what, Color fore, Color back, double at)
            {
                var c = Palette.Contrast(fore, back);
                if (c < at) unreadable.Add($"{p.Name}: {what} contrast is {c:0.00}, under {at}.");
            }
            foreach (var (name, back) in new[] { ("window", p.Window), ("bar", p.Bar), ("card", p.Card), ("sheet", p.Sheet) })
            {
                Readable($"text on {name}", p.Text, back, 7);
                Readable($"dim text on {name}", p.Dim, back, 3.5);
                Readable($"headings on {name}", p.Heading, back, 4.5);
                foreach (var (colour, c) in new[] { ("accent", p.Accent), ("value", p.Value), ("link", p.Link), ("server", p.Server), ("good", p.Good), ("warning", p.Warning), ("error", p.Error) })
                    Readable($"{colour} on {name}", c, back, 3);
            }
            Readable("found text on its highlight", p.HighlightText, p.Highlight, 4.5);
            Readable("text on a chosen row", p.Text, p.Band, 4.5);
            Assert.Equal(p.IsDark, Palette.Contrast(p.Window, Colors.Black) < Palette.Contrast(p.Window, Colors.White));
        }
        Assert.True(unreadable.Count == 0, string.Join("\n", unreadable));
    }

    [Fact]
    public void System_follows_the_computer_and_is_dark_when_it_does_not_say() => HeadlessApp.Run(() =>
    {
        try
        {
            AppTheme.SystemPrefersDark = () => false;
            AppTheme.Apply(AppTheme.FollowSystem);
            Assert.Equal(Palette.Light, AppTheme.Current);
            Assert.Equal(ThemeVariant.Light, Application.Current!.RequestedThemeVariant);
            AppTheme.SystemPrefersDark = () => true;
            AppTheme.Apply(AppTheme.FollowSystem);
            Assert.Equal(Palette.Dark, AppTheme.Current);
            AppTheme.SystemPrefersDark = () => null;
            AppTheme.Apply(AppTheme.FollowSystem);
            Assert.Equal(Palette.Dark, AppTheme.Current);
            Assert.Equal(ThemeVariant.Dark, Application.Current.RequestedThemeVariant);
            AppTheme.Apply("not a theme");
            Assert.Equal(AppTheme.FollowSystem, AppTheme.Chosen);
        }
        finally
        {
            AppTheme.SystemPrefersDark = () => null;
            AppTheme.Apply(AppTheme.FollowSystem);
        }
    });

    [Fact]
    public void The_window_recolours_and_remembers_its_theme() => HeadlessApp.Run(() =>
    {
        var w = WindowTests.Open(5, 1);
        try
        {
            var items = ((IEnumerable<object>)w.ThemeMenu.ItemsSource!).OfType<MenuItem>().ToList();
            Assert.Equal(Palette.All.Count + 1, items.Count);
            Assert.True(items.Single(m => (string?)m.Tag == AppTheme.FollowSystem).IsChecked);

            var nord = Palette.Named("Nord")!;
            w.UseTheme("Nord");
            Assert.Equal(nord.Window, ((ISolidColorBrush)w.Background!).Color);
            Assert.Equal("Nord", w.AgentSettings.Theme);
            Assert.True(items.Single(m => (string?)m.Tag == "Nord").IsChecked);
            Assert.Equal(nord.Accent, (Color)Application.Current!.Resources["SystemAccentColor"]!);
            if (Environment.GetEnvironmentVariable("THEME_PNG") is { Length: > 0 } png)
                foreach (var name in new[] { "Light", "Solarized Light", "Dracula", "Nord" })
                {
                    w.UseTheme(name);
                    w.Tabs.SelectedIndex = 1;
                    for (var i = 0; i < 10; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(2); }
                    w.CaptureRenderedFrame()?.Save(png.Replace(".png", $"-{name.Replace(' ', '-')}.png"));
                }

            w.UseTheme("Solarized Light");
            Assert.Equal(ThemeVariant.Light, Application.Current.RequestedThemeVariant);
            Assert.Equal(Palette.Named("Solarized Light")!.Heading, ((ISolidColorBrush)w.txtStatusBar.Foreground!).Color);
        }
        finally
        {
            w.UseTheme(AppTheme.FollowSystem);
            w.Close();
        }
    });
}
