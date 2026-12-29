<#
.SYNOPSIS
Copies the walk-through's sample and its kit into a dabbler project.

.DESCRIPTION
Copies samples/csv-parser, without build output, samples/csv-walkthrough and
the baseline batch into -Target, the root of a git repository that dabbler was
set up in, and commits what it copied. The kit's session plan replaces
dabbler's starter one, and the script refuses a project with another plan, or
with a session that was started. No other file is overwritten:
one that is there already stays as it is, .gitignore gets the lines it lacks,
and dabbler.yaml gets the sample's tests when it declares none. It deletes nothing, and running it again changes nothing.
#>
param(
    [Parameter(Mandatory)][string]$Target
)

$ErrorActionPreference = 'Stop'

$Target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Target)
$planName = 'docs/sessions/session-plan.md'
$plan = Join-Path $Target $planName
if (-not (Test-Path -LiteralPath $plan) -or -not (Test-Path -LiteralPath (Join-Path $Target '.git'))) {
    throw "$Target does not hold a dabbler project. Set one up there first: dabbler bootstrap --project-dir <folder> --remote <address>"
}

$samples = Join-Path $PSScriptRoot '../samples'
$kitPlan = Join-Path $samples 'csv-walkthrough' $planName
$replacesPlan = (Get-Content -LiteralPath $plan) -join "`n" -ne ((Get-Content -LiteralPath $kitPlan) -join "`n")
$isStarter = [bool](Select-String -LiteralPath $plan -SimpleMatch '### Session 1: Author or import the solution plan')
if ($replacesPlan -and -not $isStarter) {
    throw "The project in $Target has a session plan of its own, which is not replaced. Name another project."
}
if ($replacesPlan -and (Test-Path -LiteralPath (Join-Path $Target 'docs/sessions/sessions.json'))) {
    throw "A session was started in $Target already, so its session plan is not replaced. Name another project."
}

$copied = [Collections.Generic.List[string]]::new()

function Copy-New($Source, $Name) {
    $copy = Join-Path $Target $Name
    if (Test-Path -LiteralPath $copy) {
        if ((Get-FileHash -LiteralPath $Source).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            Write-Output "Left $Name as it was."
        }
        return
    }
    $null = New-Item -ItemType Directory -Force (Split-Path $copy)
    Copy-Item -LiteralPath $Source -Destination $copy
    $copied.Add($Name)
}

foreach ($folder in 'csv-parser', 'csv-walkthrough') {
    $source = Join-Path $samples $folder
    # What git would commit, which leaves out bin and obj.
    $files = git -C $source ls-files --cached --others --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw "Could not list the files of $folder." }
    foreach ($file in $files | Where-Object { $_ -notin '.gitignore', $planName }) {
        Copy-New (Join-Path $source $file) $file
    }
}
Copy-New (Join-Path $samples 'csv-parser-baseline.json') 'scripts/csv-parser-baseline.json'

if ($replacesPlan) {
    Copy-Item -LiteralPath $kitPlan -Destination $plan -Force
    $copied.Add($planName)
}

$ignore = Join-Path $Target '.gitignore'
$ignored = (Test-Path -LiteralPath $ignore) ? @(Get-Content -LiteralPath $ignore) : @()
$lacking = @(Get-Content -LiteralPath (Join-Path $samples 'csv-parser/.gitignore') | Where-Object { $_ -notin $ignored })
if ($lacking.Count -gt 0) {
    # The blank line keeps them apart from a last line without an ending.
    Add-Content -LiteralPath $ignore (@('') + $lacking)
    $copied.Add('.gitignore')
}

# dabbler was set up before the sample was there, so it found no tests to declare.
$settings = Join-Path $Target 'dabbler.yaml'
if ((Test-Path -LiteralPath $settings) -and -not (Select-String -LiteralPath $settings -Pattern '^testing:' -Quiet)) {
    Add-Content -LiteralPath $settings @'

testing:
  suites:
    - name: csv-parser
      command: dotnet test CsvParser.slnx --blame-hang-timeout 1m
      covers: ["."]
      test_roots: [CsvParser.Tests]
      test_glob: "*Tests.cs"
'@
    $copied.Add('dabbler.yaml')
}

if ($copied.Count -eq 0) {
    Write-Output "The sample and the kit are in $Target already."
    return
}

git -C $Target add -- $copied
if ($LASTEXITCODE -ne 0) { throw 'Could not add the files.' }

git -C $Target commit --quiet --message 'The CSV parser as it is, and the walk-through kit' -- $copied
if ($LASTEXITCODE -ne 0) { throw 'Could not commit the files.' }

Write-Output "The sample and the kit are in $Target."
