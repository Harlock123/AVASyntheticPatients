using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AVASyntheticPatients.Mcp;
using McpTool = ModelContextProtocol.Protocol.Tool;

namespace AVASyntheticPatients.Agents.Chat;

/// <summary>The Claude models the chat offers, by their API ids.</summary>
public static class ChatModels
{
    public const string Opus = "claude-opus-5-5";
    public const string Sonnet = "claude-sonnet-5-5";
    public const string Haiku = "claude-haiku-4-5-20251001";

    /// <summary>The model a new chat starts with.</summary>
    public const string Default = Opus;

    /// <summary>The choices, most capable first, with a name to show.</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> All =
    [
        (Opus, "Claude Opus 5.5"),
        (Sonnet, "Claude Sonnet 5.5"),
        (Haiku, "Claude Haiku 4.5"),
    ];

    public static string Label(string id) => All.FirstOrDefault(m => m.Id == id).Label ?? id;
}

/// <summary>What the model is told: the MCP server's own instructions, and a few lines about working inside the program.</summary>
public static class ChatPrompt
{
    public const string InApp = """
        You are working inside AVA Synthetic Patients itself, in its AI Chat panel, with the person watching. Talk to them briefly and plainly: say what you're about to do, do it (generate, summarize_population, list_patients, get_patient, get_patient_as, check_output, write_files), then answer in plain words, naming the patients (by number and name), claims or files your answer rests on, and the seed that makes them again. Keep it to a few sentences; the tool calls show in the panel on their own. Read before you answer: never guess a value, a code or what a file holds; the tools give them. To point the person at a patient, use show_in_view (it selects them in the window) or render_view. Everything here is made up, so quote it freely. Files you write go in new folders in the working folder.
        """;

    /// <summary>The system prompt: the same instructions every MCP agent gets, then <see cref="InApp"/>.</summary>
    public static string System => ExplorerServer.Instructions.TrimEnd() + "\n\n" + InApp.TrimEnd();

    /// <summary>Added for a model given only <see cref="ChatTools.Core"/>.</summary>
    public const string CoreToolsNote =
        "In this chat you have a core set of the server's tools, not all of them: the instructions above may name tools you don't have, so work with the ones you're given.";

    /// <summary>Added for a model that can't see pictures (its tools' pictures become a line of text).</summary>
    public const string NoPicturesNote =
        "You can't see pictures in this chat: render_view still shows the person the patient, but read the values yourself with get_patient and get_patient_as.";
}

/// <summary>Which of the MCP server's tools the chat offers a model.</summary>
public static class ChatTools
{
    /// <summary>
    /// The core set for small local models, which choose better among fewer tools: making a population, finding
    /// patients and claims, reading a patient, checking and writing the files.
    /// </summary>
    public static readonly IReadOnlyList<string> Core =
    [
        "describe_generator", "generate", "summarize_population", "list_patients", "get_patient", "get_patient_as", "list_claims",
        "check_output", "write_files", "show_in_view", "get_note", "write_note",
    ];

    /// <summary>The core tools among <paramref name="tools"/>, in the server's order.</summary>
    public static IReadOnlyList<McpTool> CoreOf(IReadOnlyList<McpTool> tools) => tools.Where(t => Core.Contains(t.Name)).ToList();
}
