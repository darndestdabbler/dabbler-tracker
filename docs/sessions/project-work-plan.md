# Project work plan — sessions

**Written by `dabbler` as a fold of `activity-log.json`.**
Hand edits are overwritten by the next append. The record is the log;
this page is one view of it.

---

## Sessions

The numbered sessions are declared from `session-plan.md`; each one's task is what its own plan step declared.

| # | Session | Releasable | Declared |
| ---: | --- | --- | --- |
| 1 | Author or import the solution plan | no | 2026-12-22 |
| 2 | Propose the structure, then break the plan into numbered sessions | no | 2026-12-22 |
| 3 | Skeleton — the solution, its projects and the test suite | no | 2026-12-22 |
| 4 | Remove the template's samples; sign-in end to end | no | 2026-12-22 |
| 5 | Port signing and form-definition validation into Domain | no | 2026-12-22 |
| 6 | Sign strings the way JSON.stringify writes them | no | 2026-12-23 |
| 7 | The pinned renderer, its host page and the bridge | no | 2026-12-23 |
| 8 | The business DbContext, tenant scoping and the first migration | no | 2026-12-23 |
| 9 | The compose stack runs under Podman | no | 2026-12-23 |
| 10 | Projects and members | no | 2026-12-23 |
| 11 | Form definitions, versions and assignments | no | 2026-12-23 |
| 12 | Form links with POST redemption and the 6-digit code | no | 2026-12-23 |
| 13 | Drafts, signed submission and the purge job | no | 2026-12-23 |
| 14 | Server-side validation with Jint, and the assignment block | no | 2026-12-24 |
| 15 | Work items and revisions | no | 2026-12-24 |
| 16 | The pipeline and its history | no | 2026-12-24 |
| 17 | The board and the list | no | 2026-12-24 |
| 18 | Intake and attachments | no | 2026-12-24 |
| 19 | Comments, item links and PII deletion | no | 2026-12-24 |
| 20 | Refinement rounds | no | 2026-12-24 |
| 21 | AI form drafting | no | 2026-12-24 |
| 22 | Review and send | no | 2026-12-24 |
| 23 | Proposed revisions and approval | no | 2026-12-24 |
| 24 | Spec packs and development runs | no | 2026-12-24 |
| 25 | Deployments and their gates | no | 2026-12-24 |
| 26 | Testing forms | no | 2026-12-24 |
| 27 | Sign-off and the MVP loop | no | 2026-12-24 |
| 28 | The hand-over script | no | 2026-12-24 |
| 29 | Packaging | no | 2026-12-24 |
| 30 | Release 0.1.0 (release: 0.1.0) | yes | 2026-12-24 |
| 31 | Project API tokens | no | 2026-12-24 |
| 32 | The dabbler endpoints | no | 2026-12-24 |
| 33 | Mid-session clarification and notifications | no | 2026-12-24 |
| 34 | Release 0.2.0 (release: 0.2.0) | yes | 2026-12-25 |
| 35 | Requirement origin and verification | no | 2026-12-25 |
| 36 | Baseline import and the links to a requirement | no | 2026-12-25 |
| 37 | The baseline review page | no | 2026-12-25 |
| 38 | The walk-through sample | no | 2026-12-25 |
| 39 | Release 0.3.0 (release: 0.3.0) | yes | 2026-12-25 |
| 40 | Approve in Backlog, and projects without a PM | no | 2026-12-25 |
| 41 | Pin renderer 1.3.0 and accept a walkthrough | no | 2026-12-25 |
| 42 | Walkthrough media from attachments | no | 2026-12-25 |
| 43 | Recordings in Web, and the files a published form shows | no | 2026-12-25 |
| 44 | Mockups in a Clarify form | no | 2026-12-25 |
| 45 | Run evidence and the analyst's check | no | 2026-12-25 |
| 46 | Release 0.4.0 (release: 0.4.0) | yes | 2026-12-26 |
| 47 | The walk-through kit: its script and its patches | no | 2026-12-29 |
| 48 | The walk-through's session plan and its form | no | 2026-12-29 |
| 49 | The walk-through starts with one command | no | 2026-12-29 |
| 50 | The walk-through kit after its first whole walk | no | 2026-12-30 |
| 51 | A build without an address, and what "Access denied" says | no | 2026-12-30 |
| 52 | Find the item to link, and one scrollbar | no | 2026-12-30 |
| 53 | The queue of assignments | no | 2026-12-30 |
| 54 | Correct a submitted form | no | 2026-12-30 |
| 55 | Release 0.5.0 (release: 0.5.0) | yes | 2026-12-30 |
| 56 | Edit, move and close an item from its page | no | 2026-12-30 |
| 57 | An assignee and a due date | no | 2026-12-30 |
| 58 | Tasks on Web | no | 2026-12-30 |
| 59 | Search, sort and pages | no | 2026-12-30 |
| 60 | Drag a card to another stage | no | 2026-12-30 |
| 61 | My work, and my forms | no | 2026-12-30 |
| 62 | Projects: search, and back from the archive | no | 2026-12-31 |
| 63 | Users and their roles | no | 2026-12-31 |
| 64 | Release 0.6.0 (release: 0.6.0) | yes | 2026-12-31 |

### Session 1 — Author or import the solution plan

**Releasable: no.**

Import the existing docs/planning/solution-plan.md (draft v0.5, written from the product owner's brief, the outside review in docs/planning/outside-review.md and the person's decisions D1-D5 and Q1-Q7) as this repository's solution plan, keeping its substance. The person confirmed the import as described. Amend only what session 1 asks for and the plan lacks: correct the stale header (the repository is now a git repository bootstrapped for dabbler); add a section on what the repository holds today; add a guidance section saying what was taken from outside-review.md (the brief verbatim and the Astra and Carbon reviews); state the constraints as the person gave them; give each increment a rough count of focused AI sessions; and record what the person did not say (for example hosting target and CI provider) as not said, for a later session to settle. No code, project, build file, test, dabbler.yaml suite or packaging is touched.

### Session 2 — Propose the structure, then break the plan into numbered sessions

**Releasable: no.**

Propose the structure of Dabbler Tracker in docs/planning/solution-plan.md, then break the plan into numbered sessions appended to docs/sessions/session-plan.md. The structure section follows the person's decisions (D1-D5, Q1-Q7): the projects of the dabbler-app solution (Web, Api, Shared, Domain, Drafting and the test project), what each is for, the contract each exposes (what must be true going in, what is guaranteed coming out, how it fails), the dependency direction, and how each is handed over with its standard command (dotnet publish for the Web and Api sites, dotnet ef migrations script --idempotent for the database). The session list starts with the skeleton session (the solution file, every project with its references, and the test suite declared in dabbler.yaml with a hang limit), then follows increments 0 to 5 in dependency order with at most about three work steps per session, places one packaging session that writes only the packaging block, and ends releases with step-less release sessions whose versions are proposed for the person to approve. No code, project, build file, test, dabbler.yaml suite or packaging is touched.

### Session 3 — Skeleton — the solution, its projects and the test suite

**Releasable: no.**

Lay down the skeleton of the solution. Scaffold it with `dotnet new dabbler-app -n Dabbler.Tracker` from Dabbler.Templates 2.0.2, the current release on nuget.org, whose Dabbler.* references are pinned to 2.0.2. Keep the Web, Api and Shared projects under src/ and the test project under tests/, where Structure in docs/planning/solution-plan.md puts them. The template calls its test project Dabbler.Tracker.Web.Tests; it is renamed to Dabbler.Tracker.Tests, the name Structure gives it. Then add the empty class libraries src/Dabbler.Tracker.Domain and src/Dabbler.Tracker.Drafting and an empty Playwright project tests/Dabbler.Tracker.EndToEnd, all listed in the root Dabbler.Tracker.slnx. Wire the project references in Structure's dependency direction (Web to Shared; Api to Shared, Domain and Drafting; Drafting to Domain; Tests to every src project), proven by building the solution. Because Tests references both web hosts, the Api, which serves no static files, turns off static web assets so that its assets and Web's do not clash. Last, declare the `tracker` test suite in dabbler.yaml. The template's sample page, entity and report stay as scaffolded; later sessions replace them.

### Session 4 — Remove the template's samples; sign-in end to end

**Releasable: no.**

Clear the high-severity Microsoft.Extensions.Validation 10.0.15 that Dabbler.Tracker.Tests restores (NU1903) by pinning the patched 10.0.16; remove the template's samples (Web's sample AppDbContext, SampleItem, its seed, grid provider, report and pages, the Api's weather-forecast endpoint, and the bUnit test that covered them) so Web holds no business DbContext; configure Dabbler.Security sign-in by magic link or 6-digit code with mail sent over SMTP to the compose stack's Mailpit, the Api accepting only requests that carry X-Internal-Api-Key (InternalUserMiddleware) and exposing GET /api/me, and Web calling it through a typed HttpClient that sends the key and runs UserIdentityHandler, its home page showing the signed-in user as the Api reports it; send a signed-out user to /login instead of the access-denied card; prove the Api's 401 and the redirect with xUnit and bUnit tests in Dabbler.Tracker.Tests; and write the first Playwright test in Dabbler.Tracker.EndToEnd, which signs in as admin@local.test with the code read from Mailpit's API against the running app, declaring its suite `e2e` in dabbler.yaml.

**Amended after acceptance:**

- 2026-12-22 — step 'e2e-sign-in': its files: The test runs against the compose stack, where the template's sign-in cannot work as is: Login.razor posts to its own /auth endpoints at Navigation.BaseUri (localhost:5010, unreachable inside the container, which listens on 8080) and never reads the Services:WebSelfBaseUrl the compose file already sets for it; and the compose file leaves Testing:ActionTracking off, so the data-blazor-ready attribute the test waits on is never written. Login.razor reads Services:WebSelfBaseUrl, and the compose file turns action tracking on for web. (claude-code (anthropic, claude-opus-5-5))
- 2026-12-22 — step 'e2e-sign-in': its files: Withdraws the previous amendment. The compose app images do not build today (the Api Dockerfile copies neither nuget.config nor Domain and Drafting, the Web Dockerfile not Shared), so the test runs against Web and Api under dotnet run (Development: action tracking on, the login page's self-calls resolve) with Mailpit from the compose infra stack, as the session plan says; Login.razor and the compose file need no change for that. The broken app images are left for a session of their own. (claude-code (anthropic, claude-opus-5-5))

### Session 5 — Port signing and form-definition validation into Domain

**Releasable: no.**

Port form-portal's signing and form-definition validation into Dabbler.Tracker.Domain under the Dabbler.Tracker.* namespace: CanonicalJson, the file-backed ECDSA P-256 signature service with its interface, options and JWK record, and FormDefinitionValidator. Behaviour is carried over as it is; the service is named SignatureService so its tests are SignatureServiceTests.cs. Form-portal has no direct tests of CanonicalJson or the signature service, and tests its validation only through a Web preview helper that mirrors it, so the preview's validation cases are carried over and the missing tests are written here. Nothing is wired into the Api, and form-portal's submission framing stays for the session that ports submissions.

### Session 6 — Sign strings the way JSON.stringify writes them

**Releasable: no.**

Change CanonicalJson in Dabbler.Tracker.Domain so strings and property names carry only the escapes JSON.stringify writes (\", \\, \b, \t, \n, \f, \r, and lowercase \u00xx for the other control characters) and every other character, emoji included, is written as itself, so form-portal's offline verifier page rebuilds the same bytes. System.Text.Json's writer always escapes characters outside the BMP and cannot write a raw property name, so the canonical text is built with a StringBuilder and a small string-writing method in its place. Number text, key order, the duplicate-key refusal and the public methods stay as they are. CanonicalJsonTests.cs is updated to match.

### Session 7 — The pinned renderer, its host page and the bridge

**Releasable: no.**

Pin the html-json-form-app renderer and port form-portal's renderer host and postMessage bridge (protocol version 1) into Web. The person chose the first pin: a new tag, renderer-v1.1.0, on html-json-form-app's current master (192d19e), because its only existing tag lacks the draft-restore fix and the December security and accessibility work. scripts/refresh-renderer.ps1 copies that tag's renderer/index.html, byte for byte, into src/Dabbler.Tracker.Web/wwwroot/renderer/, and is run once. The bridge is ported as a JavaScript module and tested in Playwright against the pinned renderer itself, with files served from disk by request interception, so those tests need a browser but no running app. The host is ported as a Blazor component, RendererHost, that takes the form definition and an optional draft as parameters and hands saved and submitted data to its parent through callbacks, tested with bUnit. It gets no route yet: the Api has no form to serve until session 10 and nowhere to save one until session 12, which wires it.

### Session 8 — The business DbContext, tenant scoping and the first migration

**Releasable: no.**

Give the Api its business DbContext. Add Project and ProjectMember (user, project, roles) and the ProjectRole enum to Domain; add TrackerDbContext in Api on SQL Server, with OrganizationId on every business row, the platform's SysStart/SysEnd temporal columns, and a query filter that limits each query to the signed-in user's active organization, using Dabbler.Security's OrganizationScopeFilter for the roles that see every organization (the package supplies that rule and the claims, not an EF filter). Prove the scoping on SQLite with two seeded organizations, then add dotnet-ef as a local tool, create the first migration and say in the README how to apply it.

**Amended after acceptance:**

- 2026-12-23 — step 'first-migration': its files and checks: The migration files carry their real generation time, and dotnet-ef needs --context because Dabbler.Security registers a second DbContext in the Api. (claude-code (anthropic, claude-opus-5-6))

### Session 9 — The compose stack runs under Podman

**Releasable: no.**

Make the compose stack build and run under Podman. The Api image copies nuget.config and every project the Api references (Shared, Domain, Drafting), and the Web image copies Shared. In the app compose file, Web listens on 5010 inside its container as well as outside, because the login page posts to its own browser address; the unread Services__WebSelfBaseUrl goes; and action tracking is on, which the browser tests need. The whole stack is brought up with podman compose and the browser tests pass against it. Then the compose files' comments and the README's container commands change to podman, with --wait on up and 127.0.0.1,1433 for reaching the stack's SQL Server from the host, and the README says that the Api's migration is applied to the stack's database.

### Session 10 — Projects and members

**Releasable: no.**

Add projects and their members, end to end. The Api gets actions to list, create, rename and archive a project, and to list, add, change the roles of and remove a member. A project's organization is the creator's active organization, a member's is the project's; whoever creates a project becomes its first PM. Every action checks the organization, then project membership, then role: 404 for a project in another organization or one the caller is not a member of, 403 for a member who is not a PM, and 409 for a change that would leave a project with no PM. The controllers follow the shape of the dabbler-crud-service scaffold (routes, ApiController, DTOs from Shared) without its generic update, delete and grid query, which do not fit actions that are named and role-checked. Web gets a projects page and a page for one project with its members, over a small typed client that turns an Api refusal into a message. Because a project needs an organization and the seeded admin has none, Web's startup seed also creates the default organization.

**Amended after acceptance:**

- 2026-12-23 — step 'api-projects': its files: ProjectsController reads the active organization that TrackerDbContext already works out, so that property becomes public. (claude-code (anthropic, claude-opus-5-6))
- 2026-12-23 — step 'web-projects-page': its files: Both pages show role names as people read them (End user, not EndUser), so the label is one small helper. (claude-code (anthropic, claude-opus-5-6))

### Session 11 — Form definitions, versions and assignments

**Releasable: no.**

Add form definitions, their published versions and their assignments, in Domain, the database and the Api. A FormDefinition is a form's identity, owned by a project. A FormVersion comes into being only by being published: Domain refuses a definition that fails session 5's validation, numbers count up per form, and no property can be changed afterwards. A FormAssignment asks one person to fill in one version, with nullable columns for the work item and base revision it may be about; the Api does not take those two until session 15 adds work items to check them against. All three carry the project's organization, are limited to the caller's active organization by the same query filter as projects, and come with one migration. The Api gets three actions, for a PM or BA of the project: create a form, publish a version and assign a version to a member of the project. They follow the existing refusals: 404 for a project, form or version that is another organization's, another project's or not the caller's, 403 for a member without the role, and 400 with the reasons for an invalid definition or a person who is not on the project. No Web page and no read endpoint is added, because the plan names none here.

### Session 12 — Form links with POST redemption and the 6-digit code

**Releasable: no.**

Add form links: the way a respondent reaches one assigned form without a full sign-in. In the Api, a FormLink row holds the hash of a random 256-bit token and names one assignment, its user and its project; it is valid for a configurable 7 to 14 days and reusable within them. FormLinkService issues a link and mails it to the assignee, redeems one (rechecking expiry, the assignment, project membership and that the user is active), and sends a person their own link when they ask from someone else's; issuing and redeeming are rate-limited with Dabbler.Security's store. The token travels in the URL's fragment, which browsers never send, so no server log or referrer holds it, and the page removes it from the address bar at once. A PM or BA sends an assignment's link; nobody is ever shown its token. In Web, the /form-link page does nothing until the person clicks, which makes the POST that redeems the link and mails a 6-digit code through Dabbler.Security's IMagicLinkService; the right code grants a session with no roles and one assignment's id. Web's pages refuse that session but for the assignment's own page, and the Api refuses it everything but that assignment. The assignment page shows which form is asked for; filling it in is wired in session 13, as the plan says.

### Session 13 — Drafts, signed submission and the purge job

**Releasable: no.**

Let the person an assignment asks fill its form in: save a draft, come back to it, and submit it once. Domain gains FormResponse, one per assignment, with the answers as character data and the searchable metadata in columns; submitting signs one canonical JSON object holding the answers and that metadata with the signature service ported in session 5, and nothing changes the response afterwards. The Api maps it with a migration. The table keeps no temporal history, unlike the others, because the purge job must really delete an abandoned draft and a submitted response never changes. form-portal's purge job is ported as a daily background job that deletes drafts not saved for a configurable number of days (180 by default). The Api gets save-draft and submit actions for the assignee, refusing a stale or already submitted copy with 409, and the assignment read returns the form definition and the saved answers. Web's assignment page shows the renderer host page wired to those actions, and a receipt once the form is submitted. Server-side validation of the answers and the assignment block are session 14's.

### Session 14 — Server-side validation with Jint, and the assignment block

**Releasable: no.**

Refuse an invalid submission on the server with the renderer's own rules, and stamp each served form with what it was issued for. The pinned renderer moves to html-json-form-app's renderer-v1.2.0, which holds a DOM-free validation core. The Api links that same file as an embedded resource, takes the core out between its two markers and runs it with Jint on every submit. It takes only the answers from the submission and the rules from the form version it stored, because a submitted file carries its rules with it and they can be edited; it names no locked sections. A failure is a 400 with the field errors and stores nothing; a draft is not checked. A parity suite holds form-and-answer cases with their recorded errors in one file: Dabbler.Tracker.Tests runs them under Jint with no browser, and Dabbler.Tracker.EndToEnd runs the same cases in the pinned renderer in Chromium. The assignment read stamps the assignment block (projectId, assignmentId, formId, formVersion, issuedTo) into the form definition it serves, as information that nothing in the Api reads back.

### Session 15 — Work items and revisions

**Releasable: no.**

Add work items and their revisions, and the Markdown rendering that will show them. A WorkItem is a Requirement, an Issue or a Task with a number in its project (REQ-12, ISS-40), a priority rank counted separately for requirements and for issues, tags normalized to lower case, and a RowVersion that every change moves on. What it asks for is in WorkItemRevision, which nothing changes once saved: an edit saves the item's next revision, and an acceptance criterion that is kept keeps its id. Every member of a project can create and read items; a PM, a BA or the person who reported the item can edit it and set its tags, and a change made from a stale RowVersion is a 409. Nothing can approve an item yet, so every item is still a draft. Stages, history, queries and pages come in later sessions. Web gets MarkdownService, MarkdownRenderer and MarkdownViewerDialog from issue-tracking-with-ai: raw HTML is escaped, a link that could run a script is left without its address, and long text is cut short behind a View full dialog.

### Session 16 — The pipeline and its history

**Releasable: no.**

Add the pipeline that work items move through, and the history of what happened to them. A requirement or an issue goes Backlog, Clarify, Develop, Verify, Deploy, Done, or is Closed as rejected, won't do, a duplicate or cannot reproduce; a task goes Backlog, Develop, Done only. Done and Closed have no move out. Verify may go back to Develop, and Develop or Verify back to Clarify, always with a reason; going back to Clarify marks the item's approval stale. The fast track takes an item from Backlog straight to Develop, with a reason, when its current revision is approved and has an acceptance criterion; no Api action approves a revision until session 23, so until then only Domain can show it. A PM or BA takes a requirement or issue out of Backlog and closes one; a Developer may make the other moves too. The gates that need rounds, runs, deployments or sign-offs come with those sessions. Blocked and Deferred are flags with a reason: a blocked item may still move, a deferred one keeps its stage until a PM or BA resumes it. WorkItemEvent is the append-only history: its kind, who, when, the reason, and the stages of a move. The Api gets the transition, defer and resume actions, the block and unblock actions that the two blocked kinds of event need, and a read of an item's history; a refusal by the pipeline is a 409 with its reason. Web pages come in session 17.

### Session 17 — The board and the list

**Releasable: no.**

Show a project's work items on a board and in a list, and one item on a page of its own. The Api's item list takes a query: my submissions, type, stage, a range of priority ranks, and tags, where an item matches only when it carries every tag asked for. Deferred items are left out unless the query asks for them. The Web board has one column for each stage, with Blocked and the tags on each card, and the same page shows the same items as a table; both are narrowed with DeclarativeFilterPanel, a My submissions switch and a Show deferred switch, and the page's address carries all of it, so that a reload, a shared link or the Back button shows the same items. The item page shows the item's current revision with its specification rendered as Markdown, its tags and its history, with the names of the people in it. The pages only read: creating, editing and moving items from Web come in later sessions.

### Session 18 — Intake and attachments

**Releasable: no.**

Add attachments and the intake page. An Attachment is a file that belongs to one work item or to one form response: its metadata (name, MIME type, size, SHA-256, who added it and when) is in the database under the organization, and its bytes are behind IAttachmentStore, whose file-system implementation keeps them in a folder for each organization. The Api accepts images and form JSON files of up to 10 MB, tells the type from the bytes and not from what the sender says, and lets only the people who may see the item or the response download the file. Any member of the project adds a file to an item; the person who answers a form adds one to their draft, and the draft purge deletes those files with the draft. Web gets an intake page, where a member submits an issue or a requirement, pastes or uploads screenshots, and attaches an intake form's JSON; the item page lists the item's files for download, because otherwise nobody could see what was submitted. The link to a comment comes with Comment itself in session 19, whose section of the session plan is amended to say so.

### Session 19 — Comments, item links and PII deletion

**Releasable: no.**

Add comments, directed questions, links between items, one timeline, and the deletion of a person's personal data. A Comment is Markdown text on a work item, with files if it needs them. Any member of the project adds one; its author edits or deletes it, until it is a question with a reply, or a reply. A comment addressed to one member of the project is a question, and that person's first reply answers it. A question changes nothing on the item, and the list gets a "Questions for me" filter. An ItemLink says that one item duplicates, relates to or blocks another item of the same project, is seen from both, and changes neither. One Api read endpoint gives the item's timeline, which merges comments and events in time order; it replaces the events endpoint, and the item page shows it in place of the history. The item page also gets what is needed to use all this: a form to comment, ask and reply, and the links. PII deletion is ported from form-portal as one Api action, for the person themselves or a SystemAdmin: the name and the address in Dabbler.Security are overwritten, in the tables' history too, sign-in data, form links and unsubmitted drafts are deleted, and signed submissions stay as they are, because changing them would break their signatures.

**Amended after acceptance:**

- 2026-12-24 — step 'item-timeline': its files: The list of files on the item page is now shown for each comment too, so it became AttachmentList.razor instead of being written twice. (claude-code (anthropic, claude-opus-5-6))
- 2026-12-24 — step 'links-on-the-item-page': its files: In the browser the bullets of the file list hung outside its card, so AttachmentList.razor takes the page's list style too. (claude-code (anthropic, claude-opus-5-6))

### Session 20 — Refinement rounds

**Releasable: no.**

Add refinement rounds. A RefinementRound is one round of asking people about a work item: its kind (Clarify or Verify), its number, the revision it is based on, the people to ask, the form assignments and so the responses that belong to it, the revision proposed from the answers, and its outcome with who decided it and when. A round never changes the item. A PM or BA requests clarification of an item that is in Clarify and picks members of the project to ask, which opens a round on the item's current revision; every member sees an item's rounds. After two Clarify rounds the app says that the item needs a live conversation, and a third needs a reason, which is a warning and not a block. The item page gets a panel with the rounds and, for a PM or BA, the form to request clarification. Nothing is sent to anyone yet: drafting the form is session 21, sending it to the people picked is session 22, and proposing a revision and deciding a round is session 23, so this session has the rules for those in Domain and no Api action for them. Verify rounds are opened from session 26 on.

### Session 21 — AI form drafting

**Releasable: no.**

Draft the Clarify form of a refinement round with AI. IFormDrafter in Drafting takes the round's base revision with its acceptance criteria, the project roles of the people to ask, the earlier rounds with their submitted answers, and the item's and the answers' files, and returns a .form.json of 3 to 7 questions or the reason there is none. Its implementation calls the latest Claude Opus model through the official Anthropic SDK, with the key in the ANTHROPIC_API_KEY environment variable. The model fills in a small schema of questions, and code builds the form from it, so that every pre-filled guess is flagged requiresHumanReview by code and not by the model. Everything people wrote, answers and files included, is sent as data that the model is told never to follow. A round keeps one draft, and Domain accepts it only when the form-definition validation passes, it has 3 to 7 questions and every guess is flagged, whether the app or an outside agent wrote it. The Api gets two actions for a PM or BA: draft the form with AI, and submit a draft written elsewhere, which needs no Claude key in the app. Nothing is sent to anyone: reviewing, editing and sending the draft is session 22, so this session adds no page.

### Session 22 — Review and send

**Releasable: no.**

Let a PM or BA review the draft form of a Clarify round and send it. A new Web page, reached from the item page's rounds panel, shows who will be asked and lets the person have the form drafted with AI when there is no draft yet, edit its title, introduction and questions, save it, and preview it in the renderer as the recipients will see it. A guess that the person writes is flagged requiresHumanReview by the page, and whatever else an outside agent's draft holds is kept as it was. Sending takes the form that is on the page, so that nobody is sent something that was not reviewed. The Api's send action checks it as a draft is checked, publishes it as the first FormVersion of a form of its own, creates one FormAssignment per recipient pinned to the round's base revision, all in one transaction, and then mails each recipient their form link. It works once per round, only for a round that has a draft and only while the item is in Clarify, and of two people who send at the same moment one is refused. A mail that fails does not undo the sending: the answer says who was not mailed, and the page can mail the link again. No table changes, so there is no migration.

**Amended after acceptance:**

- 2026-12-24 — step 'send-action': its files: The fake mailer in TrackerApiFactory needs a way to fail, to test a link that is not mailed (claude-code (anthropic, claude-opus-5-6))
- 2026-12-24 — step 'review-page': its files: Trying the page showed that the renderer does not show the form's title, so the sent form takes it as its name, which the mail and the recipient's page show (claude-code (anthropic, claude-opus-5-6))

### Session 23 — Proposed revisions and approval

**Releasable: no.**

Turn the answers of a Clarify round into a proposed revision that a PM or BA approves. Drafting gets IRevisionSynthesizer: Claude reads the item's current revision and the submitted answers, and returns changes to numbered lines and criteria, each naming the answers behind it; code applies them, so a change without an answer or outside the text is refused. When the item changed while people were answering, the proposal is built on the newer revision and Claude also sees the one that was asked about. The proposal is kept on the round as a list of unchanged and changed parts, which is also the diff that a new Web page shows, with the answers beside each change. On it a PM or BA approves the proposal, edits it first, or records that no change is needed; the Api saves the new revision, approves it, adds that to the item's history and closes the round, all in one save. A proposal made before the item's latest revision has to be made again. The Clarify to Develop gate then holds an item until every form of its open rounds is submitted, with every suggested answer confirmed, and its current revision is approved and has an acceptance criterion.

### Session 24 — Spec packs and development runs

**Releasable: no.**

Exchange work with dabbler by hand: a spec pack goes out, and a development run comes back. For an item in Develop, the Api exports a spec pack as JSON and as Markdown: the target repository, the item, its approved revision with the specification and acceptance criteria, the clarification answers that revision was built from, and links to the files. A task, which nobody approves, is exported at its current revision. Each link is signed with the Api's existing signing key, works for 7 days without signing in, and goes through Web, because no browser or agent can reach the Api. The pack's correlation id names the item's revision, so it is the same on every export and needs no table. DevelopmentRun records the results: repository, session numbers, a stable run id, outcome, verdict summary, branch, commits and change summary. A PM, BA or developer imports it with the pack's correlation id, which pins it to the revision it was built from; a run id is taken once per item, and the import shows in the item's timeline. The session adds Api actions and no new Web page.

### Session 25 — Deployments and their gates

**Releasable: no.**

Record deployments, and let the pipeline ask for them. A Deployment belongs to a project and says which environment it went to (test or production), its URL, build version, commit SHA and time, and which of the project's items it carries. Naming the items is what ties a deployment to an item: the app has no repository to work out from a commit what is in a build. A PM, BA or developer records one through the Api, every member can list them, nothing changes one afterwards, and it shows in the timeline of each item it carries. Two gates follow. A requirement or an issue goes from Develop to Verify only with a passed development run of its approved revision, with commits, and a test deployment that carries it. It goes from Deploy to Done only with a production deployment that carries it. For both gates only what came since the item last went to Develop counts, so an item that was sent back needs a new run and a new deployment. Tasks keep having no gates. The session adds Api actions and no new Web page; the app records deployments and does not run them.

### Session 26 — Testing forms

**Releasable: no.**

Ask people to test what was built, with a form drafted for them and pinned to one Deployment. TestingFormDrafter in Drafting makes the testing form in code, without AI, because everything in it is already written: it shows the change summary of the development run and where the build is, and asks Pass, Fail or Change request for each acceptance criterion of the approved revision. Notes and a screenshot are shown and required only on Fail or Change request (visibleWhen). The pinned renderer has no field for a file, so the screenshot field takes the name of an image attached to the answers; the assignment page gets the file picker to attach it, and the Api refuses a submission that names an image that is not attached. For an item in Verify, a PM or BA picks members of the project, and the Api opens a Verify round, publishes the form, and creates and mails one assignment each, pinned to the revision and to the latest test deployment that carries the item since it last went to Develop. A later deployment therefore starts with no answers, and its testers are asked again. Every member can list an item's testing rounds with the build each is about and who has answered. Testing is requested through the Api, with no new page. What a Fail or a Change request does, and the Verify to Deploy gate, is session 27.

**Amended after acceptance:**

- 2026-12-24 — step 'screenshots': its files: A file can be attached only to saved answers, so the page has the renderer save them before the first one (claude-code (anthropic, claude-opus-5-6))

### Session 27 — Sign-off and the MVP loop

**Releasable: no.**

Say what testing decides, and prove the whole loop in a browser. Once everyone asked in a testing round has answered, a PM or BA signs the round off through the Api, and what happens follows from the answers. When every criterion passed, the round is accepted. For failed criteria the person chooses: the item goes back to Develop, or each failed criterion becomes an Issue of its own, linked to the item, and the round is accepted. A change request sends the item to Clarify and opens a Clarify round that asks the people who requested the change. Only a round about the item's latest test deployment can be signed off. The list of testing rounds gains what did not pass, with notes and a link to the screenshot, and what was decided, so that the person can see what they sign off. An item then goes from Verify to Deploy only when it was tested in its latest test deployment and every round about that deployment is accepted. The outcome of a sent-back round is a new value in a text column, so there is no migration, and signing off is an Api action with no new Web page, like requesting testing and recording deployments. A Playwright test, MvpLoopTests, then takes one requirement from the intake page to Done against the running app, with one failed testing round that goes back to Develop: people's own steps are made in the pages that exist, and the steps that no page offers yet go to the Api. It drafts the clarification form without AI, so it needs no Claude key.

### Session 28 — The hand-over script

**Releasable: no.**

Write scripts/handover.ps1, which takes an output folder and a version and runs the three standard hand-over commands from the solution plan's Structure section: dotnet publish for Web and for Api, stamped with the version, and dotnet ef migrations script --idempotent for the database. Its check runs it into a scratch folder and confirms the three outputs. The table's database command fails as written, because the Api has two DbContexts, so the table gains the --context it needs, and the README says how to run the script. No packaging block, application code or test changes.

### Session 29 — Packaging

**Releasable: no.**

Write the packaging block in dabbler.yaml and change nothing else. The person named the feed: the folder D:\Releases\dabbler-tracker, which takes no credential. The framework pushes every file a pack leaves in {output} on its own, by full path, so a loose site folder would lose its layout on the way to the feed. The pack therefore runs scripts/handover.ps1 with {version} into the step's scratch folder and zips the result into {output} as dabbler-tracker-{version}.zip, and the push copies that one zip to the feed. handover.ps1 itself is unchanged, and nothing is published in this session.

### Session 30 — Release 0.1.0 (release: 0.1.0)

**Releasable: yes.**

Release 0.1.0: the framework packs and publishes what is on the trunk.

### Session 31 — Project API tokens

**Releasable: no.**

Give dabbler and other automation a way into the Api without a person's sign-in: API tokens, each bound to one project of one organization. A PM of the project issues a token under a name, sees its text that one time, lists the project's tokens and revokes them; the Api stores only a SHA-256 hash, as it does for form links. An authentication handler reads the token from the Authorization: Bearer header and signs the request in as the project, in its organization, with no user. A token opens only the addresses under api/dabbler, and nothing else opens those, so every action that expects a person stays closed to it. The one address there for now names the token's project, to check a token with; the spec pack and run endpoints are session 32. Web gets a page for PMs, linked from the project page, to issue and revoke tokens.

### Session 32 — The dabbler endpoints

**Releasable: no.**

Let dabbler exchange work with Tracker by itself, with a project's API token, in place of the exchange by hand. Two addresses are added under api/dabbler, for the items of the token's project: one pulls the spec pack of an item in Develop, and one posts the results of a run. Posting is idempotent by run id: a run the item already has is answered with what was recorded, and nothing is added. New results built against a revision that is no longer the one to develop are refused with 409, as are results for an item that is not in Develop. Both use the exporter and the import that the exchange by hand uses. A token has no user, so an imported run and its entry in the timeline name the PM who issued the token. No table changes.

### Session 33 — Mid-session clarification and notifications

**Releasable: no.**

Let a dabbler session raise a requirement question it cannot settle, and mail people what they need to act on. A new action under api/dabbler, for a requirement or an issue of the token's project that is in Develop, takes the question and the correlation id of the spec pack. It flags the item Blocked with the question as the reason, opens a Clarify round on the revision being developed, and has the form drafted as for any other round. The item stays in Develop, so the board shows where it is stuck: a PM or BA reviews the draft, and moves the item to Clarify to send it, or unblocks it when the question needs no round. The person who reported the item is the one to ask, or the project's PMs and BAs when that person has left the project. A draft that fails does not undo the request, because the PM or BA can draft it again on the page. Notifications go by email through the SMTP server that form links use: a clarification request to the project's PMs and BAs, a form assignment to the person who is asked, and a sign-off that sends an item back to the project's PMs, BAs and developers, except the person who signed off. A mail that fails is logged and undoes nothing. No table changes.

### Session 34 — Release 0.2.0 (release: 0.2.0)

**Releasable: yes.**

Release 0.2.0: the framework packs and publishes what is on the trunk.

### Session 35 — Requirement origin and verification

**Releasable: no.**

Give a requirement an origin and a verification, so that an application can be brought in with what it does inferred as requirements that nobody has verified yet. A requirement is Stated or Inferred, and an issue or a task has no origin; every requirement that exists today becomes Stated. An inferred one carries its evidence, a list of a source path and a note, and WorkItem.CreateBaseline is the one way an item starts at Done. VerifiedRevisionNumber names the revision a PM or BA verified, and any later revision clears it. A PM or BA verifies an inferred requirement that is Done with one of three actions of their own, in Domain and in Api: Confirm, Correct, and Not intended, which closes it with the new resolution NotIntended and splits an Issue in Backlog, linked with the existing relates-to link. The Issue carries the requirement's text and evidence in its specification, and no acceptance criteria, because the requirement's own criteria describe what is not wanted. The pipeline's stage moves stay as they are: an ordinary close cannot use NotIntended, and Done stays final for every other item. Showing origin, verification and evidence in lists and on pages is session 37's, and the import endpoint and the new link kinds are session 36's.

### Session 36 — Baseline import and the links to a requirement

**Releasable: no.**

Let an outside agent import a baseline, and link issues and requirements to a requirement. With a project's API token the agent posts a batch of inferred requirements to POST api/dabbler/baseline, each with a stable inference key, a title, a summary, a specification, acceptance criteria and evidence. The post is one transaction and is idempotent by key: a new key creates an inferred requirement at Done, what was last imported under the key changes nothing, changed text adds a revision while nobody has ever verified the requirement, and one that a PM or BA has verified (even if that went stale since) or closed is left alone and reported back as skipped. A work item keeps its inference key, unique in its project, and the number of the revision the import last wrote, so that a person's own edit is not taken for a change by the agent. Tracker reads no repository, and what is posted is only stored: no model is called, and the existing drafters already pass item text as untrusted data. Two link kinds are added: Against, from an issue to the requirement the application departs from, and Changes, from a requirement to the one it alters. When the source of a Changes link reaches Done, the target's verification goes stale and its history names the source; an Against link makes nothing stale. The item page's existing link list and picker name the new kinds. The review page, the filters and showing origin and verification are session 37's.

### Session 37 — The baseline review page

**Releasable: no.**

Give a PM or BA a page to review a project's baseline, and show and filter by where a requirement comes from. The Api says of each requirement its origin (Stated or Inferred), its evidence, and its verification: not yet verified, to revise when it was verified before and that went stale, or verified. The verification is worked out from the verified revision and the item's history, so nothing new is stored. One new read action returns a project's inferred requirements that are Done, whole, for the page. The new Web page at /projects/{id}/baseline, reached from the project page, shows them in three tabs with a count of each; each requirement shows its specification as Markdown, its acceptance criteria and its evidence, and offers a PM or BA Confirm (unless it is verified already), Correct, which edits it in place, and Not intended, which asks first. Other members read it only. The item list takes three more filters, on the board page and in its address: origin, verification, and no requirement, which leaves the issues with no Against link and the stated requirements with no Changes link from them to a requirement. The list view and the item page show the origin and the verification, and the item page the evidence. The README describes the page and the filters.

### Session 38 — The walk-through sample

**Releasable: no.**

Session 38 adds the walk-through sample: samples/csv-parser/, a copy of the csv-parser-dotnet code and tests with no documents, two defects left as found and one planted; scripts/walkthrough-reset.ps1, which puts a fresh copy of it in an empty folder as a new git repository; samples/csv-parser-inference.md, the instruction for an agent that infers its requirements and posts them to the import endpoint; samples/csv-parser-baseline.json, the batch such a reading gives; BaselineWalkthroughTests.cs, a Playwright test that imports that batch, confirms one requirement and marks the skipped-row one Not intended; and docs/walkthrough.md, the two-hour script a person follows. The application's own source does not change, and the sample stays out of Dabbler.Tracker.slnx and both suites.

**Amended after acceptance:**

- 2026-12-25 — the remaining steps, replaced: baseline, walkthrough-test, walkthrough-doc -> baseline, walkthrough-test, walkthrough-doc: The blank-line and quoted-field defects are filed as issues, not inferred as requirements, and the application has no way to approve an item in Backlog for the fast track (claude-code (anthropic, claude-opus-5-6))

### Session 39 — Release 0.3.0 (release: 0.3.0)

**Releasable: yes.**

Release 0.3.0: the framework packs and publishes what is on the trunk.

### Session 40 — Approve in Backlog, and projects without a PM

**Releasable: no.**

Let a project do without a PM and a BA: while it has no PM, each of its Developers serves as one, by one rule in Domain that the role checks, the notifications, the recipients of a dabbler question and the pages use. Let a SystemAdmin make themselves a PM of any project of their active organization, from the projects page. Let a PM or BA, or a Developer who serves as one, approve the current revision of a requirement or an issue in Backlog, so that it can take the fast track. Bring the walk-through, the README and sections 5 and 6 of the solution plan up to date.

### Session 41 — Pin renderer 1.3.0 and accept a walkthrough

**Releasable: no.**

Move the renderer pin to renderer-v1.3.0, accept the new walkthrough display field and the aboutStep reference in FormDefinitionValidator, and let the walkthrough's slide show fill the screen in the hosted renderer. The pin comes first and depends on the renderer-v1.3.0 tag of html-json-form-app, which exists only once that repository has run its sessions 18 to 20 and a person has pushed the tag.

### Session 42 — Walkthrough media from attachments

**Releasable: no.**

Let an attachment be a screen recording, and let the steps of a walkthrough name attachments of the form's project. Attachment accepts MP4 and WebM by their bytes; the store writes every file as a stream and hashes it as it writes; AttachmentOptions gains the largest size of an image and of a recording; and downloads answer range requests, through Web too, because no browser reaches the Api. A step may name an image, a recording or a poster as attachment:<id>: publishing refuses an id that is not an attachment of the project or is of the wrong kind and stamps each with its sha256, and each time a form is handed to the renderer, to the person who answers or in the preview of a draft, the Api writes a fresh signed link in place of each name. The files of a form response are not offered as media, because only the person who answers sees them and the draft purge deletes them. The file picker in Web keeps taking images and form JSON only: choosing recordings there is not in this session's section.

### Session 43 — Recordings in Web, and the files a published form shows

**Releasable: no.**

Let a person add a screen recording in Web, and keep the files that a published form shows. The Api gains an address that says the largest image and the largest recording it takes, which needs Web's key alone, because a form link's session asks too. FilePicker asks for them and says them, takes MP4 and WebM where its page allows them (the intake page and the comment form, and not a form's respondent), and sends every chosen file straight from the browser through TrackerApiClient to the Api as a stream, with its progress shown and a way to cancel; so no file is held whole in Web's memory. A Playwright test makes a real WebM recording, adds it to a comment, publishes a form whose walkthrough shows it, plays it in the hosted renderer and moves to a later point. Deleting a comment is refused with 409 while a published form version names one of its attachments. Deleting a person's data is not held up by that, and a form that names a file that is no longer there says that it could not be loaded.

### Session 44 — Mockups in a Clarify form

**Releasable: no.**

Put mockups in a Clarify form. On the page where a PM or BA reviews a draft form, add a walkthrough built from the images and recordings of the item and of its comments: pick them, order them, and give each step its title, caption and alt or description (a recording also gets the poster image that the form format requires). QuestionEditor lets a question be tied to a step. IFormDrafter gets the walkthrough the item already has, from the round's own draft or else from the form of its latest earlier Clarify round, sends the model the titles and captions only, as untrusted data, and keeps the walkthrough in the new draft so that a drafted question may name a step in aboutStep. The review page can have the form drafted again, so that a walkthrough added there is used in the same round. The synthesizer is told the step that each answer is about, and the proposed revision names that step beside the answer behind a change.

### Session 45 — Run evidence and the analyst's check

**Releasable: no.**

Let dabbler post what a run shows, and let a BA check it before users are asked to test. With a project token, dabbler posts each screenshot or recording of a recorded run on its own, with the run's id, a key, a place in the order, a title, a caption and, when it shows one, the id of an acceptance criterion. The file becomes an attachment of the run's item. Posting a key again is answered with what was recorded first, and evidence of a run of an outdated revision, or for an item that is not in Develop, is refused with 409, as runs are. For an item in Verify, a PM or BA then asks one PM or BA for an analyst's check of the latest passed run: Tracker makes the form without AI, with the evidence as a walkthrough and, for each criterion, Looks right, Wrong or Change request, tied to the step that shows it, with notes required only on the last two. Once it is answered, a PM or BA closes it: a Wrong sends the item back to Develop with the notes as the reason, a Change request sends it to Clarify and opens a round there. The check is a round of a kind of its own that no gate looks at, so Verify to Deploy still needs sign-off against a deployment. As with testing rounds, the check is requested and closed through the Api, and only its form has a page.

### Session 46 — Release 0.4.0 (release: 0.4.0)

**Releasable: yes.**

Release 0.4.0: the framework packs and publishes what is on the trunk.

### Session 47 — The walk-through kit: its script and its patches

**Releasable: no.**

Add samples/csv-walkthrough/, the kit that a person copies into a dabbler project of their own: scripts/walkthrough.ps1, whose commands do one at a time what docs/walkthrough.md has a person paste today, and three patches of the sample with their tests. Every command names its item by a word, finds it by its title, and changes nothing when it is run again. scripts/walkthrough-reset.ps1 copies the sample and the kit into a folder that already holds a dabbler project, replaces the starter session plan and overwrites nothing else; docs/walkthrough.md gets only the reordering which that needs, because session 48 rewrites it. Tests in Dabbler.Tracker.EndToEnd run the scripts against the running stack and apply the patches to a fresh copy of the sample. Tracker's own code does not change.

### Session 48 — The walk-through's session plan and its form

**Releasable: no.**

Write the walk-through's session plan and its form, and make docs/walkthrough.md the short way in to them. The kit's docs/sessions/session-plan.md gets four sessions whose numbered steps each run a command of walkthrough.ps1, ask the person whether to go on, or apply a patch. The kit's walkthrough.form.json documents every one of those steps under the same number and in the same order, for the standalone renderer, and takes Pass, Fail or Skipped with notes that are required on Fail. WalkthroughFormTests.cs checks the form against the schema of the pinned renderer, which scripts/refresh-renderer.ps1 copies with the renderer, and holds the plan and the form together. docs/walkthrough.md and the README are brought up to date. Tracker's own code does not change.

### Session 49 — The walk-through starts with one command

**Releasable: no.**

Make the walk-through start with one command and ask the person for ten steps only. scripts/start-walkthrough.ps1 replaces walkthrough-reset.ps1: without arguments it makes a new folder outside this repository with a bare repository beside it, sets up the dabbler project there, copies the sample and the kit in, copies the form out, says so when dabbler reports that a session could not start and what puts it right, and opens the project in VS Code and the form's page in the browser. The kit gets a script that session 1 runs before the baseline: it checks what is installed and which keys are set, by name only, writes docker/.env with a generated password where there is none, starts the stack and applies the Api's migration. The kit's session plan and form are cut to the person's ten steps, numbered 1 to 10 through the four sessions, with one short field each; the engine runs everything between them without asking, gives the address of each page, and reports its own failures. walkthrough.ps1 gives those addresses, and opens the round that an approval in Clarify needs. docs/walkthrough.md becomes one short page, sending the form back moves to the end of the form, and the README and the tests are brought up to date. The four sessions, the patches and Tracker's own code do not change.

### Session 50 — The walk-through kit after its first whole walk

**Releasable: no.**

Correct the walk-through kit after its first whole walk, changing nothing in Tracker: scripts/start-walkthrough.ps1 declares the csv-parser suite expensive in the dabbler.yaml it writes, with its test holding that; and the kit's walkthrough.form.json and session-plan.md say at step 7 that the private window is signed in for that one form only and is closed once the form is submitted, and at step 8 to go back to the window signed in as admin@local.test, with WalkthroughFormTests.cs holding the two together.

### Session 51 — A build without an address, and what "Access denied" says

**Releasable: no.**

Let a deployment be recorded without an address: Url becomes optional in the domain, the contracts and the database, an address that is given is checked as today, and the testing form of a build without one names none. The walk-through kit then sends no address with its builds, because its sample is a console program. AccessDeniedCard tells someone whose sign-in a form link opened that the sign-in is for one form only, links back to that form and offers to sign in to Tracker; everyone else reads what they read today.

### Session 52 — Find the item to link, and one scrollbar

**Releasable: no.**

Let a person find the item to link instead of typing its number, and give the page of a form one vertical scrollbar. The Api's list of a project's items takes a search text that matches part of a title, a key or a number. ItemLinks gets a Find item button that opens a dialog with that search, usable from the keyboard and by a screen reader, in place of the Item number field. The pages that show a form in RendererHost fit the window, the form takes the height that is left, and Files for your answers folds to one line; a browser test in a window of 1280 by 720 proves it. Steps 2 and 6 of the walk-through kit's form, and its session plan where it speaks of them, describe the dialog.

### Session 53 — The queue of assignments

**Releasable: no.**

Give a PM of a project, and a SystemAdmin, the queue of the project's form assignments. The Api gets the list of a project's assignments (form name, whether it asks questions or for a test, item and round, whom it asks, when it was sent, its state and since when), narrowed by person and by state, and the reading of one assignment with its answers and files; everyone else is refused both. Web gets the page /projects/{id}/assignments, reached from the project's page by those who may see it, with the two filters, and each row opens the assignment as its person filled it in, in the pinned renderer, where nothing can be changed. No migration, and the renderer itself is not changed. Tests: the controllers' tests with a member who is not a PM, bUnit tests for the pages, and one browser test.

### Session 54 — Correct a submitted form

**Releasable: no.**

Let a PM of the project or a SystemAdmin correct a submitted form. A correction is a second signed record beside the person's own signed answers, with the corrected answers, a required reason and its author; the answers stay as they were, and further corrections are kept beside the first. It keeps the form's rules as a submission does, and is refused for a draft and once the form's round is decided or signed off. Every reader of answers then uses the latest correction: a round's proposal, the sign-off of a test, the analyst's check, the drafting of a next round and the spec pack. A proposal made from the answers before a correction is dropped, so it has to be made again. The item's timeline shows the correction with its author, its reason and the answers before it, and the person is told by mail. The page of session 53 gets Correct answers, and the person's own page says that the form was corrected, by whom and when.

### Session 55 — Release 0.5.0 (release: 0.5.0)

**Releasable: yes.**

Release 0.5.0: the framework packs and publishes what is on the trunk.

### Session 56 — Edit, move and close an item from its page

**Releasable: no.**

Let a person edit, move, close and delete a work item from its page. The Api gains one read action that says what the caller may do on an item now: edit it, move it to which stages and whether each move needs a reason, block, unblock, defer, resume or delete it. ItemPage shows only those. Edit saves the title, the summary, the specification and the criteria as the next revision, and the tags are set on their own; each stage the item can go to has a button, which asks for a reason where the pipeline needs one, Close asks for its resolution, and Block, Unblock, Defer and Resume are there too. A move that a gate refuses shows the Api's own words. The Api also gains the deletion of a draft: an item in Backlog that was not approved, or a task in Backlog, is deleted by its reporter or a PM with its comments, its files and its links, and any other item is refused; the page has a Delete button that asks once more. Tests cover each in the Api and on the page, and one browser test takes an issue from Backlog to Closed.

### Session 57 — An assignee and a due date

**Releasable: no.**

Give every work item an optional assignee and an optional due date. WorkItem gains both, with a migration; the assignee is a member of the item's project, and someone who is removed from the project is taken off its items. One Api action sets both, for a PM, a BA or a developer of the project; each change is an event in the item's timeline, and the new assignee is told by mail. The item's page shows both and is where they are set, and the board's cards and the list show them too. A due date that has passed on an item that is not Done or Closed is marked with the word Overdue. WorkItemQuery and the board's filters gain: assigned to me, assigned to one person, without an assignee, and overdue. Tests cover the domain, the controller, the mail, the timeline, each filter and the pages.

### Session 58 — Tasks on Web

**Releasable: no.**

Show and work the tasks of a requirement or an issue on Web. The Api gets one read of an item's tasks, each with the moves the caller may make, and a new item can be given its assignee and due date as it is created, by those who may assign. The item's page lists the tasks with stage, assignee and due date, says how many are done, and adds one with a title, a description, an assignee and a due date. A task offers Start, Complete and Reassign, in that list and on its own page, to those who may. Controller tests, bUnit tests in ItemPageTests.cs, and one browser test that adds a task, reassigns it and completes it.

### Session 59 — Search, sort and pages

**Releasable: no.**

Widen the search of a project's work items and let the list be sorted and paged. On the Api, WorkItemQuery's text is also looked for in the current revision's summary and specification, and the query gains the reporter, the days from and to which an item was reported and last changed, a sort by number, title, stage, priority, assignee, due date or last change in either direction, and a page of a given size; the answer stays a JSON list and a response header carries the number of items found, so that no other caller changes. The last change is the latest entry in the item's history, a revision or an event, so no migration is needed. On BoardPage, the search field, the reporter and the dates join the filters, the headings of the list view sort by their column, and the list shows a page at a time with the number of items found, all of it kept in the page's address. Tests in WorkItemQueriesTests, TrackerApiClientTests and BoardPageTests; the README describes it.

### Session 60 — Drag a card to another stage

**Releasable: no.**

Let a card on the board be dragged to another column, which makes the same move as the buttons on the item's page. The Api's list of items gains, for each item, its RowVersion and the moves that the person who asks may make, worked out by the method that the item's page already relies on. The board uses MudBlazor's own drop container, so that a column the item cannot go to does not take it; a move that needs a reason or a resolution asks for it in a dialog before it is made, with the same form as the item's page; and a move that the Api refuses leaves the card in its column and says why in the Api's words. Each card also has a Move to menu, which works from the keyboard. Api tests, bUnit tests, and one browser test that drags a card and reads the new stage.

### Session 61 — My work, and my forms

**Releasable: no.**

Give a person what is their own through all their projects, and let a PM cancel a form that was not submitted. The Api gets one action, GET api/my-work, with the items assigned to the caller, the items they reported, the questions to them that they have not answered yet, and their form assignments with whether each is not opened, a draft or submitted, in the projects that they are on. Home shows these as My work, where each item names its project, stage and due date, and My forms, where a form that is not submitted opens to be filled in. On the queue of assignments a PM cancels one that was not submitted, with a reason that is required and a migration to keep it. The person is mailed, their link then opens a page that says it was cancelled, by whom and why, and it takes no more answers. A submitted one is never cancelled, also when both happen at the same moment. A cancelled assignment is not waited for any more: not by the gate out of Clarify, nor by the sign-off of a testing round, and a testing round of which every assignment was cancelled counts as if nobody was asked.

### Session 62 — Projects: search, and back from the archive

**Releasable: no.**

Make archiving a project mean something, make it reversible, and make projects findable. In the Api, one MVC resource filter refuses every request that would change an archived project or what it holds, with 409 and a message that says the project is archived and that a PM can restore it; it covers the project's own addresses, a person's form assignment, and the addresses of the project's API token. Someone who is not on the project still gets the 404 they get today. A form link of an archived project mails nobody a new link. A PM restores the project with POST api/projects/{projectId}/restore. Exempt, by a marker on the action, are only restoring, archiving again (which changes nothing), a SystemAdmin's stepping in as PM (without which a project whose PM has left could never be restored), and the preview of a draft form, which saves nothing. The deletion of a person's data and the purge of old drafts are not changes to a project by its members, and go on. On ProjectsPage, a search by name filters the lists, and the archived projects are in a table of their own, shown only when a switch asks for them. On ProjectPage, an archived project says that it is archived, offers a PM Restore, and offers no change that the Api would refuse. The README says so in a short section.

### Session 63 — Users and their roles

**Releasable: no.**

Open the user pages of Dabbler.Security.Blazor in Web for a SystemAdmin (the list of users, a new user, a user's roles, the roles and the audit), each routed by a thin page of Tracker's own, because the library's whole assembly cannot be routed: its login page has the same address as Tracker's. The library stays as it is, at its pinned version. The menu's dead Security Dashboard link gives way to links to these pages, for a SystemAdmin only. A user added there joins the organization of the admin who adds them, so that they can be put on a project. Tracker adds what the library lacks: a search of the users by name and address, and a page for one user with their projects and roles on them, their name, deactivation and reactivation, and the deletion of their personal data, all through the Api, which refuses anyone who is not a SystemAdmin. The README is brought up to date.

### Session 64 — Release 0.6.0 (release: 0.6.0)

**Releasable: yes.**

Release 0.6.0: the framework packs and publishes what is on the trunk.
