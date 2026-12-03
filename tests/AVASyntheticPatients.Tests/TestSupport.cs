using Avalonia;
using Avalonia.Headless;
using AVASyntheticPatients.Core;

[assembly: AvaloniaTestApplication(typeof(AVASyntheticPatients.Tests.HeadlessApp))]

namespace AVASyntheticPatients.Tests;

/// <summary>The headless Avalonia app the window and agent tests run on: one for the whole run, with Skia so frames can be captured.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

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

    /// <summary>A new empty folder for a test to write in.</summary>
    public static string Folder() => Directory.CreateTempSubdirectory("synthetic-test-").FullName;
}
