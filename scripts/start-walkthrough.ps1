#Requires -Version 7
<#
.SYNOPSIS
Starts the walk-through: run it once, without arguments, in a VS Code terminal.

.DESCRIPTION
Makes a new folder, csv-walkthrough in your home folder, with a bare repository
beside it as its remote, and sets up a dabbler project there. Copies the sample
and the walk-through's kit into it, and commits them. Copies the form to a file
beside the folder. Then opens the folder in VS Code, and the page that shows
the form in the browser.

It changes nothing that is there already: when the name is taken, it takes the
next one that is free, such as csv-walkthrough-2.

.PARAMETER Folder
Another folder than csv-walkthrough in your home folder.

.PARAMETER NoOpen
Opens neither VS Code nor the browser.
#>
param(
    [string]$Folder = (Join-Path $HOME 'csv-walkthrough'),
    [switch]$NoOpen
)

$ErrorActionPreference = 'Stop'

$formPage = 'https://formapp.darndestdabbler.org/'
$tracker = Split-Path $PSScriptRoot
$samples = Join-Path $tracker 'samples'

foreach ($program in 'git', 'dabbler') {
    if (-not (Get-Command $program -ErrorAction Ignore)) {
        throw "There is no $program here. Install what docs/walkthrough.md names, and run this in a VS Code terminal."
    }
}

function Invoke-Git {
    git -C $project @args
    if ($LASTEXITCODE -ne 0) { throw "git $args failed." }
}

$Folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder)
$project = $Folder
for ($next = 2; "$project", "$project.git", "$project.form.json" | Where-Object { Test-Path -LiteralPath $_ }; $next++) {
    $project = "$Folder-$next"
}
$remote = "$project.git"
$form = "$project.form.json"

Write-Output "Setting up $project. This takes about a minute."
$null = New-Item -ItemType Directory $project
git init --quiet --bare $remote
if ($LASTEXITCODE -ne 0) { throw "Could not make $remote." }
$said = @(dabbler bootstrap --project-dir $project --remote $remote 2>&1 | ForEach-Object { "$_" })
if ($LASTEXITCODE -ne 0) { throw "dabbler could not set the project up:`n$($said -join "`n")" }

foreach ($name in 'csv-parser', 'csv-walkthrough') {
    $source = Join-Path $samples $name
    # What git would commit, which leaves out bin and obj.
    $files = git -C $source ls-files --cached --others --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw "Could not list the files of $name." }
    foreach ($file in $files | Where-Object { $_ -ne '.gitignore' }) {
        $copy = Join-Path $project $file
        $null = New-Item -ItemType Directory -Force (Split-Path $copy)
        # The kit's session plan takes the place of dabbler's starter one.
        Copy-Item -LiteralPath (Join-Path $source $file) -Destination $copy -Force
    }
}
Copy-Item -LiteralPath (Join-Path $samples 'csv-parser-baseline.json') (Join-Path $project 'scripts')
# Session 1 starts Tracker from there.
Set-Content -LiteralPath (Join-Path $project 'walkthrough-tracker.txt') $tracker

# The blank line keeps them apart from a last line without an ending.
Add-Content -LiteralPath (Join-Path $project '.gitignore') (@('') + (Get-Content -LiteralPath (Join-Path $samples 'csv-parser/.gitignore')))

# dabbler was set up before the sample was there, so it found no tests to declare.
Add-Content -LiteralPath (Join-Path $project 'dabbler.yaml') @'

testing:
  suites:
    - name: csv-parser
      command: dotnet test CsvParser.slnx --blame-hang-timeout 1m
      expensive: true
      covers: ["."]
      test_roots: [CsvParser.Tests]
      test_glob: "*Tests.cs"
'@

# Its warnings about line endings would only hide what is printed below.
Invoke-Git -c core.safecrlf=false add --all
Invoke-Git commit --quiet --message 'The CSV parser as it is, and the walk-through kit'
Invoke-Git push --quiet

# Outside the project: a file that changes there while dabbler works makes it refuse a report.
Copy-Item -LiteralPath (Join-Path $samples 'csv-walkthrough/walkthrough.form.json') $form

if (-not $NoOpen) {
    if (Get-Command code -ErrorAction Ignore) { code --new-window $project }
    else { Write-Output "Open the folder $project in VS Code." }
    Start-Process $formPage
}

Write-Output '' "The project: $project" "Your form:   $form" ''
$refusal = $said | Select-String -Pattern 'would refuse -- (.+)' | Select-Object -First 1
if ($refusal) {
    Write-Output 'A session could not start yet. Put this right first, which dabbler says:' $refusal.Matches[0].Groups[1].Value ''
}
Write-Output "1. On $formPage choose Open Form, and choose your form." '2. In the new VS Code window, open the Work Explorer and choose Start Session.'
