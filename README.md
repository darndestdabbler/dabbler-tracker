# Dabbler.Tracker

Generated from the **dabbler-app** template — a multi-project starter with a Blazor Server web app, a Web API starter, a shared library, and bUnit tests.

## Solution layout

- `Dabbler.Tracker.slnx` — solution file
- `src/Dabbler.Tracker.Web/` — Blazor Server host with Dabbler security
- `src/Dabbler.Tracker.Api/` — starter Web API host for app-specific endpoints
- `src/Dabbler.Tracker.Shared/` — shared contracts and models
- `tests/Dabbler.Tracker.Tests/` — xUnit and bUnit tests
- `tests/Dabbler.Tracker.EndToEnd/` — Playwright tests over the running app
- `samples/csv-parser/` — an application with nothing written down, for the walk-through; it is not in the solution
- `samples/csv-walkthrough/` — the walk-through's kit, which is copied into a dabbler project with that application: a session plan, a form with the person's ten steps, a script that starts Tracker, a script for what the engine does in Tracker, and patches of the application

To see all of it work, follow the [walk-through](docs/walkthrough.md): it brings that application in, and takes two bugs and a requirement to Done. One command, `./scripts/start-walkthrough.ps1`, sets it up. An engine then does the work in four dabbler sessions, and a form says how to do the ten steps that are yours.

## Before you run

Choose the startup path that fits your workflow:

- **Podman Compose** (recommended) — fully containerised SQL Server, Mailpit, Web and Api. One-time setup, then two `podman compose` commands.
- **`dotnet run`** — connect to a local SQL Server (LocalDB or named instance) and run Mailpit separately.

---

### Podman Compose path

The template ships a `docker/` folder with a split compose stack — infrastructure (SQL Server + Mailpit) runs persistently; the app stack rebuilds on demand.

#### Prerequisites

- Podman, with its machine running (`podman machine start`) on Windows and macOS, and Docker Compose v2 (`docker-compose`), which `podman compose` runs; Docker itself need not be running
- Internet access on first build — the `Dabbler.*` platform packages restore from **nuget.org** (anonymous; no auth token). They are pinned to an exact preview version in the `.csproj` files, and the image build restores them inside the image. No local `packages/` feed or `pack-output/` copy step is required.

#### Start

```bash
# 1. Copy the env template and set your SA password
cp docker/.env.example docker/.env
#   Edit docker/.env and replace the placeholder SA password with a strong value.

# 2. Start the persistent infrastructure (SQL Server + Mailpit)
podman compose -f docker/docker-compose.infra.yml up -d --wait

# 3. Build and start the app services (restores Dabbler.* from nuget.org)
podman compose -f docker/docker-compose.app.yml up --build -d --wait
```

`--wait` returns once the services are healthy, so the app stack finds SQL Server ready.

Once up:

| Service | URL |
|---------|-----|
| Web app | <http://localhost:5010> |
| Web health | <http://localhost:5010/_health> |
| Api | <http://localhost:5020> |
| Api health | <http://localhost:5020/_health> |
| Mailpit UI | <http://localhost:8025> |

The compose files set `ASPNETCORE_ENVIRONMENT=Docker`, which activates `appsettings.Docker.json` inside the containers. That file overrides the connection string to point at the `db` container — no manual `appsettings.json` edits needed.

Web runs `Database.MigrateAsync()` at startup, which creates the security tables, and seeds `admin@local.test` and one organization with the admin in it. Tracker's own tables come from the Api's migration, which you apply to the stack's database yourself: see [Business database migrations](#business-database-migrations).

To sign in, navigate to <http://localhost:5010/login>, request a sign-in link for `admin@local.test`, then open the Mailpit UI to retrieve the link.

#### Rebuild after code changes

```bash
podman compose -f docker/docker-compose.app.yml up --build -d --wait
```

#### Tear down

```bash
# Stop the app stack (keep infra up for the next run)
podman compose -f docker/docker-compose.app.yml down

# Stop everything including SQL Server and Mailpit
podman compose -f docker/docker-compose.infra.yml down
```

---

### `dotnet run` path

#### 1. Database

Update the connection string in `src/Dabbler.Tracker.Web/appsettings.json` to point to your SQL Server instance:

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=.;Database=Dabbler.Tracker_Dev;Trusted_Connection=True;TrustServerCertificate=True"
}
```

The app runs `Database.MigrateAsync()` at startup to create the security schema and seeds `admin@local.test` with the SystemAdmin role. No manual `dotnet ef database update` is needed.

#### 2. Email (magic-link sign-in)

Start Mailpit (or MailHog) before running the app:

```bash
podman run -d -p 1025:1025 -p 8025:8025 docker.io/axllent/mailpit
```

Browse to <http://localhost:8025> to see delivered magic-link emails.

#### 3. Seeded admin user

On first run, the app seeds **admin@local.test** in the security database, and one organization, "Internal Operations", with the admin in it. Projects belong to an organization, and a project's PM can add anyone who is in the same one. To sign in:

1. Navigate to `/login`
2. Enter `admin@local.test`
3. Click **Send sign-in link**
4. Open Mailpit at <http://localhost:8025>, find the email, and click the link

## Users and their roles

A SystemAdmin has three more links in the menu; anyone else is refused the pages.

- **Users** (`/admin/users`) lists everyone, and **Search by name or address** finds someone by any part of either.
- **Roles** (`/admin/roles`) lists the roles. There is one, SystemAdmin. PM, BA, End user and Developer are roles on a project, which its PM gives on the project's page.
- **Audit log** (`/admin/audit`) shows who was given or lost a role, and which users were added, changed or deleted, by their ids.

**To add someone**, choose **New User** and give their address and name. They join your organization, so a project's PM can add them, and they can sign in at once. Tracker does not mail them: tell them the address of the sign-in page.

**To make someone a SystemAdmin**, open them from **Users**, choose **Change roles**, and then **SystemAdmin** under Available Roles. Choosing it under Assigned Roles takes it away. They have to sign in again to see the menu's links.

The page of one user (`/admin/users/{userId}`) shows their projects, with their roles on each, and does the rest:

- **Rename** changes their name wherever Tracker shows it.
- **Deactivate** stops them from signing in, and the Api refuses them at once if they are signed in. They get no mail. They stay on their projects, and all they did stays under their name. **Activate** lets them in again.
- **Delete personal data** is for good: see [Deleting a person's data](#deleting-a-persons-data).

On these pages nobody can deactivate themselves, change their own roles or delete their own data, so there is always a SystemAdmin left. A SystemAdmin who is deactivated or loses the role is signed out when they next load a page, or within a minute on a page that is open.

On the Api these are `GET api/users`, and `GET` and `PUT api/users/{userId}`, for a SystemAdmin only.

## Who runs a project

Whoever creates a project starts as its PM, adds its members, and gives each of them one or more roles: PM, BA, End user and Developer. No project needs a PM or a BA. While a project has no PM, each of its developers serves as one: they may do all that a PM or a BA may, with their own work too, and are mailed what a PM is mailed. The project page says when that is so. Once someone is made PM, a developer has only a developer's rights again. A creator who wants no PM gives themselves the Developer role, and then takes their PM role away. A project always keeps a PM or a developer: the last one cannot be taken off it.

Wherever this README says what a PM or a BA does, a developer who serves as PM can do it too.

### When a PM is away or has left

A PM who is ill or has left still counts as the project's PM, so its developers do not take over by themselves. If the project has another PM, that one carries on. If not, a SystemAdmin steps in:

1. On the **Projects** page, a SystemAdmin also sees the projects of their active organization that they are not a PM of. Choose **Step in as PM** for the project, and confirm.
2. They are now a PM like any other, and keep any other roles they had there. On the project's page they can make someone else PM, and take the absent one off the project.
3. When that is done, they can leave the project again.

Until they step in, a SystemAdmin has no more rights on a project than anyone else, except that they can read its [assignments](#who-was-asked-and-who-answered) and correct the submitted ones.

**Have two people who are SystemAdmin**, so that this does not hang on one person either. Only the seeded admin is one at first, and [gives the role](#users-and-their-roles) to someone else. The person also has to be in the organization whose projects they step in on.

### Finding, archiving and restoring a project

The **Projects** page lists the active projects, and **Search by name** finds one by any part of its name. **Show archived projects** adds the archived ones, in a list of their own.

A PM archives a finished project with **Archive** on its page. From then on it can be read, but the Api refuses every change to it and to what it holds: its name, members and API tokens, its items with their comments and files, its forms and their answers, and what dabbler posts with one of its tokens. The refusal is a 409 that says the project is archived. A form link that was already sent still opens its form, to be read, and no new one is mailed.

**Restore** on the same page brings the project back as it was. Only a PM can do that. If the project's PM has left, a SystemAdmin can [step in](#when-a-pm-is-away-or-has-left) on an archived project too, and then restore it.

On the Api these are `POST api/projects/{projectId}/archive` and `POST api/projects/{projectId}/restore`. Two things go on in an archived project, because they are about people's data and not about the project: drafts that were left too long are still purged, and a person's data can still be deleted.

### Who was asked, and who answered

**Assignments** on the project's page (`/projects/{projectId}/assignments`) lists every form that someone was asked to fill in on the project, last sent first: whether it asks for answers or for a test, its item and round, the person, when it was sent, and whether it is not opened, a draft, submitted or [cancelled](#cancelling-a-form), and since when. Narrow it to one person, to one state, or to both. "Not opened" means that no answers were saved: Tracker does not record that someone only looked at a form, and a draft that was deleted for its age shows as not opened again.

Choose a form to see it as its person filled it in, with the files they attached. Nothing in it can be changed there, except by [a correction](#correcting-a-submitted-form). Drafts can be read too, before the person has submitted them.

A PM of the project sees this, and a SystemAdmin does for every project of their active organization, without stepping in: from the project's page, or from the **Projects** page for a project that they are not on. Everyone else opens only the forms that they were asked to fill in themselves.

### Correcting a submitted form

When someone calls to say that they meant to answer differently, a PM of the project or a SystemAdmin opens their form from **Assignments** and chooses **Correct answers**. The form opens filled in as it was. Change it, give the reason, and choose **Store the correction**.

- **What was submitted stays.** The person's own answers are kept as they signed them. The correction is a record beside them, with its reason, signed by whoever made it, and so is each one after it.
- **From then on Tracker goes by the last correction**, wherever it reads an answer: for a proposed revision, a sign-off, an analyst's check, the draft of a next round and a spec pack. A revision that was proposed from the answers before is dropped, so have it proposed again.
- **Everyone can see it.** The item's timeline shows the correction with its author, its reason, what changed and the answers before it. The person is mailed who corrected their answers and why, and their own page of the form says so too.
- **It keeps the form's rules**, as submitting does. In a testing form, a criterion that is corrected to Fail or Change request needs notes and the name of an image that the person attached. A correction cannot add an image, so when there is none, have the build tested again.
- **It is too late once the round is decided**, or the testing round signed off. A draft is not corrected either: its person can still change it.

On the Api it is `POST api/projects/{projectId}/assignments/{assignmentId}/corrections` with `{"data": <the whole filled-in form>, "reason": "They called", "lastCorrectionNumber": null}`. `lastCorrectionNumber` is that of the correction that the data was made from, as `GET` on the assignment gives it, or null for the first: a correction made from older answers is refused.

### Cancelling a form

When a form need not be answered any more, a PM of the project chooses **Cancel form** beside it on **Assignments**, and gives the reason. A SystemAdmin who only reads the page cannot. It cannot be undone; ask the person again instead.

- **The person is mailed** who cancelled the form and why. The link they have still opens, to a page that says the same. The form takes no answers any more, and it is gone from their **My forms**. A draft that they saved is not submitted, and is deleted for its age like any other.
- **Nothing waits for it.** An item can leave Clarify, and a testing round can be signed off, without that answer. When every form of a testing round was cancelled, it counts as if nobody was asked to test the build: ask for another round.
- **A submitted form is never cancelled.** It is [corrected](#correcting-a-submitted-form).

On the Api it is `POST api/projects/{projectId}/assignments/{assignmentId}/cancel` with `{"reason": "Not needed"}`.

## My work and my forms

**Home** shows what is your own in all the projects that you are on:

- **My work** has the items assigned to you, the items you reported, and the questions to you that you have not answered yet. Each names its project, its stage and its due date; those that are due first come first. Items that are Done or Closed are shown when you ask for them.
- **My forms** has the forms you were asked to fill in, with how far each is. Those that you have not submitted come first: choose **Fill in** or **Continue**. No link from a mail is needed for that.

On the Api it is `GET api/my-work`.

## Changing an item on its page

The page of an item offers what the person who looks at it may do, and nothing else:

| On the page | Who | What it does |
|-------------|-----|--------------|
| **Edit** | a PM, a BA or the person who reported the item | saves the title, the summary, the specification and the acceptance criteria as the item's next revision, which needs an approval of its own |
| **Add tags**, **Edit tags** | the same | sets all of the item's tags; they are not part of a revision |
| **Set assignee and due date**, or **Reassign** on a task | a PM, a BA or a developer | says [who is to see to the item, and by when](#an-assignee-and-a-due-date) |
| **Move to** a stage | a PM or a BA, and a developer too, except out of Backlog | moves the requirement or the issue. Going back, and skipping Clarify, ask for a reason |
| **Start**, **Complete** | a PM, a BA or a developer | moves a task from Backlog to Develop, and from there to Done |
| **Add task** | every member of the project | adds [a task](#tasks) to the requirement or the issue |
| **Close** | a PM or a BA | closes a requirement or an issue for good, with a resolution; a task has no such move |
| **Block**, **Unblock** | a PM, a BA or a developer | says what the item is stuck on, in the stage it is in |
| **Defer**, **Resume** | a PM or a BA | parks the item: it keeps its stage, and cannot be moved until it is resumed |
| **Delete** | a PM or the person who reported the item | deletes a draft, after asking once more |

A stage is offered even when its gate still wants something. The move is then refused, and the page says what is missing.

**Only a draft can be deleted:** a requirement or an issue that is in Backlog and was never approved, or a task in Backlog. Its comments, files and links go with it. A draft is kept all the same while it has tasks, when a deployment carries it, and when a published form shows one of its files. Any other requirement or issue is closed instead, so that its history stays. When the project's newest item is deleted, the next new item gets its number.

`GET api/projects/{projectId}/items/{number}/actions` says what the caller may do on the item, and `DELETE api/projects/{projectId}/items/{number}?rowVersion=3` deletes a draft.

### Tasks

The page of a requirement or an issue lists its tasks, each with its stage, its assignee and its due date, and says how many are done. **Add task** takes a title, a description and, from a PM, a BA or a developer, an assignee and a due date. A task is started, completed and reassigned in that list or on its own page. Its parent moves on its own: nothing waits for the tasks to be done.

`GET api/projects/{projectId}/items/{number}/tasks` gives the tasks, each with the moves that the caller may make on it.

### An assignee and a due date

Every item can have an assignee, who is a member of its project, and a due date; neither is needed, and neither is part of a revision. Each change is in the item's timeline, and a new assignee is [told by mail](#email-notifications). Someone who is removed from the project is taken off its items.

The item's page, the board and the list show both. An item is **Overdue** from the day after its due date, in UTC, until it is Done or Closed. The board can show only the items that are assigned to you, that are assigned to one person, that have no assignee, or that are overdue.

On the Api it is `PUT api/projects/{projectId}/items/{number}/assignment` with `{"rowVersion": 3, "assigneeUserId": 12, "dueDate": "2027-01-08"}`, which sets both: null takes one away. The list takes `AssignedToMe=true`, `AssigneeUserId=12`, `Unassigned=true` and `Overdue=true`.

## Finding an item

A project's work items are shown as a board or as a list, with the same filters. **Search** looks for the text in the title, the summary and the specification as they are now, in upper or lower case, and finds an item by its key, such as `REQ-12`, or its number too. Other filters are the person who reported the item, and the first and last day on which it was reported or last changed. The days are in UTC. An item last changed when the latest entry was added to its history; a change of its tags is not in the history, so it does not count.

On the board, drag a card to another column to move the item to that stage, or use **Move to** on the card, which works from the keyboard too. While a card is dragged, the columns that take it have a dashed outline; a card that you cannot move has no **Move to** and stays in place. The rules are those of the buttons on the item's page: a move that needs a reason or a resolution asks for it first, and a move that is refused leaves the card where it was and says why.

In the list, choose the heading of a column to sort by it, and choose it again to turn the order around. An item that has nothing in that column, such as no due date, comes last either way. The list shows 50 items at a time, and says how many were found.

The page's address carries the filters, the order and the page, so a bookmark keeps a search.

On the Api it is `GET api/projects/{projectId}/items`, which takes, beside the other filters:

| Parameter | What it does |
|-----------|--------------|
| `Text=quoted field` | searches, as above |
| `ReporterUserId=12` | only what this person reported |
| `ReportedFrom=2027-01-01`, `ReportedTo=2027-01-31` | only what was reported on these days or between them; either one can be left out |
| `ChangedFrom=2027-01-01`, `ChangedTo=2027-01-31` | the same for the last change |
| `Sort=DueDate`, `Descending=true` | sorts by `Number`, `Title`, `Stage`, `Priority`, `Assignee`, `DueDate` or `LastChange`. Without `Sort`, the items come type by type, each in its order of priority |
| `PageSize=50`, `Page=2` | gives one page, of at most 200 items. Without `PageSize`, all of them come |

Each item comes with the moves that the caller may make on it, and with its `rowVersion`, which a move sends back. The answer's `X-Total-Count` header says how many items match, on every page together.

## Business database migrations

Tracker's own tables (projects, members, API tokens, forms, form links, form responses with their corrections, work items with their revisions, history, comments, links, refinement rounds, development runs and deployments, and what is known about attachments) belong to `TrackerDbContext` in the Api. They live in the same database as the security tables, but no app creates them at startup: apply the Api's migrations yourself, once the database is reachable. Run these from the repository root:

```bash
# Once per clone: install the pinned dotnet-ef
dotnet tool restore

# Create or update the tables in the Api's DefaultConnection
dotnet ef database update --project src/Dabbler.Tracker.Api --context TrackerDbContext

# After changing an entity or its mapping: write the next migration
dotnet ef migrations add <Name> --project src/Dabbler.Tracker.Api --context TrackerDbContext
```

`--context` is needed because the Api also registers Dabbler.Security's context.

### The compose stack's database

The Api's migration is applied to the stack's database as well, from the host. With the stack up, pass its connection string, with the SA password from `docker/.env`:

```bash
dotnet ef database update --project src/Dabbler.Tracker.Api --context TrackerDbContext --connection "Server=127.0.0.1,1433;Database=Dabbler.Tracker_Dev;User Id=sa;Password=<SA password>;TrustServerCertificate=True"
```

Use `127.0.0.1,1433`, not `localhost,1433`, which times out under Podman on Windows. Repeat the command after adding a migration, or after removing the `Dabbler.Tracker-sqlserver-data` volume.

## AI form drafting

A PM or BA can have the form of a refinement round drafted: 3 to 7 questions about the work item, each guess at an answer flagged for a person to confirm. The item page links each round that is not sent yet to a page where they draft, edit, preview and save the form, and then send it. Nobody is sent a form that a person has not reviewed there.

To show mockups in the form, attach the images or recordings to the item or to a comment on it, and choose **Add a walkthrough** on that page. Pick the files, put them in order, and give each step a title, a caption if it needs one, and a text for people who cannot see it. A recording also needs an image to show before it plays. A question can be tied to a step, and the form then opens the walkthrough at that step from the question.

**Draft again with AI** saves the form on the page and has new questions written in place of its own. The walkthrough stays. Claude gets the titles and captions of its steps, so that it can ask about them. A later round starts with the walkthrough of the latest earlier form that has one. Images attached to the item itself go to Claude as before, whether or not a walkthrough shows them; the files of comments do not.

A step of a `walkthrough` in a form can show a file of any item of the project, or of a comment on it: write `attachment:<id>` as the `src` of its image, video or poster. Publishing or sending the form refuses a file that is not there or is of the wrong kind, and notes the SHA-256 of each. Whoever opens the form gets links to the files that work for 7 days, and new ones each time they open it. A comment cannot be deleted while a published form names one of its files. Where a file is gone all the same, the form says that it could not be loaded.

People add a screen recording, MP4 or WebM, on the page for a new item and with a comment. Someone who answers a form attaches images. The files go from the browser through Web to the Api without being held in Web's memory.

Sending publishes the form, asks each recipient to fill it in, and mails each their own link. It works once per round, while the item is in Clarify. When a link cannot be mailed, the page says so and can mail it again.

The drafting actions are on the Api, at `api/projects/{projectId}/items/{number}/rounds/{roundNumber}/draft`:

- **`POST`** drafts the form with Claude Opus 5.6 through the Claude API. The Api reads the key from the `DABBLER_ANTHROPIC_API_KEY` environment variable only, so never put it in a file. Without it, the action answers 502 and says that drafting is not set up; everything else works.
- **`PUT`** with `{"definition": <the .form.json>}` takes a draft that an outside agent wrote, and needs no Claude key.

### Proposed revisions and approval

Once someone has answered a round, a PM or BA opens it from the item page. Claude works out what the submitted answers change in the specification and the acceptance criteria, and the page shows each change with the answers behind it, and the step of the walkthrough that a question was about. The person approves the proposal, edits it first, or records that no change is needed. Only that decision changes the item: it approves the revision and closes the round. When the item was edited while people were answering, the answers are kept and the revision is proposed again, on the newer one. When an answer is [corrected](#correcting-a-submitted-form) after the revision was proposed, it is proposed again too.

An item goes from Clarify to Develop only when every form of its undecided rounds is submitted, and its current revision is approved and has at least one acceptance criterion. An edit after the approval needs a new approval.

A requirement or an issue that is clear needs no round. While it is in Backlog and has an acceptance criterion, a PM or BA chooses **Approve** on its page, or sends `POST api/projects/{projectId}/items/{number}/approve` with `{"rowVersion": 3}`. It can then take the fast track, from Backlog straight to Develop, with a reason.

The actions of a round are at `api/projects/{projectId}/items/{number}/rounds/{roundNumber}`: `GET` and `POST` on `/proposal`, and `POST` on `/approve` and `/no-change-needed`. `POST /proposal` needs the same key as drafting; `/no-change-needed` does not.

### The key, and what is sent

For the compose stack, set the variable in the shell that runs `podman compose`; for `dotnet run`, in the shell that runs the Api.

What is sent to Anthropic is the item's title, type, summary, specification and acceptance criteria, the roles of the people to ask, the reasons, outcomes and submitted answers of earlier rounds, and the files of the item and of those answers. For a proposed revision it is the item's current text, the text that was asked about when that is another, the reason for the round, and its questions and submitted answers with the roles of those who gave them, without files. Names and addresses of the people asked are not added, but whatever people typed is sent as it is. At most 10 images, of at most 7.5 MB each, and forms of at most 100 KB are sent; of any other file, only the name. Claude Opus 5.6 needs an Anthropic organization that allows 30-day data retention.

## API tokens

A token lets dabbler, or another program, use the Api without a person signing in. Each is bound to one project, in that project's organization. A PM issues and revokes them on the project's **API tokens** page (`/projects/{projectId}/api-tokens`).

The token is shown once, when it is issued: the Api stores only its SHA-256 hash. It works until it is revoked, and a revoked one stays in the list. The program sends it with every request, and `GET api/dabbler/project` answers with the project the token is for:

```bash
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" http://localhost:5020/api/dabbler/project
```

A token opens only the addresses under `api/dabbler`, and only a token opens those. Without a valid one, the answer is 401. Send tokens over HTTPS outside your own machine.

## Handing work to dabbler

A spec pack goes out, and the results come back, while the item is in Develop. Dabbler can do both by itself (see below), or a PM, BA or developer of the project does them by hand, through the Api. No page offers it yet. The actions by hand are at `api/projects/{projectId}/items/{number}`:

- **`GET /spec-pack?repository=<where the work is to be done>`** is the pack as JSON, and **`GET /spec-pack/markdown?repository=...`** is the same pack to read. It has the approved revision, even when someone has edited the item since, with its acceptance criteria, the clarification answers it was built from, and links to the files of the item and of those answers. Nobody approves a task, so a task's pack has its current revision.
- **`POST /development-runs`** imports the results of a run, and `GET` lists them. The import also shows in the item's timeline.

```json
{
  "correlationId": "p7-REQ-12-r3",
  "runId": "website-s24",
  "repository": "acme/website",
  "sessionNumbers": [24, 25],
  "outcome": "Passed",
  "verdictSummary": "Verified after 1 round",
  "branch": "main",
  "commitShas": ["78dd8ee"],
  "changeSummary": "The list can be saved as a CSV file."
}
```

`correlationId` comes from the spec pack and says which revision was developed. `runId` is a name you choose and keep for the run: an item takes each one once, and a run cannot be changed afterwards. `outcome` is `Passed`, when dabbler's checks and review passed, or `Failed`; `commitShas` may be empty.

The links in a pack work for 7 days, for anyone who has them, without signing in. Export the pack again for new ones. They are signed with the key in `Signing.KeyDirectory` and point to `FormLinks.WebBaseUrl`.

### Dabbler's own addresses

With an [API token](#api-tokens) of the project, dabbler makes the same exchange without a person. The item's number is enough, because the token says which project is meant:

```bash
# Pull the spec pack of item 12
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" "http://localhost:5020/api/dabbler/items/12/spec-pack?repository=acme/website"

# Post the results of a run, in the JSON shown above
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" -H "Content-Type: application/json" --data @run.json http://localhost:5020/api/dabbler/items/12/runs
```

- **Posting is safe to repeat.** When the item already has a run with this `runId`, the answer is the run as it was first recorded, and nothing changes, even if the results sent now are different. Give each new run its own `runId`.
- **Outdated results are refused with 409.** That is so when the `correlationId` names another revision than the one a spec pack has now. Pull the pack again and develop that revision. An import by hand still takes such results, and keeps them with the revision they are of.
- **409 is also the answer** to both when the item is not in Develop, except for a run that was already recorded.

A token is no person, so the item's timeline shows a posted run under the name of the PM who issued the token.

### Showing what was built

After a run is posted, dabbler can post what shows its result: screenshots, and recordings where a screenshot is not enough. Each is one request, with its file and what is said about it as form fields:

```bash
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" \
  -F runId=run-1 -F key=filter-kept -F order=2 -F "title=The filter" \
  -F "caption=The filter is still set after the export" \
  -F criterionId=5b1e6c1e-6f0e-4f5e-9a53-0d6b1c8f7a21 -F file=@filter.png \
  http://localhost:5020/api/dabbler/items/12/runs/evidence
```

| Field | What it is |
|-------|------------|
| `runId` | the run that was posted; an unknown one is refused with 404 |
| `key` | dabbler's own name for this piece of evidence, once in a run |
| `order` | its place among the run's evidence, from 1 |
| `title`, `caption` | what it is called and what it shows; the caption is also what people who cannot see it are given |
| `criterionId` | the acceptance criterion that it shows, by its id in the spec pack; leave it out when it shows none |
| `file` | a PNG, JPEG, GIF or WebP image, or an MP4 or WebM recording, no larger than any other attachment may be |

The file becomes an attachment of the item, but later spec packs leave it out, because it is not part of what is asked for. As with runs, posting the same `runId` and `key` again is answered with what was recorded first. New evidence is refused with 409 when its run developed an outdated revision, and when the item is not in Develop, so post it before the item moves to Verify.

### Raising a question

When a session meets a question about a requirement or an issue that the spec pack does not settle, it raises a clarification request:

```bash
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" -H "Content-Type: application/json" \
  --data '{"correlationId": "p7-REQ-12-r3", "question": "Does the export include archived rows?"}' \
  http://localhost:5020/api/dabbler/items/12/clarification-requests
```

The item is flagged Blocked with the question, and a Clarify round is opened with a form [drafted by AI](#ai-form-drafting). The form asks the person who reported the item, or the project's PMs and BAs when that person has left the project. The answer has the `roundNumber`, and `isDrafted`, which is `false` when drafting failed: the round is there all the same, and a PM or BA can have its form drafted on its page. Drafting can take a few minutes, so give the request time.

The project's PMs and BAs are [mailed](#email-notifications) a link to the form, which goes to nobody else until one of them has reviewed it. The item stays in Develop, where it is stuck, until one of them decides:

- **Ask people:** move the item to Clarify, with a reason, and send the form. That makes the earlier approval stale, as always. Once the revision is approved, move the item back to Develop and unblock it.
- **Answer it directly:** unblock the item, with the answer as the reason.

The answer is 409 when the item is not in Develop, is blocked already, or is a task, and when the `correlationId` names an outdated revision. A request sent twice is therefore refused the second time, and opens no second round.

## Deployments and the moves that need them

Tracker does not deploy anything: whatever does, or a person, records it. A PM, BA or developer of the project can do that with `POST api/projects/{projectId}/deployments`, and `GET` lists the project's deployments for every member, the latest first. No page offers it yet.

```json
{
  "environment": "Test",
  "url": "https://test.example.com",
  "buildVersion": "1.4.2",
  "commitSha": "78dd8ee",
  "deployedAt": "2026-12-24T14:30:00-05:00",
  "itemNumbers": [12, 40]
}
```

`environment` is `Test` or `Production`. `url` can be left out when the build has no address, as a console program has none. `itemNumbers` says which items have their work in the build, because Tracker has no repository to work that out from; the deployment shows in the timeline of each. `deployedAt` cannot be in the future. A deployment cannot be changed afterwards: record it again when something was wrong.

A requirement or an issue needs these for three of its moves:

| Move | What it needs |
|------|---------------|
| Develop to Verify | a passed development run of the approved revision, with commits, and a `Test` deployment that carries the item |
| Verify to Deploy | testing of the latest `Test` deployment, with every round about it accepted (see below) |
| Deploy to Done | a `Production` deployment that carries the item |

Only what came since the item last went to Develop counts, so an item that was sent back needs a new run and a new deployment. A run counts from when it was imported, and a deployment from its `deployedAt`. Tasks need neither.

## The analyst's check

Before users are asked to test, a PM or BA can look at what the latest passed run [showed](#showing-what-was-built). Once the item is in Verify, a PM or BA requests that with `POST api/projects/{projectId}/items/{number}/analyst-checks` and `{"analystUserId": 4}`, which names a PM or BA of the project. No page offers it yet. That person is mailed a link to a form, which Tracker makes without AI:

- It shows the run's evidence as a walkthrough. The run needs at least one screenshot, because a recording shows the first one until it plays.
- It asks **Looks right**, **Wrong** or **Change request** for each acceptance criterion, and opens the walkthrough at the first step that shows the criterion, if one does. Wrong and Change request also need notes.

`GET` on the same address lists the checks for every member, with what did not look right. Once a check is answered, a PM or BA closes it with `POST` on `/analyst-checks/{roundNumber}/close` and `{"rowVersion": 7}`, where `rowVersion` is the item's:

| What the analyst said | What closing the check does |
|-----------------------|-----------------------------|
| Everything looks right | the item stays in Verify |
| A Wrong | sends the item back to Develop, with the notes as the reason |
| A Change request | sends the item to Clarify, and opens a round there for the analyst; what is wrong goes back with it |

**A check is not a test of the application.** It is made of images and recordings, so it counts for no move: Verify to Deploy still needs testing of the deployment, signed off as below, whatever a check said. An item can also be tested without a check.

## Testing what was deployed

Once an item is in Verify, a PM or BA asks members of the project to test it with `POST api/projects/{projectId}/items/{number}/testing-rounds` and `{"recipientUserIds": [4, 9]}`. No page offers it yet. Each person is mailed a link to a testing form, which Tracker makes without AI from what is there already:

- It says which build to try, and where it is if it has an address, and shows the `changeSummary` of the latest development run that passed.
- It asks **Pass**, **Fail** or **Change request** for each acceptance criterion of the approved revision. Fail and Change request also need notes and a screenshot. The person attaches the image on the page around the form and writes its file name in the form; a name that no attached image has is refused.

Each testing round is about one deployment: the latest `Test` deployment that carries the item since it last went to Develop. Its answers say nothing about a later one, so after a new deployment, ask again. `GET` on the same address lists the rounds for every member, each with its build, who was asked, when they answered, what did not pass, with the notes and a link to the screenshot that works for 7 days, and what was decided.

### Signing a round off

Once everyone who was asked has answered, but for those whose form was [cancelled](#cancelling-a-form), a PM or BA signs the round off with `POST` on `/testing-rounds/{roundNumber}/sign-off` and `{"rowVersion": 7, "failuresGoTo": "Develop"}`. `rowVersion` is the item's, and `failuresGoTo` is needed only when a criterion failed. No page offers it yet. What happens follows from the answers:

| What testing found | What signing off does |
|--------------------|-----------------------|
| Everything passed | accepts the round |
| A Fail, with `"Develop"` | sends the item back to Develop, with what was found as the reason |
| A Fail, with `"LinkedIssues"` | makes an issue of each failed criterion, linked to the item, and accepts the round |
| A Change request | sends the item to Clarify, and opens a round there for the people who asked for the change; failures go back with it, or to their issues |

Only a round about the latest `Test` deployment can be signed off. When someone does not answer, a PM can [cancel their form](#cancelling-a-form). An answer that was not meant can be [corrected](#correcting-a-submitted-form) until the round is signed off.

## Importing what an application already does

An agent outside Tracker can read an existing application and post what it does as inferred requirements. Tracker reads no repository and runs no code. It stores what is posted as untrusted data, and asks no model about it. With an [API token](#api-tokens) of the project:

```bash
curl -H "Authorization: Bearer $TRACKER_API_TOKEN" -H "Content-Type: application/json" --data @baseline.json http://localhost:5020/api/dabbler/baseline
```

```json
{
  "requirements": [
    {
      "inferenceKey": "export/csv-header",
      "title": "The export starts with a header row",
      "summary": "People open the file in a spreadsheet.",
      "specificationMarkdown": "The first row has the name of each column.",
      "acceptanceCriteria": ["The first row has the column names"],
      "evidence": [{ "sourcePath": "src/Export.cs", "note": "WriteHeader" }]
    }
  ]
}
```

`inferenceKey` is the agent's own name for the requirement: lower-case letters, digits, `.`, `_`, `/` and `-`, at most 200 characters, and once in a project. Keep it the same in every import, because it says which requirement is meant. Each requirement needs at least one place in `evidence`.

The answer has, for each requirement, its `inferenceKey`, the item's `number` and `key`, and the `outcome`:

| Outcome | When |
|---------|------|
| `Created` | the key is new: an inferred requirement is added at Done, not verified yet |
| `Unchanged` | it is what was last imported, even when a person has edited the requirement since |
| `Updated` | the text changed, which adds a revision, or only the evidence did, which replaces it |
| `Skipped` | a PM or BA has verified the requirement, even if that is stale by now, or it is closed; `reason` says which |

A batch is imported as a whole: when one requirement is wrong, the answer is 400 and nothing is saved. The requirements are reported by the PM who issued the token.

## Verifying an inferred requirement

A requirement is either stated, because someone asked for it, or inferred, because it was read from an application that already does it. An inferred one starts at Done with its evidence, the files it was read from, and nobody has verified it yet. A PM or BA of the project does that on the project's **Baseline** page, `/projects/{projectId}/baseline`. Its three tabs, each with a count, are:

- **Not yet verified**: nobody has verified the requirement since it was imported.
- **To revise**: it was verified, and a later edit, or a requirement that [changes it](#links-to-a-requirement), made that stale.
- **Verified**.

Each requirement shows its specification, its acceptance criteria and its evidence. **Confirm**, **Correct** and **Not intended** are the actions below; the other members of the project only read the page. The page gets its requirements from `GET api/projects/{projectId}/items/baseline`, and each action is a `POST` on `api/projects/{projectId}/items/{number}`:

| Address | Body | What it does |
|---------|------|--------------|
| `/confirm` | `{"rowVersion": 7}` | verifies the current revision as it is |
| `/correct` | the same as for an edit of the item | saves a new revision and verifies that one |
| `/not-intended` | `{"rowVersion": 7}` | closes the requirement as not intended, because the application does this and should not, and makes an issue in Backlog, linked to it, with its text and evidence |

`rowVersion` is the item's. Each action shows in the item's timeline. A later edit of the requirement makes its verification stale, so it needs verifying again. The new issue has no acceptance criteria: those of the requirement say what should stop, so they are in its specification, and someone writes what should happen instead. The answer is 409 for any item that is not an inferred requirement at Done.

### Links to a requirement

Two kinds of link, added on the item page like the others, say what an item has to do with a requirement:

- **Against**, from an issue: the application departs from the requirement. The requirement stays verified, because a fix restores it.
- **Changes**, from a requirement: it alters another one. When it reaches Done, the other one's verification goes stale, and its timeline says which requirement did that. A PM or BA then revises it with **Correct**, so that it still says what the application does. A link that is added after the move to Done makes nothing stale.

### Finding requirements by origin and verification

The work items page filters by **Origin** and by **Verification**, and its list shows both. **No requirement** leaves the items that should name a requirement and do not: the issues without an Against link, and the stated requirements without a Changes link, to another requirement. A link that names the item from the other side does not count.

## Email notifications

The Api mails people what they need to act on, through the SMTP server of `DabblerSecurity.Email`:

| What happened | Who is mailed |
|---------------|---------------|
| A dabbler session raised a clarification request | the project's PMs and BAs, or its BAs and developers when it has no PM, with the question and a link to the draft form |
| An item got [a new assignee](#an-assignee-and-a-due-date) | that person, with who assigned it, the due date and a link to the item |
| Someone was asked to fill in a form | that person, with their own link to it |
| A sign-off, or the closing of an analyst's check, sent an item back to Develop or Clarify | the project's PMs, BAs and developers, except the person who did that, with what was found |
| Someone's submitted answers [were corrected](#correcting-a-submitted-form) | that person, with who corrected them, why, and a link to the form |
| A form that someone was asked to fill in [was cancelled](#cancelling-a-form) | that person, with who cancelled it and why |

Only people who are still active are mailed, and only those on the project, except about a correction or a cancellation. A mail that cannot be sent is logged, and undoes nothing. A form link can be mailed again; the others are not repeated, but the item page shows the same.

## Deleting a person's data

**Delete personal data** on a user's [page](#users-and-their-roles) deletes what identifies a person, for good, once a SystemAdmin confirms it. On the Api it is `DELETE api/users/{userId}/personal-data`, which a person can also send for themselves; no page offers them that, and a SystemAdmin's own page does not either.

- **Overwritten:** their name and address in Dabbler.Security, in the tables' history too. They can no longer sign in, and everything they wrote stays, by "Deleted user".
- **Deleted:** their roles, sign-in codes, external logins and MFA, their form links, and the drafts they never submitted, with the files.
- **Kept:** submitted forms, with the address they were signed with, because a change would make the signature invalid; the corrections they made, for the same reason; and their project memberships. If they were a project's only PM, give someone else the role first, or have a SystemAdmin [step in](#when-a-pm-is-away-or-has-left).

The Api's database user needs the `ALTER` permission on the Dabbler.Security tables for this, because SQL Server deletes from a history table only while its table keeps no history.

## NuGet packages & versions

The `Dabbler.*` platform packages restore from **nuget.org** (anonymous read — no auth token in this repo or its CI). Each `Dabbler.*` reference is **pinned to the exact version of the `Dabbler.Templates` package that scaffolded this app** in the `.csproj` files — never a floating range — so restore is reproducible.

**Upgrading:** bump every `Dabbler.*` `<PackageReference>` to the next published version in lockstep (all platform packages share one version), then `dotnet restore` and rebuild.

### Offline restore (opt-in)

The default `nuget.config` is feed-only. For an air-gapped build, create a local feed and pass an override config explicitly — do **not** commit it to git:

```bash
# On a machine that has the packages, populate a local feed
mkdir packages
cp <source>/Dabbler.*.nupkg packages/

# Restore against an override config that adds the local source
dotnet restore --configfile nuget.offline.config
```

where `nuget.offline.config` adds `<add key="local" value="./packages" />` alongside nuget.org. The populated `packages/` folder is already git-ignored (`*.nupkg`/`*.snupkg`).

## Before you deploy to production

Replace these settings in `src/Dabbler.Tracker.Web/appsettings.json` before any production deployment:

| Setting | What to do |
|---------|------------|
| `DabblerSecurity.InternalApiKey` | Replace with a strong random key |
| `DabblerSecurity.MfaEncryptionKey` | Replace with a securely-generated 32-byte base64 key |
| `ConnectionStrings.DefaultConnection` | Use your production SQL Server |
| `Email.SenderType` | Switch to `Smtp` and configure `Email.SmtpHost`, etc. |

And these in `src/Dabbler.Tracker.Api/appsettings.json`:

| Setting | What to do |
|---------|------------|
| `DabblerSecurity.InternalApiKey` | The same key as Web's |
| `ConnectionStrings.DefaultConnection` | The same database as Web's |
| `DabblerSecurity.Email` | Configure `SmtpHost`, `FromAddress`, etc.: the Api mails form links and notifications itself |
| `FormLinks.WebBaseUrl` | The address people open Web at; form links, the links in notifications and the file links of spec packs point to it |
| `FormLinks.ValidDays` | How long a form link can be used, from 7 to 14 days (default 14) |
| `Drafts.RetentionDays` | How many days after its last save an unsubmitted draft is deleted (default 180) |
| `Signing.KeyDirectory` | A folder that is kept and backed up. The Api creates the private key that signs submitted forms and file links there on first use; without it, their signatures can no longer be verified |
| `Attachments.Directory` | A folder that is kept and backed up. The Api stores attachments there, in a folder for each organization |
| `Attachments.MaxImageBytes` | The size of the largest image or form's JSON file that the Api accepts (default 10 MB). Web asks the Api for this size and the next, and tells people |
| `Attachments.MaxRecordingBytes` | The size of the largest screen recording, MP4 or WebM, that the Api accepts (default 200 MB). A proxy in front of the Api must let a request of that size through |

## Handing over a release

`scripts/handover.ps1` writes everything a release hands over into one folder. Give it a new or empty folder and the version:

```bash
# Once per clone: install the pinned dotnet-ef
dotnet tool restore

pwsh scripts/handover.ps1 -Output ../tracker-0.1.0 -Version 0.1.0
```

| Output | What it is |
|--------|------------|
| `web/` | The IIS site package of Web, with the pinned renderer |
| `api/` | The IIS site package of the Api |
| `tracker-database.sql` | The Api's migrations as one SQL script, for Tracker's own tables. It is idempotent: on a database that already has some of the migrations, it applies only the rest. Web creates the security tables itself at startup |

The script needs no database. The two packages carry the settings files of this repository, so replace the settings [above](#before-you-deploy-to-production) before you deploy them.

## What's included

| Feature | Location |
|---------|----------|
| Magic-link sign-in | `src/Dabbler.Tracker.Web/Components/Pages/Login.razor` |
| Users, roles and audit | `src/Dabbler.Tracker.Web/Components/Pages/Admin/`, most of them pages of Dabbler.Security.Blazor |
| Starter API host | `src/Dabbler.Tracker.Api/Program.cs` |
| Shared contracts library | `src/Dabbler.Tracker.Shared/` |
| Pinned form renderer | `src/Dabbler.Tracker.Web/wwwroot/renderer/index.html` |

## The pinned renderer

The form renderer is a copy of `renderer/index.html` from a tagged [html-json-form-app](https://github.com/darndestdabbler/html-json-form-app) release. Never edit the copy. To move to another release, clone html-json-form-app beside this repository, change the default of `-Tag` in `scripts/refresh-renderer.ps1`, and run:

```bash
pwsh scripts/refresh-renderer.ps1
```

The script also copies that release's form schema to `tests/Dabbler.Tracker.Tests/form-schema.json`. `WalkthroughFormTests` checks the walk-through's form against it, and holds that form and the walk-through's session plan together.

The Api embeds the same file. On every submit it runs the renderer's own validation code, the text between the `BEGIN validation core` and `END validation core` lines, with [Jint](https://github.com/sebastienros/jint), and refuses answers that break the rules of the stored form version. A release without those lines fails the Api's tests.

The cases in `tests/validation-parity-cases.json` hold the two to the same answers. `ValidationParityTests` runs them twice: in `Dabbler.Tracker.Tests` with Jint, and in `Dabbler.Tracker.EndToEnd` with the renderer in Chromium.

## Running tests

```bash
dotnet test tests/Dabbler.Tracker.Tests/
```

Tests use `Dabbler.Platform.Stubs` for DI stub providers — no running app needed.

### Browser tests

`tests/Dabbler.Tracker.EndToEnd/` holds the Playwright tests. They drive the running app and read sign-in codes from Mailpit's HTTP API, so start both first. With the whole compose stack up, both are running: skip to step 3.

```bash
# 1. Mailpit, from the compose infra stack
podman compose -f docker/docker-compose.infra.yml up -d --wait mail

# 2. The Api and Web (Development, on ports 5020 and 5010), each in its own terminal
dotnet run --project src/Dabbler.Tracker.Api --launch-profile http
dotnet run --project src/Dabbler.Tracker.Web --launch-profile http

# 3. Once, after the first build: Playwright's browser
pwsh tests/Dabbler.Tracker.EndToEnd/bin/Debug/net10.0/playwright.ps1 install chromium

# 4. The tests
dotnet test tests/Dabbler.Tracker.EndToEnd/
```

`RendererBridgeTests` and `ValidationParityTests` need only step 3: they run the pinned renderer with files from disk, with no app or Mailpit running. To run one alone, add `--filter` and its name.

`MvpLoopTests` takes one requirement from the intake page to Done, with one testing round that fails. It leaves a project named "MVP loop" and the time behind on each run, and needs no Claude key. For the steps that no page offers yet it calls the Api as the seeded admin, so it needs the Api's address, `TRACKER_API_URL` (default `http://localhost:5020`), and its internal key, `TRACKER_INTERNAL_API_KEY` (default: the development key).

`ItemPageTests` takes an issue from Backlog to Closed on its page, and leaves a project named "Item page" and the time behind on each run.

`BoardPageTests` drags a card to another column of the board, and leaves a project named "Board" and the time behind on each run.

`UsersPageTests` adds a user, makes them a SystemAdmin, deactivates them and deletes their personal data, which leaves a "Deleted user" behind on each run.

`AssignmentPageTests` opens a long form in a window of 1280 by 720 and checks that only the form scrolls. It uses the Api in the same way, and leaves projects named "Long form", "Queue" and "Correction" and the time behind on each run.

`WalkthroughScriptTests` runs the walk-through's scripts, `scripts/start-walkthrough.ps1` and the kit in `samples/csv-walkthrough/`, against the same Api, with stand-ins for `dabbler`, and for `podman` and `dotnet` where they would start the stack. It needs no browser, but `pwsh` and `git`, and leaves two projects behind on each run. `scripts/check-walkthrough-patches.ps1` checks the kit's patches without the stack: it applies them to a copy of the sample, and runs the sample's tests after each.

`TRACKER_BASE_URL` (default `http://localhost:5010`) and `MAILPIT_URL` (default `http://localhost:8025`) point the tests elsewhere.
