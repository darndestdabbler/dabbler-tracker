using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using Dabbler.Security.Authorization;
using Dabbler.Security.Data;
using Dabbler.Security.Entities;
using Dabbler.Tracker.Api;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Drafting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// The Api hosted in memory, with its business and security databases in
/// SQLite. Organization A has a project with a PM and a developer, and one
/// person who is on no project; organization B has a project with its own PM.
/// </summary>
public sealed class TrackerApiFactory : WebApplicationFactory<CurrentUser>
{
    public const int OrganizationA = 1;
    public const int OrganizationB = 2;

    public const int Pm = 10;
    public const int Developer = 11;
    public const int NotOnTheProject = 12;
    public const int PmInB = 20;
    public const int WithoutOrganization = 30;

    // Each in-memory database lasts as long as its connection is open.
    private readonly SqliteConnection _business = new("DataSource=:memory:");
    private readonly SqliteConnection _security = new("DataSource=:memory:");

    private readonly string _keyDirectory = Directory.CreateTempSubdirectory("tracker-signing-").FullName;
    private readonly string _attachmentDirectory = Directory.CreateTempSubdirectory("tracker-attachments-").FullName;

    public TrackerApiFactory()
    {
        _business.Open();
        _security.Open();

        using var security = CreateSecurityContext();
        security.Database.EnsureCreated();
        security.AddRange(
            new AppOrganization { Id = OrganizationA, Key = "a", Name = "Organization A" },
            new AppOrganization { Id = OrganizationB, Key = "b", Name = "Organization B" },
            User(Pm, "pm", OrganizationA),
            User(Developer, "developer", OrganizationA),
            User(NotOnTheProject, "other", OrganizationA),
            User(PmInB, "pm-in-b", OrganizationB),
            User(WithoutOrganization, "nowhere", organizationId: null));
        security.SaveChanges();

        ProjectA = new Project { OrganizationId = OrganizationA, Name = "Project A" };
        ProjectB = new Project { OrganizationId = OrganizationB, Name = "Project B" };
        Business(db =>
        {
            db.Database.EnsureCreated();
            db.AddRange(ProjectA, ProjectB);
            db.SaveChanges();
            db.AddRange(
                Member(ProjectA, Pm, ProjectRole.PM),
                Member(ProjectA, Developer, ProjectRole.Developer),
                Member(ProjectB, PmInB, ProjectRole.PM));
            return db.SaveChanges();
        });
    }

    public Project ProjectA { get; }

    public Project ProjectB { get; }

    /// <summary>The form links the Api mailed.</summary>
    public SentFormLinks Mailer { get; } = new();

    /// <summary>The other mail the Api sent.</summary>
    public SentNotifications Notifications { get; } = new();

    /// <summary>Drafts in place of the Claude API.</summary>
    public FakeFormDrafter Drafter { get; } = new();

    /// <summary>Proposes revisions in place of the Claude API.</summary>
    public FakeRevisionSynthesizer Synthesizer { get; } = new();

    /// <summary>The stored bytes of attachments, as paths such as "1/0f8f...".</summary>
    public List<string> StoredFiles() => Directory
        .GetFiles(_attachmentDirectory, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(_attachmentDirectory, file).Replace('\\', '/'))
        .ToList();

    /// <summary>A client whose requests carry what Web sends for this user.</summary>
    public HttpClient CreateClientFor(int userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Services.GetRequiredService<IConfiguration>()["DabblerSecurity:InternalApiKey"]);
        client.DefaultRequestHeaders.Add("X-App-User-Id", userId.ToString());
        return client;
    }

    /// <summary>
    /// Reads or writes the business database with no user. Its queries need
    /// IgnoreQueryFilters.
    /// </summary>
    public T Business<T>(Func<TrackerDbContext, T> use)
    {
        using var scope = Services.CreateScope();
        return use(scope.ServiceProvider.GetRequiredService<TrackerDbContext>());
    }

    public void MakeSystemAdmin(int userId) => Security(security =>
    {
        var role = security.AppRoles.SingleOrDefault(r => r.Name == BakedInRoles.SystemAdmin)
            ?? security.Add(new AppRole { Name = BakedInRoles.SystemAdmin, Description = "All" }).Entity;
        security.Add(new AppUserRole { UserId = userId, Role = role });
        return security.SaveChanges();
    });

    /// <summary>Replaces everyone who is on Project A.</summary>
    public void StaffProjectA(params (int UserId, ProjectRole Role)[] members) => Business(db =>
    {
        db.ProjectMembers.IgnoreQueryFilters().Where(m => m.ProjectId == ProjectA.Id).ExecuteDelete();
        db.AddRange(members.Select(m => Member(ProjectA, m.UserId, m.Role)));
        return db.SaveChanges();
    });

    public Task ArchiveProjectAAsync() => PostAsPmAsync("archive");

    public Task RestoreProjectAAsync() => PostAsPmAsync("restore");

    /// <summary>
    /// Sends a change while Project A is archived, which is refused with the
    /// reason and stores nothing, and again once it is restored, which is taken.
    /// </summary>
    public async Task AssertRefusedUntilRestoredAsync(
        Func<Task<HttpResponseMessage>> change, Action assertNothingStored)
    {
        await ArchiveProjectAAsync();
        var refused = await change();
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("archived", (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        assertNothingStored();

        await RestoreProjectAAsync();
        var taken = await change();
        Assert.True(taken.IsSuccessStatusCode, await taken.Content.ReadAsStringAsync());
    }

    private async Task PostAsPmAsync(string action)
    {
        using var pm = CreateClientFor(Pm);
        (await pm.PostAsync($"api/projects/{ProjectA.Id}/{action}", null)).EnsureSuccessStatusCode();
    }

    /// <summary>As <see cref="Business"/>, for Dabbler.Security's database.</summary>
    public T Security<T>(Func<DabblerSecurityDbContext, T> use)
    {
        using var security = CreateSecurityContext();
        return use(security);
    }

    /// <summary>A form with one required field, and a section whose rows each need an address.</summary>
    public const string FormWithRules = """
        {
          "formTitle": "Contact",
          "sections": [
            { "sectionId": "about", "sectionTitle": "About you", "sectionType": "standard", "fields": [
              { "fieldId": "name", "fieldLabel": "Full name", "fieldType": "text", "required": true } ] },
            { "sectionId": "references", "sectionTitle": "References", "sectionType": "repeating", "fields": [
              { "fieldId": "email", "fieldLabel": "Email", "fieldType": "email", "required": true } ] }
          ]
        }
        """;

    /// <summary>Asks someone to fill in a form version, or a new form of the project.</summary>
    public FormAssignment AssignForm(
        Project project,
        int userId,
        int? versionId = null,
        string definitionJson = """{"formTitle":"Feedback","sections":[{"name":"a"}]}""") => Business(db =>
    {
        if (versionId is null)
        {
            var form = new FormDefinition
            {
                OrganizationId = project.OrganizationId,
                ProjectId = project.Id,
                Name = "Feedback"
            };
            db.Add(form);
            db.SaveChanges();

            using var definition = JsonDocument.Parse(definitionJson);
            var version = FormVersion.Publish(
                form, 1, FormPurpose.Clarify, definition.RootElement, Pm, DateTime.UtcNow, out _)!;
            db.Add(version);
            db.SaveChanges();
            versionId = version.Id;
        }

        var assignment = new FormAssignment
        {
            OrganizationId = project.OrganizationId,
            FormVersionId = versionId.Value,
            UserId = userId,
            AssignedByUserId = Pm,
            AssignedAtUtc = DateTime.UtcNow
        };
        db.Add(assignment);
        db.SaveChanges();
        return assignment;
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("Signing:KeyDirectory", _keyDirectory)
            .UseSetting("Attachments:Directory", _attachmentDirectory)
            .ConfigureTestServices(services =>
        {
            var options = new DbContextOptionsBuilder<TrackerDbContext>().UseSqlite(_business).Options;
            services.AddScoped(provider =>
                ActivatorUtilities.CreateInstance<TrackerDbContext>(provider, options));
            services.AddScoped(_ => CreateSecurityContext());
            services.AddSingleton<IFormLinkMailer>(Mailer);
            services.AddSingleton<IMailer>(Notifications);
            services.AddSingleton<IFormDrafter>(Drafter);
            services.AddSingleton<IRevisionSynthesizer>(Synthesizer);
        });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _business.Dispose();
        _security.Dispose();
        foreach (var directory in new[] { _keyDirectory, _attachmentDirectory })
        {
            if (disposing && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>For what is given a context to keep; <see cref="Security"/> is enough otherwise.</summary>
    public DabblerSecurityDbContext CreateSecurityContext(params IInterceptor[] interceptors) => new SqliteSecurityDbContext(
        new DbContextOptionsBuilder<DabblerSecurityDbContext>()
            .UseSqlite(_security).AddInterceptors(interceptors).Options);

    private static AppUser User(int id, string name, int? organizationId) => new()
    {
        Id = id,
        Email = $"{name}@example.test",
        DisplayName = name,
        IsProvisioned = true,
        IsActive = true,
        OrganizationMemberships = organizationId is { } organization
            ? [new AppUserOrganizationMembership { OrganizationId = organization, IsActive = true, IsDefault = true }]
            : []
    };

    private static ProjectMember Member(Project project, int userId, ProjectRole role) => new()
    {
        OrganizationId = project.OrganizationId,
        ProjectId = project.Id,
        UserId = userId,
        Roles = [role]
    };

    /// <summary>Keeps each form link in place of mailing it.</summary>
    public sealed class SentFormLinks : IFormLinkMailer
    {
        public List<(string Email, string Url)> Sent { get; } = [];

        /// <summary>The addresses that the mail server does not take.</summary>
        public HashSet<string> Failing { get; } = [];

        public string LastToken => new Uri(Sent[^1].Url).Fragment[1..];

        public Task SendAsync(
            string email, string formName, string url, DateTime expiresAtUtc, CancellationToken ct)
        {
            if (Failing.Contains(email))
            {
                throw new SmtpException("The mailbox is not available.");
            }

            Sent.Add((email, url));
            return Task.CompletedTask;
        }
    }

    /// <summary>Keeps each notification in place of mailing it.</summary>
    public sealed class SentNotifications : IMailer
    {
        public List<(string Email, string Subject, string Html)> Sent { get; } = [];

        /// <summary>The addresses that the mail server does not take.</summary>
        public HashSet<string> Failing { get; } = [];

        public Task SendAsync(string email, string subject, string html, CancellationToken ct)
        {
            if (Failing.Contains(email))
            {
                throw new SmtpException("The mailbox is not available.");
            }

            Sent.Add((email, subject, html));
            return Task.CompletedTask;
        }
    }

    /// <summary>Answers with a set draft, and keeps what it was asked.</summary>
    public sealed class FakeFormDrafter : IFormDrafter
    {
        public List<FormDraftRequest> Requests { get; } = [];

        public FormDraft Draft { get; set; } = new(null, "No draft was set.");

        /// <summary>Runs while the draft is being made.</summary>
        public Action Meanwhile { get; set; } = () => { };

        public Task<FormDraft> DraftAsync(FormDraftRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            Meanwhile();
            return Task.FromResult(Draft);
        }
    }

    /// <summary>Answers with a set synthesis, and keeps what it was asked.</summary>
    public sealed class FakeRevisionSynthesizer : IRevisionSynthesizer
    {
        public List<RevisionRequest> Requests { get; } = [];

        /// <summary>Makes the answer. It can also do what happens in the meantime.</summary>
        public Func<RevisionRequest, RevisionSynthesis> Synthesize { get; set; } =
            _ => new(null, "No synthesis was set.");

        public Task<RevisionSynthesis> SynthesizeAsync(RevisionRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Synthesize(request));
        }
    }

    /// <summary>
    /// Dabbler.Security's model without its temporal period columns, which
    /// SQL Server fills in and SQLite would find missing.
    /// </summary>
    private sealed class SqliteSecurityDbContext(DbContextOptions<DabblerSecurityDbContext> options)
        : DabblerSecurityDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => e.IsTemporal()))
            {
                var period = new[] { entity.GetPeriodStartPropertyName()!, entity.GetPeriodEndPropertyName()! };
                entity.SetIsTemporal(false);
                foreach (var name in period)
                {
                    entity.RemoveProperty(name);
                }
            }
        }
    }
}
