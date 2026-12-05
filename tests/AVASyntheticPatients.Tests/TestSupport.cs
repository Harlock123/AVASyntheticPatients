using Avalonia;
using Avalonia.Headless;
using AVASyntheticPatients.Core;

[assembly: AvaloniaTestApplication(typeof(AVASyntheticPatients.Tests.HeadlessApp))]

namespace AVASyntheticPatients.Tests;

/// <summary>The headless Avalonia app the window and agent tests run on: one for the whole run, with Skia so frames can be captured.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // The tests' "computer" doesn't say whether it's light or dark, so System means Dark, whatever this machine is set to.
        AppTheme.SystemPrefersDark = () => null;
        return AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    /// <summary>Runs <paramref name="action"/> on the headless UI thread.</summary>
    public static void Run(Action action) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HeadlessApp).Assembly)
            .Dispatch(action, CancellationToken.None).GetAwaiter().GetResult();
}

/// <summary>Populations for tests: fixed settings (and a fixed "today"), so every run makes the same people.</summary>
public static class Pop
{
    public static readonly DateOnly AsOf = new(2026, 11, 30);

    public static Settings Settings(int patients = 40, int seed = 11) => new() { Seed = seed, Patients = patients, AsOf = AsOf };

    private static readonly Dictionary<(int, int), Population> Made = [];

    /// <summary>A population, made once per run for each size and seed (they never change).</summary>
    public static Population Make(int patients = 40, int seed = 11)
    {
        lock (Made)
        {
            if (!Made.TryGetValue((patients, seed), out var p)) Made[(patients, seed)] = p = Generator.Generate(Settings(patients, seed));
            return p;
        }
    }

    /// <summary>A new empty folder for a test to write in, inside this run's folder (deleted when the run ends).</summary>
    public static string Folder() => TestFolders.New("t-");
}

/// <summary>
/// Every folder the tests write in is inside one per run, /tmp/avasyntheticpatients-tests-{process}, deleted when the
/// run ends. A run that was killed leaves its folder; the next run deletes any whose process has gone.
/// </summary>
public static class TestFolders
{
    private const string Prefix = "avasyntheticpatients-tests-";

    public static readonly string Run = Start();

    private static string Start()
    {
        foreach (var old in Directory.EnumerateDirectories(Path.GetTempPath(), Prefix + "*"))
            if (!int.TryParse(Path.GetFileName(old)[Prefix.Length..], out var pid) || !Alive(pid)) Delete(old);
        var run = Path.Combine(Path.GetTempPath(), Prefix + Environment.ProcessId);
        Directory.CreateDirectory(run);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Delete(run);
        return run;
    }

    /// <summary>A new empty folder inside this run's.</summary>
    public static string New(string prefix) => Directory.CreateDirectory(Path.Combine(Run, prefix + Guid.NewGuid().ToString("N")[..10])).FullName;

    private static bool Alive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
