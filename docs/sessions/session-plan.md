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
