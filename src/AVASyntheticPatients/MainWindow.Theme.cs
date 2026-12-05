using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AVASyntheticPatients.Core;

namespace AVASyntheticPatients;

/// <summary>View › Theme: System, then the dark palettes, then the light ones; the choice is remembered.</summary>
public sealed partial class MainWindow
{
    private MenuItem? _themeMenu;

    /// <summary>The View › Theme submenu, a radio item per choice.</summary>
    public MenuItem ThemeMenu => _themeMenu ??= MakeThemeMenu();

    private MenuItem MakeThemeMenu()
    {
        var items = new List<object>();
        MenuItem Choice(string name, string header)
        {
            var m = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, GroupName = "theme", Tag = name };
            m.Click += (_, _) => UseTheme(name);
            return m;
        }
        items.Add(Choice(AppTheme.FollowSystem, "_System (follows this computer)"));
        items.Add(new Separator());
        foreach (var p in Palette.All.Where(p => p.IsDark)) items.Add(Choice(p.Name, p.Name));
        items.Add(new Separator());
        foreach (var p in Palette.All.Where(p => !p.IsDark)) items.Add(Choice(p.Name, p.Name));
        return new MenuItem { Header = "_Theme", ItemsSource = items };
    }

    /// <summary>Uses a theme ("System" or a palette's name), remembers it, and redraws what draws itself.</summary>
    public void UseTheme(string? name)
    {
        AppTheme.Apply(name);
        AgentSettings.Theme = AppTheme.Chosen;
        foreach (var m in ((IEnumerable<object>)ThemeMenu.ItemsSource!).OfType<MenuItem>()) m.IsChecked = (string?)m.Tag == AppTheme.Chosen;
        Redraw(this);
        foreach (var w in OwnedWindows) Redraw(w);
    }

    /// <summary>Custom-drawn controls (graphs, the Output view) don't notice their brushes changing colour: ask them to draw again.</summary>
    private static void Redraw(Visual root)
    {
        foreach (var v in root.GetVisualDescendants().Prepend(root))
        {
            v.InvalidateVisual();
            if (v is AvaloniaEdit.Editing.TextArea area) area.TextView.Redraw();
        }
    }
}
