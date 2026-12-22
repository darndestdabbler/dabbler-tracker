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

### Session 1 — Author or import the solution plan

**Releasable: no.**

Import the existing docs/planning/solution-plan.md (draft v0.5, written from the product owner's brief, the outside review in docs/planning/outside-review.md and the person's decisions D1-D5 and Q1-Q7) as this repository's solution plan, keeping its substance. The person confirmed the import as described. Amend only what session 1 asks for and the plan lacks: correct the stale header (the repository is now a git repository bootstrapped for dabbler); add a section on what the repository holds today; add a guidance section saying what was taken from outside-review.md (the brief verbatim and the Astra and Carbon reviews); state the constraints as the person gave them; give each increment a rough count of focused AI sessions; and record what the person did not say (for example hosting target and CI provider) as not said, for a later session to settle. No code, project, build file, test, dabbler.yaml suite or packaging is touched.

### Session 2 — Propose the structure, then break the plan into numbered sessions

**Releasable: no.**

Propose the structure of Dabbler Tracker in docs/planning/solution-plan.md, then break the plan into numbered sessions appended to docs/sessions/session-plan.md. The structure section follows the person's decisions (D1-D5, Q1-Q7): the projects of the dabbler-app solution (Web, Api, Shared, Domain, Drafting and the test project), what each is for, the contract each exposes (what must be true going in, what is guaranteed coming out, how it fails), the dependency direction, and how each is handed over with its standard command (dotnet publish for the Web and Api sites, dotnet ef migrations script --idempotent for the database). The session list starts with the skeleton session (the solution file, every project with its references, and the test suite declared in dabbler.yaml with a hang limit), then follows increments 0 to 5 in dependency order with at most about three work steps per session, places one packaging session that writes only the packaging block, and ends releases with step-less release sessions whose versions are proposed for the person to approve. No code, project, build file, test, dabbler.yaml suite or packaging is touched.
