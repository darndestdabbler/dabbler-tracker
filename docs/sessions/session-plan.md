# Session plan

> **Purpose:** the numbered sessions this repository runs, in order. The
> first two set the work up; everything after them is the work.
> **Workflow:** Full

---

## Sessions

### Session 1: Author or import the solution plan

1. Register.
2. Read what this repository holds.
   The brief is the prompt this session was started with, or
   `docs/planning/brief.md`. The plan's substance is the person's: do
   not search neighbouring directories for one, and do not draft one
   from the folder name or the code.
3. In one message, ask the person
   who started the session what the repository and the brief do not
   already answer:
   - **The purpose:** what the work is for, and what it should produce.
   - **The general direction:** new work or work on something that
     exists, the approach, and any technology they prefer.
   - **The major constraints:** for example, that all communication
     with the database goes through an API layer.
   - **The main guidance:** documents to read -- written requirements,
     a sample architecture, an example of the document wanted --
     standards or online guidance to follow, and anything to research
     first.

   Take the answer in whatever form it comes: a paragraph, a list, a
   pasted document. Ask a follow-up only where the purpose calls for it,
   and a few at most: these questions are not a checklist to complete.
   What they did not say is recorded as not said, for a later session
   to settle. With no brief at all, that one message is how the brief is
   asked for: declare `docs/planning/brief.md` as the first step's file
   in the work plan, and write their answer to it when that step is
   asked for.
4. Then create — or import — `docs/planning/solution-plan.md`: the
   purpose and the direction, stated so a reader can act on them; the
   constraints, in their words; the guidance, and what you took from
   each document you read; what the repository holds today; and the
   areas of work with their key deliverables, each scoped to a handful
   of focused AI sessions. A plan that already records a *Production
   split* keeps it, as a constraint they stated. A repository that
   already has `docs/planning/project-plan.md` amends that file instead.

The framework then verifies the work cross-provider, runs the suites as
the run of record and closes the session. These are the framework's,
not steps to plan.

This session writes the plan and nothing else: it creates, edits or
deletes no code, project, build file, test, `dabbler.yaml` suite or
packaging.

**Creates:** `docs/planning/solution-plan.md`. A later revision is just
another plan session that amends the same file.

### Session 2: Propose the structure, then break the plan into numbered sessions

1. Register.
2. Read `docs/planning/solution-plan.md` (or `docs/planning/project-plan.md`
   where that is the file this repository keeps its plan in).
   The plan's constraints are the person's, in their words, and the work
   follows them. An architecture test is planned only for a constraint the
   person said, in so many words, is hard: do not ask whether one is, and
   do not infer it from an example. No session plans a refactor towards a
   constraint the person did not ask for, and none refuses work because
   existing code breaks one.
3. Where the plan builds new software, propose its structure in the plan
   before listing sessions: the projects or modules, what each is for,
   the contract each exposes (what must be true going in, what is
   guaranteed coming out, how it fails), the dependency direction, and
   how each is handed over, with the standard command for its form
   -- for .NET an IIS site package (`dotnet publish`) or a Windows Service
   (a Worker Service published for a service host); for Java a runnable jar
   or a war (`mvn package` writing into `{output}`, which `packaging.pack`
   requires -- say through a property the POM's jar or war plugin takes as
   its output directory, `-Dhandoff.dir={output}`) or an image (Spring
   Boot's `build-image`); for the database a SQL migration script
   (`dotnet ef migrations script --idempotent`). The real form is produced
   later, and a tutorial produces the easiest one to test.
   One module is a fine answer, and most small solutions are one. Where a
   cut is not obvious, give more than one candidate in plain language,
   recommend one and say why. Each module is a project: a `.csproj`
   listed in the root solution file for .NET, or a Maven module listed in
   the parent `pom.xml`, each reaching a sibling by project reference --
   a `<ProjectReference>`, or a dependency at `${project.version}`. A
   document, a script or a website is given no skeleton, no modules and
   no packaging session.
4. Break the plan into numbered sessions appended to this file. Each
   session is a focused unit of
   work one AI coding session can complete: one
   `### Session <N>: <title>` heading, and its steps as a top-level
   ordered list. Step 1 registers the session and the rest are the
   work: cross-provider verification, the run of record and the close
   are the framework's, never steps to plan. Never
   write a step that says "run the tests" without saying which run it
   means. Order sessions so earlier ones unblock later ones — a module
   before the modules that depend on it — and keep at most ~3 work steps
   per session.

   Where the plan builds new software,
   the first numbered session is the skeleton. For .NET it writes the
   solution file and every project the plan names, with their
   references; for Maven or Gradle, the parent build and every module.
   Either way it declares the test suite in `dabbler.yaml` under
   `testing.suites`, even before any tests exist -- a suite that covers
   the whole repository (`covers: ["."]`) is `expensive: true` -- with
   a hang limit in its command --
   `dotnet test --blame-hang-timeout 5m`, or Surefire's
   `forkedProcessTimeoutInSeconds` -- so every later run inherits it.
   Later sessions fill the modules in and never re-create what the
   skeleton made.

   Packaging and releases are sessions of their own. Where the structure
   says how parts are handed over, plan one packaging session -- early,
   with project files only, or later -- that writes the `packaging:` block in
   `dabbler.yaml` and does nothing else; its check is `dabbler packaging
   --rehearse`, which runs the pack and pushes nothing. A release is a
   session with no steps, headed `### Session <N>: Release <version> (release:
   <version>)`; propose its version -- patch, minor or major by what the
   sessions it releases change -- for the person to approve with the plan.

The framework then verifies the work cross-provider, runs the suites as
the run of record and closes the session. These are the framework's,
not steps to plan.

This session writes the plan and nothing else: it creates, edits or
deletes no code, project, build file, test, `dabbler.yaml` suite or
packaging.

**Creates:** the numbered session list the rest of this repository runs,
starting, where new software is built, with the skeleton session.

> Do NOT hand-author `sessions.json`. The first `session start`
> bootstraps it from this plan — state files are the writers' job.

### Session 3: Skeleton — the solution, its projects and the test suite

1. Register.
2. Scaffold the solution with `dotnet new dabbler-app -n Dabbler.Tracker`
   on the current `Dabbler.*` packages from nuget.org, keeping the Web,
   Api, Shared and test projects it makes where *Structure* in
   `docs/planning/solution-plan.md` puts them. Add the class libraries
   `src/Dabbler.Tracker.Domain` and `src/Dabbler.Tracker.Drafting`, and
   an empty Playwright project `tests/Dabbler.Tracker.EndToEnd`, all
   listed in the root solution file.
3. Wire the `<ProjectReference>`s exactly as *Structure*'s dependency
   direction says: Web to Shared; Api to Shared, Domain and Drafting;
   Drafting to Domain; `Dabbler.Tracker.Tests` to every `src` project.
   Its check is `dotnet build` of the solution.
4. Declare the test suite in `dabbler.yaml` under `testing.suites`: name
   `tracker`, command `dotnet test
   tests/Dabbler.Tracker.Tests/Dabbler.Tracker.Tests.csproj
   --blame-hang-timeout 5m`, `covers: ["."]`, `expensive: true`,
   `test_roots: [tests]`, `test_glob: "*Tests.cs"`. The browser tests get
   their own suite in session 4, when the first one exists.

### Session 4: Remove the template's samples; sign-in end to end

1. Register.
2. Clear the known vulnerability the skeleton restores. `Dabbler.Tracker.Tests`
   gets `Microsoft.Extensions.Validation` 10.0.15, flagged high severity
   (NU1903, GHSA-rqwp-67g9-2w53), through `bunit` and
   `Dabbler.Platform.Stubs` by way of `Microsoft.AspNetCore.Components.Web`.
   The Web and Api projects take it from the shared framework instead and
   are not flagged. Pin the patched 10.0.16 with a direct
   `<PackageReference>` in `Dabbler.Tracker.Tests.csproj`, with a comment
   saying it can go once the packages that bring it in reach 10.0.16 or
   later. Its check is `dotnet build Dabbler.Tracker.slnx
   -p:WarningsAsErrors=NU1903`, which fails while the flagged version is
   restored. (`dotnet list package --vulnerable` exits 0 even when it
   finds one, so it proves nothing as a check.)
3. Remove the template's samples: Web's sample `AppDbContext` (Web holds
   no business `DbContext`), and the sample pages, endpoints and
   entities, with the tests that covered them.
4. Configure `Dabbler.Security` sign-in by magic link or 6-digit code in
   Web and Api, with Mailpit from the compose stack, and Web calling the
   Api with `X-Internal-Api-Key` and `UserIdentityHandler`. Add tests in
   `Dabbler.Tracker.Tests`: the Api refuses a request without the key
   (401), and a bUnit test shows a signed-out user sent to the login page.
5. Write the first Playwright test in `Dabbler.Tracker.EndToEnd` (signing
   in with the code read from Mailpit, using `Dabbler.Testing.Blazor`),
   and declare its suite in `dabbler.yaml`: name `e2e`, command `dotnet
   test tests/Dabbler.Tracker.EndToEnd/Dabbler.Tracker.EndToEnd.csproj
   --blame-hang-timeout 10m`, covering `src` and
   `tests/Dabbler.Tracker.EndToEnd`, `expensive: true`.

### Session 5: Port signing and form-definition validation into Domain

1. Register.
2. Port form-portal's `CanonicalJson` and ECDSA signature service into
   `Dabbler.Tracker.Domain`, renamed to the `Dabbler.Tracker.*`
   namespace, with their tests carried into `Dabbler.Tracker.Tests` as
   `CanonicalJsonTests.cs` and `SignatureServiceTests.cs` (a signature
   verifies only over the exact canonical JSON it signed).
3. Port form-portal's form-definition validation into Domain, with its
   tests as `FormDefinitionValidatorTests.cs`.

### Session 6: Sign strings the way JSON.stringify writes them

1. Register.
2. Change `CanonicalJson` in `Dabbler.Tracker.Domain` so strings and
   property names carry only the escapes `JSON.stringify` writes: `\"`,
   `\\`, `\b`, `\t`, `\n`, `\f`, `\r`, and lowercase `\u00xx` for the other
   control characters. Every other character, emoji included, is written
   as itself. Today .NET's encoder escapes emoji and some other
   characters, and writes its hex in uppercase, so form-portal's offline
   verifier page would rebuild different bytes and report a valid
   signature as invalid. Do it before session 13 signs the first real
   submission: changing it later invalidates existing signatures over
   such text. Number text and key order stay as they are.
3. Update `CanonicalJsonTests.cs`: the emoji case now expects the emoji
   itself, with new cases for a control character whose hex has a letter
   (`\u001f`), U+007F, U+2028 and an emoji in a property name.

### Session 7: The pinned renderer, its host page and the bridge

1. Register.
2. Read form-portal's `renderer-coupling.md`. Ask the person which
   tagged html-json-form-app release to pin first (*Not said*), then
   write `scripts/refresh-renderer.ps1`, which copies that tag's
   `index.html` into `src/Dabbler.Tracker.Web/wwwroot/renderer/`, and run
   it once to commit the pinned copy.
3. Port the renderer host page and the `postMessage` bridge (protocol
   version 1) into Web, with bUnit tests as `RendererHostTests.cs` and
   bridge message tests as `RendererBridgeTests.cs`.

### Session 8: The business DbContext, tenant scoping and the first migration

1. Register.
2. Add `TrackerDbContext` in Api on SQL Server, with the platform's
   standard entity shape (`OrganizationId` on every business row) and
   `Dabbler.Security`'s org-scope filter; add `Project` and
   `ProjectMember` (User, Project, Roles[]) to Domain and map them; add
   `dotnet-ef` as a local tool and create the first migration.
3. Add the SQLite test fixture that seeds two organizations, and
   `TrackerDbContextTests.cs` proving a query in one organization never
   returns the other's projects or members.

### Session 9: The compose stack runs under Podman

1. Register.
2. Fix the images and the app stack. The Api's `Dockerfile` copies
   `nuget.config`, and the project files and source of every project the
   Api references (Shared, Domain, Drafting): today it copies only Shared
   and the Api, so the build fails. Web's `Dockerfile` copies Shared too.
   In `docker/docker-compose.app.yml`, Web listens on 5010 inside its
   container as well as outside, because the login page posts to its own
   browser address; `Services__WebSelfBaseUrl`, which nothing reads, goes;
   and `Testing__ActionTracking__Enabled` is `true`, which the browser
   tests need. Checks: `podman build` of each image. Before reporting,
   bring the whole stack up with `podman compose` and pass the browser
   tests against it.
3. Change the compose files' comments and the README's container commands
   to `podman`, with `--wait` on `up`, and `127.0.0.1,1433` in place of
   `localhost,1433` for reaching the stack's SQL Server from the host,
   which times out under Podman on Windows. Say in the README that the
   Api's migration is applied to the stack's database.

### Session 10: Projects and members

1. Register.
2. Add the Api's project and member actions (create, rename, archive a
   project; add, change roles of, remove a member), scaffolded with
   `Dabbler.CrudSlice` where it fits, with `OrganizationId` set from the
   project and only a project's PM managing its members. Tests in
   `ProjectsControllerTests.cs` and `ProjectMembersControllerTests.cs`,
   including 404 for another organization's project and 403 for a member
   without the role.
3. Add the Web pages for projects and members, with bUnit tests as
   `ProjectsPageTests.cs`.

### Session 11: Form definitions, versions and assignments

1. Register.
2. Add `FormDefinition`, `FormVersion` (`Purpose` = Intake, Clarify or
   Verify; a published version cannot be edited) and `FormAssignment`
   (one person, one form version, optionally an item and its base
   revision) to Domain, map them, and add a migration. Domain tests in
   `FormVersionTests.cs`.
3. Add the Api actions to create a definition, publish a version (it
   must pass the form-definition validation from session 5) and assign
   it, with tests in `FormsControllerTests.cs` and
   `FormAssignmentsControllerTests.cs`.

### Session 12: Form links with POST redemption and the 6-digit code

1. Register.
2. Add form links in Api: random tokens stored only as hashes, scoped to
   one assignment, user and project, valid for a configurable 7 to 14
   days, reusable within that window, rate-limited on issue and redeem,
   and kept out of logs, referrers and later URLs. Tests in
   `FormLinkServiceTests.cs`.
3. Add the Web landing page that waits for an explicit POST (opening a
   link never uses it up), asks for the 6-digit code through
   `Dabbler.Security`'s code flow, offers "Not you? Request your own
   link", and grants a session limited to that one assignment. Tests in
   `FormLinkRedemptionTests.cs`, including a forwarded link refused
   without the code.

### Session 13: Drafts, signed submission and the purge job

1. Register.
2. Add `FormResponse` to Domain and map it: `DataJson` stored as
   character data, the searchable metadata in its own columns (form id
   and version, project, item, submitter user and email, status, saved
   and submitted times, `Signature`, `KeyId`), and a migration. Port
   form-portal's drafts and their purge job. Tests in
   `FormResponseTests.cs` and `DraftPurgeJobTests.cs`.
3. Add the Api save-draft and submit actions (submit signs the response
   and makes it read-only) and wire the renderer host page to them.
   Tests in `FormResponsesControllerTests.cs`.

*Before session 14, html-json-form-app runs its own two sessions (§9 of
the solution plan: the optional `assignment` block and the DOM-free
validation core) and tags a release. Those sessions are that
repository's, not this one's.*

### Session 14: Server-side validation with Jint, and the assignment block

1. Register.
2. Refresh the pinned renderer to the html-json-form-app release with
   the validation core, using `scripts/refresh-renderer.ps1`. Link the
   pinned file into Api as an embedded resource (*Structure*, cut (a)),
   extract the validation block and run it with Jint on every submit;
   a failure returns 400 with the field errors. Tests in
   `FormValidatorTests.cs`.
3. Add the parity suite as `ValidationParityTests.cs`: form-and-answer
   cases that must give the same verdict in the renderer's JavaScript
   and under Jint.
4. Stamp the `assignment` block (`projectId`, `assignmentId`, `formId`,
   `formVersion`, `issuedTo`) into each copy the Api serves, treated as
   information and never as authority. Tests in
   `AssignmentStampTests.cs`.

### Session 15: Work items and revisions

1. Register.
2. Add `WorkItem` (Requirement, Issue or Task; number per project, such
   as REQ-12 and ISS-40; `PriorityRank` ordered separately for
   requirements and issues; `Tags`, a set of short labels normalized to
   lower case and scoped to the item's project; `RowVersion`) and
   `WorkItemRevision` (saved revisions cannot be edited; acceptance
   criteria with stable ids) to Domain, map them, and add a migration.
   Tags belong to the item, not to a revision. Tests in
   `WorkItemTests.cs` and `WorkItemRevisionTests.cs`.
3. Add the Api's *create item* and *edit draft item* actions, a *set
   tags* action, and the item read endpoints, with tests in
   `WorkItemsControllerTests.cs`, including 409 on a stale `RowVersion`.
4. Port Markdown rendering from `D:\Projects\issue-tracking-with-ai` into
   Web, renamed to the `Dabbler.Tracker.*` namespace: `MarkdownService`
   (Markdig, with raw HTML disabled), `MarkdownRenderer.razor`, and
   `MarkdownViewerDialog.razor`, with long text cut short behind a "View
   full" dialog. Carry its tests over as `MarkdownServiceTests.cs`,
   including one proving raw HTML in the text is escaped, and add bUnit
   tests in `MarkdownRendererTests.cs`. Every later page that shows a
   specification or a comment renders it with this component.

### Session 16: The pipeline and its history

1. Register.
2. Add the pipeline to Domain: Backlog → Clarify → Develop → Verify →
   Deploy → Done, Closed with its resolutions, Blocked as a flag,
   Deferred as a second flag (parked on purpose, with a reason; the item
   keeps its stage and cannot change stage until it is resumed),
   backward moves with a reason (back to Clarify marks earlier approvals
   stale), the fast track, the Task stages, and the Backlog → Clarify
   gate. The gates that need later increments are added there. Tests in
   `PipelineTests.cs`.
3. Add the Api's *transition item*, *defer item* and *resume item*
   actions (a PM or BA defers and resumes), and `WorkItemEvent`, the
   append-only history the user sees. Each event carries a `Kind`
   (created, transitioned, blocked, unblocked, deferred, resumed, with
   later sessions adding theirs), who did it, when, and the reason. Tests
   in `WorkItemTransitionsTests.cs`.

### Session 17: The board and the list

1. Register.
2. Add the Api's item queries with `Dabbler.Api.Querying`: "My
   submissions", type, stage, priority, and tags (an item matches only
   when it carries every tag asked for). Deferred items are left out
   unless the query asks for them. Tests in `WorkItemQueriesTests.cs`.
3. Add the Web board (one column per stage, Blocked and the tags shown
   on the card, Deferred items hidden behind a "Show deferred" switch)
   and list with `DeclarativeFilterPanel`, and the item page with its
   specification rendered as Markdown, its tags and its history. bUnit
   tests in `BoardPageTests.cs` and `ItemPageTests.cs`.

### Session 18: Intake and attachments

1. Register.
2. Add `Attachment` (metadata in the database with SHA-256, MIME type and
   size limits; bytes behind an `IAttachmentStore` with a file-system
   implementation, since the production store is *Not said*), linked to
   an item, a comment or a response, and stored under the organization
   id. Tests in `AttachmentsControllerTests.cs`, including no download
   across organizations.
3. Add the intake page: submit an issue or a requirement, paste or upload
   a screenshot, attach an intake form's JSON. bUnit tests in
   `IntakePageTests.cs`.

### Session 19: Comments, item links and PII deletion

1. Register.
2. Add `Comment` and `ItemLink` (duplicates, relates-to, blocks) with
   their Api actions and a migration. A comment can carry attachments:
   `Attachment` gets its link to a comment here. Tests in
   `CommentsControllerTests.cs` and `ItemLinksControllerTests.cs`.
3. Add the directed question and the timeline. A comment may be
   addressed to one member of the item's project, which makes it a
   question; that person's first reply answers it (`AnsweredAt`). A
   question gates no stage move and changes nothing on the item: it is
   the light way to ask one person one thing, where a Clarify form would
   be too much. Add a "Questions for me" filter to the list. Replace the
   item page's history with one timeline that merges comments and
   `WorkItemEvent`s in time order, each entry labelled with its kind
   (comment, question, answer, or the event's `Kind`), served by one Api
   read endpoint. Comment text is rendered as Markdown. Tests in
   `DirectedQuestionsTests.cs` and `ItemTimelineTests.cs`, with the
   bUnit tests in `ItemPageTests.cs` updated.
4. Port form-portal's PII deletion as a dedicated Api action. Tests in
   `PiiDeletionTests.cs`.

### Session 20: Refinement rounds

1. Register.
2. Add `RefinementRound` to Domain (`Kind`, base revision, assignments
   and responses, proposed revision, `Outcome`, decided by and at), map
   it, and add a migration; the round-cap warning asks for a reason to
   open a third round on one item. Tests in `RefinementRoundTests.cs`.
3. Add the Api's *request clarification* action (pick the recipients)
   and the item page's rounds panel. Tests in
   `RefinementRoundsControllerTests.cs`.

### Session 21: AI form drafting

1. Register.
2. Implement `IFormDrafter` in Drafting over the Claude API, with the
   latest Claude model (Q3) and its key in an environment variable:
   3 to 7 questions, guesses flagged `requiresHumanReview`, answers and
   attachments passed as untrusted data, and the output checked by the
   form-definition validation before it is returned. Tests in
   `ClaudeFormDrafterTests.cs` against a fake HTTP handler, never the
   real API.
3. Add the Api's drafting action, and the action an outside agent uses
   to submit its own draft with no key in the app. Tests in
   `DraftingControllerTests.cs`, with a fake `IFormDrafter`.

### Session 22: Review and send

1. Register.
2. Add the Web page where a PM or BA reviews and edits a draft form,
   with bUnit tests in `ReviewDraftPageTests.cs`.
3. Add the Api's *send* action: publish the `FormVersion`, create one
   `FormAssignment` per recipient pinned to the base revision, and email
   each a form link. Tests in `SendRoundTests.cs`.

### Session 23: Proposed revisions and approval

1. Register.
2. Implement `IRevisionSynthesizer` in Drafting: the base revision plus
   the answers into a proposed revision, each change linked to the
   answer behind it, built against the newer revision when the item
   changed meanwhile. Tests in `ClaudeRevisionSynthesizerTests.cs` with
   a fake HTTP handler.
3. Add the Web diff page and the Api's *approve revision* action
   (approve, approve with edits, no change needed), and the Clarify →
   Develop gate. Tests in `ApproveRevisionTests.cs` and
   `ProposedRevisionPageTests.cs`.

### Session 24: Spec packs and development runs

1. Register.
2. Add the spec pack export (JSON plus Markdown, pinned to a revision,
   with a correlation id and signed attachment links). Tests in
   `SpecPackExporterTests.cs`.
3. Add `DevelopmentRun` (repo, session numbers, a stable run id,
   outcome, verdict summary, branch, commits, change summary) with its
   manual import action and a migration. Tests in
   `DevelopmentRunsControllerTests.cs`.

### Session 25: Deployments and their gates

1. Register.
2. Add `Deployment` (environment, URL, build version, commit SHA,
   deployed at) with its *record deployment* action and a migration.
   Tests in `DeploymentsControllerTests.cs`.
3. Add the Develop → Verify and Deploy → Done gates to the pipeline.
   Tests added to `PipelineTests.cs`.

### Session 26: Testing forms

1. Register.
2. Draft a testing form from the revision's acceptance criteria and the
   run's change summary: Pass / Fail / Change request per criterion, a
   screenshot and notes required only on Fail or Change request
   (`visibleWhen`). Tests in `TestingFormDrafterTests.cs`.
3. Pin each testing assignment to a Deployment, so a later Deployment
   never inherits an earlier sign-off. Tests in
   `TestingAssignmentsTests.cs`.

### Session 27: Sign-off and the MVP loop

1. Register.
2. Add sign-off handling: a Fail sends the item back to Develop or
   splits a linked Issue, a Change request opens a Clarify round, and the
   Verify → Deploy gate. Tests in `SignOffTests.cs`.
3. Add a Playwright test in `Dabbler.Tracker.EndToEnd`, as
   `MvpLoopTests.cs`: one requirement from intake to Done, with one failed
   testing round that goes back to Develop.

### Session 28: The hand-over script

1. Register.
2. Write `scripts/handover.ps1`, which takes an output folder and a
   version and runs the three standard commands from *Structure*'s
   hand-over table: `dotnet publish` for Web and for Api, and `dotnet ef
   migrations script --idempotent` for the database. Its check runs it
   into a scratch folder and confirms the three outputs.

### Session 29: Packaging

1. Register.
2. Ask the person for the feed (*Not said*: a folder on disk takes no
   credential), then write the `packaging:` block in `dabbler.yaml`:
   `pack` runs `scripts/handover.ps1` with `{output}` and `{version}`,
   and `push` names that feed. Nothing else changes. Its check is
   `dabbler packaging --rehearse`.

The release versions are proposals for the person to approve with this
plan. 0.1.0 is the first release, at the MVP (increments 0 to 4), and
stays below 1.0 until the MVP proof in §12 of the solution plan has run
on real items. 0.2.0 (session 34) is a minor release: increment 5 adds
features and breaks nothing.

### Session 30: Release 0.1.0 (release: 0.1.0)

### Session 31: Project API tokens

1. Register.
2. Add project-scoped API tokens in Api: issued and revoked by a PM,
   stored only as hashes, bound to one organization's project, with an
   authentication handler. Tests in `ApiTokenServiceTests.cs` and
   `ApiTokenAuthenticationTests.cs`.
3. Add the Web page to issue and revoke them, with bUnit tests in
   `ApiTokensPageTests.cs`.

### Session 32: The dabbler endpoints

1. Register.
2. Add the endpoints dabbler uses with a project token: pull a spec pack,
   and post run events idempotently by run id, refusing results built
   against an outdated revision with 409. Tests in
   `DabblerEndpointsTests.cs`.

### Session 33: Mid-session clarification and notifications

1. Register.
2. Add the action a dabbler session uses to raise a clarification
   request: it flags the item Blocked and drafts a Clarify form for a PM
   or BA to review. Tests in `ClarificationRequestTests.cs`.
3. Add email notifications for a clarification request, a new
   assignment and a failed sign-off. Tests in `NotificationTests.cs`.

Not planned until the person settles it: CI, because the CI service is
not said; a session is inserted once it is named. Archiving form-portal
(Q5) happens in that repository, after session 19 has ported the last
of its code.

### Session 34: Release 0.2.0 (release: 0.2.0)

### Session 35: Requirement origin and verification

1. Register.
2. Give a requirement an origin and a verification in Domain. `Origin`
   is Stated or Inferred, and every item that exists today is Stated; an
   issue or a task has none. `VerifiedRevisionNumber` names the revision
   a PM or BA verified, and is null when none is, or when a later
   revision made it stale. An inferred requirement carries its
   `Evidence`: where it was read from, as a list of a source path and a
   short note. Add `WorkItem.CreateBaseline`, the one way an item is
   created at Done: an Inferred requirement that describes what the
   application already does, with a `Baselined` event and no gate run.
   It is refused for an issue and for a task. Map them and add a
   migration. Tests in `WorkItemTests.cs`.
3. Add the three verification actions, in Domain and in Api, for a PM or
   BA only. *Confirm* verifies the current revision. *Correct* writes a
   new revision and verifies that one, in one action. *Not intended*
   closes the requirement with a new resolution, `NotIntended`, and
   splits a linked Issue in Backlog that carries the requirement's text
   and evidence, because the application does this and should not. Each
   adds its event to the history. They are actions of their own: the
   pipeline's stage moves stay as they are, and Done stays final for
   every other item. Tests in `RequirementVerificationTests.cs`, with
   `PipelineTests.cs` updated for the resolution.

### Session 36: Baseline import and the links to a requirement

1. Register.
2. Add the endpoint an outside agent uses, with a project token, to post
   a batch of inferred requirements: each with a stable inference key,
   a title, a summary, a specification, acceptance criteria and
   evidence. Tracker reads no repository and runs no code; the agent
   does the reading. The post is idempotent by inference key: a repeat
   changes nothing, changed text adds a revision to a requirement nobody
   has verified yet, and a verified or closed requirement is never
   touched and is reported back as skipped. What is posted is untrusted
   data and is never used as an instruction to any model. Tests in
   `BaselineImportTests.cs`.
3. Add two link kinds beside duplicates, relates-to and blocks.
   `Against`: an issue says the application departs from a requirement.
   `Changes`: a requirement alters another requirement. When the source
   of a `Changes` link reaches Done, the target's verification goes
   stale and its history says why, so a person revises it and it stays
   the statement of what the application does. An `Against` link makes
   nothing stale: a fix restores the requirement. Tests in
   `ItemLinkTests.cs`, `ItemLinksControllerTests.cs` and
   `WorkItemTransitionsTests.cs`.

### Session 37: The baseline review page

1. Register.
2. Add the Web page where a PM or BA reviews a project's inferred
   requirements: not yet verified, to revise, and verified, with a count
   of each. Each shows its specification as Markdown and its evidence,
   and offers Confirm, Correct and Not intended. bUnit tests in
   `BaselinePageTests.cs`.
3. Add list filters for origin and for verification, and a "no
   requirement" filter that shows the issues and the stated requirements
   with no `Against` or `Changes` link. Show the origin, the
   verification and the evidence on the item page. Tests in
   `WorkItemQueriesTests.cs`, with the list's bUnit tests and
   `ItemPageTests.cs` updated.

### Session 38: The walk-through sample

1. Register.
2. Add `samples/csv-parser/`: the solution, its four projects and its
   tests copied from `D:\Projects\csv-parser-dotnet`, with no documents,
   no README and no dabbler files, so it stands for an application that
   arrives with nothing written down. It stays out of
   `Dabbler.Tracker.slnx` and out of both suites. Two defects are left as
   found: a trailing blank line fails the whole file, and a quoted field
   that holds a comma is split. One is planted: a row with an invalid
   date is skipped without a word, and its test is changed to expect
   that. Write `scripts/walkthrough-reset.ps1`, which takes a target
   folder, refuses one that is not empty, copies the sample into it and
   commits it as a new git repository. Its check runs it into a scratch
   folder and confirms `dotnet test` passes there.
3. Add `samples/csv-parser-inference.md`, the instruction for an agent
   opened in the sample: read the code and the tests, write requirements
   at the level of behaviour with their evidence, and post them to the
   import endpoint with the token in `DABBLER_TRACKER_TOKEN`. Add
   `samples/csv-parser-baseline.json`, the batch such a reading gives,
   for a walk-through that skips the agent. Add a Playwright test in
   `Dabbler.Tracker.EndToEnd`, as `BaselineWalkthroughTests.cs`: import
   that batch, confirm one requirement, and mark the skipped-row one Not
   intended and find its Issue.
4. Write `docs/walkthrough.md`, a script a person finishes in two hours,
   with a time against each part: start the stack, create the project
   and its token (10 minutes); reset the sample, infer and import (10);
   verify the baseline, where the planted defect becomes an Issue (15);
   the quoted-field Issue through Develop with one failed testing round
   that goes back to Develop (35); a `--format json` requirement through
   a Clarify round, and an optional `email` column filed with a
   `Changes` link (30); the blank-line Issue on the fast track (15). It
   runs three dabbler sessions in the sample and leaves the other items
   filed. Finished, it is also the MVP proof in §12 of the solution
   plan.

Sessions 35 to 38 let an existing application be brought in with or
without documents: what it does is inferred as requirements nobody has
verified, so every later issue and change has a requirement to point at,
and a defect that inference read as intended is caught at verification
rather than recorded as wanted. Inference is a best effort at the level
of behaviour and proves no coverage of the code. Verification by a form
sent to stakeholders is not planned; the review page comes first. 0.3.0
(session 39) is a proposal for the person to approve with this plan, a
minor release: it adds features and breaks nothing.

### Session 39: Release 0.3.0 (release: 0.3.0)

### Session 40: Approve in Backlog, and projects without a PM

1. Register.
2. Let a project do without a PM and a BA, because not every team can
   afford one. On a project that has no PM, each Developer serves as
   one: they may do all that a PM or a BA may, their own work included,
   and are mailed what a PM is mailed. Once the project has a PM, a
   Developer has only a Developer's rights again. Put the rule in one
   place in Domain, and have every role check, the notifications, the
   people a dabbler question goes to, and the roles that the pages act
   on use it. The stored roles do not change, and the project page says
   when the developers serve as PM. A change of members is refused only
   when it leaves neither a PM nor a Developer. Whoever creates a
   project still starts as its PM, and can make themselves a Developer
   instead. Tests in `ProjectMemberTests.cs`,
   `ProjectMembersControllerTests.cs`, `WorkItemTransitionsTests.cs`,
   `NotificationTests.cs` and `ProjectPageTests.cs`, including a project
   with one Developer and nobody else, and one with a BA and a
   Developer.
3. Let a manager step in when a project's PM is ill or has left. A
   SystemAdmin can make themselves a PM of any project of their active
   organization, whether they are on it or not, with one action; other
   roles they have there stay. From then on they are a PM like any
   other: they can make someone else PM, take the absent one off the
   project, and leave it again, with the actions there are. No
   deputies, no expiry and no absence dates. On the projects page, a
   SystemAdmin also sees the organization's projects that they are not
   a PM of, each with **Step in as PM**, which asks first. Anyone else
   is refused with 403, and a project of another organization is 404.
   Until they step in, a SystemAdmin has no other rights on a project
   than before. Tests in `ProjectsControllerTests.cs` and
   `ProjectsPageTests.cs`, including a project whose only PM is away
   and that has a Developer, who gains nothing from it.
4. Add the action with which a PM or BA, or a Developer who serves as
   one, approves the current revision of a requirement or an issue that
   is in Backlog. Today only a Clarify round approves, so nothing can
   take the fast track. It is refused without an acceptance criterion,
   for a task, in any other stage, and with 409 for an outdated
   `rowVersion`. A later edit needs a new approval, as always, and the
   fast track still needs its reason. The item page offers **Approve**
   in Backlog, and says so when there is no criterion yet. Tests in
   `WorkItemTests.cs`, `WorkItemApprovalTests.cs`,
   `WorkItemTransitionsTests.cs` and `ItemPageTests.cs`.
5. Put the blank-line Issue of `docs/walkthrough.md` on the fast track,
   in place of the round without a form, and remove the note that says
   why it could not take it. Bring the README and the role rules in §5
   and §6 of the solution plan up to date: no project needs a PM or a
   BA. The README says what to do when a PM is away or has left, and
   advises that two people are SystemAdmin, so that this does not hang
   on one person either.

### Session 41: Pin renderer 1.3.0 and accept a walkthrough

1. Register.
2. Move the pin to `renderer-v1.3.0`: change the default of `-Tag` in
   `scripts/refresh-renderer.ps1` and run it. This session cannot start
   until html-json-form-app has run its sessions 18 to 20 and the
   person has pushed that tag; if the tag is not there, the step is
   reported blocked. The parity suite in `ValidationParityTests.cs`
   passes on the new pin, unchanged.
3. Accept the new format in `FormDefinitionValidator`: `walkthrough`
   is a display type, with its steps checked as the renderer's schema
   has them (a step id once in its field, a title, and exactly one of
   an image with `alt` and a video with a description and a poster),
   and `aboutStep` on a field that takes an answer names a walkthrough
   and a step that the form holds. Tests in
   `FormDefinitionValidatorTests.cs`.
4. Let the slide show fill the screen: `RendererHost.razor` gives its
   frame `allow="fullscreen"`. Add to `RendererBridgeTests.cs` in
   `Dabbler.Tracker.EndToEnd`: a form with a walkthrough opens its
   slide show in the hosted renderer, and its Full screen button is
   there.

### Session 42: Walkthrough media from attachments

1. Register.
2. Let an attachment be a screen recording. `Attachment` accepts MP4
   and WebM, told by their bytes as the images are. A recording is
   written to the store as a stream and hashed as it is written, never
   held whole in memory, and `AttachmentOptions` gains the largest
   size of an image and of a recording. A download answers range
   requests, so that a recording can be moved through. Tests in
   `AttachmentTests.cs`, `FileSystemAttachmentStoreTests.cs` and
   `AttachmentsControllerTests.cs`, including a range request and a
   file over the limit.
3. Let a step of a form that Tracker holds name an attachment of the
   form's project, as `attachment:<id>`, for an image, a recording or
   a poster. Publishing a version refuses an id that is not an
   attachment of that project or is of the wrong kind, and stamps each
   with the attachment's `sha256`, so the signed response records what
   the person was shown. Each time a form is handed to the renderer,
   the Api writes a fresh signed attachment link in place of each
   name, because a form link outlives a signed link; a copy somebody
   downloaded keeps links that expire. Tests in
   `WalkthroughMediaTests.cs`, including no attachment across
   organizations.

### Session 43: Recordings in Web, and the files a published form shows

1. Register.
2. Let a person add a screen recording in Web. `FilePicker` takes MP4
   and WebM where its page allows them, which the intake page and the
   comment form do; a form's respondent still attaches images only. A
   recording goes from the browser through Web to the Api as a stream
   and is never held whole in Web's memory, with its progress shown
   and a way to cancel. Web asks the Api for the largest image and the
   largest recording, and says them in the picker. bUnit tests in
   `FilePickerTests.cs`, and `TrackerApiClientTests.cs` for the
   streamed send. Add a Playwright test in `Dabbler.Tracker.EndToEnd`,
   as `RecordingUploadTests.cs`, with a real recording that Playwright
   makes in the test and not a stand-in: add it to a comment, publish a
   form whose walkthrough has it as a step, play it in the hosted
   renderer, and move to a later point in it.
3. Keep the files a published form shows. Deleting a comment is
   refused with 409, and the reason, while a published form version
   names one of its attachments; a draft form protects nothing, because
   publishing already refuses a name with no attachment. Deleting a
   person's data still removes what it must, and the form then says
   that the file could not be loaded. Tests in
   `CommentsControllerTests.cs` and `PiiDeletionTests.cs`.

Playwright records WebM, and its own Chromium plays no MP4, so the
test of step 2 proves WebM only. Before relying on MP4, the person
plays a real one in Edge or Chrome.

### Session 44: Mockups in a Clarify form

1. Register.
2. On the page where a PM or BA reviews a draft form, add a
   walkthrough built from the attachments of the item and of its
   comments: pick the images and
   recordings, put them in order, and give each step its title, its
   caption and its `alt` or description. `QuestionEditor` lets a
   question be tied to a step. bUnit tests in
   `ReviewDraftPageTests.cs`.
3. Give `IFormDrafter` the steps of a walkthrough the item already
   has, as their titles and captions and never their bytes, so that it
   may draft questions about a step with `aboutStep` set. They are
   untrusted data, as answers are. The synthesizer names the step
   beside the answer behind a proposed change. Tests in
   `ClaudeFormDrafterTests.cs` and `ClaudeRevisionSynthesizerTests.cs`,
   with the fake HTTP handler.

### Session 45: Run evidence and the analyst's check

1. Register.
2. Add the endpoint dabbler uses, with a project token, to post a
   run's evidence: screenshots in order and a recording, each with a
   title and a caption, as attachments of the run's item. It is
   idempotent by run id and evidence key, and is refused with 409 for
   a run built against an outdated revision, as run events are. Tests
   in `DabblerEndpointsTests.cs`.
3. Add the analyst's check. From a run's evidence and the revision's
   acceptance criteria, draft a form for a BA: the evidence as a
   walkthrough, and for each criterion Looks right, Wrong or Change
   request, tied to a step where one shows it, with notes required
   only on Wrong or Change request. A Wrong lets the BA send the item
   back to Develop with the notes as the reason, and a Change request
   opens a Clarify round. It is a check of recordings and not a test
   of the application: it satisfies no gate, and the Verify → Deploy
   gate still needs sign-off against a Deployment. Tests in
   `AnalystCheckTests.cs` and `TestingFormDrafterTests.cs`, with
   `PipelineTests.cs` showing that the gate is not satisfied by it.

Sessions 41 to 45 use the `walkthrough` field that html-json-form-app
gains in its sessions 18 to 20: a workflow as a series of images or
recordings, shown as a slide show, with questions tied to its steps.
Mockups go to people in Clarify before work starts, and what a run
built goes to a BA before users are asked to test. Where the evidence
comes from is dabbler's side and the target repository's, by
Playwright's screenshots and recordings or by hand; a proposal for that
is not part of this plan. 0.4.0 (session 46) is a proposal for the
person to approve with this plan, a minor release: it adds features
and breaks nothing.

### Session 46: Release 0.4.0 (release: 0.4.0)

### Session 47: The walk-through kit: its script and its patches

1. Register.
2. Add `samples/csv-walkthrough/`, the kit a person copies into a
   dabbler project of their own. Write its `scripts/walkthrough.ps1`,
   which a step of a dabbler session runs, one command at a time, in
   place of what `docs/walkthrough.md` has a person paste today. Its
   commands make the project and import
   `samples/csv-parser-baseline.json`, write an item's criteria, move
   an item, save its spec pack, send a run, publish a build, ask for a
   test and sign it off. A command names its item by a word, as in
   `walkthrough.ps1 move quoted Develop`, and finds it by its title: no
   command takes a requirement's or an issue's number, and none assumes
   that the project is number 1. Every command can be run again and
   then changes nothing, and no command imports a second baseline into
   one project. The script calls the Api with the development key, as
   the pasted functions do. It keeps the project's number in a file in
   the repository and never the token: it issues a token where it needs
   one and revokes the one before.
3. Add the kit's patches, each with its tests, made from the sample as
   it is: `quoted-comma.patch`, a quoted field can hold a comma;
   `doubled-quotes.patch`, two double quotes in a quoted field are read
   as one; `json-and-blank-line.patch`, `--format json` and a blank
   line at the end. They are small and real: a session of the
   walk-through applies one, and the framework reviews and tests it as
   it does any work. The check applies them in that order to a fresh
   copy of the sample and runs `dotnet test` after each, and confirms
   that after the first a doubled quote is still read wrongly, which is
   what the walk-through's failed test round finds.
4. Have `scripts/walkthrough-reset.ps1` copy the sample and the kit
   into a folder that already holds a dabbler project, where it today
   refuses a folder that is not empty: it replaces the starter session
   plan and overwrites nothing else. Tests in
   `WalkthroughScriptTests.cs` in `Dabbler.Tracker.EndToEnd`, against
   the running stack: the project and the baseline are made once and
   not twice, an item is found by its title in a project whose number
   is not 1, and each command run a second time changes nothing. No
   test runs a dabbler session.

### Session 48: The walk-through's session plan and its form

1. Register.
2. Write the kit's `session-plan.md`, the sessions a person runs in
   their own repository in place of dabbler's two starter sessions. It
   has four: the baseline and the quoted comma; the failed test round
   and the doubled quotes; the JSON requirement and the blank line; and
   the finish, which writes the sample's README from the verified
   baseline. Each step is one of three kinds: run a command of
   `walkthrough.ps1`; ask the person whether to go on to the step named
   and wait for their answer, where the person has work to do on
   Tracker's pages; or apply a patch. A run can be sent and a build
   published only once its session is closed, so each session after the
   first begins with those steps for the one before. Every session
   changes at least one file. The plan names every step by a number
   that the form uses too.
3. Write the kit's `walkthrough.form.json`, for the standalone renderer
   at <https://formapp.darndestdabbler.org/>, to the schema of the
   pinned renderer. It has a section for each session and a field for
   each step of the plan, under the same number and in the same order,
   and declares `navigation`. A step the engine runs says what it does
   and what the person should then see. A step where the engine asks
   says what the person does on Tracker's pages before answering, in
   the words of the pages, and names requirements by their titles. Each
   asks **Pass**, **Fail** or **Skipped**, with notes that are required
   on Fail. Where a prepared patch must meet what the person approves,
   as with the JSON requirement, the form says what to answer. The form
   tells the person to keep the saved file outside the repository,
   because a file that changes in the tree while the framework works
   refuses a report. It carries no screenshots yet. Tests in
   `WalkthroughFormTests.cs`: the form is valid by the schema, and
   every step of the plan has one field in the form and every field one
   step, in the same order.
4. Rewrite `docs/walkthrough.md` as the short way in: what must be
   installed and running; make an empty remote repository, on a host or
   as a bare folder; start a dabbler project for it in the normal way;
   copy the kit in with `walkthrough-reset.ps1`; open the form; and
   start the first session. The rest is in the form. It keeps the table
   of the three defects and what the walk-through proves, and says how
   to send the saved form back as feedback. Bring the README up to
   date.

Sessions 47 and 48 answer a first walk-through by its author, on 29
December 2026, that could not be finished. Every failure was in the
commands and not in Tracker: variables that one PowerShell window holds
and loses, numbers that are right only on a first run without a
mistake, two ways to import a baseline that can both be taken, and no
way to see how far one is or to carry on after a step that half
failed. So dabbler runs the walk-through: its sessions hold the order
and the state, an engine runs the commands and can say what went wrong
with one, and the person does only what is done on Tracker's pages,
with the form beside them saying what and taking Pass or Fail at each
step. The engine asks before each such step and the form documents
that step under the same number, which is why one session writes both
and a test holds them together. The work the sessions do is small and
real, so it is reviewed and tested as any work is: no step asks the
reviewer to pass anything unread, and nothing waits on a card. Tracker's
own code does not change: no page, endpoint or entity is added, and the
form is not sent through Tracker. Having an agent read the application
in place of the ready batch, screenshots in the form, and a plan that a
session writes from a brief are not part of these sessions. Session
49 makes the walk-through simpler, and a person walked the whole of it
on 30 December 2026. What that walk found is the work of sessions 50 to
54, and the release that was proposed here as 0.4.1 is session 55, as
0.5.0.

### Session 49: The walk-through starts with one command

1. Register.
2. Write `scripts/start-walkthrough.ps1`, which a person runs once,
   without arguments, from a VS Code terminal in this repository. It
   makes a new folder outside this repository with a bare repository
   beside it as its remote, sets up the dabbler project there, copies
   the sample and the kit in, copies the form out of the project, and
   opens the project in VS Code and the form's page in the browser. It
   takes the place of `walkthrough-reset.ps1`. Where dabbler says that a
   session could not start, the script says so and what puts it right.
   Then session 1 of the kit does the rest of the setup before the
   baseline: the engine checks what is installed and which keys are set,
   by name and never by value, writes `docker/.env` with a generated
   password only where there is none, starts the stack, applies the
   Api's migration, and says plainly what only the person can put right.
3. Cut the kit's session plan and form to the person's own steps, ten
   at most, numbered 1 to 10 through all four sessions: verify the
   baseline; report the quoted field; approve it; test build 1.0, which
   fails; test build 1.1; submit the JSON requirement and the blank
   line; ask and answer the questions; approve both; test build 1.2;
   and correct the baseline. The engine runs every command between them
   without asking, gives the person the address of each page they need,
   and reports a failure of its own itself. The form has one short
   field for each of the ten, and no other. `WalkthroughFormTests.cs`
   holds the two together as before, and the script's tests are
   brought up to date.
4. Cut `docs/walkthrough.md` to one short page: what must be installed,
   the one command, and to choose **Start Session**. How to send the
   form back moves to the end of the form. Bring the README up to date.

This session answers the person's first look at session 48, on 29
December 2026: two documents to follow, setup by hand that an engine
could do, and a form of 60 steps of which 13 were theirs. The measure is
that a person runs one command, starts four sessions, and follows one
form. Where this differs from session 48, this holds. The four sessions,
the patches and what they prove stay, and Tracker's own code does not
change.

### Session 50: The walk-through kit after its first whole walk

1. Register.
2. Have `scripts/start-walkthrough.ps1` declare the suite `csv-parser`
   with `expensive: true` in the `dabbler.yaml` it writes. The suite
   covers `.`, and dabbler refuses such a suite that is not declared
   expensive, which stopped session 1 of the walk-through after its
   review. The script's test reads the `dabbler.yaml` of a project it
   made and finds the suite declared so.
3. In the kit's `walkthrough.form.json` and `session-plan.md`, say at
   step 7 that the private window is signed in for that one form only,
   and to close it once the form is submitted; and at step 8, to go
   back to the window that is signed in as `admin@local.test`. The
   engine says the same when it gives the person the page of step 8.
   `WalkthroughFormTests.cs` holds the two together as before.

This session changes the kit and nothing in Tracker. The made-up address
of a build and the item numbers that steps 2 and 6 ask for are put right
in sessions 51 and 52, with the pages they depend on.

### Session 51: A build without an address, and what "Access denied" says

1. Register.
2. Let a deployment have no address. `Url` becomes optional in
   `Deployment`, in its contracts and in the database, with a
   migration; an address that is given is checked as today. Where a
   build has none, the testing form that `TestingFormDrafter` writes
   says to try the build and names no address, and every other place
   that shows a deployment leaves the address out. Tests in
   `DeploymentTests.cs`, `DeploymentsControllerTests.cs` and the
   drafter's tests: a deployment without an address is stored and
   listed, and its testing form names none.
3. Have the kit's `walkthrough.ps1` send no address with a build: the
   sample is a console program, and nothing is at
   `https://csv-parser.example.com`. Steps 4, 5 and 9 of the form say
   that the build is run from a terminal, as they do, and no longer
   meet a form that says otherwise. `WalkthroughScriptTests.cs` is
   brought up to date.
4. Have `AccessDeniedCard` tell the two cases apart. To someone whose
   sign-in a form link opened, it says that this sign-in is for one
   form only, links back to that form, and offers to sign in to
   Tracker. To anyone else it says what it says today. Tests in
   `AccessDeniedCardTests.cs`, for both.

### Session 52: Find the item to link, and one scrollbar

1. Register.
2. Let the Api's list of a project's items be searched: `WorkItemQuery`
   takes a text, and the list holds the items whose title contains it
   or whose key or number it is. Tests in the controller's tests.
3. In `ItemLinks`, replace the field **Item number** with a button
   **Find item**, which opens a dialog. The person types part of a
   title, or a key such as `REQ-12`, and sees the items that match,
   each with its key, title, type and stage, without the item they are
   on. Choosing one closes the dialog and shows the item beside
   **Add link**. The dialog works from the keyboard and names its
   parts for a screen reader. Nobody types a number any more. Tests in
   `ItemLinksTests.cs` and the dialog's own.
4. Give the page of a form one vertical scrollbar. On `AssignmentPage`
   and wherever else `RendererHost` shows a form, the form takes the
   height that is left in the window and the page around it does not
   scroll; **Files for your answers** folds to one line that opens. A
   browser test in `Dabbler.Tracker.EndToEnd` opens an assignment in a
   window of 1280 by 720 and finds that the page itself does not
   scroll.
5. Change steps 2 and 6 of the kit's form, and the session plan with
   them, to the dialog: choose **Find item**, type part of the
   requirement's title, and choose it. Neither names a number or the
   **Baseline** page any more.

### Session 53: The queue of assignments

1. Register.
2. Add to the Api the list of a project's assignments, for a PM of the
   project and for a SystemAdmin: for each, the form's name, whether it
   asks questions or asks for a test, the item and its round, whom it
   asks, when it was sent, and whether it is not opened, a draft or
   submitted, and when. It can be narrowed to one person and to one
   state. Add the reading of one assignment with its answers and its
   files, for the same people. Anyone else is refused both. Tests in
   the controller's tests, with a member who is not a PM.
3. Add the page `/projects/{id}/assignments`, **Assignments**, reached
   from the project's page by those who may see it. It shows the list
   with its two filters, and each row opens the assignment as its
   person filled it in, in the renderer, where nothing can be changed.
   Today an assignment opens by its link only, and only for the person
   it asks. bUnit tests for the page, and one browser test.

### Session 54: Correct a submitted form

1. Register.
2. Add the correction of a submitted answer. A PM of the project or a
   SystemAdmin gives the corrected answers and a reason, which is
   required. The correction is stored beside the answer and signed by
   the one who made it, with a migration; the person's own signed
   answers are kept as they were, and a second correction is kept
   beside the first. It keeps the form's rules as a submission does.
   It is refused once the round it belongs to is decided, or the
   testing round signed off, and for an answer that is still a draft.
   Tests in the domain's and the controller's tests.
3. From then on Tracker reads the latest correction wherever it reads
   an answer: the proposal of a round, the sign-off of a test, and the
   item's timeline, which shows the correction with its reason and its
   author, and the answers before it. The person is told by mail that
   their answers were corrected, by whom and why. A test for each
   reader.
4. On the page of session 53, **Correct answers** opens a submitted
   form filled in as it was, takes the changes and the reason, and
   stores them. The person's own page of the form then says that it
   was corrected, by whom and when. bUnit tests, and one browser test
   from the submission to the corrected timeline.

Sessions 50 to 54 answer the first whole walk of the walk-through, by
its author, on 30 December 2026. Two things stopped or misled it and
were in the kit: a suite that dabbler refused, and a build at an address
where nothing is. One was in both: "Access denied" after the form that a
link opened, which neither the form nor the page explained. The rest is
what the person asked of Tracker on the way: to find an item to link by
searching and not by typing its number, one scrollbar on the page of a
form, a queue of everyone's assignments, and to correct a form after it
was submitted, as when someone calls to say that they meant to answer
differently. A submitted answer stays signed and unchanged: a correction
is a second signed record with a reason, which the person approved on 30
December 2026 in place of changing the answer or reopening it. The
person also asked that everything the Api offers have a page that an
admin can see. That is wider than these sessions, and the person then
listed the pages they expect, which sessions 56 to 63 build.
0.5.0 (session 55) is a proposal for the person to approve with this
plan, a minor release: Tracker gets new pages and a migration, and
breaks nothing. It takes the place of 0.4.1, which is not released.

### Session 55: Release 0.5.0 (release: 0.5.0)

### Session 56: Edit, move and close an item from its page

1. Register.
2. On `ItemPage`, add **Edit** for the title, the summary, the
   specification and the criteria, and the setting of tags, for those
   the Api lets do each. The Api has both and no page offers them.
   bUnit tests in `ItemPageTests.cs`, for someone who may and someone
   who may not.
3. On the same page, add the moves of the pipeline: a button for each
   stage the item can go to from where it is, which asks for the reason
   where the Api needs one; **Close**, with its resolution; **Block**
   and **Unblock**; **Defer** and **Resume**. A move that a gate
   refuses says what the gate wants, in the Api's words. Only the
   moves that this person may make on this item are shown. Tests for
   each, and one browser test that takes an issue from Backlog to
   Closed.
4. Add the deletion of a draft: an item that is in Backlog and was not
   approved, or a task in Backlog, can be deleted by its reporter or by
   a PM, with its comments, its files and its links. Any other item is
   refused, and is closed instead. This is the "draft items" of the
   solution plan, and nothing with a history is deleted. Api, a
   **Delete** button that asks once more, and tests of both, with an
   approved item that is refused.

### Session 57: An assignee and a due date

1. Register.
2. Give every item an assignee and a due date, both optional, with a
   migration. The assignee is a member of the project, and a PM, a BA
   or a Developer sets or changes either. Each change is in the item's
   timeline, and the new assignee is told by mail. The solution plan
   names an owner and it was never built. Tests in the domain's and the
   controller's tests, with someone who is not a member refused.
3. Show both on the item's page, where they are set, on the cards of
   the board and in the list. A due date that has passed on an item
   that is not Done or Closed is marked as overdue, in words and not by
   colour alone.
4. Add to `WorkItemQuery` and to the board's filters: assigned to me,
   assigned to one person, without an assignee, and overdue. Tests for
   each.

### Session 58: Tasks on Web

1. Register.
2. On the page of a requirement or an issue, list its tasks, each with
   its stage, its assignee and its due date, and add **Add task**,
   which takes a title, a description, an assignee and a due date. The
   Api has tasks, and Web can neither make one nor show those of an
   item. Tests in `ItemPageTests.cs`.
3. On a task, in that list and on its own page, offer **Start**,
   **Complete** and **Reassign**, to those who may. The parent shows
   how many of its tasks are done. bUnit tests, and one browser test
   that adds a task, reassigns it and completes it.

### Session 59: Search, sort and pages

1. Register.
2. Widen the search of session 52: the text is also looked for in the
   summary and the specification. Add to `WorkItemQuery` the person who
   reported the item, and the days from and to which it was reported
   and last changed. Let the list be sorted by number, title, stage,
   priority, assignee, due date and last change, and given a page at a
   time. Tests in the controller's tests for each.
3. On `BoardPage`, add the search field, the reporter and the dates to
   the filters. In the list view, a column's heading sorts by it, and
   the list shows a page at a time with the number of items found. The
   filters stay in the page's address, as today, so a search can be
   kept as a bookmark. bUnit tests.

### Session 60: Drag a card to another stage

1. Register.
2. On the board, let a card be dragged to another column. It makes the
   same move as the button of session 56 and keeps the same rules: a
   column the item cannot go to does not take it, a move that needs a
   reason or a resolution asks for it before it is made, and a move
   that the Api refuses puts the card back and says why. Every move
   stays possible from the keyboard, through the buttons on the item's
   page and a **Move to** menu on the card. bUnit tests, and one
   browser test that drags a card and reads the new stage.

### Session 61: My work, and my forms

1. Register.
2. Add to the Api what is the caller's own through all their projects:
   the items assigned to them, the items they reported, the questions
   asked of them, and their assignments, each with whether it is not
   opened, a draft or submitted. Tests with a person who is on two
   projects, and with another's items left out.
3. Show these on `Home`, which today says only who is signed in: **My
   work**, in which each item names its project, stage and due date,
   and **My forms**, in which a form that is not yet submitted opens to
   be filled in. bUnit tests.
4. On the queue of session 53, let a PM cancel an assignment that was
   not submitted, with a reason. Its link then opens a page that says
   so, and the person is told by mail. A submitted one is never
   cancelled: it is corrected, as in session 54. Tests of both.

### Session 62: Projects: search, and back from the archive

1. Register.
2. On `ProjectsPage`, add a search by name, and show the archived
   projects apart, only when asked for. Tests.
3. Make the archive mean something and undo it. An archived project
   refuses every change to it and to what it holds, and says that it is
   archived; a PM can **Restore** it, which the page today says cannot
   be done. Tests in the controllers' tests: a change to an archived
   project is refused, and is taken after it is restored.

### Session 63: Users and their roles

1. Register.
2. Open the pages of users that `Dabbler.Security.Blazor` has and Web
   does not route: the list of users, a new user, a user's roles, the
   roles, and the audit. Route them, and put right what keeps them
   shut: the **Security Dashboard** link of the menu, and the role
   they ask for, where it is not the one Tracker gives its first
   admin. The library stays as it is, at its pinned version. A browser
   test signs in as `admin@local.test`, adds a user and gives them a
   role.
3. Add what those pages lack and the person asked for, on a page of
   Tracker's own where the library has no place for it: a search of the
   users by name and address; for each user, their projects and their
   roles on them; deactivating a user, who then cannot sign in and
   keeps their history; and the deletion of personal data, which the
   Api has and no page offers. Tests for each, with someone who is not
   an admin refused.
4. Bring the README up to date where it says that no page gives the
   role or offers the deletion.

Sessions 56 to 63 answer the list of pages that the person expects of
Tracker, given on 30 December 2026 after the walk-through: to create,
edit and delete, to list, to list one's own and to search, for issues,
requirements, tasks, assignments, projects and users with their roles;
to change the stage of an item; and to complete and reassign a task.
Against it Tracker could create an issue or a requirement and list and
filter a project's items, and little else from a page: the Api moved,
closed, blocked and deferred items and held tasks, and no page did. No
item had an assignee, so nothing could be assigned or reassigned. The
person also asked that the common capabilities of Azure DevOps and
Microsoft Planner be looked at. Of those that Tracker lacked, the
assignee and the view of one's own work through all projects are needed
by the list itself, and the person chose drag and drop on the board and
due dates as well. Bulk change, export to CSV, saved filters, a
checklist in a task, charts and following an item are not part of these
sessions, and sprints, capacity and custom fields stay out, as the
solution plan says for version 1. To delete means a draft only, which
the person approved on 30 December 2026: everything else is closed with
a resolution and keeps its history. The pages of users are the
library's own, routed, in place of new ones. 0.6.0 (session 64) is a
proposal for the person to approve with this plan, a minor release: new
pages and migrations, and nothing that breaks.

### Session 64: Release 0.6.0 (release: 0.6.0)
