using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, with an image and a recording attached.</summary>
public sealed class WalkthroughMediaTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Webm = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x82, 0x84, .. "webm"u8];

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private AttachmentDto _image = null!;
    private AttachmentDto _recording = null!;

    public WalkthroughMediaTests() => _pm = _api.CreateClientFor(TrackerApiFactory.Pm);

    private string Item => $"api/projects/{_api.ProjectA.Id}/items/1";

    public async Task InitializeAsync()
    {
        await CreateItemAsync(_pm, _api.ProjectA);
        _image = await AttachAsync(_pm, Item, "screen.png", Png);
        _recording = await AttachAsync(_pm, Item, "run.webm", Webm);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Publish_StampsEachFileWithItsHash()
    {
        var definition = Form(Image(_image.Id), Video(_recording.Id, _image.Id));
        // A hash that whoever wrote the form put there does not count.
        definition["sections"]![0]!["fields"]![0]!["steps"]![0]!["image"]!["sha256"] = new string('0', 64);

        await AssertOkAsync(await PublishAsync(definition));

        var steps = StepsOf(Published());
        Assert.Equal(_image.Sha256, steps[0]!["image"]!["sha256"]!.ToString());
        Assert.Equal(_recording.Sha256, steps[1]!["video"]!["sha256"]!.ToString());
        Assert.Equal(_image.Sha256, steps[1]!["video"]!["poster"]!["sha256"]!.ToString());
        Assert.Equal($"attachment:{_image.Id}", steps[0]!["image"]!["src"]!.ToString());
    }

    [Fact]
    public async Task Publish_FindsAWalkthroughInATab_AndLeavesOtherAddressesAlone()
    {
        var elsewhere = Image(1);
        elsewhere["image"]!["src"] = "https://example.test/a.png";
        var form = Form(Image(_image.Id), elsewhere);
        var fields = form["sections"]![0]!["fields"]!.DeepClone();
        form["sections"]![0] = new JsonObject
        {
            ["sectionType"] = "tabbed",
            ["tabs"] = new JsonArray(new JsonObject { ["fields"] = fields })
        };

        await AssertOkAsync(await PublishAsync(form));

        var steps = JsonNode.Parse(Published())!["sections"]![0]!["tabs"]![0]!["fields"]![0]!["steps"]!;
        Assert.Equal(_image.Sha256, steps[0]!["image"]!["sha256"]!.ToString());
        Assert.True(JsonNode.DeepEquals(elsewhere, steps[1]));
    }

    [Fact]
    public async Task Publish_TakesAFileOfAComment()
    {
        var response = await _pm.PostAsJsonAsync($"{Item}/comments", new AddCommentRequest("See the picture"));
        response.EnsureSuccessStatusCode();
        var commentId = _api.Business(db => db.Comments.IgnoreQueryFilters().Single().Id);
        var file = await AttachAsync(_pm, $"{Item}/comments/{commentId}", "comment.png", Png);

        await AssertOkAsync(await PublishAsync(Form(Image(file.Id))));
    }

    [Fact]
    public async Task Publish_RefusesAFileOfTheWrongKind()
    {
        var mp4 = Video(_recording.Id, _image.Id);
        mp4["video"]!["contentType"] = "video/mp4";

        Assert.Equal(
            [
                $"The image of the step s1 of the walkthrough tour names attachment:{_recording.Id}, which is video/webm and not an image.",
                $"The video of the step s2 of the walkthrough tour names attachment:{_image.Id}, which is image/png and not the contentType of the step, video/webm.",
                $"The poster of the step s2 of the walkthrough tour names attachment:{_recording.Id}, which is video/webm and not an image.",
                $"The video of the step s3 of the walkthrough tour names attachment:{_recording.Id}, which is video/webm and not the contentType of the step, video/mp4."
            ],
            await RefusalAsync(Form(Image(_recording.Id), Video(_image.Id, _recording.Id), mp4)));
    }

    [Theory]
    [InlineData("attachment:999")]
    [InlineData("attachment:")]
    [InlineData("attachment:-1")]
    [InlineData("attachment:one")]
    public async Task Publish_RefusesANameThatIsNoAttachment(string src)
    {
        var step = Image(1);
        step["image"]!["src"] = src;

        Assert.Equal(
            [$"The image of the step s1 of the walkthrough tour names {src}, which is not an attachment of this project."],
            await RefusalAsync(Form(step)));
    }

    [Fact]
    public async Task Publish_RefusesAFileOfAnotherOrganization_AndOfAnotherProject()
    {
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        await CreateItemAsync(pmInB, _api.ProjectB);
        var inB = await AttachAsync(pmInB, $"api/projects/{_api.ProjectB.Id}/items/1", "secret.png", Png);
        var inOther = await AttachInAnotherProjectAsync();

        Assert.Equal(2, (await RefusalAsync(Form(Image(inB.Id), Image(inOther.Id)))).Length);
    }

    [Fact]
    public async Task Publish_RefusesAFileOfAResponse()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Pm);
        var response = $"api/form-assignments/{assignment.Id}/response";
        (await _pm.PostAsJsonAsync(
            $"{response}/save-draft", new SaveFormResponseRequest(JsonElement.Parse("{}"), null))).EnsureSuccessStatusCode();
        var file = await AttachAsync(_pm, response, "answer.png", Png);

        Assert.Single(await RefusalAsync(Form(Image(file.Id))));
    }

    [Fact]
    public async Task Publish_RefusesAPropertyThatIsThereTwice()
    {
        var error = Assert.Single(await RefusalAsync("""{"formTitle":"A","formTitle":"B","sections":[{"a":1}]}"""));

        Assert.Contains("a property twice", error);
    }

    [Fact]
    public async Task Send_StampsTheFormOfARound_AndRefusesTheSameFiles()
    {
        await OpenRoundWithDraftAsync();

        var refused = await SendAsync(ClarifyForm(Image(999)));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty(_api.Mailer.Sent);

        await AssertOkAsync(await SendAsync(ClarifyForm(Image(_image.Id))));
        Assert.Equal(_image.Sha256, StepsOf(Published())[0]!["image"]!["sha256"]!.ToString());
    }

    [Fact]
    public async Task TheAssignedForm_HasLinksThatOpenTheFiles_AndTheVersionKeepsTheNames()
    {
        await AssertOkAsync(await PublishAsync(Form(Image(_image.Id), Video(_recording.Id, _image.Id))));

        var steps = StepsOf(await AssignedFormAsync());

        Assert.Equal(Png, await OpenAsync(steps[0]!["image"]!));
        Assert.Equal(Webm, await OpenAsync(steps[1]!["video"]!));
        Assert.Equal(Png, await OpenAsync(steps[1]!["video"]!["poster"]!));
        Assert.Equal(_image.Sha256, steps[0]!["image"]!["sha256"]!.ToString());
        Assert.Equal($"attachment:{_image.Id}", StepsOf(Published())[0]!["image"]!["src"]!.ToString());
    }

    [Fact]
    public async Task AFileThatIsGone_GetsALinkThatOpensNothing()
    {
        await AssertOkAsync(await PublishAsync(Form(Image(_image.Id), Video(_recording.Id, _image.Id))));
        _api.Business(db => db.Attachments.IgnoreQueryFilters().Where(a => a.Id == _recording.Id).ExecuteDelete());

        var steps = StepsOf(await AssignedFormAsync());

        await AssertOpensNothingAsync(steps[1]!["video"]!, _recording.Id);
        Assert.Equal(Png, await OpenAsync(steps[0]!["image"]!));
    }

    [Fact]
    public async Task ALink_IsAbsolute_WhereWebIsAtAnHttpsAddress()
    {
        _api.Services.GetRequiredService<IOptions<FormLinkOptions>>().Value.WebBaseUrl = "https://tracker.example.test/";
        await AssertOkAsync(await PublishAsync(Form(Image(_image.Id))));

        var src = StepsOf(await AssignedFormAsync())[0]!["image"]!["src"]!.ToString();

        Assert.StartsWith($"https://tracker.example.test/attachment-links/{_image.Id}?", src);
    }

    [Fact]
    public async Task ThePreview_HasLinks_AndSavesNothing()
    {
        await OpenRoundWithDraftAsync();
        var draft = _api.Business(db => db.RefinementRounds.IgnoreQueryFilters().Single().DraftDefinitionJson);

        var steps = StepsOf(await PreviewAsync(ClarifyForm(Image(_image.Id), Video(_recording.Id, _image.Id))));

        Assert.Equal(Webm, await OpenAsync(steps[1]!["video"]!));
        Assert.Equal(draft, _api.Business(db => db.RefinementRounds.IgnoreQueryFilters().Single().DraftDefinitionJson));
    }

    [Fact]
    public async Task ThePreview_LinksNoFileOfAnotherOrganization_OrProject()
    {
        await OpenRoundWithDraftAsync();
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        await CreateItemAsync(pmInB, _api.ProjectB);
        var inB = await AttachAsync(pmInB, $"api/projects/{_api.ProjectB.Id}/items/1", "secret.png", Png);
        var inOther = await AttachInAnotherProjectAsync();

        var steps = StepsOf(await PreviewAsync(ClarifyForm(Image(inB.Id), Image(inOther.Id))));

        await AssertOpensNothingAsync(steps[0]!["image"]!, inB.Id);
        await AssertOpensNothingAsync(steps[1]!["image"]!, inOther.Id);
    }

    [Fact]
    public async Task ThePreview_IsForAPmOrBa_AndNeedsADefinition()
    {
        await OpenRoundWithDraftAsync();
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var body = new SubmitFormDraftRequest(JsonSerializer.SerializeToElement(Form(Image(_image.Id))));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await developer.PostAsJsonAsync($"{Item}/rounds/1/draft/preview", body)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await _pm.PostAsJsonAsync($"{Item}/rounds/1/draft/preview", new { })).StatusCode);
    }

    /// <summary>The last version published, as the person it is assigned to gets it.</summary>
    private async Task<string> AssignedFormAsync()
    {
        var versionId = _api.Business(db => db.FormVersions.IgnoreQueryFilters().Max(v => v.Id));
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer, versionId);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        return (await developer.GetFromJsonAsync<AssignedFormDto>($"api/form-assignments/{assignment.Id}"))!.DefinitionJson;
    }

    private async Task<string> PreviewAsync(JsonNode definition)
    {
        var response = await _pm.PostAsJsonAsync(
            $"{Item}/rounds/1/draft/preview", new SubmitFormDraftRequest(JsonSerializer.SerializeToElement(definition)));
        await AssertOkAsync(response);
        return (await response.Content.ReadFromJsonAsync<FormDraftDto>())!.Definition!.Value.GetRawText();
    }

    /// <summary>The file behind the src, which is relative to Web, as Web asks the Api for it.</summary>
    private Task<byte[]> OpenAsync(JsonNode medium)
    {
        var src = medium["src"]!.ToString();
        Assert.StartsWith("/attachment-links/", src);
        return _pm.GetByteArrayAsync($"api{src}");
    }

    /// <summary>The renderer takes the address, and the Api has no file there.</summary>
    private async Task AssertOpensNothingAsync(JsonNode medium, int id)
    {
        Assert.Equal($"/attachment-links/{id}", medium["src"]!.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await _pm.GetAsync($"api/attachment-links/{id}")).StatusCode);
    }

    private static JsonObject Image(int id) => new()
    {
        ["title"] = "Open the list",
        ["image"] = new JsonObject { ["src"] = $"attachment:{id}", ["alt"] = "The list" }
    };

    private static JsonObject Video(int id, int posterId) => new()
    {
        ["title"] = "Export it",
        ["video"] = new JsonObject
        {
            ["src"] = $"attachment:{id}",
            ["contentType"] = "video/webm",
            ["description"] = "Someone exports the list",
            ["poster"] = new JsonObject { ["src"] = $"attachment:{posterId}", ["alt"] = "The list" }
        }
    };

    /// <summary>A form whose first field is the walkthrough "tour" of these steps, s1 and on.</summary>
    private static JsonObject Form(params JsonObject[] steps)
    {
        foreach (var (index, step) in steps.Index())
        {
            step["stepId"] = $"s{index + 1}";
        }

        return new JsonObject
        {
            ["formTitle"] = "Export",
            ["sections"] = new JsonArray(new JsonObject
            {
                ["sectionId"] = "main",
                ["sectionType"] = "standard",
                ["fields"] = new JsonArray(new JsonObject
                {
                    ["fieldId"] = "tour",
                    ["fieldLabel"] = "How it works",
                    ["fieldType"] = "walkthrough",
                    ["steps"] = new JsonArray([.. steps])
                })
            })
        };
    }

    /// <summary>As <see cref="Form"/>, with the questions that a Clarify form needs.</summary>
    private static JsonObject ClarifyForm(params JsonObject[] steps)
    {
        var form = Form(steps);
        for (var number = 1; number <= 3; number++)
        {
            form["sections"]![0]!["fields"]!.AsArray().Add((JsonNode)new JsonObject
            {
                ["fieldId"] = $"q{number}",
                ["fieldLabel"] = $"Question {number}?",
                ["fieldType"] = "text"
            });
        }

        return form;
    }

    private static JsonNode StepsOf(string definitionJson) =>
        JsonNode.Parse(definitionJson)!["sections"]![0]!["fields"]![0]!["steps"]!;

    /// <summary>The definition of the last version published.</summary>
    private string Published() =>
        _api.Business(db => db.FormVersions.IgnoreQueryFilters().OrderBy(v => v.Id).Last().DefinitionJson);

    private Task<HttpResponseMessage> PublishAsync(JsonNode definition) => PublishAsync(definition.ToJsonString());

    private async Task<HttpResponseMessage> PublishAsync(string definitionJson)
    {
        var forms = $"api/projects/{_api.ProjectA.Id}/forms";
        var form = await (await _pm.PostAsJsonAsync(forms, new CreateFormRequest("Export")))
            .Content.ReadFromJsonAsync<FormDto>();
        return await _pm.PostAsJsonAsync(
            $"{forms}/{form!.Id}/versions",
            new PublishFormVersionRequest(FormPurpose.Clarify, JsonElement.Parse(definitionJson)));
    }

    private Task<string[]> RefusalAsync(JsonNode definition) => RefusalAsync(definition.ToJsonString());

    /// <summary>Why the form is not published, which leaves no version behind.</summary>
    private async Task<string[]> RefusalAsync(string definitionJson)
    {
        var versions = _api.Business(db => db.FormVersions.IgnoreQueryFilters().Count());

        var response = await PublishAsync(definitionJson);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(versions, _api.Business(db => db.FormVersions.IgnoreQueryFilters().Count()));
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["Definition"];
    }

    private async Task OpenRoundWithDraftAsync()
    {
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;
        await AssertOkAsync(await _pm.PostAsJsonAsync(
            $"{Item}/transition", new TransitionWorkItemRequest(item.RowVersion, WorkItemStage.Clarify, null, "Decided")));
        await AssertOkAsync(await _pm.PostAsJsonAsync(
            $"{Item}/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer], null)));
        await AssertOkAsync(await _pm.PutAsJsonAsync(
            $"{Item}/rounds/1/draft",
            new SubmitFormDraftRequest(JsonSerializer.SerializeToElement(ClarifyForm(Image(_image.Id))))));
    }

    private Task<HttpResponseMessage> SendAsync(JsonNode definition) => _pm.PostAsJsonAsync(
        $"{Item}/rounds/1/send", new SendRoundRequest(JsonSerializer.SerializeToElement(definition)));

    /// <summary>A file of an item in a second project of organization A, which has the same PM.</summary>
    private async Task<AttachmentDto> AttachInAnotherProjectAsync()
    {
        var project = _api.Business(db =>
        {
            var other = new Project { OrganizationId = TrackerApiFactory.OrganizationA, Name = "Other" };
            db.Add(other);
            db.SaveChanges();
            db.Add(new ProjectMember
            {
                OrganizationId = other.OrganizationId,
                ProjectId = other.Id,
                UserId = TrackerApiFactory.Pm,
                Roles = [ProjectRole.PM]
            });
            db.SaveChanges();
            return other;
        });
        await CreateItemAsync(_pm, project);
        return await AttachAsync(_pm, $"api/projects/{project.Id}/items/1", "other.png", Png);
    }

    private static async Task CreateItemAsync(HttpClient client, Project project) =>
        await AssertOkAsync(await client.PostAsJsonAsync(
            $"api/projects/{project.Id}/items",
            new CreateWorkItemRequest(WorkItemType.Requirement, null, "Export", "", "As a file", [])));

    /// <summary>Adds a file to the item, the comment or the response at the address.</summary>
    private static async Task<AttachmentDto> AttachAsync(HttpClient client, string owner, string name, byte[] content)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
        var response = await client.PostAsync($"{owner}/attachments", form);
        await AssertOkAsync(response);
        return (await response.Content.ReadFromJsonAsync<AttachmentDto>())!;
    }

    private static async Task AssertOkAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
