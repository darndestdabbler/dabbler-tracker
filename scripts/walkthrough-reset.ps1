<#
.SYNOPSIS
Puts a fresh copy of the walk-through sample in a folder, as a new git
repository.

.DESCRIPTION
Copies samples/csv-parser into -Target, without build output, and commits it.
Refuses a target that is not empty, and deletes nothing: for a second
walk-through, name another folder.
#>
param(
    [Parameter(Mandatory)][string]$Target
)

$ErrorActionPreference = 'Stop'

$Target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Target)
if ((Test-Path -LiteralPath $Target) -and (Get-ChildItem -LiteralPath $Target -Force | Select-Object -First 1)) {
    throw "$Target is not empty. Name an empty folder, or one that does not exist yet."
}

$sample = Join-Path $PSScriptRoot '../samples/csv-parser'

# What git would commit, which leaves out bin and obj.
$files = git -C $sample ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -ne 0) { throw 'Could not list the files of the sample.' }

foreach ($file in $files) {
    $copy = Join-Path $Target $file
    New-Item -ItemType Directory -Force (Split-Path $copy) | Out-Null
    Copy-Item -LiteralPath (Join-Path $sample $file) -Destination $copy
}

git -C $Target init --quiet --initial-branch=main
if ($LASTEXITCODE -ne 0) { throw 'Could not make the git repository.' }

git -C $Target add --all
if ($LASTEXITCODE -ne 0) { throw 'Could not add the files.' }

git -C $Target commit --quiet --message 'The CSV parser as it is'
if ($LASTEXITCODE -ne 0) { throw 'Could not commit the files.' }

Write-Output "The sample is in $Target."
