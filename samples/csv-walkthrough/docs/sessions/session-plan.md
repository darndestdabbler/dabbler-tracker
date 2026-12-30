# Session plan

The walk-through of Dabbler Tracker, in four sessions. The person does ten
steps on Tracker's pages, numbered 1 to 10 through all four sessions, with their
copy of `walkthrough.form.json` open beside them, which says how to do each. The
engine does everything else.

## How to do a session

This holds for every session below.

- **The work plan has one step for each item of the list**, in this order and
  without the first, which the framework does.
- **Run:** run the commands in their order, with PowerShell 7 from the root of
  the repository, as in `pwsh scripts/walkthrough.ps1 project`. Do not ask
  first, and do not tell the person about a command that worked. Every command
  can be run again, and then changes nothing that is done already.
- **Ask:** tell the person the number and the title of the step, and the
  address of each page that the item names, as the commands printed them. Then
  wait for their answer. Do not do the step for them, and do not go on without
  an answer. They note in their form how it went.
- **Apply:** run `git apply` with the patch. When its change is in the code
  already, go on.
- **When something of yours fails,** put it right if you can, and run it again.
  Tell the person what failed and why, and plainly what only they can put
  right. Add a line about it to `walkthrough-problems.md`, which they send back
  with their form. Never write a key or a password there, or show one.
- Change no other file than an item does.

`walkthrough.ps1 project` prints the addresses of the project's pages again at
any time. Mailpit, where all of Tracker's mail arrives, is at
<http://localhost:8025>.

## Sessions

### Session 1: The baseline, and the quoted comma

1. Register.
2. Run `start-tracker.ps1`. The first time takes many minutes. When it says
   that only the person can put something right, tell them that and wait, and
   then run it again. A key that is not set does not hold this session up.
3. Run `walkthrough.ps1 project`, and `walkthrough.ps1 import`.
4. **Step 1** Ask: verify the baseline.
   Give the addresses of Tracker, of Mailpit and of the baseline.
5. **Step 2** Ask: report the quoted field.
   Give the addresses of a new issue and of the baseline.
6. Run `walkthrough.ps1 criteria quoted`, `walkthrough.ps1 move quoted Clarify`
   and `walkthrough.ps1 round quoted`.
7. **Step 3** Ask: approve the quoted field.
   Give the address to decide on the round.
8. Run `walkthrough.ps1 move quoted Develop`, and
   `walkthrough.ps1 spec-pack quoted`.
9. Apply `patches/quoted-comma.patch`.

This session builds the first acceptance criterion of
`docs/spec-packs/quoted.md` only: a quoted field can hold a comma. The second,
about two double quotes, is left out on purpose. The person finds that in step
4, and session 2 builds it.

### Session 2: The failed test round, and the doubled quotes

1. Register.
2. Run `start-tracker.ps1`.
3. Run `walkthrough.ps1 run quoted 1 'A quoted field can hold a comma.'`,
   `walkthrough.ps1 publish Test 1.0 quoted`,
   `walkthrough.ps1 move quoted Verify` and `walkthrough.ps1 test quoted`.
4. **Step 4** Ask: test build 1.0, which fails.
   Give the address of the test's form.
5. Run `walkthrough.ps1 signoff quoted Develop`.
6. Apply `patches/doubled-quotes.patch`.

This session builds the second acceptance criterion of
`docs/spec-packs/quoted.md`.

### Session 3: The JSON requirement, and the blank line

1. Register.
2. Run `start-tracker.ps1`. This session needs `DABBLER_ANTHROPIC_API_KEY`: when
   it is not set, tell the person, and wait until it is.
3. Run `walkthrough.ps1 run quoted 2 'Two double quotes inside a quoted field are read as one.'`,
   `walkthrough.ps1 publish Test 1.1 quoted`,
   `walkthrough.ps1 move quoted Verify` and `walkthrough.ps1 test quoted`.
4. **Step 5** Ask: test build 1.1.
   Give the address of the test's form.
5. Run `walkthrough.ps1 signoff quoted`, `walkthrough.ps1 move quoted Deploy`,
   `walkthrough.ps1 publish Production 1.1 quoted`,
   `walkthrough.ps1 move quoted Done` and `walkthrough.ps1 project`.
6. **Step 6** Ask: submit the JSON requirement and the blank line.
   Give the addresses of a new issue or requirement and of the baseline.
7. Run `walkthrough.ps1 move json Clarify`, `walkthrough.ps1 round json` and
   `walkthrough.ps1 criteria blank`.
8. **Step 7** Ask: ask and answer the questions.
   Give the address to write the questions of the round, and of Mailpit. Say
   that the private window is signed in for that one form only, and to close the
   private window once the form is submitted.
9. **Step 8** Ask: approve both.
   Give the address to decide on the round of the JSON requirement, and of the
   page of the blank line, which `criteria blank` printed. Say to go back to the
   window that is signed in as `admin@local.test`.
10. Run `walkthrough.ps1 move json Develop`,
    `walkthrough.ps1 move blank Develop 'The bug is clear, and so is what must hold'`,
    `walkthrough.ps1 spec-pack json` and `walkthrough.ps1 spec-pack blank`.
11. Apply `patches/json-and-blank-line.patch`.

This session builds all of `docs/spec-packs/json.md` and
`docs/spec-packs/blank.md`. The form tells the person which answers the patch
meets. Where `json.md` asks for something else all the same, tell the person,
and change the code and its tests to meet it once the patch is applied.

### Session 4: The finish

1. Register.
2. Run `start-tracker.ps1`.
3. Run `walkthrough.ps1 run json 3 'With --format json, the people are written as JSON.'`,
   `walkthrough.ps1 run blank 3 'A blank line at the end of the file is ignored.'`,
   `walkthrough.ps1 publish Test 1.2 json blank`,
   `walkthrough.ps1 move json Verify`, `walkthrough.ps1 move blank Verify`,
   `walkthrough.ps1 test json` and `walkthrough.ps1 test blank`.
4. **Step 9** Ask: test build 1.2.
   Give the addresses of both forms, and say which item each is for.
5. Run `walkthrough.ps1 signoff json`, `walkthrough.ps1 signoff blank`,
   `walkthrough.ps1 move json Deploy`, `walkthrough.ps1 move blank Deploy`,
   `walkthrough.ps1 publish Production 1.2 json blank`,
   `walkthrough.ps1 move json Done`, `walkthrough.ps1 move blank Done` and
   `walkthrough.ps1 project`.
6. **Step 10** Ask: correct the baseline.
   Give the address of the baseline.
7. Run `walkthrough.ps1 readme`.

The last item writes `README.md` from the requirements that the person
verified, so its text is theirs.
