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
/// scripts/start-walkthrough.ps1 makes it, the kit's start-tracker.ps1 is run
/// with stand-ins for podman and dotnet, and its walkthrough.ps1 works
/// against the running Api, which TRACKER_API_URL and TRACKER_INTERNAL_API_KEY
/// name for both. It needs pwsh and git, and runs no dabbler session. The test
/// rounds mail the admin, so it shares the mailbox's collection.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed partial class WalkthroughScriptTests : IDisposable
{
    private const string Quoted = "A quoted field that holds a comma is split";
    private const string PlanFile = "docs/sessions/session-plan.md";

    private static readonly string TrackerRoot = FindTrackerRoot();

    private readonly string _root = Directory.CreateTempSubdirectory("walkthrough-").FullName;
    private readonly HttpClient _api = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    /// <summary>The walk-through's project.</summary>
    private readonly string _folder;

    public WalkthroughScriptTests()
    {
        _folder = Path.Combine(_root, "project");
        _api.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Environment.GetEnvironmentVariable("TRACKER_INTERNAL_API_KEY") ?? "dev-internal-key-dabbler.tracker");
        _api.DefaultRequestHeaders.Add("X-App-User-Id", "1");
    }

    public void Dispose()
    {
        _api.Dispose();
        // Git makes its objects read-only.
        foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Start_MakesAProjectWithTheSampleAndTheKit_AndPushesIt()
    {
        var output = await StartAsync();

        Assert.Equal(
            File.ReadAllLines(Path.Combine(TrackerRoot, "samples", "csv-walkthrough", PlanFile)),
            File.ReadAllLines(InFolder(PlanFile)));
        Assert.Contains("schema_version: 1", Read("dabbler.yaml"));
        Assert.Contains("dotnet test CsvParser.slnx", Read("dabbler.yaml"));
        // dabbler refuses a suite that covers "." and is not declared expensive.
        Assert.Matches(@"- name: csv-parser\r?\n( {6}.*\n)* {6}expensive: true", Read("dabbler.yaml"));
        Assert.Superset(new HashSet<string> { ".dabbler/", "bin/", "obj/" }, Lines(Read(".gitignore")).ToHashSet());
        Assert.True(File.Exists(InFolder("CsvParser.Parser/PersonCsvParser.cs")));
        Assert.True(File.Exists(InFolder("scripts/csv-parser-baseline.json")));
        Assert.Equal(TrackerRoot, Read("walkthrough-tracker.txt").Trim());

        Assert.Empty(await RunAsync("git", "status", "--short"));
        Assert.Equal(
            await RunAsync("git", "rev-parse", "HEAD"),
            await RunAsync("git", "--git-dir", _folder + ".git", "rev-parse", "HEAD"));

        Assert.Equal(Read("walkthrough.form.json"), File.ReadAllText(_folder + ".form.json"));
        Assert.Contains(_folder + ".form.json", output);
        Assert.DoesNotContain("could not start", output);
    }

    [Fact]
    public async Task Start_WhenTheNameIsTaken_TakesTheNextAndLeavesTheFirst()
    {
        Write("mine.txt", "mine");

        await StartAsync();

        Assert.Equal(["mine.txt"], Directory.EnumerateFileSystemEntries(_folder).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(_folder + "-2", PlanFile)));
        Assert.True(File.Exists(_folder + "-2.form.json"));
    }

    [Fact]
    public async Task Start_WhenASessionCouldNotStart_SaysSoAndWhatPutsItRight()
    {
        var output = await StartAsync("Write-Output 'bootstrap: the next `session start` would refuse -- No reviewer. Run dabbler configure.'");

        Assert.Contains("A session could not start yet", output);
        Assert.Contains("No reviewer. Run dabbler configure.", output);
    }

    [Fact]
    public async Task Start_WhenDabblerFails_SaysWhatDabblerSaid()
    {
        await StandInAsync("dabbler", "Write-Output 'bootstrap: no luck'; exit 1");

        var (exitCode, output) = await TryRunAsync("pwsh", StartArguments);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("bootstrap: no luck", output);
        Assert.False(File.Exists(_folder + ".form.json"));
    }

    [Fact]
    public async Task StartTracker_WithoutAPassword_MakesOneAndStartsTheStackBeforeTheMigration()
    {
        await StandInForTrackerAsync(hasDatabase: false);

        var output = await StartTrackerAsync();

        var password = File.ReadAllText(TrackerSettings).Trim().Split('=', 2)[1];
        Assert.True(password.Length > 20);
        Assert.DoesNotContain(password, output);
        Assert.Matches("DABBLER_ANTHROPIC_API_KEY is (not )?set", output);
        Assert.Collection(
            Lines(File.ReadAllText(CallsFile)).Where(call => call.Contains(" up ") || call.Contains(" ef ")),
            call => Assert.StartsWith("podman compose -f docker/docker-compose.infra.yml up", call),
            call => Assert.StartsWith("podman compose -f docker/docker-compose.app.yml up", call),
            call =>
            {
                Assert.StartsWith("dotnet ef database update", call);
                Assert.Contains(password, call);
            });

        // Run again, it keeps the password, though the database is there now.
        await StandInForTrackerAsync(hasDatabase: true);
        await StartTrackerAsync();
        Assert.Equal($"MSSQL_SA_PASSWORD={password}", File.ReadAllText(TrackerSettings).Trim());
    }

    [Fact]
    public async Task StartTracker_WithADatabaseWhosePasswordIsGone_StartsNothingAndWritesNone()
    {
        await StandInForTrackerAsync(hasDatabase: true);

        var (exitCode, output) = await TryRunAsync("pwsh", StartTrackerArguments);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("Only you can put this right", output);
        Assert.False(File.Exists(TrackerSettings));
        Assert.DoesNotContain(" up ", File.ReadAllText(CallsFile));
    }

    [Fact]
    public async Task EachCommand_RunAgain_ChangesNothing()
    {
        await StartAsync();
        // So that the walk-through's own project is not number 1, even in a new database.
        await OkAsync(_api.PostAsJsonAsync("api/projects", new ProjectNameRequest("Before the walk-through")));

        var pages = await TwiceAsync("project");
        Assert.Contains($"/projects/{ProjectNumber}/items/new", pages);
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
        await TwiceAsync("move", "quoted", "Clarify");
        var round = await TwiceAsync("round", "quoted");
        Assert.Contains($"/projects/{ProjectNumber}/items/{number}/rounds/1/draft", round);
        Assert.Contains($"/projects/{ProjectNumber}/items/{number}/rounds/1/proposal", round);
        await OkAsync(_api.PostAsJsonAsync(
            item + "/rounds/1/no-change-needed", new NoChangeNeededRequest((await GetAsync<WorkItemDto>(item)).RowVersion)));
        await TwiceAsync("move", "quoted", "Develop");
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

        // The sample is a console program, so no build has an address.
        Assert.All(
            await GetAsync<List<DeploymentDto>>($"api/projects/{ProjectNumber}/deployments"),
            build => Assert.Null(build.Url));

        // A command of an earlier step does not take the item back.
        var done = await StateAsync();
        await WalkthroughAsync("move", "quoted", "Develop");
        await WalkthroughAsync("round", "quoted");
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
            state.Add(await _api.GetStringAsync(item + "/rounds"));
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

    /// <summary>
    /// Starts the walk-through, with a stand-in for dabbler that leaves a
    /// repository as dabbler bootstrap does, as far as the scripts look.
    /// </summary>
    private async Task<string> StartAsync(string alsoDo = "")
    {
        await StandInAsync("dabbler", $$"""
            $project, $remote = $args[2], $args[4]
            git -C $project init --quiet
            git -C $project config user.name 'Walk-through test'
            git -C $project config user.email walkthrough@local.test
            git -C $project remote add origin $remote
            $null = New-Item -ItemType Directory "$project/docs/sessions"
            Set-Content "$project/{{PlanFile}}" '### Session 1: Author or import the solution plan'
            Set-Content "$project/.gitignore" .dabbler/
            Set-Content "$project/dabbler.yaml" 'schema_version: 1'
            git -C $project add --all
            git -C $project commit --quiet --message 'Set up Dabbler'
            git -C $project push --quiet --set-upstream origin HEAD
            {{alsoDo}}
            """);
        return await RunAsync("pwsh", StartArguments);
    }

    private string[] StartArguments =>
        ["-NoProfile", "-File", Path.Combine(TrackerRoot, "scripts", "start-walkthrough.ps1"), "-Folder", _folder, "-NoOpen"];

    /// <summary>
    /// The kit's start-tracker.ps1 beside an empty repository of Tracker, and
    /// stand-ins for podman and dotnet that only write down how they were called.
    /// </summary>
    private async Task StandInForTrackerAsync(bool hasDatabase)
    {
        Write("scripts/start-tracker.ps1", File.ReadAllText(
            Path.Combine(TrackerRoot, "samples", "csv-walkthrough", "scripts", "start-tracker.ps1")));
        Write("walkthrough-tracker.txt", _root);
        Directory.CreateDirectory(Path.GetDirectoryName(TrackerSettings)!);
        await File.WriteAllTextAsync(Path.Combine(_root, "docker", "docker-compose.app.yml"), "");
        await StandInAsync("podman", $$"""
            Add-Content '{{CallsFile}}' "podman $args"
            exit ("$args" -like 'volume exists*' ? {{(hasDatabase ? 0 : 1)}} : 0)
            """);
        await StandInAsync("dotnet", $$"""
            Add-Content '{{CallsFile}}' "dotnet $args"
            if ("$args" -eq '--list-sdks') { '10.0.100 [here]' }
            if ("$args" -eq '--list-runtimes') { 'Microsoft.AspNetCore.App 10.0.0 [here]' }
            exit 0
            """);
    }

    private Task<string> StartTrackerAsync() => RunAsync("pwsh", StartTrackerArguments);

    private string[] StartTrackerArguments => ["-NoProfile", "-File", InFolder("scripts/start-tracker.ps1")];

    private string TrackerSettings => Path.Combine(_root, "docker", ".env");

    private string CallsFile => Path.Combine(_root, "calls.txt");

    /// <summary>Puts a script on the PATH, before the program of that name.</summary>
    private Task StandInAsync(string program, string script)
    {
        Directory.CreateDirectory(StandIns);
        return File.WriteAllTextAsync(Path.Combine(StandIns, program + ".ps1"), script);
    }

    private string StandIns => Path.Combine(_root, "stand-ins");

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

    /// <summary>Runs a program in the project, for a minute at most.</summary>
    private async Task<(int ExitCode, string Output)> TryRunAsync(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = Directory.Exists(_folder) ? _folder : _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PATH"] = StandIns + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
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
