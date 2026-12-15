using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AVASyntheticPatients;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://AVASyntheticPatients/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        // Every window (the main one, the chat's, every dialog) wears the app's icon, so a new one does too.
        Styles.Add(new Style(x => x.Is<Window>())
        {
            Setters = { new Setter(Window.IconProperty, new WindowIcon(AssetLoader.Open(new Uri("avares://AVASyntheticPatients/Assets/Icon/AppIcon.ico")))) },
        });
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // AVASyntheticPatients [--seed N] [--patients N] [--min-age N] …: the population to start with.
            Core.Settings? start = null;
            try
            {
                if (desktop.Args is { Length: > 0 } args) start = Core.GenerateCommand.Parse(args, out _, out _, out _);
            }
            catch (ArgumentException)
            {
                // Settings that don't make sense: start with the defaults.
            }
            desktop.MainWindow = new MainWindow(start);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
