using Avalonia;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Mcp;

namespace AVASyntheticPatients;

internal static class Program
{
    /// <summary>
    /// Starts the generator's window. With <c>--mcp</c> it opens no window: it serves the Model Context Protocol for AI
    /// agents instead (see <see cref="McpCommandLine"/> and Agents/AgentMain). With <c>--generate FOLDER</c> it writes a
    /// population's files and exits (see <see cref="GenerateCommand"/>).
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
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
