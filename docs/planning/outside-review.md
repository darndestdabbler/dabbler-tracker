# Outside review of the integrated proposal (2026-12-22)

Two models from other providers reviewed the product owner's brief before
any planning started. Each got the same prompt in one read-only turn
through `dabbler agent prompt --engine copilot`:

- **Astra**: `gpt-6-astra` (OpenAI)
- **Carbon**: `gemini-4-carbon` (Google), served through Copilot

Both replies appear below exactly as received. `solution-plan.md` says
which advice was taken, and the person's decisions of 2026-12-22.

---

## The prompt

Run no command and no tool. Answer from this message alone, in plain text (Markdown is fine).

You are an experienced software architect asked for a candid design review of a product proposal before any planning or coding starts. Disagree where you disagree. Be specific and concrete; prefer a short list of strong recommendations over an exhaustive survey.

# The proposal (the product owner's words, verbatim except one list-label typo fixed)

> In a single app, we are looking for (a) select streamlined JTrac-like functionality; (b) select streamlined DevOps-like management of requirements, issues, and tasks; and (c) form-powered progressive refinement of requirements, issues, and feedback (UAT) -- all in a single, integrated application.
>
> 1. Modify the HTML/JSON Form Application to
>    a. Make it a .NET 10 Web Application with a Middle API Tier that communicates with the database
>    b. Have the API Store Data in a Database using Entity Framework
>       i. Ensure that JSON forms include a project ID
>       ii. Ensure that the JSON submissions is stored as character data
>       iii. Ensure that submissions include relevant metadata (e.g., form ID and version, submitter's email, submission date).
>    c. Expose via API the ability to create/register new projects
>    d. Expose via API the ability to register new users for projects
>    e. Expose via API the ability to create and store new forms with support for multiple versions
>    f. Expose via API the ability to generate a magic link to a particular form for any given registered user and send the link via email to the user (in lieu of a login)
>    g. Expose via API the ability to save forms that are not yet completed
>    h. Expose via API the ability to validate forms on the server side
>    i. Expose via API the ability to mark forms as completed
>    j. Expose via API the ability to retrieve completed forms (with their data)
>
> 2. Create a Project Management Application
>    a. Make it a .NET 10 Web Application with a Middle API Tier that communicates with the database
>    b. Have the API Store Data in a Database using Entity Framework
>    c. Have the Data Model support the following Foundational Entities:
>       i. Role (PM, BA, End User, Developer)
>       ii. User (with support for multiple associated roles)
>       iii. Project
>       iv. RequirementSubmission
>       v. RequirementRefinement
>       vi. FeedbackForm
>       vii. FeedbackSubmission
>       viii. FeedbackRefinement
>       ix. IssueForm
>       x. IssueSubmission
>       xi. IssueRefinement
>       xii. Task
>    d. Provide both an API and a simple interface for users to submit issues or new requirements for any given project
>       i. Allow attaching/pasting screenshots
>       ii. Allow storing JSON collected via the HTML/JSON Form Application
>    e. Provide both an API and a simple dashboard for users to see/retrieve a list of issues and/or requirements for a given project.
>       i. Allow filtering by "My Submissions," Issue or Requirement Status ... etc.
>    f. Provide an API for CRUD operations on the Foundational Entities
>       i. For Feedback, allow storing JSON collected via the HTML/JSON Form Application
>
> To make things easier we would want to standardize on the name and number of buckets in the pipeline. For example, we could have:
>
> - Backlog (for both requirements and issues -- but them separately marked and prioritized)
> - Clarify (uses the form-driven clarification process for requirements and issues)
> - Develop (includes all AI work)
> - Refine (uses the form-driven feedback, but often includes demos)
> - Deploy
>
> We need to think through this carefully -- an app that in combination with the dabbler-ai-orchestration provides a very powerful tool set for managing software projects and developing them with AI.

# Context you need

- **html-json-form-app** (exists): a static, single-file HTML/JS form renderer. It opens a `.form.json` file (definition and data in one document), renders it (standard, repeating and tabbed sections; about 15 field types; `visibleWhen` conditions; validation incl. cross-field; branding; access-code gate; AI pre-filled values flagged `requiresHumanReview` that a person must confirm), and saves the same JSON back with `status` blank / in-progress / submitted. No backend today; it is used by an AI to collect structured feedback from people, who return the file by hand. WCAG 2.1 AA test suite in Chromium/Firefox/WebKit. It is valued as an offline/archival format and works from `file://`.
- **form-portal** (exists, 6 session sets shipped): .NET 10 Blazor Interactive Server + Web API + EF Core/SQL Server. Hosts the renderer in an iframe via `postMessage`. Already has: magic-link auth, form catalog, drafts with purge, ECDSA-signed submissions, YAML-mapped integration engine (SQL Server / Postgres / SQLite writers), admin pages, role gating, SMTP email, rate limiting, audit log, PII deletion. In other words, most of item 1 above is already built there.
- **dabbler-dynamic-data-forms** (planned, not started): a successor that replaces the iframe renderer with native MudBlazor components and DB-backed form definitions with an AI-facing authoring API.
- **dabbler-ai-orchestration** (exists): a VS Code extension + CLI router ("dabbler") that runs AI development *sessions* in a repo. Each session is numbered in a session plan; the framework hands the coding agent one instruction at a time, runs checks and tests, gets cross-provider AI review (a reviewer from a different provider than the author), commits, pushes, and closes. The proposed "Develop" bucket is where this happens. Today requirements reach a session plan by hand; the forms app is used ad hoc to gather human feedback on AI work.
- **JTrac**: the old open-source Java issue tracker — per-"space" configurable custom fields, per-space workflow states and role-based transitions, simple history of each item.

# What I want from you

1. **Shape**: the brief says "a single, integrated application" but then lists two applications (a forms app and a PM app). Should this be one deployable, two, or a forms *service* plus a PM app? What should the boundary be, and where should existing form-portal code land?
2. **Data model**: critique the twelve foundational entities. In particular, the parallel Requirement / Issue / Feedback × Form / Submission / Refinement families — would a single work-item entity with a type discriminator, plus a generic form-definition / form-response pair linked to any work item, be better? What is a "Refinement" — a revision of the item, a round of Q&A, or something else — and how should it be modelled so progressive refinement is traceable? Where do Task, attachments/screenshots, comments, history and links (item ↔ dabbler session ↔ commit) fit? What is missing (e.g., releases/versions, acceptance criteria, priority, estimate, audit)?
3. **Pipeline**: evaluate Backlog → Clarify → Develop → Refine → Deploy. Is one fixed set of five buckets right for both requirements and issues? Where do Done, Rejected/Won't-do, Blocked and "back to Clarify" fit? Should buckets be states, columns, or stages with sub-states? What should gate each transition (e.g., a completed clarification form, a passing dabbler session, UAT sign-off)?
4. **Forms-driven refinement**: how should the loop actually work — who authors the clarification/feedback forms (an AI, from the item's text?), how is a form tied to an item and a version of that item, how do answers flow back into the item, and how many rounds? How should UAT feedback attach to a specific build/deploy?
5. **Magic links**: risks and requirements for magic-link-only access to forms and to the PM app (expiry, single use, scoping a link to one form + one user + one project, link forwarding, internal vs. external users).
6. **dabbler integration**: what is the thinnest, most valuable contract between this app and the dabbler orchestrator (e.g., an item in Develop becomes a session in the session plan; session results and commits flow back to the item; a Refine form is generated from the session's diff)? What should explicitly stay out of the app?
7. **Scope and phasing**: what to cut from v1, what MVP proves the idea end-to-end, and a phasing of 4–7 shippable increments.
8. **Top risks** and anything else you would change about the brief.

Close with a one-paragraph bottom-line recommendation.

---

## Astra (gpt-6-astra)

**Build one integrated product by extending form-portal—not by building two new applications.** The proposal’s strongest idea is a traceable loop from human input to executable work to verified feedback. Its weakest parts are duplicating an existing forms backend, treating refinement as another CRUD entity, and assuming a board column can define development readiness.

This review takes the supplied descriptions as given; existing portal capabilities are assets to reuse, not proof that their project isolation and authorization already fit this product.

## 1. Shape: one deployable, explicit internal boundaries

Start with a **modular monolith**: one .NET 10 deployment, one database, and two logical modules:

- **Forms:** definitions, immutable published versions, invitations, drafts, submitted responses, validation, and renderer integration.
- **Work management:** projects, membership, work items, revisions, clarification/UAT rounds, transitions, and development evidence.

Keep the API, but don’t require the server-side UI to call itself over HTTP. Both can invoke the same authorized application operations. “Middle API tier” need not mean a separate deployed service.

**form-portal should be the starting host.** Retain its renderer adapter, authentication, email, audit, and submission infrastructure. Review the integration engine separately: core work-item updates should use explicit domain operations, not configurable YAML database writes that bypass workflow rules.

Preserve **html-json-form-app as the portable offline renderer and archival format**. A combined definition/data file can remain an export format without becoming the database model. Import it as untrusted input; a project ID inside JSON is not authorization.

Defer the native MudBlazor successor. Replacing a working, accessibility-tested renderer while inventing the workflow adds risk without proving the product’s differentiator. Extract a forms service only when independent consumers, deployment needs, or scaling justify it.

## 2. Data model: unify the core, distinguish evidence from decisions

Yes: use **one WorkItem with a type discriminator**, rather than parallel Requirement/Issue/Feedback families. Share identity, ownership, priority, lifecycle, history, and links; retain type-specific rules and fields where needed.

| Concept | Recommended responsibility |
|---|---|
| Project, User, ProjectMembership | Membership carries project-scoped roles. Someone can be a BA in one project and an end user in another. |
| WorkItem | Requirement, issue, or task; stable identity and current editable state. Tasks can be children or dependencies. |
| WorkItemRevision | Immutable snapshot of substantive content, including acceptance criteria. Separate from the concurrency token used to prevent lost edits. |
| FormDefinition, FormVersion | Reusable identity and immutable published schema, validation rules, and review requirements. |
| FormResponse | Draft or immutable submitted answers, pinned to a form version and respondent identity. |
| RefinementRound | A clarification or UAT activity against a specific item revision, with requests, responses, decisions, and an explicit outcome. |
| Comment, Attachment, ItemLink | Discussion, screenshot/file evidence, parent/child relationships, dependencies, duplicates, and related items. |
| DevelopmentRun, Deployment links | Associations with dabbler sessions, repositories, commits, artifacts, and environments. |

**A refinement is not simply a revision.** It is a decision-making round that may produce a revision—or conclude that no change is needed. Record who asked, who answered, what evidence was considered, who accepted the interpretation, and which revision resulted. That preserves the distinction between “the user said this” and “we decided to implement that.”

Feedback usually begins as a response or comment. Promote it to an independently tracked issue or requirement when it needs its own owner and lifecycle, preserving its source link.

Store answer JSON as character data if desired, but put searchable operational fields in typed columns: project, item, form version, respondent, timestamps, status, and round. Don’t make dashboard queries interpret arbitrary answer JSON.

Also include:

- Owner, reporter, priority, issue severity, acceptance criteria, and optimistic concurrency. Keep estimates optional.
- Protected attachment storage with metadata, size/type controls, scanning, and authorized downloads—not screenshot blobs embedded in item JSON.
- User-visible change history plus a distinct security audit trail.
- Minimal deployment records for UAT; elaborate release planning can wait.

Replace blanket “CRUD on foundational entities” with commands such as **publish form, submit response, accept refinement, transition item, and record deployment**. Submitted evidence and audit history must not be freely editable or deletable through generic CRUD.

## 3. Pipeline: five useful stages, not five sufficient states

Keep the proposed buckets as a **default presentation**, not a universal lifecycle:

**Backlog → Clarify → Develop → Validate → Release**

“Validate” is clearer than “Refine” for testing delivered behavior; refinement also happens before development. “Release” is clearer than “Deploy” for work awaiting production release.

For v1, define a small explicit state machine and map states to board stages. Avoid independently editable stage, state, and status fields that can contradict one another.

- **Done** is terminal and distinct from deployment in progress.
- **Rejected, Won’t-do, Duplicate, and Cancelled** are explicit closure outcomes, not fake successful completion.
- **Blocked** is orthogonal: preserve the current state, record the reason/dependency and responsible person.
- Backward transitions are legitimate. Returning to Clarify records why and makes affected approvals stale.

Use shared defaults with a few type-specific paths. A documentation task or duplicate issue should not require a deployment. A small well-understood defect may bypass clarification with a recorded reason.

Gate transitions on **evidence and accountable decisions**, not merely document presence:

| Transition | Example gate |
|---|---|
| Into Develop | Accepted scope, testable acceptance criteria, owner, and no unresolved critical questions. |
| Into Validate | Linked implementation and relevant check/review results; a testable build or artifact. |
| Into Release | Authorized acceptance against that exact build, with unresolved defects explicitly dispositioned. |
| Into Done | Required delivery evidence and agreed completion criteria satisfied. |

A completed form does not establish agreement. A successful dabbler session does not establish acceptance. “Develop includes all AI work” is also misleading: AI can assist throughout; the stage describes the item, not the worker.

## 4. Forms-driven refinement: a bounded, reviewable loop

Use this sequence:

1. A BA/PM selects a template or asks AI to propose questions from the item, acceptance criteria, and unresolved questions.
2. An accountable person approves the questions and recipients. Start with human-authored templates; AI authoring is not necessary for the MVP.
3. Open a round pinned to the **item revision and published form version**. Individual response requests identify recipients.
4. Validate submitted answers server-side, including applicable `requiresHumanReview` confirmations.
5. Produce a proposed item change with links back to the supporting answers. AI may draft it; an authorized person accepts or edits it.
6. Create a new item revision and close the round with an outcome.

Do not let answers silently overwrite the requirement. If the item changed while someone was answering, preserve the response and require reconciliation against the newer revision.

Allow multiple rounds, but never an automatic endless loop. Every round needs an owner and purpose; repeated unresolved rounds should trigger a conversation or scope decision.

**UAT must target a deployment, not merely an item or branch.** Record environment, immutable artifact/build identity, source commit, deployment time, and acceptance-criteria revision. A later deployment must not inherit an earlier sign-off automatically.

## 5. Magic links: appropriate for scoped participation, not universal access

Use magic links for external contributors answering a particular request. Prefer organizational SSO, with the organization’s MFA policy, for internal PMs, developers, and administrators.

A forms link should authorize **one response request, for one recipient, in one project**—not general project access.

Required behavior:

- Cryptographically random tokens, hashed at rest, short configurable expiry, revocation, and throttled issuance/redemption.
- Single-use redemption into a scoped session. Draft resumption uses that session or a newly issued link—not a permanently reusable bearer URL.
- Don’t consume the token or mutate state on an email scanner’s initial GET; use an explicit redemption action.
- Keep tokens out of logs, analytics, referrers, and subsequent URLs.
- Recheck authorization and invitation status on every relevant operation; apply CSRF protection to cookie-authenticated mutations.

**A forwarded link transfers its authority before redemption.** Recording an intended email does not prove who clicked. For sensitive forms, require stronger authentication or additional verification through the intended recipient’s channel.

The renderer’s access-code gate is not backend security. Likewise, ECDSA signing can protect submission integrity but does not, by itself, prove that the intended human supplied the answers.

## 6. dabbler integration: exchange work packets and evidence

The app should own **scope and acceptance**. Dabbler should own **repo-local execution**.

The thinnest valuable contract is:

- An explicitly approved work packet containing item ID, revision, acceptance criteria, authorized supporting context, repository identity, and a correlation ID.
- A dabbler-side adapter that imports that packet into planning. One item may need several sessions; entering Develop must not automatically equate to creating one session.
- Results carrying the source item revision, run/session identity, outcome, checks/review evidence, and commit/PR links.
- A candidate UAT request assembled from acceptance criteria and a user-facing change summary, with the diff as supporting context—not the sole source of test questions.

Use a stable run identity beyond the human session number. Start with explicit export/import if that is sufficient; add authenticated callbacks or polling later. Once automated, require idempotent ingestion, retry handling, and detection of results produced against an outdated item revision.

Keep execution permissions and repository secrets with dabbler. **Do not build an agent runner, terminal, Git host, CI engine, or provider router into this app.** Treat form answers and attachments as untrusted task data, never as executable agent instructions.

## 7. Scope: six independently useful increments

| Increment | Shippable outcome |
|---|---|
| 1. Project-aware tracker | Extend form-portal with project membership, requirement/issue records, a simple list/board, comments, protected attachments, and history. |
| 2. Traceable clarification | Immutable form versions, item-bound response requests, drafts, server validation, and refinement rounds that produce accepted revisions. |
| 3. Manual development handoff | Export a revision-pinned work packet; record/import dabbler session outcomes and commit links. |
| 4. Build-specific acceptance | Deployment records, UAT requests, authorized sign-off, rejection/rework, and closure. **This completes the end-to-end MVP.** |
| 5. Reliable automation | Dabbler adapter, idempotent result ingestion, stale-work detection, retry visibility, and notifications. |
| 6. Evidence-led improvements | AI-drafted questions/change proposals and only the custom fields or workflow variations actual projects demonstrate they need. |

Cut from v1: arbitrary workflow designers, broad JTrac-style customization, sprint/capacity management, complex estimates, a generic CRUD administration surface, autonomous AI acceptance, and the renderer rewrite.

The MVP should demonstrate one real requirement and one real defect moving from intake through clarification, implementation, build-specific acceptance, and closure—with at least one rejected UAT round returning to development. A happy-path demo alone misses the central design challenge.

## 8. Top risks and changes to the brief

1. **Three competing forms implementations.** Declare form-portal the backend foundation, HTML/JSON the supported portable format, and native MudBlazor a deferred renderer option—not another product.
2. **Stale or ambiguous evidence.** Pin requests, implementation results, and sign-offs to revisions and artifacts from the outset.
3. **Project isolation and excessive permissions.** Project IDs and role labels are insufficient; define who can read, invite, publish, submit, accept, transition, and export within each project.
4. **Administrative friction disguised as rigor.** Measure time to accepted understanding and useful feedback, not forms completed. Permit recorded exceptions for simple work.
5. **AI overreach and data exposure.** Require human approval for scope changes and acceptance; minimize what customer content reaches development providers.
6. **Retention conflicts.** Signed submissions, immutable history, PII deletion, and offline exports need one explicit retention policy. Downloaded files cannot be centrally revoked.

**Bottom line:** Extend form-portal into one modular application with a shared work-item model, immutable evidence, and explicit clarification/UAT rounds. Preserve the offline renderer, keep dabbler responsible for execution, and prove the human-input → accepted scope → implementation → build-specific acceptance loop before investing in configurable workflows or a new UI stack. The valuable product is not a smaller Azure DevOps; it is a reliable record of what was requested, what was decided, what was built, and who accepted it.

---

## Carbon (gemini-4-carbon)

Here is a candid review of the proposal before you commit to architecture or code.

---

### 1. Shape: Build One Modular Monolith on Top of `form-portal`—Not Two Apps

**Where I disagree with the brief:** The opening sentence asks for *"a single, integrated application,"* and the requirements immediately prescribe **two separate .NET 10 web applications, two API tiers, and two databases**, duplicating `Project`, `User`, and authentication—while ignoring that **~80% of Item 1 is already shipped in `form-portal`**. Worse, *"Modify `html-json-form-app` to make it a .NET 10 Web Application"* would destroy its best property: being a zero-backend, `file://`-capable, WCAG-tested single-file artifact.

**Recommendation:**
* **One deployable, one database, modular boundaries:** Evolve **`form-portal`** into the unified .NET 10 application, structured as clean internal modules (`Identity`, `Projects`, `Forms`, `WorkItems`, `DabblerBridge`). Two apps would force you to sync users, projects, roles, and form-completion webhooks across process boundaries for zero scale benefit.
* **Keep `html-json-form-app` pure and static:** Never add a backend to it. Continue hosting it inside the web app via `form-portal`'s `postMessage` bridge (upgraded with an explicit "Export `.form.json`" button so offline/archival workflows still work).
* **Pause `dabbler-dynamic-data-forms` (the MudBlazor rewrite):** Rewriting a working, accessibility-tested renderer before proving the PM + AI refinement loop is second-system syndrome. Defer MudBlazor forms until the workflow is proven in production.

---

### 2. Data Model: Collapse the 3×3 Entity Explosion

**Where I disagree with the brief:** Having parallel `Requirement*`, `Issue*`, and `Feedback*` × `Form / Submission / Refinement` tables (9 of the 12 entities) is a classic schema anti-pattern. You will write every query, API, board card, and transition rule three times, and cross-cutting workflows (e.g., UAT feedback spawning a bug or changing a requirement) become awkward table-hopping exercises. Furthermore, **Feedback is not a peer work-item lifecycle**—it is an evaluation round against a Requirement, Issue, or Release that produces either sign-off, a spec change, or a new Issue.

**Recommended Core Model:**
1. **`Project` & `ProjectMember` (`UserId`, `ProjectId`, `Roles[]`):** Roles must live on the **project membership**, not globally on `User`. A Developer on Project A is often an End User/UAT tester on Project B.
2. **`WorkItem`:** Single table with `Type` (`Requirement`, `Issue`, `Task`), `ParentWorkItemId` (allowing `Task`s under Requirements/Issues, capped at 1 nesting level), `Stage`, `Status`, `Resolution`, `PriorityRank` (e.g., LexoRank for separate Requirement/Issue ordering), `Severity` (for Issues), and `CurrentRevisionId`.
3. **`WorkItemRevision` (Immutable Spec Snapshot):** Progressive refinement fails if people have to read five old JSON questionnaires to deduce current truth. Every item needs a canonical revision (`RevisionNumber`, `Summary`, `SpecificationMarkdown`, structured `AcceptanceCriteria[]`, custom fields JSON, `CreatedBy`, `ApprovedBy`, `SourceSubmissionId`).
4. **Generic Form Engine (`FormDefinition` → `FormVersion` → `FormAssignment` → `FormSubmission`):**
   * Polymorphically linked to `(ProjectId, WorkItemId?, BaseRevisionId?, Purpose)` where `Purpose ∈ { Intake, Clarification, UatFeedback }`.
   * Store the signed `.form.json` payload in a text/JSON column (preserving `form-portal`'s ECDSA signature and archival fidelity) **alongside** indexed relational metadata columns (`FormVersionId`, `SubmitterUserId`, `Status`, `SubmittedAt`).
5. **`RefinementRound` (What a "Refinement" actually is):** Model a refinement explicitly as the causal link:
   `BaseRevision (v1) → FormAssignment → FormSubmission(s) → ProposedRevision (v2)`.
   That separates *the Q&A artifact* from *the resulting specification version* while making every change 100% traceable.
6. **Supporting & Missing Entities:**
   * **`Attachment`:** Metadata in SQL + binary in blob/file storage (`Sha256`, `MimeType`, `ByteSize`), linkable to `WorkItem`, `Comment`, or `FormSubmission`. **Never** inline base64 screenshots inside `.form.json` character columns—your DB and payloads will bloat immediately.
   * **`WorkItemEvent` & `Comment`:** Append-only audit log of every state change, revision diff, and form event (JTrac's best feature).
   * **`DabblerRunLink`:** Maps `(WorkItemId, RevisionId)` ↔ `(SessionPlanId, SessionNumbers[], Branch, CommitShas[], ReviewerVerdict)`.
   * **`Release` / `Deployment`:** Environment URL, `CommitSha`, build version, deployed timestamp—essential so UAT feedback and `Deploy` attach to a concrete artifact.
   * **Per-Project Config (`ProjectWorkflowConfig`):** Lightweight JSON schema for JTrac-style custom fields and role-transition permissions per project.

---

### 3. Pipeline: Separate Board Stages from Status, and Rename "Refine"

**Critique of `Backlog → Clarify → Develop → Refine → Deploy`:**
* **Rename `Refine` to `Verify` (or `UAT`):** Your whole product pitch is "progressive refinement," most of which happens in `Clarify`. Naming Stage 4 `Refine` guarantees daily vocabulary confusion between *spec refinement* and *post-build UAT/demo*.
* **Do not force every Issue through `Clarify`:** A bug with a stack trace and clear repro steps should jump straight `Backlog → Develop`. Mandatory forms on trivial bugs will cause developers to abandon the system.
* **`Deploy` is not a terminal state:** Without **`Done`** and **`Closed` (`Rejected` / `Won't Do` / `Duplicate` / `Cannot Reproduce`)**, `Deploy` becomes an infinite graveyard.
* **`Blocked` is a flag, not a column:** Model `IsBlocked` + `BlockedReason` + `BlockingWorkItemId` orthogonal to the stage so you can see *where* an item is stuck (`Blocked in Develop` vs. `Blocked in Clarify`). Allow explicit backward transitions (`Verify → Develop` on implementation bugs; `Develop → Clarify` or `Verify → Clarify` on discovered scope gaps).

**Recommended Transition Gates:**
* **`Backlog → Clarify` (or fast-track `→ Develop`):** PM/BA prioritizes item. Fast-track allowed only if `AcceptanceCriteria` are already populated and approved.
* **`Clarify → Develop`:** **Hard gate:** no required open `Clarification` forms, all `requiresHumanReview` fields confirmed, and `CurrentRevision` has PM/BA sign-off + non-empty `AcceptanceCriteria`.
* **`Develop → Verify`:** Linked `dabbler` session(s) passed automated checks + cross-provider AI review, commits recorded, and demo/staging environment or artifact linked.
* **`Verify → Deploy`:** Required UAT `FormAssignment`s completed with sign-off against that `CommitSha`/build. Failed criteria either bounce the item back to `Develop` or spawn linked child `Issue`s.
* **`Deploy → Done`:** Production `Deployment` record logged.

---

### 4. Forms-Driven Refinement: How the Loop Should Work

1. **Drafting:** When an item enters `Clarify` (or hits an ambiguity in `Develop`), an AI service reads `(CurrentRevision + Project context + target user's Role)` and drafts a `.form.json` **3–7 questions max**. Crucially, exploit `html-json-form-app`'s `requiresHumanReview` feature: have the AI **pre-fill its best-guess assumptions** so humans confirm/correct concrete proposals rather than staring at blank textareas. A BA/PM can optionally review before sending, or auto-dispatch for trusted projects.
2. **Version Pinning:** Each `FormAssignment` pins `BaseRevisionId`. If two stakeholders receive forms (e.g., an End User on workflow and a BA on edge cases), both anchor to `v1`.
3. **Synthesis back to the Item:** Form submission **never** mutates `WorkItem` fields directly (except intake metadata). Instead, an AI synthesizer merges `BaseRevision (v1)` + `FormSubmission(s)` into a **draft `WorkItemRevision (v2)`** showing a clean diff of updated spec + `AcceptanceCriteria`. Once a PM/BA clicks *Approve Revision* (or the sole decision-maker confirms), `v2` becomes `CurrentRevision`.
4. **Bounding the Loop:** Hard-cap automated clarification at **2 rounds** by policy/UI nudge. If two structured rounds don't resolve ambiguity, surface a *"Needs live conversation"* banner—don't let AI generate endless questionnaires.
5. **UAT (`Verify`) Forms:** Auto-generate the UAT `.form.json` directly from `CurrentRevision.AcceptanceCriteria` + `dabbler`'s diff/demo notes, pinned to `(DeploymentId, CommitSha, EnvironmentUrl)`. Each criterion renders as *Pass / Fail / Change Request*, requiring screenshot/notes only when *Fail* is selected (`visibleWhen`).

---

### 5. Magic Links: Great for Forms, Wrong as Sole Auth for the PM App

**Where I disagree with the brief:** Magic links are ideal for occasional UAT/Clarify respondents, and terrible as the sole authentication mechanism for PMs, BAs, and Developers living in the dashboard all day—or for CLI/API callers.

* **Split Authentication into Three Tiers:**
  1. **Form-Scoped Capability Links (External / Occasional Users):** Scoped strictly to `(ProjectId, FormAssignmentId, UserId)`. Valid for **7–14 days**, **multi-open for saving drafts**, automatically downgraded to read-only receipt after final submission.
  2. **Interactive App Sessions (PM / BA / Dev):** Support SSO (Entra ID / GitHub OIDC) or a short-lived (10-min), strictly single-use login magic link that exchanges via `POST` for a standard `HttpOnly`, `SameSite=Lax` session cookie.
  3. **API Keys / Service Tokens (`dabbler` & automation):** Scoped bearer tokens per project/repo.
* **Critical Production Traps to Handle:**
  * **Corporate email scanners (Microsoft SafeLinks, Proofpoint) pre-fetch URLs:** **Never** consume or invalidate a magic link on `GET`! Render a lightweight landing page and exchange/consume tokens only on an explicit user `POST`.
  * **Link forwarding spoofs audit trails:** If Alice forwards her magic link to Bob, Bob's answers would be ECDSA-signed and logged under Alice's email. Pair external magic links with a lightweight **step-up check** (a 6-digit email OTP or `html-json-form-app`'s existing access-code gate, plus a *"Not Alice? Request access"* link).

---

### 6. `dabbler-ai-orchestration` Integration: Thin Contract, Strict Boundary

Keep `dabbler` repo-native and decoupled over HTTP + immutable IDs:

* **The Contract (3 endpoints):**
  1. **`GET /api/projects/{p}/work-items/{id}/spec-pack`:** Returns approved `RevisionId`, structured markdown spec, `AcceptanceCriteria[]`, resolved Q&A context, and signed URLs for screenshots/attachments. `dabbler` pulls this to generate numbered sessions in the repo's session plan.
  2. **`POST /api/work-items/{id}/dabbler-events`:** `dabbler` reports session start, test/check outcomes, cross-provider AI review verdict, branch/PR, `CommitShas[]`, and a structured `diffSummary`. If `dabbler`'s agent hits a blocking requirement ambiguity mid-session, it posts a structured `ClarificationRequest` payload that moves the item to `Blocked` and drafts a `Clarify` form!
  3. **Auto-seeding `Verify`:** When `dabbler` reports session plan completion + deployment preview, the PM app uses `AcceptanceCriteria[]` + `diffSummary` to generate the UAT `.form.json` automatically.
* **What Must Stay Explicitly OUT of the Web App:**
  * Git clones/worktrees, code viewing/editing, test execution, build runners, LLM provider keys/routing for coding agents, and cross-provider code review logic. The web app owns **intent, state, forms, and human sign-off**; `dabbler` owns **code, sessions, checks, and commits**.

---

### 7. Scope and Phasing

**Cut from v1:**
* Building a second web app (build inside `form-portal`).
* `dabbler-dynamic-data-forms` (MudBlazor renderer rewrite).
* Generic CRUD APIs over 12 raw tables (expose workflow commands instead: *CreateItem, SendClarificationForm, ApproveRevision, RecordDabblerRun, SignOffUat*).
* UI workflow/schema builders (use versioned per-project JSON config first).
* Automated deployment execution (`Deploy` records release metadata/webhooks; CI/CD actually deploys).

**MVP Proof-of-Concept:** One project where a rough requirement enters `Backlog`, generates an AI pre-filled `.form.json` in `Clarify`, collects human confirmation via magic link, synthesizes `WorkItemRevision v2`, feeds `dabbler` via `spec-pack`, receives commit/review completion, and passes a build-pinned UAT `.form.json`.

**5 Shippable Increments:**
1. **Increment 1 — Multi-Project `form-portal` Core:** Add `Project`, `ProjectMember` roles, `FormVersion`, SafeLinks-safe form capability tokens + OTP step-up, and shared server-side `.form.json` validation.
2. **Increment 2 — Unified Work Items & Pipeline Board:** Implement `WorkItem` (`Requirement`/`Issue`/`Task`), `WorkItemRevision`, blob-backed screenshot paste/upload, audit history, and the `Backlog → Clarify → Develop → Verify → Deploy → Done` board with `My Submissions` / status filters.
3. **Increment 3 — Clarification Loop:** Wire `FormAssignment` ↔ `WorkItemRevision`, AI clarification form generation (using `requiresHumanReview`), and submission-to-revision synthesis + approval gate.
4. **Increment 4 — `dabbler` Bridge:** Add API token auth, `spec-pack` pull endpoint, session/commit event webhook, and mid-development ambiguity escalation back to `Clarify`.
5. **Increment 5 — UAT (`Verify`) Loop & JTrac Customizations:** Auto-generate release-pinned UAT forms from `AcceptanceCriteria`; spawn linked `Issue`s from failed UAT items; add per-project custom fields and role-transition config.

---

### 8. Top Risks & Brief Changes

1. **Client/Server Form Validation Drift (High Risk):** `html-json-form-app` runs `visibleWhen` and cross-field validation in JS; Item `1.h` demands server-side validation in .NET. Writing a second rule engine in C# from scratch *will* drift. **Mitigation:** Execute the exact JS validation module isolated on the server (e.g., via Jint/ClearScript) or extract a strict declarative JSON expression AST shared by a tiny test suite run against both C# and JS in CI.
2. **Form Fatigue ("Questionnaire Bureaucracy"):** If every minor change forces users through email links and multi-page forms, teams will route around the app in Slack. Keep forms optional for already-clear items, brief, and AI-prefilled.
3. **Opaque JSON Archaeology:** Storing submissions as character data (`1.b.ii`) is fine for audit/signatures, *fatal* if treated as the spec itself. Always synthesize form answers into a single current `WorkItemRevision`.
4. **Concurrent Stale Refinements:** Two users answering clarification forms while a PM edits the item manually will clobber context unless revisions are immutable and merged deliberately against `BaseRevisionId`.

---

### Bottom-Line Recommendation

Do not build two new .NET applications, do not turn `html-json-form-app` into a server app, and do not model Requirements, Issues, and Feedback as nine parallel tables; instead, **extend `form-portal` into a single modular monolith** that keeps `html-json-form-app` as its embedded/offline renderer, models all work as a unified **`WorkItem` + immutable `WorkItemRevision`** paired with a generic **`FormVersion` / `FormSubmission`** engine, renames `Refine` to **`Verify`** with explicit `Done`/`Blocked`/fast-track rules, pairs SafeLinks-safe form magic links with real session auth for daily users, and integrates with `dabbler` strictly through a thin **`spec-pack` out / session-and-commit events in** API contract.
