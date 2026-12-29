# Session plan

The walk-through of Dabbler Tracker, in four sessions. An engine runs the
commands and applies the patches. A person does what is done on Tracker's
pages, with `walkthrough.form.json` open beside them, which describes each step
under the same number.

## How to do a step

This holds for every session below.

- **The work plan has one step for each numbered step**, in this order and
  without the first, which the framework does. Its id is the number: `step-1-2`
  for step 1.2.
- **Run:** run the command with PowerShell 7 from the root of the repository, as
  in `pwsh scripts/walkthrough.ps1 project`. Tell the person the number of the
  step and what the command printed, with any address in it. When it fails, say
  why and what would put it right. Every command can be run again, and then
  changes nothing that is done already.
- **Ask:** name the step by its number and title, ask the person whether to go
  on, and wait for their answer. They do the work on Tracker's pages, and the
  form says how. Do not do it for them, and do not go on without an answer.
- **Apply:** run `git apply` with the patch. When its change is in the code
  already, go on.
- Change no other file than the step does.

## Sessions

### Session 1: The baseline, and the quoted comma

1. **1.1** Register.
2. **1.2** Run `walkthrough.ps1 project`.
3. **1.3** Run `walkthrough.ps1 import`.
4. **1.4** Ask: verify the baseline.
5. **1.5** Ask: report the quoted field.
6. **1.6** Run `walkthrough.ps1 criteria quoted`.
7. **1.7** Run `walkthrough.ps1 move quoted Clarify`.
8. **1.8** Ask: approve the issue as it is.
9. **1.9** Run `walkthrough.ps1 move quoted Develop`.
10. **1.10** Run `walkthrough.ps1 spec-pack quoted`.
11. **1.11** Apply `patches/quoted-comma.patch`.

This session builds the first acceptance criterion of
`docs/spec-packs/quoted.md` only: a quoted field can hold a comma. The second,
about two double quotes, is left out on purpose. The person finds that in step
2.6, and session 2 builds it.

### Session 2: The failed test round, and the doubled quotes

1. **2.1** Register.
2. **2.2** Run `walkthrough.ps1 run quoted 1 'A quoted field can hold a comma.'`
3. **2.3** Run `walkthrough.ps1 publish Test 1.0 quoted`.
4. **2.4** Run `walkthrough.ps1 move quoted Verify`.
5. **2.5** Run `walkthrough.ps1 test quoted`.
6. **2.6** Ask: test build 1.0, which fails.
7. **2.7** Run `walkthrough.ps1 signoff quoted Develop`.
8. **2.8** Apply `patches/doubled-quotes.patch`.

This session builds the second acceptance criterion of
`docs/spec-packs/quoted.md`.

### Session 3: The JSON requirement, and the blank line

1. **3.1** Register.
2. **3.2** Run `walkthrough.ps1 run quoted 2 'Two double quotes inside a quoted field are read as one.'`
3. **3.3** Run `walkthrough.ps1 publish Test 1.1 quoted`.
4. **3.4** Run `walkthrough.ps1 move quoted Verify`.
5. **3.5** Run `walkthrough.ps1 test quoted`.
6. **3.6** Ask: test build 1.1, which passes.
7. **3.7** Run `walkthrough.ps1 signoff quoted`.
8. **3.8** Run `walkthrough.ps1 move quoted Deploy`.
9. **3.9** Run `walkthrough.ps1 publish Production 1.1 quoted`.
10. **3.10** Run `walkthrough.ps1 move quoted Done`.
11. **3.11** Ask: submit the JSON requirement.
12. **3.12** Run `walkthrough.ps1 move json Clarify`.
13. **3.13** Ask: draft the questions, and send them.
14. **3.14** Ask: answer the questions.
15. **3.15** Ask: approve the revision.
16. **3.16** Run `walkthrough.ps1 move json Develop`.
17. **3.17** Ask: report the blank line.
18. **3.18** Run `walkthrough.ps1 criteria blank`.
19. **3.19** Ask: approve the issue without a round.
20. **3.20** Run `walkthrough.ps1 move blank Develop 'The bug is clear, and so is what must hold'`.
21. **3.21** Run `walkthrough.ps1 spec-pack json`.
22. **3.22** Run `walkthrough.ps1 spec-pack blank`.
23. **3.23** Apply `patches/json-and-blank-line.patch`.

This session builds all of `docs/spec-packs/json.md` and
`docs/spec-packs/blank.md`. The form tells the person which answers the patch
meets. Where `json.md` asks for something else all the same, tell the person,
and change the code and its tests to meet it in step 3.23.

### Session 4: The finish

1. **4.1** Register.
2. **4.2** Run `walkthrough.ps1 run json 3 'With --format json, the people are written as JSON.'`
3. **4.3** Run `walkthrough.ps1 run blank 3 'A blank line at the end of the file is ignored.'`
4. **4.4** Run `walkthrough.ps1 publish Test 1.2 json blank`.
5. **4.5** Run `walkthrough.ps1 move json Verify`.
6. **4.6** Run `walkthrough.ps1 move blank Verify`.
7. **4.7** Run `walkthrough.ps1 test json`.
8. **4.8** Run `walkthrough.ps1 test blank`.
9. **4.9** Ask: test build 1.2, for both items.
10. **4.10** Run `walkthrough.ps1 signoff json`.
11. **4.11** Run `walkthrough.ps1 signoff blank`.
12. **4.12** Run `walkthrough.ps1 move json Deploy`.
13. **4.13** Run `walkthrough.ps1 move blank Deploy`.
14. **4.14** Run `walkthrough.ps1 publish Production 1.2 json blank`.
15. **4.15** Run `walkthrough.ps1 move json Done`.
16. **4.16** Run `walkthrough.ps1 move blank Done`.
17. **4.17** Ask: bring the baseline up to date.
18. **4.18** Run `walkthrough.ps1 readme`.

The last step writes `README.md` from the requirements that the person
verified, so its text is theirs.
