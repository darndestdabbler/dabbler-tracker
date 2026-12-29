<#
.SYNOPSIS
Does one step of the walk-through in Tracker.

.DESCRIPTION
Every command can be run again, and then changes nothing. An item is named by a
word, quoted, json or blank, and found by its title.

  walkthrough.ps1 project                          Makes the project, and gives the addresses of its pages.
  walkthrough.ps1 import                           Imports the baseline.
  walkthrough.ps1 criteria quoted                  Writes what must hold, if nothing is written yet.
  walkthrough.ps1 move quoted Develop ['reason']   Moves the item forward to a stage.
  walkthrough.ps1 round quoted                     Opens a round to ask you, and gives the addresses of its pages.
  walkthrough.ps1 spec-pack quoted                 Saves docs/spec-packs/quoted.md.
  walkthrough.ps1 run quoted 1 'What changed'      Sends what session 1 made of the item.
  walkthrough.ps1 publish Test 1.0 quoted          Builds HEAD into bin/Test/1.0, and records it.
  walkthrough.ps1 publish Production 1.0 quoted    Copies that build to bin/Production/1.0, and records it.
  walkthrough.ps1 test quoted                      Asks you to test the latest build.
  walkthrough.ps1 signoff quoted [Develop]         Signs the latest test round off. Develop takes a failure back.
  walkthrough.ps1 readme                           Writes README.md from the verified baseline.

publish takes more than one item, with spaces between them.

The script calls the Api as the first user, who is the admin, with the key of
the development stack. TRACKER_API_URL, TRACKER_INTERNAL_API_KEY and
TRACKER_BASE_URL name another one. The project's number is kept in
walkthrough-project.txt. A token is never kept: a command that needs one issues
it, and revokes the one before.
#>
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('project', 'import', 'criteria', 'move', 'round', 'spec-pack', 'run', 'publish', 'test', 'signoff', 'readme')]
    [string]$Command,

    [Parameter(Position = 1, ValueFromRemainingArguments)]
    [string[]]$Arguments = @()
)

$ErrorActionPreference = 'Stop'

$api = ($env:TRACKER_API_URL ?? 'http://localhost:5020').TrimEnd('/')
$web = ($env:TRACKER_BASE_URL ?? 'http://localhost:5010').TrimEnd('/')
$adminKey = @{
    'X-Internal-Api-Key' = $env:TRACKER_INTERNAL_API_KEY ?? 'dev-internal-key-dabbler.tracker'
    'X-App-User-Id'      = '1'
}
$root = Split-Path $PSScriptRoot
$projectFile = Join-Path $root 'walkthrough-project.txt'
$repository = 'csv-parser'
$tokenName = 'Walk-through script'
$stages = 'Backlog', 'Clarify', 'Develop', 'Verify', 'Deploy', 'Done'

$items = @{
    quoted = @{
        Title    = 'A quoted field that holds a comma is split'
        Criteria = 'A quoted field that holds a comma is read as one field, without its quotes',
                   'Two double quotes inside a quoted field are read as one double quote'
    }
    # Its criteria come from the answers to its form.
    json   = @{ Title = 'Write the people as JSON' }
    blank  = @{
        Title    = 'A blank line at the end makes the whole file fail'
        Criteria = , 'A file with a blank line at the end is read as if the line were not there'
    }
}

function Send-Api($Method, $Path, $Body, $Headers = $adminKey) {
    $request = @{
        Uri                = "$api/api/$Path"
        Method             = $Method
        Headers            = $Headers
        ContentType        = 'application/json; charset=utf-8'
        SkipHttpErrorCheck = $true
        StatusCodeVariable = 'status'
        TimeoutSec         = 60
    }
    if ($null -ne $Body) { $request.Body = $Body -is [string] ? $Body : (ConvertTo-Json $Body -Depth 5) }
    $answer = Invoke-RestMethod @request
    if ($status -ge 400) {
        $why = $answer.errors ? ($answer.errors.PSObject.Properties.Value -join ' ') : ($answer.detail ?? $answer.title)
        throw "Tracker refused it ($status, $Method $Path). $why"
    }
    $answer                                     # gives a list item by item
}

function Get-ProjectNumber {
    if (-not (Test-Path -LiteralPath $projectFile)) {
        throw 'There is no project yet. Run: walkthrough.ps1 project'
    }
    [int](Get-Content -LiteralPath $projectFile -Raw)
}

function Send-Tracker($Method, $Path, $Body) {
    Send-Api $Method "projects/$(Get-ProjectNumber)/$Path" $Body
}

# The headers of a new token, once the ones before it are revoked.
function New-TokenHeader {
    foreach ($token in Send-Tracker Get 'api-tokens') {
        if ($token.name -eq $tokenName -and -not $token.revokedAtUtc) {
            $null = Send-Tracker Post "api-tokens/$($token.id)/revoke"
        }
    }
    @{ Authorization = "Bearer $((Send-Tracker Post 'api-tokens' @{ name = $tokenName }).token)" }
}

# The item that a word names. A closed one does not count.
function Find-Item($Word) {
    if (-not $Word -or -not $items.ContainsKey($Word)) { throw 'Name the item by its word: quoted, json or blank.' }
    $title = $items[$Word].Title
    $found = @(Send-Tracker Get 'items?includeDeferred=true' | Where-Object { $_.title -eq $title -and $_.stage -ne 'Closed' })
    if ($found.Count -eq 0) { throw "The project has no item with the title '$title'. Submit it, or correct its title." }
    if ($found.Count -gt 1) { throw "More than one item has the title '$title': $($found.key -join ', '). Close all but one." }
    Send-Tracker Get "items/$($found[0].number)"
}

function New-Project {
    if (Test-Path -LiteralPath $projectFile) {
        $number = Get-ProjectNumber
        try { $project = Send-Api Get "projects/$number" }
        catch { throw "walkthrough-project.txt names project $number, which could not be opened. $_" }
        "The project $($project.name) is there already."
        return Get-ProjectPages
    }
    $project = Send-Api Post 'projects' @{ name = 'CSV parser' }
    Set-Content -LiteralPath $projectFile $project.id
    "Made the project $($project.name)."
    Get-ProjectPages
}

function Get-ProjectPages {
    $page = "$web/projects/$(Get-ProjectNumber)"
    "The project: $page"
    "Its baseline: $page/baseline"
    "A new issue or requirement: $page/items/new"
}

function Get-ItemPage($Item) { "$web/projects/$(Get-ProjectNumber)/items/$($Item.number)" }

function Import-Baseline {
    $there = @(Send-Tracker Get 'items?origin=Inferred&includeDeferred=true')
    if ($there.Count -gt 0) { return "The project has a baseline already, of $($there.Count) requirements." }
    $batch = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'csv-parser-baseline.json') -Raw
    $imported = @(Send-Api Post 'dabbler/baseline' $batch (New-TokenHeader))
    "Imported $($imported.Count) requirements: $web/projects/$(Get-ProjectNumber)/baseline"
}

function Set-Criteria($Word) {
    $item = Find-Item $Word
    if ($item.currentRevision.acceptanceCriteria.Count -gt 0) {
        return "$($item.key) has acceptance criteria already: $(Get-ItemPage $item)"
    }
    $criteria = $items[$Word].Criteria
    if (-not $criteria) { throw "The criteria of $($item.key) come from the answers to its form." }
    $null = Send-Tracker Put "items/$($item.number)" @{
        rowVersion            = $item.rowVersion
        title                 = $item.title
        summary               = $item.currentRevision.summary
        specificationMarkdown = $item.currentRevision.specificationMarkdown
        acceptanceCriteria    = @($criteria | ForEach-Object { @{ text = $_ } })
    }
    "Wrote the acceptance criteria of $($item.key): $(Get-ItemPage $item)"
}

# Only forward: a test round that fails is what sends an item back.
function Move-WorkItem($Word, $Stage, $Reason) {
    $to = $stages | Where-Object { $_ -eq $Stage }
    if (-not $to) { throw "Name the stage to move to: $($stages -join ', ')." }
    $item = Find-Item $Word
    if ($stages.IndexOf($item.stage) -ge $stages.IndexOf($to)) {
        return "$($item.key) is in $($item.stage) already."
    }
    $moved = Send-Tracker Post "items/$($item.number)/transition" @{
        rowVersion = $item.rowVersion
        to         = $to
        reason     = $Reason
    }
    "$($moved.key) is in $($moved.stage)."
}

function Open-Round($Word) {
    $item = Find-Item $Word
    $path = "items/$($item.number)/rounds"
    $rounds = @((Send-Tracker Get $path).rounds)
    if ($rounds.Count -eq 0) {
        $null = Send-Tracker Post $path @{ recipientUserIds = @(1) }
        $rounds = @((Send-Tracker Get $path).rounds)
    }
    $number = $rounds[-1].roundNumber
    $page = "$(Get-ItemPage $item)/rounds/$number"
    "Round $number of $($item.key) is $($rounds[-1].outcome ? 'decided' : 'open')."
    "To write its questions: $page/draft"
    "To decide on it: $page/proposal"
}

function Save-SpecPack($Word) {
    $item = Find-Item $Word
    $name = "docs/spec-packs/$($Word.ToLowerInvariant()).md"
    $file = Join-Path $root $name
    $saved = (Test-Path -LiteralPath $file) ? (Get-Content -LiteralPath $file -Raw) : $null
    # A pack is given out in Develop only, and what is saved was right when it was.
    if ($saved -and $item.stage -ne 'Develop') { return "$name is there already." }

    # The correlation id names the revision. The links in a pack differ each time.
    $pack = Send-Tracker Get "items/$($item.number)/spec-pack?repository=$repository"
    if ($saved -and $saved.Contains($pack.correlationId)) { return "$name is there already." }
    $null = New-Item -ItemType Directory -Force (Split-Path $file)
    Send-Tracker Get "items/$($item.number)/spec-pack/markdown?repository=$repository" |
        Set-Content -LiteralPath $file -NoNewline
    "Saved the spec pack of $($item.key) in $name."
}

function Send-Run($Word, $Session, $ChangeSummary) {
    if ($Session -notmatch '^[1-9]\d*$') { throw 'Give the number of the session that made the change.' }
    if (-not $ChangeSummary) { throw 'Say what changed, for the person who tests it.' }
    $item = Find-Item $Word
    $runId = "$repository-s$Session"
    if ((Send-Tracker Get "items/$($item.number)/development-runs").runId -contains $runId) {
        return "$($item.key) has the run of session $Session already."
    }
    $token = New-TokenHeader
    $pack = Send-Api Get "dabbler/items/$($item.number)/spec-pack?repository=$repository" -Headers $token
    $null = Send-Api Post "dabbler/items/$($item.number)/runs" -Headers $token -Body @{
        correlationId  = $pack.correlationId
        runId          = $runId
        repository     = $repository
        sessionNumbers = @([int]$Session)
        outcome        = 'Passed'
        verdictSummary = "Session $Session was verified and closed"
        branch         = Read-Git branch --show-current
        commitShas     = @(Read-Git rev-parse HEAD)
        changeSummary  = $ChangeSummary
    }
    "Sent the run of session $Session for $($item.key)."
}

function Read-Git {
    $answer = git -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "git $args failed." }
    "$answer"
}

function Publish-Build($Environment, $Version, [Parameter(ValueFromRemainingArguments)][string[]]$Words) {
    if ($Environment -notin 'Test', 'Production') { throw 'Say where to publish: Test or Production.' }
    if ($Version -notmatch '^\d+(\.\d+)+$') { throw 'Give the version of the build, such as 1.0.' }
    if (-not $Words) { throw 'Name the items that the build carries: quoted, json or blank.' }
    $carried = @($Words | ForEach-Object { Find-Item $_ })

    $ofVersion = @(Send-Tracker Get 'deployments' | Where-Object buildVersion -eq $Version)
    $recorded = @($ofVersion | Where-Object environment -eq $Environment)
    $missing = @($carried | Where-Object number -notin $recorded.itemNumbers)
    if ($missing.Count -eq 0) { return "Build $Version is in $Environment already." }

    # The time comes from the Api, because a container's clock can differ from yours.
    $sent = $missing | ForEach-Object {
        $runs = @(Send-Tracker Get "items/$($_.number)/development-runs")
        if ($runs.Count -eq 0) { throw "$($_.key) has no run yet. Send that first." }
        $runs
    }
    $deployedAt = $sent | ForEach-Object { [datetime]::SpecifyKind($_.importedAtUtc, 'Utc') } |
        Sort-Object | Select-Object -Last 1

    # A version is built once, and a build that stopped halfway does not count.
    # bin is not committed.
    $build = Join-Path $root "bin/$Environment/$Version"
    if ($Environment -eq 'Test') {
        $commit = $recorded ? $recorded[0].commitSha : (Read-Git rev-parse HEAD)
        if (-not (Test-Path -LiteralPath $build)) {
            dotnet publish (Join-Path $root 'CsvParser.Console') --configuration Release --output "$build-partial"
            if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
            Move-Item -LiteralPath "$build-partial" $build
        }
    }
    else {
        $tested = @($ofVersion | Where-Object environment -eq 'Test')
        if ($tested.Count -eq 0) { throw "Build $Version was not in Test." }
        $commit = $tested[0].commitSha
        $null = New-Item -ItemType Directory -Force $build
        Copy-Item (Join-Path $root "bin/Test/$Version/*") $build -Recurse -Force
    }

    $null = Send-Tracker Post 'deployments' @{
        environment  = $Environment
        url          = 'https://csv-parser.example.com'
        buildVersion = $Version
        commitSha    = $commit
        deployedAt   = $deployedAt.ToString('o')
        itemNumbers  = @($missing.number)
    }
    "Build $Version is in $Environment, with $($missing.key -join ' and '): bin/$Environment/$Version"
}

function Request-Testing($Word) {
    $item = Find-Item $Word
    # The latest comes first.
    $build = Send-Tracker Get 'deployments' |
        Where-Object { $_.environment -eq 'Test' -and $_.itemNumbers -contains $item.number } | Select-Object -First 1
    $rounds = @(Send-Tracker Get "items/$($item.number)/testing-rounds")
    if ($build -and $rounds.deploymentId -contains $build.id) {
        return "You were asked to test build $($build.buildVersion) of $($item.key) already. The mail has the link."
    }
    $sent = Send-Tracker Post "items/$($item.number)/testing-rounds" @{ recipientUserIds = @(1) }
    "Test build $($build.buildVersion) of $($item.key), and fill in the form: $web/assignments/$($sent.assignment.id)"
}

function Complete-Testing($Word, $FailuresGoTo) {
    if ($FailuresGoTo -and $FailuresGoTo -ne 'Develop') { throw 'A failure can go to Develop only.' }
    $item = Find-Item $Word
    $round = Send-Tracker Get "items/$($item.number)/testing-rounds" | Select-Object -Last 1
    if (-not $round) { throw "Nobody was asked to test $($item.key) yet." }
    if ($round.outcome) {
        return "Round $($round.roundNumber) of $($item.key) is signed off already: $($round.outcome). It is in $($item.stage)."
    }
    $answer = @{ rowVersion = $item.rowVersion }
    if ($FailuresGoTo) { $answer.failuresGoTo = 'Develop' }
    $signedOff = Send-Tracker Post "items/$($item.number)/testing-rounds/$($round.roundNumber)/sign-off" $answer
    "Round $($round.roundNumber) of $($item.key): $($signedOff.outcome). It is in $($signedOff.stage)."
}

function Write-Readme {
    $baseline = @(Send-Tracker Get 'items/baseline')
    if ($baseline.Count -eq 0) { throw 'The project has no baseline.' }
    $open = @($baseline | Where-Object verification -ne 'Verified')
    if ($open.Count -gt 0) { throw "Verify these on the Baseline page first: $($open.key -join ', ')." }

    $parts = @('# CSV parser', 'It reads people from a CSV file and prints them:',
        "``````powershell`ndotnet run --project CsvParser.Console -- people.csv`n``````", '## What it does')
    foreach ($requirement in $baseline) {
        $parts += "### $($requirement.title)"
        $parts += $requirement.currentRevision.summary, $requirement.currentRevision.specificationMarkdown |
            Where-Object { $_ }
    }
    $text = ($parts -join "`n`n") -replace "`r`n", "`n"
    $file = Join-Path $root 'README.md'
    if ((Test-Path -LiteralPath $file) -and ((Get-Content -LiteralPath $file) -join "`n") -ceq $text) {
        return 'README.md is there already.'
    }
    Set-Content -LiteralPath $file $text
    "Wrote README.md from $($baseline.Count) verified requirements."
}

switch ($Command) {
    'project' { New-Project }
    'import' { Import-Baseline }
    'criteria' { Set-Criteria @Arguments }
    'move' { Move-WorkItem @Arguments }
    'round' { Open-Round @Arguments }
    'spec-pack' { Save-SpecPack @Arguments }
    'run' { Send-Run @Arguments }
    'publish' { Publish-Build @Arguments }
    'test' { Request-Testing @Arguments }
    'signoff' { Complete-Testing @Arguments }
    'readme' { Write-Readme }
}
