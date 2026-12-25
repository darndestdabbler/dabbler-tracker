# Walk-through: from an application with no documents to finished changes

You bring in a small application that has nothing written down, check what an
agent read from it, and take a bug, a new requirement and another bug from the
form where people submit them to Done. One test round fails on the way. You
play every part yourself: PM, the person who is asked, developer and tester.

| Part | Minutes |
|------|--------:|
| [1. Start Tracker, and make the project](#1-start-tracker-and-make-the-project-10-minutes) | 10 |
| [2. Read the application, and import it](#2-read-the-application-and-import-it-10-minutes) | 10 |
| [3. Verify the baseline](#3-verify-the-baseline-15-minutes) | 15 |
| [4. A bug, with a test round that fails](#4-a-bug-with-a-test-round-that-fails-35-minutes) | 35 |
| [5. A requirement, through a Clarify round](#5-a-requirement-through-a-clarify-round-30-minutes) | 30 |
| [6. The last bug, and everything to Done](#6-the-last-bug-and-everything-to-done-15-minutes) | 15 |
| **Total** | **115** |

The times are estimates. Those of parts 4 and 6 count 5 minutes for each
dabbler session, and a session can take longer.

The application is the sample in `samples/csv-parser`: a command-line program
that reads people from a CSV file and prints them. It has three defects:

| Defect | How it comes to light |
|--------|-----------------------|
| A row with an invalid date is skipped without a word, and a test expects that | Part 3: it was read as intended, and you say that it is not |
| A quoted field that holds a comma is split | Part 4: you report it |
| A blank line at the end makes the whole file fail | Part 6: you report it |

## Before you start

This is not in the two hours. You need:

- What the [README](../README.md#podman-compose-path) asks for: Podman, and
  `docker/.env` with a password. Build the stack once, because the first build
  takes long, and [apply the Api's migration to its
  database](../README.md#the-compose-stacks-database).
- PowerShell 7, git and the .NET 10 SDK.
- `dabbler` on the `PATH`, and the CLI of an AI engine. The commands below are
  for Claude Code.
- `DABBLER_ANTHROPIC_API_KEY`, for the forms that Tracker drafts, and the key of
  another provider, `DABBLER_OPENAI_API_KEY` or `DABBLER_GEMINI_API_KEY`,
  because dabbler has each session reviewed by another provider than its
  author's.

Keep one PowerShell window open from beginning to end: the commands use what
earlier ones set.

## 1. Start Tracker, and make the project (10 minutes)

1. In the root of this repository, start the stack:

   ```powershell
   podman compose -f docker/docker-compose.infra.yml up -d --wait
   podman compose -f docker/docker-compose.app.yml up -d --wait
   ```

2. Open <http://localhost:5010>, ask for a sign-in link for `admin@local.test`,
   and take the code from the mail in Mailpit, <http://localhost:8025>.
3. Under **Projects**, type `CSV parser` and choose **Create project**. Its
   address ends with the project's number.
4. Choose **API tokens**, type `Walk-through`, and choose **Issue token**. Copy
   the token: it is shown once.
5. Tell PowerShell the project, the token and an empty folder for the
   application. Then paste the functions below.

   ```powershell
   $project = 1                                # the number in the project's address
   $env:DABBLER_TRACKER_TOKEN = Read-Host 'Token' -MaskInput
   $walk = "$HOME\csv-walkthrough"             # does not exist yet
   $tracker = (Get-Location).Path
   ```

Tracker has no page yet for moving an item to another stage, for recording a
deployment, or for asking for tests and signing them off. These functions call
the Api for that, as the first user, who is the admin. The key is the one of the
development stack.

```powershell
$app = "$walk\csv-parser"

function Send-Tracker($Method, $Path, $Body) {
    $request = @{
        Uri         = "http://localhost:5020/api/projects/$project/$Path"
        Method      = $Method
        Headers     = @{ 'X-Internal-Api-Key' = 'dev-internal-key-dabbler.tracker'; 'X-App-User-Id' = '1' }
        ContentType = 'application/json; charset=utf-8'
    }
    if ($Body) { $request.Body = ConvertTo-Json $Body -Depth 5 }
    (Invoke-RestMethod @request)                # the parentheses give a list item by item
}

# Writes what must hold once the item is done.
function Set-Criteria($Number, [string[]]$Criteria) {
    $item = Send-Tracker Get "items/$Number"
    $null = Send-Tracker Put "items/$Number" @{
        rowVersion            = $item.rowVersion
        title                 = $item.title
        summary               = $item.currentRevision.summary
        specificationMarkdown = $item.currentRevision.specificationMarkdown
        acceptanceCriteria    = @($Criteria | ForEach-Object { @{ text = $_ } })
    }
}

function Move-WorkItem($Number, $To) {
    $item = Send-Tracker Get "items/$Number"
    $moved = Send-Tracker Post "items/$Number/transition" @{ rowVersion = $item.rowVersion; to = $To }
    "$($moved.key) is in $($moved.stage)."
}

# Puts what is to be developed in the application's repository, for dabbler to read.
function Save-SpecPack($Number) {
    $null = New-Item -ItemType Directory -Force "$app\docs\spec-packs"
    Send-Tracker Get "items/$Number/spec-pack/markdown?repository=csv-parser" |
        Set-Content "$app\docs\spec-packs\item-$Number.md"
}

# Commits the session plan and registers its next session.
function Start-NextSession {
    Push-Location $app
    git add --all
    git commit --quiet --message 'Plan the next session'
    git push --quiet
    dabbler session start --sessions-dir docs/sessions --engine claude-code --provider anthropic
    Pop-Location
}

# Posts what a finished session made of an item.
function Send-Run($Number, $Session, $ChangeSummary) {
    $api = "http://localhost:5020/api/dabbler/items/$Number"
    $token = @{ Authorization = "Bearer $env:DABBLER_TRACKER_TOKEN" }
    $pack = Invoke-RestMethod "$api/spec-pack?repository=csv-parser" -Headers $token
    $run = @{
        correlationId  = $pack.correlationId
        runId          = "csv-parser-s$Session"
        repository     = 'csv-parser'
        sessionNumbers = @($Session)
        outcome        = 'Passed'
        verdictSummary = "Session $Session was verified and closed"
        branch         = 'main'
        commitShas     = @(git -C $app rev-parse HEAD)
        changeSummary  = $ChangeSummary
    }
    $null = Invoke-RestMethod "$api/runs" -Method Post -Headers $token -Body (ConvertTo-Json $run) `
        -ContentType 'application/json; charset=utf-8'
}

# Builds the application for Test, or copies the tested build to Production, and records that.
function Publish-Build($Environment, [string]$Version, [int[]]$Numbers) {
    if ($Environment -eq 'Test') {
        dotnet publish "$app\CsvParser.Console" --configuration Release --output "$walk\Test\$Version"
        if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    }
    else {
        $null = New-Item -ItemType Directory -Force "$walk\Production"
        Copy-Item "$walk\Test\$Version" "$walk\Production" -Recurse
    }

    # The time comes from the Api, because a container's clock can differ from yours.
    $imported = $Numbers | ForEach-Object { Send-Tracker Get "items/$_/development-runs" } |
        ForEach-Object { [datetime]::SpecifyKind($_.importedAtUtc, 'Utc') } | Sort-Object | Select-Object -Last 1
    $null = Send-Tracker Post 'deployments' @{
        environment  = $Environment
        url          = 'https://csv-parser.example.com'
        buildVersion = $Version
        commitSha    = "$(git -C $app rev-parse HEAD)"
        deployedAt   = $imported.ToString('o')
        itemNumbers  = $Numbers
    }
}

# Asks you to test the latest build, and opens the form.
function Request-Testing($Number) {
    $sent = Send-Tracker Post "items/$Number/testing-rounds" @{ recipientUserIds = @(1) }
    Start-Process "http://localhost:5010/assignments/$($sent.assignment.id)"
}

function Complete-Testing($Number, $Round, $FailuresGoTo) {
    $item = Send-Tracker Get "items/$Number"
    $answer = @{ rowVersion = $item.rowVersion }
    if ($FailuresGoTo) { $answer.failuresGoTo = $FailuresGoTo }
    $signedOff = Send-Tracker Post "items/$Number/testing-rounds/$Round/sign-off" $answer
    "$($item.key): $($signedOff.outcome), now in $($signedOff.stage)."
}
```

**You have:** a project, and a token that opens it. To check the token:

```powershell
Invoke-RestMethod http://localhost:5020/api/dabbler/project -Headers @{ Authorization = "Bearer $env:DABBLER_TRACKER_TOKEN" }
```

## 2. Read the application, and import it (10 minutes)

1. Make a fresh copy of the sample, as a git repository of its own:

   ```powershell
   ./scripts/walkthrough-reset.ps1 $app
   ```

2. Have an agent read it, and post what it does. The agent asks before it reads
   the instruction, which is outside its folder, and before it posts.

   ```powershell
   Push-Location $app
   claude "Read $tracker\samples\csv-parser-inference.md and do what it says."
   Pop-Location
   ```

   **To skip the agent,** import a batch that is ready instead:

   ```powershell
   Invoke-RestMethod http://localhost:5020/api/dabbler/baseline -Method Post `
     -Headers @{ Authorization = "Bearer $env:DABBLER_TRACKER_TOKEN" } `
     -ContentType 'application/json; charset=utf-8' -InFile samples/csv-parser-baseline.json
   ```

3. Set the application up for dabbler. The close of a session pushes, so it
   needs a remote: a bare repository beside it will do.

   ```powershell
   git init --quiet --bare "$walk\csv-parser.git"
   dabbler bootstrap --project-dir $app --remote "$walk\csv-parser.git"
   ```

4. dabbler starts a new project with two sessions of planning. Here Tracker says
   what to do, so replace the session plan with an empty one:

   ```powershell
   Set-Content "$app\docs\sessions\session-plan.md" "# Session plan`n`n## Sessions"
   ```

**You have:** a project with inferred requirements, all at Done and not verified
yet. The ready batch gives REQ-1 to REQ-9. An agent words and numbers them in
its own way, so go by what a requirement says when its number differs from the
one below.

## 3. Verify the baseline (15 minutes)

1. On the project's page, choose **Baseline**. Everything is under **Not yet
   verified**, each with the files it was read from.
2. Read REQ-7, **A row with an invalid date of birth is skipped**. The code does
   that and a test expects it, so the agent took it for a requirement. But
   someone whose row is dropped without a word never finds out. Choose **Not
   intended**, and then **Close and make an issue**.
3. Read each of the others, compare it with its evidence if you doubt it, and
   choose **Confirm**. Where the text is wrong, choose **Correct**, change it,
   and choose **Save and verify**. Do confirm REQ-1, the arguments of the
   program, and REQ-4, the four fields of a row: later parts point at them.
4. If your own agent wrote a requirement that says that quotes have no meaning,
   or that a blank line is an error, choose **Not intended** for it as well. That
   makes the issue that part 4 or part 6 has you submit, so use that one there.
5. Choose **Back to the project**, then **Work items**. The new issue, ISS-10,
   is in Backlog, with the text and the evidence of the requirement, and a link
   to it. It stays there: the walk-through does not fix it.

**You have:** a verified baseline, and a defect that was caught although the
code and its test agree on it.

## 4. A bug, with a test round that fails (35 minutes)

### Report it (5 minutes)

1. See it fail:

   ```powershell
   Set-Content "$walk\quoted.csv" 'id,first name,last name,dob', '1,Ada,"Lovelace, Countess",1815-12-10'
   Set-Content "$walk\doubled.csv" 'id,first name,last name,dob', '1,"Ada ""Countess"" Byron",Lovelace,1815-12-10'
   dotnet run --project "$app\CsvParser.Console" "$walk\quoted.csv"
   ```

   It says `expected 4 fields but found 5`.
2. In Tracker, choose **New issue or requirement**, then **Issue: something is
   wrong**. The title is `A quoted field that holds a comma is split`, and the
   description is what you just saw. Choose **Submit**.
3. On the issue's page, under **Links**, choose **Is against** and type `4`, for
   REQ-4. Choose **Add link**. The requirement stays verified: it is right, and
   the program departs from it.

### Approve it (5 minutes)

The bug is clear, so nobody needs to be asked. An item leaves Clarify once
someone approved what it asks for, and that is done in a round.

1. Write what must hold, and take the issue up:

   ```powershell
   $quoted = 11                                # the number in the issue's address
   Set-Criteria $quoted 'A quoted field that holds a comma is read as one field, without its quotes',
                        'Two double quotes inside a quoted field are read as one double quote'
   Move-WorkItem $quoted Clarify
   ```

2. Reload the issue's page. Under **People to ask**, tick yourself, and choose
   **Request clarification**. Do not send a form. Open the decision instead:

   ```powershell
   Start-Process "http://localhost:5010/projects/$project/items/$quoted/rounds/1/proposal"
   ```

3. Choose **No change needed**, and again in the question that follows. That
   approves the issue as it is.
4. ```powershell
   Move-WorkItem $quoted Develop
   ```

### Build it, and see a test fail (15 minutes)

1. Plan the first dabbler session. The plan forgets the second criterion, as
   plans do:

   ```powershell
   Save-SpecPack $quoted
   Add-Content "$app\docs\sessions\session-plan.md" @"

   ### Session 1: Read a quoted field that holds a comma

   1. Register.
   2. Read ``docs/spec-packs/item-$quoted.md``. Build its first acceptance
      criterion only: a field in double quotes can hold a comma. Two double
      quotes inside a quoted field are not part of this session. Add tests to
      ``PersonCsvParserTests.cs``.
   "@
   Start-NextSession
   ```

2. Run it. Leave the agent open until it says that the session is done, and then
   close it:

   ```powershell
   Push-Location $app
   $run = 'Run `dabbler session next --sessions-dir docs/sessions` once. Do what the instruction''s `ask` says, then start its `answer_command` as a background command: what it prints when it exits is your next instruction. Stop when one says `done`.'
   claude $run
   Pop-Location
   ```

   In VS Code, **Start Session** in the Work Explorer does the same as this and
   the `dabbler session start` before it.
3. Send the result to Tracker, put the build in Test, and ask for a test:

   ```powershell
   Send-Run $quoted 1 'A quoted field can hold a comma.'
   Publish-Build Test 1.0 $quoted
   Move-WorkItem $quoted Verify
   Request-Testing $quoted
   ```

4. Test the build. Its address in the form is made up, because a command-line
   program has none:

   ```powershell
   dotnet "$walk\Test\1.0\CsvParser.Console.dll" "$walk\quoted.csv"
   dotnet "$walk\Test\1.0\CsvParser.Console.dll" "$walk\doubled.csv"
   ```

   The first prints `1: Ada Lovelace, Countess (1815-12-10)`. The second does
   not print `1: Ada "Countess" Byron Lovelace (1815-12-10)`, as it should.
5. In the form that opened, choose **Pass** for the first criterion and **Fail**
   for the second. Write in **Notes** what you saw. Attach a screenshot above
   the form, write its file name in **Screenshot**, and choose **Submit**.

   If the second line is right after all, the session did more than its plan.
   Fail it on purpose, and say so in the notes: this part is about the way back.
6. Sign the round off, which sends the issue back:

   ```powershell
   Complete-Testing $quoted 1 Develop
   ```

   The issue's timeline has what was found. Until there is a new run and a new
   build, `Move-WorkItem $quoted Verify` is refused.

### Build it again, to Done (10 minutes)

1. Plan the second session, and run it as before:

   ```powershell
   Add-Content "$app\docs\sessions\session-plan.md" @"

   ### Session 2: Read doubled quotes in a quoted field

   1. Register.
   2. Testing found that the second acceptance criterion of
      ``docs/spec-packs/item-$quoted.md`` does not hold: two double quotes inside
      a quoted field are read as one double quote. Build it, with tests in
      ``PersonCsvParserTests.cs``.
   "@
   Start-NextSession
   Push-Location $app
   claude $run
   Pop-Location
   ```

2. ```powershell
   Send-Run $quoted 2 'Two double quotes inside a quoted field are read as one.'
   Publish-Build Test 1.1 $quoted
   Move-WorkItem $quoted Verify
   Request-Testing $quoted
   ```

3. Try both files with the build in `$walk\Test\1.1`, choose **Pass** twice, and
   choose **Submit**.
4. ```powershell
   Complete-Testing $quoted 2
   Move-WorkItem $quoted Deploy
   Publish-Build Production 1.1 $quoted
   Move-WorkItem $quoted Done
   ```

**You have:** a bug at Done, with a failed test round in its timeline, and REQ-4
still verified.

## 5. A requirement, through a Clarify round (30 minutes)

### Submit it (5 minutes)

1. Choose **New issue or requirement**, then **Requirement: something is
   needed**. The title is `Write the people as JSON`. The description is
   `Another program reads our output. With --format json it should get JSON.`
   Choose **Submit**.
2. Under **Links**, choose **Changes** and type `1`, for REQ-1. That one says
   that the program takes one argument, which will no longer be true.
3. Take it up:

   ```powershell
   $json = 12                                  # the number in the requirement's address
   Move-WorkItem $json Clarify
   ```

### Ask, and answer (10 minutes)

The description leaves much open: the names of the members, how a date is
written, what an error looks like.

1. Reload the requirement's page, tick yourself under **People to ask**, and
   choose **Request clarification**. Then choose **Review and send the form**.
2. Choose **Draft with AI**. This can take a few minutes. Read the questions,
   change or remove what you do not want to ask, and look at the **Preview**.
3. Choose **Send**, then **Send form**.
4. Now you are the person who is asked. Open the mail in Mailpit, and copy its
   link into a private window. Choose **Send me the code**, take the code from
   the next mail, and choose **Open the form**.
5. Answer each question, confirm the guesses that ask for it, and choose
   **Submit**. Say that the text output stays as it is without `--format json`.

### Approve it (10 minutes)

1. Back in the first window, reload the requirement's page, and choose **Propose
   a revision and decide**. Choose **Propose with AI**.
2. Each change has the answer that it comes from. Check that there are acceptance
   criteria that a person can try. Choose **Edit** if something is missing. Then
   choose **Approve** and **Approve revision**.
3. ```powershell
   Move-WorkItem $json Develop
   ```

   It waits there for part 6, where one session builds it together with the last
   bug.

### File a second one, and leave it (5 minutes)

1. Submit another requirement, `Read an optional email column`, with the
   description `A file can have a fifth column, email. A file without it is
   still read.`
2. Under **Links**, choose **Changes** and type `4`, for REQ-4. It stays in
   Backlog.
3. Choose **All work items** and switch on **No requirement**. Nothing that you
   submitted is listed, because each says which requirement it is about. Only
   ISS-10 is: the requirement it came from is closed.

**You have:** a requirement in Develop that was asked about, answered and
approved, and one that is filed for later.

## 6. The last bug, and everything to Done (15 minutes)

### The short way for a clear bug (4 minutes)

1. See it fail, with `expected 4 fields but found 1`:

   ```powershell
   Set-Content "$walk\blank.csv" 'id,first name,last name,dob', '1,Ada,Lovelace,1815-12-10', ''
   dotnet "$walk\Production\1.1\CsvParser.Console.dll" "$walk\blank.csv"
   ```

2. Submit the issue `A blank line at the end makes the whole file fail`. Under
   **Links**, choose **Is against** and type `4`.
3. ```powershell
   $blank = 14                                 # the number in the issue's address
   Set-Criteria $blank 'A file with a blank line at the end is read as if the line were not there'
   Move-WorkItem $blank Clarify
   ```

4. As in part 4, reload the issue's page, tick yourself, and choose **Request
   clarification**. Then approve it without a form, with **No change needed**:

   ```powershell
   Start-Process "http://localhost:5010/projects/$project/items/$blank/rounds/1/proposal"
   ```

5. ```powershell
   Move-WorkItem $blank Develop
   ```

> **This is not the fast track.** An issue whose acceptance criteria are approved
> can go from Backlog straight to Develop, with a reason. But Tracker can approve
> an item only in a Clarify round, so nothing in Backlog is ever approved. A
> round without a form is the shortest way there is today.

### One session for both (6 minutes)

```powershell
Save-SpecPack $json
Save-SpecPack $blank
Add-Content "$app\docs\sessions\session-plan.md" @"

### Session 3: Write JSON, and accept a blank line at the end

1. Register.
2. Build all of ``docs/spec-packs/item-$json.md``, with tests in
   ``ProgramTests.cs``.
3. Build all of ``docs/spec-packs/item-$blank.md``, with tests in
   ``PersonCsvParserTests.cs``.
"@
Start-NextSession
Push-Location $app
claude $run
Pop-Location
```

### Test and finish (5 minutes)

1. One build carries both items, and each has its own test:

   ```powershell
   Send-Run $json 3 'With --format json, the people are written as JSON.'
   Send-Run $blank 3 'A blank line at the end of the file is ignored.'
   Publish-Build Test 1.2 $json, $blank
   $json, $blank | ForEach-Object { Move-WorkItem $_ Verify; Request-Testing $_ }
   ```

2. Try the build, and submit both forms:

   ```powershell
   dotnet "$walk\Test\1.2\CsvParser.Console.dll" "$walk\blank.csv"
   dotnet "$walk\Test\1.2\CsvParser.Console.dll" "$walk\quoted.csv" --format json
   ```

   If something fails, send that item back as in part 4. It then needs another
   session.
3. ```powershell
   $json, $blank | ForEach-Object { Complete-Testing $_ 1; Move-WorkItem $_ Deploy }
   Publish-Build Production 1.2 $json, $blank
   $json, $blank | ForEach-Object { Move-WorkItem $_ Done }
   ```

4. Open **Baseline** again. REQ-1 is now under **To revise**, because the
   requirement that changes it is done. Choose **Correct**, add `--format json`
   to its text, and choose **Save and verify**.

**You have:** a baseline that says what the application does now, two bugs and a
requirement at Done, and ISS-10 and the email requirement in Backlog.

## What this proves

The MVP is proven when one real requirement and one real bug each go from intake
through Clarify, Develop and Verify to Done, with at least one failed test round
that goes back to Develop ([solution plan,
§12](planning/solution-plan.md#12-increments)). In this walk-through, the
requirement is the JSON output, and the bug is the quoted field. Their timelines
are the record.

## Afterwards

Revoke the token on the project's **API tokens** page, and choose **Archive** on
the project's page. The application is all in `$walk`, which you can delete. For
another walk-through, make a new project and name another folder.

To stop the stack, in the root of this repository:

```powershell
podman compose -f docker/docker-compose.app.yml stop
podman compose -f docker/docker-compose.infra.yml stop
```
