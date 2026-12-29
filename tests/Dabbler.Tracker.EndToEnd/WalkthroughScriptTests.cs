using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// The scripts of the walk-through, in a repository made for each test:
/// scripts/walkthrough-reset.ps1 fills it, and the kit's walkthrough.ps1 works
/// against the running Api, which TRACKER_API_URL and TRACKER_INTERNAL_API_KEY
/// name for both. It needs pwsh and git, and runs no dabbler session. The test
/// rounds mail the admin, so it shares the mailbox's collection.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed partial class WalkthroughScriptTests : IDisposable
{
    private const string Quoted = "A quoted field that holds a comma is split";
    private const string PlanFile = "docs/sessions/session-plan.md";
    private const string StarterPlan = "# Session plan\n\n### Session 1: Author or import the solution plan\n";

    private static readonly string TrackerRoot = FindTrackerRoot();

    private readonly string _folder = Directory.CreateTempSubdirectory("walkthrough-").FullName;
    private readonly HttpClient _api = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    public WalkthroughScriptTests()
    {
        _api.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Environment.GetEnvironmentVariable("TRACKER_INTERNAL_API_KEY") ?? "dev-internal-key-dabbler.tracker");
        _api.DefaultRequestHeaders.Add("X-App-User-Id", "1");
    }

    public void Dispose()
    {
        _api.Dispose();
        // Git makes its objects read-only.
        foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Reset_ReplacesTheStarterPlan_AndOverwritesNothingElse()
    {
        await StartProjectAsync();
        Write("CsvParser.slnx", "mine");
        Write("notes.txt", "not committed");

        await ResetAsync();

        Assert.Equal(
            File.ReadAllLines(Path.Combine(TrackerRoot, "samples", "csv-walkthrough", PlanFile)),
            File.ReadAllLines(InFolder(PlanFile)));
        Assert.Contains("dotnet test CsvParser.slnx", Read("dabbler.yaml"));
        Assert.Equal("mine", Read("CsvParser.slnx"));
        Assert.Equal([".dabbler/", "bin/", "obj/"], Read(".gitignore").Split('\n', StringSplitOptions.TrimEntries)
            .Where(line => line is ".dabbler/" or "bin/" or "obj/"));
        Assert.True(File.Exists(InFolder("CsvParser.Parser/PersonCsvParser.cs")));
        Assert.True(File.Exists(InFolder("scripts/csv-parser-baseline.json")));
        // It commits what it copied, and nothing of the person's.
        Assert.Equal(["?? CsvParser.slnx", "?? notes.txt"], Lines(await RunAsync("git", "status", "--short")));

        var commit = await RunAsync("git", "rev-parse", "HEAD");
        await ResetAsync();
        Assert.Equal(commit, await RunAsync("git", "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task Reset_OnceASessionWasStarted_KeepsThePlan()
    {
        await StartProjectAsync();
        Write("docs/sessions/sessions.json", "{}");

        var (exitCode, output) = await TryRunAsync("pwsh", ResetArguments);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("A session was started", output);
        Assert.Equal(StarterPlan, Read(PlanFile));
        Assert.False(Directory.Exists(InFolder("CsvParser.Parser")));
    }

    [Fact]
    public async Task Reset_WithAPlanOfItsOwn_KeepsThePlan()
    {
        const string ownPlan = "# Session plan\n\n### Session 1: Build the shop\n";
        await StartProjectAsync();
        Write(PlanFile, ownPlan);

        var (exitCode, output) = await TryRunAsync("pwsh", ResetArguments);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("of its own", output);
        Assert.Equal(ownPlan, Read(PlanFile));
        Assert.False(Directory.Exists(InFolder("CsvParser.Parser")));
    }

    [Fact]
    public async Task EachCommand_RunAgain_ChangesNothing()
    {
        await StartProjectAsync();
        await ResetAsync();
        // So that the walk-through's own project is not number 1, even in a new database.
        await OkAsync(_api.PostAsJsonAsync("api/projects", new ProjectNameRequest("Before the walk-through")));

        await TwiceAsync("project");
        Assert.NotEqual(1, ProjectNumber);
        await TwiceAsync("import");
        var baseline = await ItemsAsync();
        Assert.NotEmpty(baseline);

        // Only what a person verified goes into the README.
        var (exitCode, refusal) = await TryRunAsync("pwsh", ScriptArguments("readme"));
        Assert.NotEqual(0, exitCode);
        Assert.Contains("Verify these", refusal);
        foreach (var requirement in baseline)
        {
            var path = $"api/projects/{ProjectNumber}/items/{requirement.Number}";
            await OkAsync(_api.PostAsJsonAsync(
                path + "/confirm", new VerifyRequirementRequest((await GetAsync<WorkItemDto>(path)).RowVersion)));
        }

        await TwiceAsync("readme");
        Assert.All(baseline, requirement => Assert.Contains($"### {requirement.Title}", Read("README.md")));

        await SubmitAsync("Something else");
        var number = await SubmitAsync(Quoted);
        var item = $"api/projects/{ProjectNumber}/items/{number}";
        await TwiceAsync("criteria", "quoted");
        Assert.Equal(2, (await GetAsync<WorkItemDto>(item)).CurrentRevision.AcceptanceCriteria.Count);
        await OkAsync(_api.PostAsJsonAsync(
            item + "/approve", new ApproveWorkItemRequest((await GetAsync<WorkItemDto>(item)).RowVersion)));
        await TwiceAsync("move", "quoted", "Develop", "It is clear");
        await TwiceAsync("spec-pack", "quoted");
        Assert.Contains(Quoted, Read("docs/spec-packs/quoted.md"));

        // The first build fails its test, and the item goes back.
        await BuildAsync(session: "1", version: "1.0");
        await AnswerAsync(item, await TwiceAsync("test", "quoted"), "Pass", "Fail");
        await TwiceAsync("signoff", "quoted", "Develop");
        Assert.Equal(WorkItemStage.Develop, (await GetAsync<WorkItemDto>(item)).Stage);

        await BuildAsync(session: "2", version: "1.1");
        await AnswerAsync(item, await TwiceAsync("test", "quoted"), "Pass", "Pass");
        await TwiceAsync("signoff", "quoted");
        await TwiceAsync("move", "quoted", "Deploy");
        await TwiceAsync("publish", "Production", "1.1", "quoted");
        Assert.True(File.Exists(InFolder("bin/Production/1.1/built.txt")));
        await TwiceAsync("move", "quoted", "Done");
        Assert.Equal(WorkItemStage.Done, (await GetAsync<WorkItemDto>(item)).Stage);

        // A command of an earlier step does not take the item back.
        var done = await StateAsync();
        await WalkthroughAsync("move", "quoted", "Develop", "It is clear");
        await WalkthroughAsync("spec-pack", "quoted");
        await WalkthroughAsync("run", "quoted", "1", "Session 1");
        Assert.Equal(done, await StateAsync());

        var tokens = await GetAsync<List<ApiTokenDto>>($"api/projects/{ProjectNumber}/api-tokens");
        Assert.Equal(3, tokens.Count);
        Assert.Single(tokens, token => token.RevokedAtUtc is null);
    }

    /// <summary>What follows a session: its run, its build in Test, and the item in Verify.</summary>
    private async Task BuildAsync(string session, string version)
    {
        await TwiceAsync("run", "quoted", session, $"Session {session}");
        // The version is there, so the script does not build it: no test starts a build.
        Write($"bin/Test/{version}/built.txt", version);
        await TwiceAsync("publish", "Test", version, "quoted");
        await TwiceAsync("move", "quoted", "Verify");
    }

    /// <summary>
    /// Runs a command that changes something, and then again, which changes
    /// nothing. Returns what it wrote the first time.
    /// </summary>
    private async Task<string> TwiceAsync(params string[] command)
    {
        var before = await StateAsync();
        var output = await WalkthroughAsync(command);
        var after = await StateAsync();
        Assert.NotEqual(before, after);

        await WalkthroughAsync(command);
        Assert.Equal(after, await StateAsync());
        return output;
    }

    /// <summary>All that a command can change, in Tracker and in the repository.</summary>
    private async Task<string> StateAsync()
    {
        var state = new List<string> { await _api.GetStringAsync("api/projects") };
        state.AddRange(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(_folder, file).StartsWith(".git" + Path.DirectorySeparatorChar))
            .Order()
            .Select(file => $"{file} {File.GetLastWriteTimeUtc(file):O}"));
        if (!File.Exists(InFolder("walkthrough-project.txt")))
        {
            return string.Join('\n', state);
        }

        var project = $"api/projects/{ProjectNumber}";
        state.Add(await _api.GetStringAsync(project + "/api-tokens"));
        state.Add(await _api.GetStringAsync(project + "/deployments"));
        foreach (var summary in await ItemsAsync())
        {
            var item = $"{project}/items/{summary.Number}";
            state.Add(await _api.GetStringAsync(item));
            state.Add(await _api.GetStringAsync(item + "/development-runs"));
            // Without the findings, whose links differ each time.
            state.AddRange((await GetAsync<List<TestingRoundDto>>(item + "/testing-rounds"))
                .Select(round => $"{round.RoundNumber} {round.BuildVersion} {round.Outcome} {round.DecidedAtUtc:O}"));
        }

        return string.Join('\n', state);
    }

    /// <summary>Submits the form that the script gave the address of, with a result for each criterion.</summary>
    private async Task AnswerAsync(string item, string output, params string[] results)
    {
        var assignment = AssignmentAddress().Match(output);
        Assert.True(assignment.Success, output);
        var response = $"api/form-assignments/{assignment.Groups[1].Value}/response";
        var criteria = (await GetAsync<WorkItemDto>(item)).CurrentRevision.AcceptanceCriteria;
        var answers = JsonSerializer.SerializeToElement(new
        {
            sections = criteria.Zip(results).Select((answered, index) => new
            {
                sectionId = $"criterion-{index + 1}",
                fields = new[]
                {
                    Field(answered.First, "result", answered.Second),
                    Field(answered.First, "notes", "The quotes are still there"),
                    Field(answered.First, "screenshot", "seen.gif")
                }.Take(answered.Second == "Pass" ? 1 : 3)
            })
        });

        // A file can be attached once the answers were saved.
        var saved = await OkAsync(_api.PostAsJsonAsync(response + "/save-draft", new { data = answers }));
        using var image = new ByteArrayContent("GIF89a"u8.ToArray());
        image.Headers.ContentType = new MediaTypeHeaderValue("image/gif");
        using var file = new MultipartFormDataContent { { image, "file", "seen.gif" } };
        await OkAsync(_api.PostAsync(response + "/attachments", file));
        var lastSavedAtUtc = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("savedAtUtc");
        await OkAsync(_api.PostAsJsonAsync(response + "/submit", new { data = answers, lastSavedAtUtc }));

        static object Field(AcceptanceCriterionDto criterion, string part, string value) =>
            new { fieldId = $"{criterion.Id}-{part}", value };
    }

    private async Task<int> SubmitAsync(string title)
    {
        var response = await OkAsync(_api.PostAsJsonAsync(
            $"api/projects/{ProjectNumber}/items",
            new CreateWorkItemRequest(WorkItemType.Issue, null, title, "", "What I saw.", [])));
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!.Number;
    }

    private int ProjectNumber => int.Parse(Read("walkthrough-project.txt"));

    private Task<List<WorkItemSummaryDto>> ItemsAsync() =>
        GetAsync<List<WorkItemSummaryDto>>($"api/projects/{ProjectNumber}/items");

    private async Task<T> GetAsync<T>(string path) => (await _api.GetFromJsonAsync<T>(path))!;

    private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return response;
    }

    /// <summary>A repository as dabbler bootstrap leaves it, as far as the scripts look.</summary>
    private async Task StartProjectAsync()
    {
        await RunAsync("git", "init", "--quiet");
        await RunAsync("git", "config", "user.name", "Walk-through test");
        await RunAsync("git", "config", "user.email", "walkthrough@local.test");
        Write(PlanFile, StarterPlan);
        Write(".gitignore", ".dabbler/\n");
        Write("dabbler.yaml", "schema_version: 1\n");
        await RunAsync("git", "add", "--all");
        await RunAsync("git", "commit", "--quiet", "--message", "Set up Dabbler");
    }

    private string[] ResetArguments =>
        ["-NoProfile", "-File", Path.Combine(TrackerRoot, "scripts", "walkthrough-reset.ps1"), _folder];

    private Task ResetAsync() => RunAsync("pwsh", ResetArguments);

    private Task<string> WalkthroughAsync(params string[] command) =>
        RunAsync("pwsh", ScriptArguments(command));

    private string[] ScriptArguments(params string[] command) =>
        ["-NoProfile", "-File", InFolder("scripts/walkthrough.ps1"), .. command];

    private async Task<string> RunAsync(string program, params string[] arguments)
    {
        var (exitCode, output) = await TryRunAsync(program, arguments);
        Assert.True(exitCode == 0, $"{program} {string.Join(' ', arguments)}\n{output}");
        return output;
    }

    /// <summary>Runs a program in the folder, for a minute at most.</summary>
    private async Task<(int ExitCode, string Output)> TryRunAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = _folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0 ? (0, await output) : (process.ExitCode, await output + await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} {string.Join(' ', arguments)} took more than a minute.");
        }
    }

    private static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private string InFolder(string name) => Path.Combine(_folder, name);

    private string Read(string name) => File.ReadAllText(InFolder(name));

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(InFolder(name))!);
        File.WriteAllText(InFolder(name), text);
    }

    private static string FindTrackerRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Dabbler.Tracker.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The tests do not run from the source tree.");
        }

        return folder.FullName;
    }

    [GeneratedRegex(@"/assignments/(\d+)")]
    private static partial Regex AssignmentAddress();
}
