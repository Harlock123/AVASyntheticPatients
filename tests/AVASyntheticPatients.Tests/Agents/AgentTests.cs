using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Threading;
using AVASyntheticPatients.Agents;
using AVASyntheticPatients.Agents.Chat;
using AVASyntheticPatients.Core;
using AVASyntheticPatients.Mcp;
using ModelContextProtocol.Server;
using static AVASyntheticPatients.Tests.Agents.FakeModelServer;

namespace AVASyntheticPatients.Tests.Agents;

/// <summary>
/// Before any test runs: the AI side's settings, keys, token and saved chats go to a temporary folder, so no test
/// reads or writes the person's own (and none ever finds a real API key).
/// </summary>
internal static class SettingsIsolation
{
    [ModuleInitializer]
    internal static void Isolate() =>
        AgentSettings.FolderOverride = Directory.CreateTempSubdirectory("avasyntheticpatients-agents-").FullName;
}

internal sealed class AvaloniaThread : IUiThread
{
    public Task<T> InvokeAsync<T>(Func<Task<T>> work) => Dispatcher.UIThread.InvokeAsync(work);
}

/// <summary>
/// The MCP server and the AI Chat, driven as agents drive them: through an in-process MCP client over the real server,
/// on Avalonia's headless platform, in a new working folder, mostly on a population of 25 already made. The chat's
/// models are scripted fakes of both APIs; no real model or key is ever used.
/// </summary>
public sealed class AgentTests
{
    /// <summary>Every tool the server offers. A new tool goes here, with descriptions on it and its arguments.</summary>
    internal static readonly string[] ToolNames =
    [
        "describe_generator", "generate", "summarize_population", "list_patients", "get_patient", "get_patient_as",
        "list_claims", "check_output", "write_files", "render_view", "get_view", "show_in_view", "batch", "get_recording",
        "save_steps", "run_steps", "checkpoint", "diff", "render_checkpoint", "restore_checkpoint", "get_note", "write_note",
    ];

    /// <summary>A server in a new working folder, with no window round it, and (unless asked not to) 25 patients made.</summary>
    internal sealed class Rig : IDisposable
    {
        private readonly Window _window;

        public HeadlessDesk Desk { get; }
        public string Root { get; } = Pop.Folder();
        public McpToolBridge Bridge { get; }
        public HeadlessSession Session => (HeadlessSession)Desk.Session;

        public Rig(bool population = true)
        {
            Desk = new HeadlessDesk();
            if (population) Desk.Session.Use(Pop.Make(25, seed: 6));
            var stage = new Panel();
            _window = new Window { Width = 20, Height = 20, Content = stage };
            _window.Show();
            Bridge = Wait(McpToolBridge.StartAsync(new ExplorerHost(new AvaloniaThread(), Desk, new ViewPainter(stage), Root)));
        }

        public ToolOutcome Call(string tool, object? args = null) =>
            Wait(Bridge.CallAsync(tool, JsonSerializer.SerializeToElement(args ?? new { }).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())), 120);

        public JsonElement Ok(string tool, object? args = null)
        {
            var o = Call(tool, args);
            Assert.False(o.IsError, $"{tool} failed: {o.Text}");
            return o.Text.StartsWith('{') ? JsonDocument.Parse(o.Text).RootElement.Clone() : default;
        }

        public string Error(string tool, object? args = null)
        {
            var o = Call(tool, args);
            Assert.True(o.IsError, $"{tool} should have failed: {o.Text}");
            return o.Text;
        }

        public void Dispose()
        {
            Wait(Bridge.DisposeAsync().AsTask().ContinueWith(_ => true));
            _window.Close();
        }
    }

    internal static T Wait<T>(Task<T> task, int seconds = 20)
    {
        for (var i = 0; i < seconds * 500 && !task.IsCompleted; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
        Assert.True(task.IsCompleted, "It didn't finish in time.");
        Dispatcher.UIThread.RunJobs();
        return task.GetAwaiter().GetResult();
    }

    private static void WithRig(Action<Rig> test, bool population = true) => HeadlessApp.Run(() =>
    {
        using var rig = new Rig(population);
        test(rig);
    });

    private static IEnumerable<string> Strings(JsonElement e, string name) => e.GetProperty(name).EnumerateArray().Select(x => x.GetString()!);

    // ───────────────────────────── the tools ─────────────────────────────

    [Fact]
    public void The_tools_are_the_ones_listed_and_each_says_what_it_and_its_arguments_are() => WithRig(rig =>
    {
        var tools = Wait(rig.Bridge.ListToolsAsync());
        Assert.Equal(ToolNames.Order(), tools.Select(t => t.Name).Order());
        foreach (var t in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description), $"{t.Name} has no description");
            if (t.InputSchema.TryGetProperty("properties", out var props))
                foreach (var p in props.EnumerateObject())
                {
                    Assert.True(p.Value.TryGetProperty("description", out _), $"{t.Name}.{p.Name} has no description");
                    Assert.Matches("^[a-z][a-z0-9_]*$", p.Name);
                }
        }
        foreach (var name in ChatTools.Core) Assert.Contains(name, ToolNames);
        var changing = tools.Where(t => t.Annotations?.ReadOnlyHint != true).Select(t => t.Name).Order();
        Assert.Equal(["batch", "checkpoint", "generate", "restore_checkpoint", "run_steps", "save_steps", "show_in_view", "write_files", "write_note"], changing);
        Assert.All(tools, t => Assert.NotEqual(true, t.Annotations?.DestructiveHint));
        Assert.All(tools, t => Assert.NotEqual(true, t.Annotations?.OpenWorldHint));
    }, population: false);

    [Fact]
    public void Without_a_population_tools_say_to_make_one_and_describe_generator_explains_how() => WithRig(rig =>
    {
        Assert.Contains("generate", rig.Error("list_patients"));
        var d = rig.Ok("describe_generator");
        Assert.Contains("seed", d.GetProperty("settings").GetProperty("seed").GetString());
        Assert.Contains(d.GetProperty("conditions").EnumerateArray(), c => c.GetProperty("icd10").GetString() == "E11.9 Type 2 diabetes mellitus without complications");
        Assert.True(d.GetProperty("formats").TryGetProperty("x12", out _));
        Assert.Contains("isn't a date", rig.Error("generate", new { as_of = "tomorrow" }));
        Assert.Contains("patients is from 1", rig.Error("generate", new { patients = 0 }));
    }, population: false);

    [Fact]
    public void Generate_makes_the_same_population_as_the_settings_and_it_becomes_the_current_one() => WithRig(rig =>
    {
        var made = rig.Ok("generate", new { seed = 21, patients = 30, as_of = "2026-11-30", state = "TX", min_age = 40 });
        Assert.Equal(30, made.GetProperty("patients").GetInt32());
        Assert.Equal("TX", made.GetProperty("settings").GetProperty("state").GetString());
        Assert.Equal(30, rig.Session.Population!.Patients.Count);
        var expected = Generator.Generate(new Settings { Seed = 21, Patients = 30, AsOf = Pop.AsOf, State = "TX", MinAge = 40 });
        Assert.Equal(expected.Patient(9).Person.Name, rig.Session.Population.Patient(9).Person.Name);
        var stats = rig.Ok("summarize_population");
        Assert.Equal(0, stats.GetProperty("ages").GetProperty("0–17").GetInt32());
        Assert.Contains(stats.GetProperty("conditions").EnumerateArray(), c => c.GetProperty("condition").GetString() == "hypertension");
        Assert.True(stats.GetProperty("claims").TryGetProperty("paid", out _));
    }, population: false);

    [Fact]
    public void Patients_and_claims_are_found_read_and_shown_in_every_format() => WithRig(rig =>
    {
        var pop = rig.Session.Population!;
        var diabetics = rig.Ok("list_patients", new { condition = "diabetes", limit = 100 });
        Assert.Equal(pop.Patients.Count(p => p.Conditions.Any(c => c.Snomed == Codes.Diabetes.Snomed && c.ActiveOn(pop.AsOf))), diabetics.GetProperty("count").GetInt32());
        var medicare = rig.Ok("list_patients", new { insurance = "medicare", min_age = 65 });
        Assert.All(medicare.GetProperty("patients").EnumerateArray(), p => Assert.Equal("Medicare", p.GetProperty("insurance").GetString()));
        Assert.Contains("isn't a condition key", rig.Error("list_patients", new { condition = "gout" }));

        var who = diabetics.GetProperty("patients")[0].GetProperty("patient").GetInt32();
        var record = rig.Ok("get_patient", new { patient = who });
        Assert.Contains(record.GetProperty("conditions").EnumerateArray(), c => c.GetString()!.StartsWith("Diabetes mellitus type 2", StringComparison.Ordinal));
        Assert.Contains(record.GetProperty("results").EnumerateArray(), c => c.GetString()!.StartsWith("Hemoglobin A1c", StringComparison.Ordinal));
        Assert.Contains("isn't one", rig.Error("get_patient", new { patient = 9999 }));

        foreach (var format in Output.Views)
        {
            var text = rig.Ok("get_patient_as", new { patient = who, format }).GetProperty("text").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(text), format);
        }
        Assert.Contains("\"resourceType\": \"Bundle\"", rig.Ok("get_patient_as", new { patient = who, format = "fhir" }).GetProperty("text").GetString());
        Assert.Contains("isn't a way to show", rig.Error("get_patient_as", new { patient = who, format = "pdf" }));

        var denied = rig.Ok("list_claims", new { status = "denied" });
        Assert.Equal(pop.Claims.Count(c => c.Status == ClaimStatus.Denied), denied.GetProperty("count").GetInt32());
        var sixteen = rig.Ok("list_claims", new { reason = "16" });
        Assert.All(sixteen.GetProperty("claims").EnumerateArray(), c => Assert.Contains("CO-16", c.GetProperty("adjustments").GetString()));
    });

    [Fact]
    public void Notes_are_listed_read_and_rewritten_in_every_format() => WithRig(rig =>
    {
        var pop = rig.Session.Population!;
        var who = pop.Patients.First(p => p.Encounters.Count(e => e.Kind != EncounterKind.Immunization) >= 2).Number;
        var list = rig.Ok("get_note", new { patient = who });
        var visit = list.GetProperty("notes")[0].GetProperty("visit").GetString()!;
        var note = rig.Ok("get_note", new { patient = who, visit });
        Assert.False(note.GetProperty("rewritten").GetBoolean());
        Assert.Contains("ASSESSMENT", note.GetProperty("text").GetString());
        Assert.True(rig.Ok("write_note", new { patient = who, visit, text = "Seen today. Doing well; plan unchanged." }).GetProperty("rewritten").GetBoolean());
        Assert.Equal("Seen today. Doing well; plan unchanged.", rig.Ok("get_note", new { patient = who, visit }).GetProperty("text").GetString());
        Assert.Contains("Seen today. Doing well; plan unchanged.", rig.Ok("get_patient_as", new { patient = who, format = "hl7-mdm" }).GetProperty("text").GetString());
        Assert.False(rig.Ok("write_note", new { patient = who, visit, text = "" }).GetProperty("rewritten").GetBoolean());
        Assert.Contains("has no note", rig.Error("get_note", new { patient = who, visit = "V999" }));
    });

    [Fact]
    public void Output_is_checked_and_written_into_a_new_folder_only() => WithRig(rig =>
    {
        var check = rig.Ok("check_output", new { patients = new[] { 1, 2, 3, 4, 5 } });
        Assert.Equal(0, check.GetProperty("findings").GetInt32());
        Assert.True(check.GetProperty("files_checked").GetInt32() >= 10);
        Assert.Contains("sound", check.GetProperty("verdict").GetString());
        var written = rig.Ok("write_files", new { folder = "out/first", formats = new[] { "fhir", "hl7", "csv" } });
        Assert.Equal(rig.Session.Population!.Patients.Count, written.GetProperty("by_kind").GetProperty("fhir").GetInt32());
        Assert.True(File.Exists(Path.Combine(rig.Root, "out", "first", "hl7", "oru.hl7")));
        Assert.Contains("isn't empty", rig.Error("write_files", new { folder = "out/first" }));
        rig.Ok("write_files", new { folder = "out/three", patients = new[] { 1, 2, 3 }, formats = new[] { "fhir" } });
        Assert.Equal(3, Directory.GetFiles(Path.Combine(rig.Root, "out", "three", "fhir")).Length);
        Assert.Contains("outside the working folder", rig.Error("write_files", new { folder = "../escape" }), StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public void The_view_is_drawn_for_the_agent_and_shown_and_remembered() => WithRig(rig =>
    {
        var picture = rig.Call("render_view", new { patient = 2, format = "hl7-adt" });
        Assert.False(picture.IsError, picture.Text);
        Assert.Single(picture.Images);
        Assert.Contains("Patient 2", picture.Text);
        rig.Ok("show_in_view", new { patient = 3, tab = "output", format = "fhir" });
        var view = rig.Ok("get_view");
        Assert.Equal(3, view.GetProperty("patient").GetInt32());
        Assert.Equal("output", view.GetProperty("tab").GetString());
        Assert.Equal(new ViewState(3, "output", "fhir"), rig.Session.View);
        Assert.Contains("tab is one of", rig.Error("show_in_view", new { patient = 3, tab = "chart" }));
    });

    [Fact]
    public void Batches_steps_files_and_checkpoints_work() => WithRig(rig =>
    {
        var batch = rig.Ok("batch", new { steps = new object[] { new { tool = "get_patient", args = new { patient = 1 } }, new { tool = "list_claims", args = new { status = "denied" } } } });
        Assert.Equal(2, batch.GetProperty("answers").GetArrayLength());
        Assert.Contains("can't be in a batch", rig.Error("batch", new { steps = new object[] { new { tool = "generate", args = new { seed = 1 } } } }));
        Assert.Contains("Step 1 (get_patient) failed", rig.Error("batch", new { steps = new object[] { new { tool = "get_patient", args = new { patient = 999 } } } }));
        var kept = rig.Ok("batch", new { keep_going = true, steps = new object[] { new { tool = "get_patient", args = new { patient = 999 } }, new { tool = "summarize_population" } } });
        Assert.Equal(1, kept.GetProperty("failed").GetInt32());

        rig.Ok("get_patient", new { patient = 2 });
        Assert.Equal("get_patient", rig.Ok("get_recording").GetProperty("steps")[0].GetProperty("tool").GetString());
        rig.Ok("save_steps", new
        {
            path = "steps/write-fhir",
            steps = new object[] { new { tool = "write_files", args = new { folder = "${folder}", formats = new[] { "fhir" }, patients = new[] { 1 } } } },
            parameters = new { folder = "steps-out/a" },
            description = "Write patient 1's FHIR.",
        });
        rig.Ok("run_steps", new { path = "steps/write-fhir.avasteps.json", values = new { folder = "steps-out/b" } });
        Assert.Single(Directory.GetFiles(Path.Combine(rig.Root, "steps-out", "b", "fhir")));

        rig.Ok("checkpoint", new { name = "start" });
        rig.Ok("generate", new { seed = 77, patients = 8, as_of = "2026-11-30" });
        rig.Ok("show_in_view", new { patient = 5 });
        var diff = rig.Ok("diff", new { since = "start" });
        Assert.True(diff.GetProperty("changed").GetBoolean());
        Assert.Contains(Strings(diff, "changed_elements"), c => c.StartsWith("population: 8 patients, seed 77", StringComparison.Ordinal));
        Assert.Single(rig.Call("render_checkpoint", new { name = "start" }).Images);
        rig.Ok("restore_checkpoint", new { name = "start" });
        Assert.Equal(25, rig.Session.Population!.Patients.Count);
        Assert.Contains("no checkpoint", rig.Error("diff", new { since = "nope" }));
    });

    // ───────────────────────────── recipes ─────────────────────────────

    [Fact]
    public void Every_recipe_runs_call_by_call() => HeadlessApp.Run(() =>
    {
        var recipes = typeof(Recipes).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.GetCustomAttribute<McpServerPromptAttribute>() != null).ToList();
        Assert.Equal(7, recipes.Count);
        foreach (var recipe in recipes)
        {
            using var rig = new Rig();
            var text = (string)recipe.Invoke(null, recipe.GetParameters().Select(_ => (object?)null).ToArray())!;
            var calls = text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(Recipes.CallMarker, StringComparison.Ordinal)).ToList();
            Assert.True(calls.Count >= 3, recipe.Name);
            foreach (var call in calls)
            {
                var rest = call[Recipes.CallMarker.Length..];
                var space = rest.IndexOf(' ');
                var tool = rest[..space];
                Assert.Contains(tool, ToolNames);
                var args = JsonDocument.Parse(rest[(space + 1)..]).RootElement;
                var outcome = Wait(rig.Bridge.CallAsync(tool, args.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())), 300);
                Assert.False(outcome.IsError, $"{recipe.Name}: {tool} failed: {outcome.Text}");
            }
        }
    });

    // ───────────────────────────── the chat ─────────────────────────────

    [Fact]
    public void A_chat_on_a_local_openai_compatible_model_reads_shows_and_its_reply_can_be_undone() => WithRig(rig =>
    {
        var server = new FakeModelServer("http://localhost:1234/v1")
            .Reply(Say("I'll look for diabetics."), Call("c1", "list_patients", new { condition = "diabetes" }))
            .Reply(Call("c2", "show_in_view", new { patient = 4, tab = "patient" }))
            .Reply(Say("Patient 4 is one; their record is on the Patient tab."));
        var chat = new ChatSession(rig.Bridge) { Provider = ChatProvider.OpenAICompatible, Server = server.Client(), ServerModel = "qwen/qwen3-8b" };
        Wait(chat.SendAsync("show me a diabetic").ContinueWith(t => { t.GetAwaiter().GetResult(); return true; }));

        Assert.Equal(["list_patients", "show_in_view"], chat.Entries.OfType<ToolEntry>().Select(t => t.Name));
        Assert.All(chat.Entries.OfType<ToolEntry>(), t => Assert.False(t.IsError, t.Result));
        var system = (string?)server.Requests[0]["messages"]![0]!["content"];
        Assert.Contains("AVA Synthetic Patients", system);
        Assert.Contains("made up", system);
        Assert.Contains("\"count\"", (string?)server.Requests[1]["messages"]!.AsArray().Last()!["content"]);
        Assert.Equal(4, rig.Session.View.Patient);

        var undo = Assert.Single(chat.Entries.OfType<ReplyUndoEntry>());
        Assert.Contains("view changed", undo.Summary);
        Assert.True(Wait(chat.UndoReplyAsync(undo)));
        Assert.Equal(0, rig.Session.View.Patient);
    });

    [Fact]
    public void A_chat_on_a_local_server_that_speaks_the_messages_api_uses_the_core_tools() => WithRig(rig =>
    {
        var claude = new FakeMessagesServer()
            .Reply(new FakeMessagesServer.ToolUse("t1", "list_claims", new { status = "denied" }))
            .Reply(new FakeMessagesServer.Words("Two claims were denied."));
        var client = new Anthropic.AnthropicClient { ApiKey = "local", BaseUrl = "http://localhost:1234", HttpClient = new HttpClient(claude) };
        var chat = new ChatSession(rig.Bridge) { Provider = ChatProvider.Anthropic, Client = client, Model = "qwen/qwen3-8b", ClaudeServer = "localhost:1234", ClaudeCoreToolsOnly = true, ClaudeSeesPictures = false };
        Wait(chat.SendAsync("which claims were denied?").ContinueWith(t => { t.GetAwaiter().GetResult(); return true; }));

        Assert.Equal("http://localhost:1234/v1/messages", claude.Urls[0]);
        Assert.Equal("qwen/qwen3-8b", (string?)claude.Requests[0]["model"]);
        var offered = claude.Requests[0]["tools"]!.AsArray().Select(t => (string?)t!["name"]).ToList();
        Assert.Equal(ChatTools.Core.Order(), offered.Order());
        Assert.Contains("core set", (string?)claude.Requests[0]["system"]![0]!["text"]);
        var call = Assert.Single(chat.Entries.OfType<ToolEntry>());
        Assert.False(call.IsError, call.Result);
        Assert.Contains("\"count\"", call.Result);
        Assert.Empty(chat.Entries.OfType<ReplyUndoEntry>());
        Assert.Equal("The model", chat.Who);
        Assert.Null(chat.Price);
    });
}
