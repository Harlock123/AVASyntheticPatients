using Avalonia;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Mcp;

namespace AVASyntheticPatients;

internal static class Program
{
    /// <summary>
    /// Starts the generator's window. With <c>--mcp</c> it opens no window: it serves the Model Context Protocol for AI
    /// agents instead (see <see cref="McpCommandLine"/> and Agents/AgentMain). With <c>--generate FOLDER</c> it writes a
    /// population's files and exits (see <see cref="GenerateCommand"/>). With <c>install-desktop</c> or
    /// <c>uninstall-desktop</c> it puts itself in the Linux app launcher, or takes itself out (see <see cref="DesktopEntry"/>).
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // Linux: put the generator in the app launcher, with its icon (or take it out); no window opens.
        if (DesktopEntry.IsCommand(args)) return DesktopEntry.Run(args[0].ToLowerInvariant(), Console.Out, Console.Error);
        if (McpCommandLine.Wanted(args)) return Agents.AgentMain.Run(args);
        if (GenerateCommand.Wanted(args)) return GenerateCommand.Run(args, Console.Out, Console.Error);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
