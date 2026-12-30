# Dabbler Tracker — Solution Plan

> **Status:** DRAFT v0.6. The decisions in §2 and Q1–Q7 in §14 are made
> (2026-12-22). Everything else is a proposal for the person to
> approve, amend or reject.
> **Created:** 2026-12-22, by Claude (Opus 5.5), from the product owner's
> brief, the outside review in `outside-review.md`, and the person's
> decisions on that review.
> **Imported:** 2026-12-22, as this repository's solution plan in
> session 1, which the person confirmed. The import added the last four
> sections (what the repository holds today, constraints, guidance, and
> what was not said) and session estimates in §12. It changed none of
> the decisions.
> **Structured:** 2026-12-22, in session 2, which added the *Structure*
> section at the end: each project's contract, the dependency direction,
> and how each part is handed over. The numbered sessions are in
> `docs/sessions/session-plan.md`.
> **Amended:** 2026-12-22, after session 3, in a consultation: five
> ideas taken from the earlier `issue-tracking-with-ai` tracker (tags, a
> Deferred flag, directed questions, one typed timeline, and its
> Markdown rendering). See *Guidance*. For the person to approve, amend
> or reject like the rest.
> **Repo:** `D:\Projects\dabbler-tracker`, a git repository set up for
> dabbler, with no source code yet (see *What the repository holds
> today*).

---

## 1. What this is

One .NET 10 web application where a project's requirements and issues
move through a fixed pipeline, and the people who asked for them help
refine them through short, AI-drafted forms. It pairs with
dabbler-ai-orchestration: the app decides **what** should be built and
records **who accepted it**; dabbler does the building in the repo.

The brief asks for three things in one app:

1. **A light JTrac-like tracker**: projects, members with roles, items
   with a history, a simple board and list.
2. **Light DevOps-style work management**: requirements, issues and
   tasks with priority, status, parent/child links and filtering.
3. **Form-driven progressive refinement**: clarification before
   development, and testing feedback (UAT) after it, collected through
   forms and folded back into the item.

The thing that makes it different is not the tracker. It is a reliable
record of **what was asked, what was decided, what was built, and who
accepted it**, with each step pinned to a specific version of the item
and a specific build.

---

## 2. Decisions made (2026-12-22)

| # | Decision | What it means |
|---|---|---|
| D1 | **One app.** | One deployable and one database, not a forms app plus a PM app. Internally it keeps form-portal's split of a Blazor web tier and a separate Web API tier, which meets the brief's "middle API tier". The two reviewers' other two changes come with it: html-json-form-app is not turned into a server app, and the twelve entities become one work-item model (§5). |
| D2 | **Pause dabbler-dynamic-data-forms.** | No native MudBlazor form renderer. The existing renderer is hosted in an iframe, as form-portal already does. The successor plan stays on file in `D:\Projects\dabbler-dynamic-data-forms-plan.md`. |
| D3 | **AI-drafted clarification forms are in the MVP.** | Clarify is built with AI drafting from the start (§7), not with hand-written templates first. |
| D4 | **New repo**, named `dabbler-tracker` (Q6). | form-portal's form-specific code is carried into this repo and renamed; form-portal itself is left as it is. html-json-form-app stays a standalone product with its own repo, because offline, no-server forms have value on their own. |
| D5 | **Blazor with MudBlazor, on the Dabbler platform.** | The app is scaffolded from `dotnet new dabbler-app` and consumes the published `Dabbler.*` packages from nuget.org (§4.1). It looks, authenticates and tests like the other Dabbler apps. Only the form-specific parts of form-portal are ported; its own auth, admin, email, audit and rate limiting are replaced by `Dabbler.Security`. |

---

## 3. The repos this plan touches

| Repo | Role from here on |
|---|---|
| `html-json-form-app` | **Standalone renderer and file format.** Still works from `file://` with no server. Gains two small, backward-compatible changes for this app (§9): optional assignment metadata in the schema, and a DOM-free validation core the server can run. |
| `dabbler-platform` | **The foundation.** Supplies the `dabbler-app` template and the `Dabbler.*` packages (§4.1). Tracker consumes released packages; a gap Tracker finds is fixed there and released, not patched in Tracker. |
| `form-portal` | **Source to port from, then frozen.** Only its form-specific code moves here: drafts, signed submissions, the renderer host and `postMessage` bridge, and form-definition validation (§4.1). The YAML integration engine is not ported in v1 (§11). |
| `issue-tracking-with-ai` | **Source of ideas and one small port.** An earlier thread-based tracker for AI coding sessions, on the same stack. Its Markdown rendering is ported (§4.1); tags, the Deferred flag, directed questions and the single timeline are taken as ideas and built on Tracker's own model (see *Guidance*). The repo itself is left as it is. |
| `dabbler-tracker` | **The product, Dabbler Tracker.** This plan. |

---

## 4. Shape

```
dabbler-tracker/                         # from `dotnet new dabbler-app -n Dabbler.Tracker`
├── src/
│   ├── Dabbler.Tracker.Web/             # Blazor Interactive Server + MudBlazor; calls the Api only
│   │   └── wwwroot/renderer/            # pinned copy of html-json-form-app's index.html
│   ├── Dabbler.Tracker.Api/             # ASP.NET Core Web API: the only tier with a business DbContext
│   ├── Dabbler.Tracker.Shared/          # DTOs and contracts shared by Web and Api
│   ├── Dabbler.Tracker.Domain/          # entities, workflow rules, signing, validation (no EF, no ASP.NET)
│   └── Dabbler.Tracker.Drafting/        # AI form drafting and revision synthesis, behind interfaces
├── tests/                               # xUnit, bUnit with Dabbler.Platform.Stubs, Playwright, validation parity
├── docker/                              # the template's compose stack: SQL Server + Mailpit, Web + Api
└── docs/
```

The code namespace is `Dabbler.Tracker.*`, beside the `Dabbler.*`
NuGet packages; any part later published as a package (a client for
the dabbler integration, say) keeps that prefix. The stack is the
Dabbler platform's: .NET 10, Blazor Interactive Server, MudBlazor 9,
ASP.NET Core Web API, EF Core on SQL Server (SQLite for tests), xUnit,
bUnit, Playwright. Business data goes through the API only, as the
platform requires; the Web tier holds no business DbContext (the
template's sample `AppDbContext` in Web is removed). Web calls the API
with the platform's `X-Internal-Api-Key` header and its
`UserIdentityHandler`, which forwards the signed-in user on each
request. *Structure*, at the end of this plan, gives each project's
contract and says how each part is handed over.

### 4.1 What comes from where

| Need | Source |
|---|---|
| Solution skeleton, MudBlazor layout, Docker stack, test project | `dotnet new dabbler-app` (`Dabbler.Templates`) |
| Sign-in by magic link or 6-digit code, sessions, Entra ID later, TOTP, rate limiting, email, security audit | `Dabbler.Security` |
| Login page, user and role admin, audit log page, `<DabblerSecured>` | `Dabbler.Security.Blazor` |
| Dashboard filters ("My submissions", type, stage, priority), item edit pages | `Dabbler.Components`: `DeclarativeFilterPanel`, `EditSession<T>`, `<DirtyAwareActionRow>` |
| Server-side grid queries behind those filters | `Dabbler.Api.Querying` |
| CRUD for the plain entities (projects, members, comments) | `Dabbler.CrudSlice` over the `dabbler-crud-service` and `dabbler-crud-page` templates, as a scaffolding aid |
| bUnit stubs; Playwright without timing flake | `Dabbler.Platform.Stubs`; `Dabbler.Testing.Blazor` |
| Drafts and their purge job, ECDSA-signed submissions (`CanonicalJson`, signature service), the renderer host page and `postMessage` bridge, form-definition validation | **Ported from form-portal** |
| Markdown rendering of specifications and comments: `MarkdownService` (Markdig, raw HTML disabled), `MarkdownRenderer`, and the "View full" dialog for long text | **Ported from issue-tracking-with-ai** |
| Form links scoped to one assignment (§8), project-scoped API tokens for dabbler | **New in Tracker.** Dabbler.Security's links are sign-in links with a single shared internal API key, so both are built here. Either may move into Dabbler.Security later if a second app needs it. |
| Work items, revisions, rounds, the pipeline, AI drafting | **New in Tracker** |

`Dabbler.Reports.*` is not used in v1; status reports and printable
item histories are a candidate later.

The renderer is a **pinned copy**, refreshed by a script from a tagged
html-json-form-app release, not a live sibling reference. The
`postMessage` contract (`renderer-coupling.md` in form-portal, protocol
version 1) carries over unchanged. The first pin is `renderer-v1.1.0`,
which the person chose in session 7.

---

## 5. Data model

### 5.0 Tenancy: organizations above projects (Q7)

v1 runs with **one organization**, but the model is multi-tenant from
the first migration, because several state agencies may later want
their own organizations in one deployment:

- **Organization** is Dabbler.Security's: the tenant (an agency, a
  company). **Project** belongs to exactly one organization. A person's
  per-project roles live in Tracker's `ProjectMember`, not in
  Dabbler.Security role assignments.
- **Every business row carries `OrganizationId`** (the platform's
  standard entity shape), set from the project, never from the caller.
  Dabbler.Security's org-scope filter then keeps one agency's projects,
  items, forms, responses and attachments out of another's, and
  Tracker's project-membership checks narrow it further inside the
  organization.
- Anything that crosses tenants is named per organization: item numbers
  are per project, form ids are unique within an organization, blob
  storage paths start with the organization id, and API tokens and form
  links are bound to one organization's project.
- One person may belong to several organizations (a contractor working
  for two agencies) and switches between them with Dabbler.Security's
  organization switcher. Within an organization, all their project roles
  apply at once.
- What stays per deployment, not per organization: the stage names and
  gates (§6), Dabbler.Security's `security-config.json`, and the drafting
  model. Per-organization branding, email sender and retention policy
  are a later increment, needed only once a second agency arrives.
- **Tests from increment 1** seed two organizations and prove that no
  API action, list, search, attachment download or form link leaks
  across them, even with one organization in production.

The brief's twelve foundational entities become one work-item model,
and every one of the twelve still has a clear home:

| Brief entity | Becomes |
|---|---|
| Role | `ProjectRole` values: PM, BA, EndUser, Developer. System administration uses Dabbler.Security's baked-in roles (`SystemAdmin`, `UserAdmin`). See Q7. No project needs a PM or a BA: see below the table. |
| User | The Dabbler.Security user, referenced by id. |
| Project | `Project`, plus `ProjectMember` (User, Project, Roles[]). Roles belong to the membership, so a person can be a Developer on one project and an EndUser on another. |
| RequirementSubmission, IssueSubmission | A `WorkItem` with `Type` = Requirement or Issue, its first `WorkItemRevision`, and, when the item came in through an intake form, that `FormResponse`. |
| Task | A `WorkItem` with `Type` = Task and a parent item (one level of nesting). |
| IssueForm, FeedbackForm | `FormDefinition` + `FormVersion`, with `Purpose` = Intake, Clarify or Verify. |
| FeedbackSubmission | `FormResponse`, with `Purpose` = Verify. |
| RequirementRefinement, IssueRefinement, FeedbackRefinement | `RefinementRound`, with `Kind` = Clarify or Verify. |

**No project needs a PM or a BA**, because not every team can afford
one. On a project that has no PM, each Developer serves as one: they may
do all that a PM or a BA may, their own work included, and are mailed
what a PM is mailed. Once the project has a PM, a Developer has only a
Developer's rights again. The stored roles do not change. A project
always keeps a PM or a Developer. When its PM is ill or has left, a
SystemAdmin of its organization can make themselves a PM of it, and is
then one like any other; until then, being SystemAdmin gives no rights
on a project.

### 5.1 Core entities

- **WorkItem**: `Id`, `ProjectId`, `Type`, `Number` (per project, e.g.
  REQ-12 / ISS-40), `Title`, `Stage` (§6), `Resolution` (set only when
  closed), `IsBlocked` + `BlockedReason` + `BlockedByItemId`,
  `IsDeferred` + `DeferredReason` (§6), `Tags` (short labels,
  normalized to lower case and scoped to the project; they belong to
  the item, not to a revision, and are not custom fields),
  `PriorityRank` (ordered separately for requirements and issues, as the
  brief asks), `Severity` (issues only), `OwnerUserId`,
  `ReporterUserId`, `ParentItemId`, `CurrentRevisionId`, `RowVersion`.
- **WorkItemRevision**: a snapshot that cannot be edited once saved.
  `RevisionNumber`, `Summary`, `SpecificationMarkdown`,
  `AcceptanceCriteria[]` (each with a stable id, so testing feedback
  can answer criterion by criterion), `CreatedBy`, `ApprovedBy`,
  `SourceRoundId`. "Current truth" is always the item's current
  revision, never a pile of old form answers.
- **FormDefinition / FormVersion**: a form's identity, owned by a
  project, and its published versions. A published version cannot be
  edited; a change publishes a new one. `DefinitionJson` holds the
  `.form.json` definition.
- **FormAssignment**: one request for one person to fill in one form
  version, optionally tied to a work item and the revision it is based
  on. This is what a magic link points at (brief 1.f).
- **FormResponse**: a draft or submitted answer to an assignment.
  `DataJson` is stored as character data (brief 1.b.ii). The searchable
  metadata lives in its own columns (brief 1.b.iii): form id and
  version, project, item, submitter user and email, status, saved and
  submitted times, and form-portal's ECDSA `Signature` and `KeyId`.
- **RefinementRound**: the record that makes refinement traceable.
  `Kind`, `WorkItemId`, `BaseRevisionId`, its assignments and responses,
  `ProposedRevisionId`, `Outcome` (Accepted, AcceptedWithEdits,
  NoChangeNeeded, Abandoned), `DecidedBy`, `DecidedAt`. A round is a
  decision-making step that may produce a new revision, or may conclude
  that none is needed.
- **Deployment**: `ProjectId`, `Environment`, `Url`, `BuildVersion`,
  `CommitSha`, `DeployedAt`. Testing sign-off is tied to one of these.
- **DevelopmentRun**: links an item revision to dabbler work: repo,
  session numbers, a stable run id, outcome, verdict summary, branch,
  commit SHAs.
- **Comment**, **Attachment** (metadata in the database, bytes in blob
  or file storage, with SHA-256, MIME type and size limits; links to an
  item, a comment or a response; screenshots are pasted or uploaded as
  attachments, never embedded in JSON), **ItemLink** (duplicates,
  relates-to, blocks, against, changes), **WorkItemEvent** (append-only history the user
  can see, each event with a `Kind`, who did it, when, and the reason)
  and **AuditEvent** (the security audit trail, carried over from
  form-portal).
- A **Comment** may be addressed to one project member
  (`AddressedToUserId`), which makes it a **directed question**; that
  person's first reply answers it (`AnsweredAt`). It is the light way
  to ask one person one thing, and it is one answer to form fatigue
  (§13). A question gates no stage move and never changes the item:
  anything that should change the specification still goes through a
  Clarify round.
- The item page shows **one timeline**: comments and `WorkItemEvent`s
  merged in time order, each entry labelled with its kind. The two stay
  separate tables; the timeline is a read model, not a shared entity.

### 5.2 Workflow actions, not generic CRUD

Brief item 2.f asks for CRUD on every foundational entity. The plan
offers full CRUD only where it is safe (projects, members, comments,
draft items), and **workflow actions** everywhere else: *create item*,
*request clarification*, *submit response*, *approve revision*,
*transition item*, *record development run*, *record deployment*,
*sign off*, *step in as PM*. A submitted response, an approved revision and the history
can never be edited or deleted through the API; PII deletion is a
dedicated action, ported from form-portal's existing one.

---

## 6. Pipeline

One fixed set of stages for both requirements and issues, as the brief
asks, with explicit ways out. Where this section says a PM or BA, a Developer
who serves as PM (§5.0) may do it too:

**Backlog → Clarify → Develop → Verify → Deploy → Done**, plus
**Closed** with a resolution of Rejected, Won't do, Duplicate, Cannot
reproduce or Not intended. The last is only for an inferred requirement,
which starts at Done because it describes what the application already
does, and closes when a PM or BA says it should not.

- **Verify** replaces the brief's **Refine**. Both reviewers flagged
  the clash: the product's whole pitch is *progressive refinement*,
  most of which happens in Clarify, so a stage named Refine invites
  confusion daily. (Open question Q1.)
- **Done** is new and terminal. Without it, Deploy becomes a place
  items never leave.
- **Blocked** is a flag, not a column, so the board still shows *where*
  an item is stuck.
- **Deferred** is a second flag, for an item parked on purpose rather
  than stuck. A PM or BA defers it with a reason and resumes it later;
  both are recorded. A deferred item keeps its stage, cannot change
  stage until it is resumed, and is hidden from the board and list
  unless asked for.
- **Backward moves** are allowed and always recorded with a reason:
  Verify → Develop (it doesn't work), Develop or Verify → Clarify (a
  scope gap). Going back to Clarify marks earlier approvals stale.
- **Fast track**: an item whose current revision already has approved
  acceptance criteria may go Backlog → Develop, with the reason
  recorded. A clear bug with repro steps should not be forced through a
  form. A PM or BA approves such an item while it is in Backlog, once it
  has an acceptance criterion.
- **Tasks** take the stages Backlog → Develop → Done only.

| Move | Gate |
|---|---|
| Backlog → Clarify | A PM or BA prioritizes it. |
| Backlog → Develop | The fast track: the current revision has at least one acceptance criterion and is approved, and a PM or BA gives the reason. |
| Clarify → Develop | No required assignment still open; every `requiresHumanReview` value confirmed; the current revision approved by a PM or BA and has at least one acceptance criterion. |
| Develop → Verify | At least one linked development run that passed dabbler's checks and review, with commits recorded, and a Deployment to a test environment. |
| Verify → Deploy | Required testing forms signed off against that Deployment; every failed criterion either sent back to Develop or split into a linked Issue. |
| Deploy → Done | A production Deployment recorded. |

---

## 7. Clarification and testing loops (D3)

### 7.1 Clarify

1. An item enters Clarify. A PM or BA clicks **Request clarification**
   and picks the people to ask.
2. **Dabbler.Tracker.Drafting** reads the item's current revision, its acceptance
   criteria, earlier rounds, and each recipient's role, and drafts a
   `.form.json` of **3 to 7 questions**. Its best guesses are pre-filled
   and flagged `requiresHumanReview`, so people confirm or correct a
   concrete proposal instead of facing a blank box. The renderer already
   enforces those confirmations.
3. The PM or BA reviews and edits the draft, then sends it. (A project
   may later allow sending without review; not in v1.) The form is
   published as a `FormVersion`, one `FormAssignment` per recipient,
   each pinned to the base revision, and a magic link is emailed to each
   recipient.
4. Answers are validated on the server (§9) and submitted.
5. Dabbler.Tracker.Drafting combines the base revision with the answers into a
   **proposed revision**, shown as a diff of the specification and the
   acceptance criteria, with each change linked to the answer behind it.
6. A PM or BA approves it, edits it, or records that no change is
   needed. The round closes with that outcome. **Answers never change
   the item directly.**
7. If the item changed while people were answering, the answers are
   kept and the proposal is built against the newer revision, for a
   person to reconcile.

**Rounds are capped as a warning, not a block**: after two rounds on one
item, the app shows "needs a live conversation" and asks for a reason to
open a third.

Drafting sits behind `IFormDrafter` and `IRevisionSynthesizer`. The v1
implementation calls the Claude API, with its key in an environment
variable, never in a file. The same operations are on the API, so an
outside AI agent (a dabbler session, say) can draft and submit through
the API with no key in the app at all. Form answers and attachments are
treated as untrusted data and are never used as instructions to any
model.

### 7.2 Verify (UAT)

When an item reaches Verify, the app drafts a testing form from the
revision's acceptance criteria and the development run's change summary.
Each criterion becomes **Pass / Fail / Change request**; a screenshot and
notes are required only on Fail or Change request (`visibleWhen`). The
assignments are pinned to the Deployment (environment, build, commit).
A failure sends the item back to Develop or creates a linked Issue; a
change request opens a Clarify round. A later Deployment never inherits
an earlier sign-off.

---

## 8. Access and magic links

Magic links stay the way in, as the brief asks, but in two kinds, plus
tokens for machines:

1. **Form links** (respondents, often occasional or external): scoped to
   one assignment, one user and one project, and nothing else. Valid for
   7 to 14 days (configurable), reusable within that window so a draft
   can be resumed, and read-only once the response is submitted.
   Redeeming one asks for a **6-digit code** sent to the same address,
   so a forwarded link cannot be used under someone else's name; the
   page also offers "Not you? Request your own link."
2. **Sign-in links** (PMs, BAs, developers): Dabbler.Security's magic
   link or 6-digit code, short-lived (10 minutes by default), exchanged
   for a session cookie. Entra ID sign-in, which Dabbler.Security
   already supports, is a later increment.
3. **API tokens** for dabbler and other automation, scoped to one
   project, built in Tracker.

Form links are Tracker's own. Their 6-digit check reuses Dabbler.Security's
code flow to prove the address, then grants a session limited to that
one assignment.

For both link kinds: tokens are random and stored only as hashes.
**Opening a link never uses it up.** Corporate email scanners open links
before people do, so the landing page waits for an explicit click (a
POST). Tokens are kept out of logs, referrers and later URLs, issuing
and redeeming are rate-limited, and every request rechecks membership
and assignment status. A project id inside a `.form.json` is never
treated as authority.

---

## 9. Changes to html-json-form-app

Both are backward compatible and done as sessions in that repo, so the
standalone renderer gains them too:

1. **Schema**: an optional `assignment` block: `projectId`,
   `assignmentId`, `formId`, `formVersion`, `issuedTo`. The server
   stamps it into each copy, so a downloaded or offline copy still says
   where it came from (brief 1.b.i). It is information, not
   authorization.
2. **Validation core for the server** (brief 1.h). The renderer checks
   required fields, `visibleWhen` and cross-field rules in JavaScript.
   Writing a second rule engine in C# would drift from it; Carbon called
   this the top technical risk. **Proposal:** move the renderer's
   validation into a delimited block of pure functions with no DOM
   access, still inside the single `index.html`. `Dabbler.Tracker.Api` extracts
   that block and runs it with Jint (a .NET JavaScript interpreter). A
   parity suite of form-and-answer cases runs in both places in CI. (Open
   question Q2.)

---

## 10. dabbler integration

The app owns **scope and acceptance**; dabbler owns **the repo, the
sessions, the checks and the commits**. The app never clones a repo,
runs code, holds a coding agent's provider keys, or runs CI.

The thinnest useful contract, built manual-first:

- **Spec pack out.** For an item in Develop, the app produces a
  revision-pinned spec pack (JSON plus Markdown): item id, revision,
  specification, acceptance criteria, the clarification answers it was
  built from, signed attachment links, target repo, and a correlation
  id. The operator, or the orchestrator acting for them, inserts
  sessions into the repo's session plan from it. One item may need
  several sessions; entering Develop does not create exactly one.
- **Results in.** A development run records session numbers, outcome,
  verdict summary, branch and commits, plus a short change summary for
  the testing form.
- **Later (increment 5):** the same exchange over the API. Dabbler pulls
  spec packs and posts run events, idempotently, with a check for
  results built against an outdated revision. A session that hits a
  requirement question it can't settle posts a clarification request,
  which flags the item Blocked and drafts a Clarify form.

What changes on the dabbler side is a separate proposal for that repo,
not part of this plan.

---

## 11. Not in v1

- The native MudBlazor renderer (D2).
- Workflow designers, per-project custom stages, and JTrac-style custom
  fields. Add custom fields later, only where real projects show the
  need.
- Sprints, capacity, estimates beyond an optional field.
- Porting form-portal's YAML integration engine (submissions into other
  databases). Nothing in this product needs it yet.
- Running deployments. The app records them; CI/CD does them.
- Sending AI-drafted forms without a person reviewing them first.
- AI approving revisions or signing off testing. A person always does.

---

## 12. Increments

Each is a set of dabbler sessions that ships something usable. The
session counts are rough estimates, one session being a focused unit of
at most about three work steps. Session 2 makes the real breakdown.

| # | Increment | What it delivers | Sessions (est.) |
|---|---|---|---|
| 0 | **Foundations** | `dotnet new dabbler-app -n Dabbler.Tracker` on the current `Dabbler.*` packages; remove the template's samples; Dabbler.Security sign-in working end to end; port form-portal's drafts, signing, renderer host and bridge, and form-definition validation; pinned renderer with refresh script; fresh EF migrations; dabbler bootstrap (already done, before session 1); CI. | 5–6 |
| 1 | **Projects and forms** | Projects, members and project roles; form definitions with versions; assignments; form links with POST redemption and the 6-digit code; drafts and submission; html-json-form-app's assignment block; server-side validation (decision Q2). Covers brief items 1.b–1.j. | 5–6 here, plus 2 in html-json-form-app (§9) |
| 2 | **Tracker** | Work items, revisions, the board and list with "My submissions", type, stage, priority and tag filters; intake (submit an issue or requirement, paste a screenshot, attach an intake form's JSON); comments, directed questions, attachments, and one timeline of comments and history; Markdown rendering; the Deferred flag; the stage rules and gates that don't depend on later increments. Covers brief items 2.c–2.f. | 5–6 |
| 3 | **Clarify** | Rounds; AI drafting with pre-filled guesses; review and send; proposed revision with a diff; approval; the round-cap warning; reconciling answers that arrived after the item changed. | 4–5 |
| 4 | **Develop and Verify** | Manual spec pack export and run import; Deployments; AI-drafted testing forms pinned to a Deployment; pass, fail and change-request handling; Deploy → Done. **This completes the MVP.** | 4–5 |
| 5 | **Automation** | API tokens; the dabbler endpoints; mid-session clarification requests; notifications. | 3–4 |
| 6 | **As needed** | SSO; custom fields; per-project settings; a portable export of one project (issue-tracking-with-ai exported a project as a SQLite file); anything real use asks for. | Not estimated |

**The MVP is proven** when one real requirement and one real bug each go
from intake through Clarify, Develop and Verify to Done, with at least
one failed testing round that goes back to Develop. A happy-path demo
alone does not prove it.

---

## 13. Top risks

1. **Form fatigue.** If every small change sends people forms, they will
   route around the app. Keep forms short, pre-filled and optional for
   clear items, and measure time to an approved revision, not forms
   completed.
2. **Validation drift** between the renderer and the server (§9, Q2).
3. **Stale evidence.** Answers, development runs and sign-offs must all
   be pinned to revisions and Deployments from the first increment, not
   added later.
4. **Tenant and project isolation.** Every API action checks the
   organization, then project membership and role; a project id or role
   label alone proves nothing. Retrofitting `OrganizationId` after data
   exists is the expensive mistake §5.0 avoids.
5. **AI overreach and data exposure.** People approve every scope change
   and sign-off. Send models only what drafting needs.
6. **Retention.** Signed submissions, history that cannot be edited, PII
   deletion and offline copies need one written retention policy. A
   downloaded file cannot be called back.

---

## 14. Questions for the person

Q1–Q5 were decided on 2026-12-22: the person accepted each
recommendation as written.

| # | Question | Decision |
|---|---|---|
| Q1 | Rename the fourth stage from **Refine** to **Verify**? | **Yes.** Both reviewers recommended it (Astra said "Validate"). |
| Q2 | How should the server validate forms: run the renderer's own validation code with Jint, or define a shared rule format that a C# and a JavaScript engine both implement? | **Jint on the renderer's code.** One engine, and the parity suite proves it. |
| Q3 | Which model does Dabbler.Tracker.Drafting call in v1? | **The latest Claude model** through the Claude API, behind the interfaces in §7.1, so it can be swapped. |
| Q4 | Database: SQL Server as form-portal uses, with SQLite for tests? | **Yes**; keep what form-portal is. |
| Q5 | Should form-portal be archived once increment 0 has ported it? | **Yes**, with a README pointing here. |
| Q6 | The product name, the repo name, and the code prefix. | **Dabbler Tracker**, repo `dabbler-tracker`, namespace `Dabbler.Tracker.*` (decided 2026-12-22). Staff already call the orchestrator "Dabbler", so the product needs a second word that stands alone in speech ("put it in Tracker"). |
| Q7 | How do Tracker projects relate to Dabbler.Security **organizations**? (a) One organization per company, and Tracker's own `ProjectMember` holds per-project roles as a union; or (b) each project *is* an organization, so Dabbler.Security's org filter, org switcher and per-org role assignments do the project scoping. | **(a)** (decided 2026-12-22). Several state agencies may later want their own organizations in one deployment, so an organization is the **tenant** and projects live inside one: see §5.0. The reasoning for (a) over (b): Dabbler.Security has no role inheritance and makes a person with several roles switch between them one at a time; the brief wants a user to hold several roles at once (a PM who also develops), and the workflow gates ask "is this person a PM or BA on this project?", which a union answers directly. (b) gives row scoping for free but makes every multi-role person switch roles to act. |

---

## What the repository holds today

As of session 1 (2026-12-22), the repository holds planning and
framework files only. It has **no source code, no project or solution
file, no tests and no build**.

| Path | What it is |
|---|---|
| `AGENTS.md`, `CLAUDE.md` | Instructions for the AI orchestrator, written by `dabbler bootstrap`. |
| `dabbler.yaml` | The repository's dabbler declaration: `posture: greenfield`, no test suite and no `packaging:` block yet. The skeleton session declares the suite (Session 2's rules). |
| `.gitignore` | Ignores `.dabbler/`, the router's machine-side state. |
| `.vscode/settings.json` | Editor settings, including the reviewer and auxiliary models. |
| `docs/planning/solution-plan.md` | This plan. |
| `docs/planning/outside-review.md` | The product owner's brief, word for word, and two cross-provider design reviews of it (see *Guidance*). |
| `docs/sessions/session-plan.md` | The numbered sessions. Today it holds only session 1 (this plan) and session 2 (structure and session breakdown). |

The sibling repositories in §3 (`html-json-form-app`, `dabbler-platform`,
`form-portal`) live outside this repository, and this session did not
read them. Increment 0 is where code first comes in from them.

---

## Constraints

The person's constraints, in their words where they gave words. First,
from the brief in `outside-review.md`:

- "a single, integrated application" combining "select streamlined
  JTrac-like functionality", "select streamlined DevOps-like management
  of requirements, issues, and tasks" and "form-powered progressive
  refinement of requirements, issues, and feedback (UAT)".
- "a .NET 10 Web Application with a Middle API Tier that communicates
  with the database".
- "Have the API Store Data in a Database using Entity Framework".
- "Ensure that JSON forms include a project ID"; "Ensure that the JSON
  submissions is stored as character data"; "Ensure that submissions
  include relevant metadata (e.g., form ID and version, submitter's
  email, submission date)".
- A magic link to a form, sent by email to a registered user, "in lieu
  of a login".
- "standardize on the name and number of buckets in the pipeline", with
  requirements and issues sharing the Backlog "but them separately marked
  and prioritized".
- With dabbler-ai-orchestration, it should provide "a very powerful tool
  set for managing software projects and developing them with AI".

Then the person's decisions of 2026-12-22, which refine the brief (§2
and §14):

- **D1:** one app, one deployable, one database, with a Blazor web tier
  and a separate Web API tier as the "middle API tier".
- **D2:** no native MudBlazor form renderer. The existing renderer is
  hosted in an iframe.
- **D3:** AI-drafted clarification forms are in the MVP.
- **D4:** a new repo, `dabbler-tracker`. html-json-form-app stays a
  standalone, serverless product, and is not turned into the web app
  that brief item 1.a describes.
- **D5:** Blazor with MudBlazor on the Dabbler platform, from `dotnet
  new dabbler-app`, consuming the released `Dabbler.*` packages. A gap
  found in the platform is fixed and released there, never patched in
  Tracker.
- **Q1:** the fourth stage is **Verify**, not Refine. **Q2:** the server
  validates forms with Jint, running the renderer's own code. **Q3:**
  drafting calls the latest Claude model, behind interfaces. **Q4:** SQL
  Server, with SQLite for tests. **Q5:** form-portal is archived once
  ported. **Q6:** the name is Dabbler Tracker, the namespace
  `Dabbler.Tracker.*`. **Q7:** an organization is the tenant, projects sit
  inside it, and `ProjectMember` holds the per-project roles.

The Dabbler platform adds one constraint that D5 brings with it:
business data reaches the database **only through the API**. The Web
tier holds no business `DbContext` (§4).

No *Production split* has been recorded.

---

## Guidance

**`docs/planning/outside-review.md`** is the one guidance document in
this repository. It holds the brief and the prompt sent to two reviewers
from other providers, Astra (`gpt-6-astra`, OpenAI) and Carbon
(`gemini-4-carbon`, Google), with both replies exactly as received.

- **The brief.** It is the source of the brief items this plan cites
  (1.a–1.j and 2.a–2.f), the twelve foundational entities (§5), and the
  five-bucket pipeline (§6).
- **Taken from both reviewers:** one deployable with internal module
  boundaries; html-json-form-app kept as the portable, serverless
  renderer and format; the native renderer paused (D2); one `WorkItem`
  with an immutable `WorkItemRevision`, and a generic form definition,
  version and response; a refinement modelled as a round that may or
  may not produce a revision; workflow actions instead of generic CRUD;
  Done, the closure resolutions, Blocked as a flag, and recorded
  backward moves; testing pinned to a Deployment; a thin dabbler
  contract with execution kept out of the app; and most of the top
  risks in §13.
- **Taken from Astra:** the stable run id and a correlation id in the
  spec pack; manual export and import first, with an idempotent API
  later; the MVP proof that needs a failed testing round (§12); and the
  retention and data-exposure risks.
- **Taken from Carbon:** the name Verify (Q1); fast-tracking clear bugs;
  the gate table in §6; AI drafting of 3 to 7 questions pre-filled with
  `requiresHumanReview`; the two-round cap, kept as a warning rather
  than a block; Pass / Fail / Change request in testing forms; three
  kinds of access, with scanner-safe POST redemption and a 6-digit step-up
  code; Jint for server-side validation (Q2); and attachments in blob
  storage.
- **Not taken:** both reviewers wanted form-portal itself extended. D4
  starts a new repo and ports only form-portal's form-specific code.
  Astra let the UI skip calling its own API over HTTP; D1 and the
  platform keep a separate API tier. Astra proposed the names Validate
  and Release; the plan uses Verify and Deploy. Astra wanted
  human-written templates before AI authoring; D3 puts AI drafting in
  the MVP. Astra wanted single-use form links; §8 makes them reusable
  within their window, behind a 6-digit code. Carbon proposed
  per-project custom fields and sending forms without review; both are
  deferred (§11). Carbon put the dabbler bridge before testing; §12 puts
  manual Develop and Verify first and the API afterwards.

**`D:\Projects\issue-tracking-with-ai`** is a second source, read in a
consultation after session 3 (its README, and its Markdown service and
renderer). It is an earlier tracker of the person's for AI coding
sessions, in which every issue is a thread of typed posts.

- **Taken:** tags with match-all filtering; Hold and its Deferred
  status, as the Deferred flag (§6); a post addressed to a person
  (`Check`), as the directed question (§5.1); the thread in which every
  reply and status change sits in one timeline (§5.1); and its Markdown
  rendering, ported (§4.1).
- **Left for later:** exporting one project as a SQLite file (§12,
  increment 6).
- **Not taken:** the model in which everything is a Post, since §5
  keeps one work item with immutable revisions; actor ids passed in the
  request body, since Dabbler.Security identifies the caller; BATON
  hand-off posts, since dabbler keeps its own session records; and
  Pending Review with owner-only closing, since the gates in §6 already
  require a PM or BA to approve and a person to sign off.

The plan also refers to documents outside this repository: form-portal's
`renderer-coupling.md` (the `postMessage` contract, protocol version 1)
and `D:\Projects\dabbler-dynamic-data-forms-plan.md` (the paused
successor). Session 1 did not read them. Increment 0 reads
`renderer-coupling.md` when it ports the bridge.

---

## Not said

These are matters the person has not settled. They stay open for a
later session to raise, and nothing here decides them.

- **Production hosting:** IIS, a Windows service, containers or a cloud
  host. The template brings a Docker compose stack for development (§4).
- **CI:** which CI service runs the builds and tests in increment 0.
- **Attachment storage:** Azure Blob, another blob store, or the file
  system (§5.1 allows "blob or file storage").
- **Email in production:** the SMTP relay or email service behind
  Dabbler.Security's sender. Development uses Mailpit.
- **Retention:** the written retention policy that risk 6 (§13) calls
  for, covering signed submissions, history, PII deletion and offline
  copies.
- **Accessibility target for Tracker's own pages.** The renderer is
  tested to WCAG 2.1 AA, but the plan does not set a level for the
  Tracker pages.
- **Release numbering** for Tracker, and whether it publishes to a feed
  at all.
- **The MVP's real items:** which project, requirement and bug serve as
  the proof in §12.

---

## Structure

Session 2 added this section. It turns the shape in §4 into projects,
each with a contract, and says how each part is handed over. It changes
no decision. The projects are the ones §4 names, plus the template's
test project and one project for browser tests. Each is a `.csproj`
listed in the root solution file, and each reaches a sibling only by
`<ProjectReference>`.

### Projects

| Project | Path | What it is for |
|---|---|---|
| `Dabbler.Tracker.Domain` | `src/` | Entities (§5), the pipeline and its gates (§6), revision and round rules, the signing ported from form-portal (`CanonicalJson`, ECDSA signature service), and form-definition validation. No EF, no ASP.NET, no HTTP. |
| `Dabbler.Tracker.Shared` | `src/` | The request and response records Web and Api exchange, the enums both show, and the API's route constants. No behaviour. |
| `Dabbler.Tracker.Drafting` | `src/` | `IFormDrafter` and `IRevisionSynthesizer` (§7.1), and their v1 implementation over the Claude API (Q3). |
| `Dabbler.Tracker.Api` | `src/` | ASP.NET Core Web API. The only business `DbContext` (EF Core, SQL Server; SQLite in tests) and its migrations; the workflow actions (§5.2); form links and their 6-digit step-up (§8); server-side validation with Jint (Q2); attachment storage; the audit trail. |
| `Dabbler.Tracker.Web` | `src/` | Blazor Interactive Server with MudBlazor. Sign-in and admin pages from `Dabbler.Security.Blazor`; the board, lists and edit pages; the renderer host page, the pinned renderer in `wwwroot/renderer/`, and the `postMessage` bridge (protocol version 1). |
| `Dabbler.Tracker.Tests` | `tests/` | xUnit and bUnit tests, and the validation parity suite (§9). Runs with no network, no browser and no API key. |
| `Dabbler.Tracker.EndToEnd` | `tests/` | Playwright tests over the running app (`Dabbler.Testing.Blazor`). |

### Dependency direction

```
Web ──► Shared
Api ──► Shared, Domain, Drafting
Drafting ──► Domain
Domain, Shared ──► nothing in this solution
Tests ──► every src project
EndToEnd ──► nothing by project reference (it drives the app through a browser)
```

Web never references Domain, Drafting or Api: everything it knows about
the business comes over HTTP as Shared's records, which is what keeps
business data behind the API (§4). The Api maps Domain to Shared at its
edge. The `Dabbler.*` packages come from nuget.org (D5): `Dabbler.Security`
in both Web and Api, `Dabbler.Security.Blazor` and `Dabbler.Components`
in Web, `Dabbler.Api.Querying` in Api.

### Contracts

**Domain.** *Going in:* plain values, never a request, a `DbContext` or a
clock it reads itself (the caller passes the time). *Coming out:* a
stage move, a gate check or a revision approval returns either the new
state or a refusal with its reasons, in words the Api can show; a saved
revision, a submitted response and a history event have no setter that
changes them; a signature verifies only over the exact canonical JSON
it signed. *How it fails:* an expected business refusal is a result,
not an exception; an exception means a programming error, such as a
null argument.

**Shared.** *Going in:* nothing. *Coming out:* records that serialize to
JSON and back unchanged. *How it fails:* it does not fail at run time;
Web and Api ship together, so a breaking change shows up as a build
failure in one of them, in the same commit.

**Drafting.** *Going in:* the item's current revision with its acceptance
criteria, earlier rounds, and each recipient's project role (Domain
types), and the Claude API key in an environment variable. Form answers
and attachments come in marked as untrusted data, never as instructions.
*Coming out:* a `.form.json` of 3 to 7 questions that passes Domain's
form-definition validation, with its guesses flagged
`requiresHumanReview`; or a proposed revision in which each change names
the answer behind it. *How it fails:* a missing key, an unreachable
model or output that fails validation returns a drafting failure with
the reason. It never returns a form or revision it has not validated,
and nothing is sent to anyone because of a failure.

**Api.** *Going in:* every request carries the internal API key and the
signed-in user that Web's `UserIdentityHandler` forwards, or a form-link
session limited to one assignment, or (increment 5) a project API token.
*Coming out:* every action checks the organization, then project
membership and role, before it reads or writes; `OrganizationId` is
set from the project, never from the caller; nothing that §5.2 calls
immutable can be edited or deleted; a form response is accepted only
after the renderer's own validation passes under Jint. *How it fails:*
`ProblemDetails` with 400 for invalid input (the field errors from
validation), 401 without a valid caller, 403 for a member without the
role, 404 for anything in another organization or project (so its
existence does not leak), and 409 for a stale `RowVersion`, a stale base
revision or a gate refusal, with the gate's reasons.

**Web.** *Going in:* the Api's base URL and the internal key in
configuration, and a signed-in user, or a redeemed form link.
*Coming out:* every business read and write goes through the Api; the
Web tier holds no business `DbContext` (the platform's own security
store is not business data); the renderer page talks to the host only
through `postMessage` protocol version 1. *How it fails:* an Api refusal
is shown as a message with its reasons, and an unreachable Api is shown
as an error, never as empty data.

**Tests and EndToEnd.** *Going in:* the .NET SDK; EndToEnd also needs
Playwright's browsers and a running app. *Coming out:* `Dabbler.Tracker.Tests`
passes under `dotnet test --blame-hang-timeout 5m` with SQLite, fakes
for `IFormDrafter` and `IRevisionSynthesizer`, and two seeded
organizations (§5.0). *How it fails:* a hang is cut off at five minutes
and fails the run.

### Two cuts that were not obvious

**Where the server gets the renderer's validation code (Q2).** The Api
runs the renderer's validation block, but the pinned renderer lives in
Web's `wwwroot/renderer/` (§4).

- (a) The Api links that same file as an embedded resource, by a file
  link in its `.csproj`, with no project reference to Web.
- (b) The refresh script writes a second copy into the Api.
- (c) The Api fetches the file from Web at run time.

**Recommended: (a).** There is one copy, so the code the browser runs and
the code the server runs cannot drift, which is the whole point of Q2;
(b) can drift if one copy is edited by hand, and (c) makes the Api
depend on Web being up.

**Where browser tests live.**

- (a) In `Dabbler.Tracker.Tests`, tagged and filtered out of the
  ordinary run.
- (b) In their own project, `Dabbler.Tracker.EndToEnd`.

**Recommended: (b).** Playwright tests need installed browsers and a
running app, and take far longer. In their own project, the ordinary
suite stays fast and needs nothing installed beyond the SDK, and the
browser tests get their own suite once the first one is written.

Two other cuts were considered and not taken: a separate data project
for the `DbContext` (§4 already makes the Api the only tier with one,
and another project adds nothing), and folding Drafting into the Api
(Drafting keeps the Claude API dependency and its prompts out of the
Api, and an outside agent that drafts through the API needs none of
it, §7.1).

### Hand-over

| Part | Form | Standard command |
|---|---|---|
| Web | IIS site package | `dotnet publish src/Dabbler.Tracker.Web -c Release -o {output}/web` |
| Api | IIS site package | `dotnet publish src/Dabbler.Tracker.Api -c Release -o {output}/api` |
| Database | Idempotent SQL migration script | `dotnet ef migrations script --idempotent --project src/Dabbler.Tracker.Api --context TrackerDbContext -o {output}/tracker-database.sql` |

Domain, Shared and Drafting are not handed over on their own: they ship
inside the Web and Api packages. The pinned renderer ships inside Web's
package. The template's Docker compose stack stays the development
environment. Production hosting is still *not said*: the IIS package is
the standard .NET site form and the easiest to inspect; if the person
later chooses containers or a cloud host, the packaging session's
commands change and nothing else does. Releases publish to no feed
until the person names one.
