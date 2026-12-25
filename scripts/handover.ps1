<#
.SYNOPSIS
Writes what is handed over for a release: the Web and Api site packages and
the database script.

.DESCRIPTION
Writes web\, api\ and tracker-database.sql into -Output. Use a new or empty
folder: files already there are not removed. Needs the pinned dotnet-ef
(dotnet tool restore), and no database.
#>
param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'

# Resolved first: the commands below run from the repository root.
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)

# dotnet finds the pinned dotnet-ef from the current folder.
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet publish src/Dabbler.Tracker.Web -c Release "-p:Version=$Version" -o (Join-Path $Output 'web')
    if ($LASTEXITCODE -ne 0) { throw 'Could not publish Web.' }

    dotnet publish src/Dabbler.Tracker.Api -c Release "-p:Version=$Version" -o (Join-Path $Output 'api')
    if ($LASTEXITCODE -ne 0) { throw 'Could not publish Api.' }

    # --no-build: the script comes from the very build that was just published.
    dotnet ef migrations script --idempotent --project src/Dabbler.Tracker.Api --context TrackerDbContext --configuration Release --no-build -o (Join-Path $Output 'tracker-database.sql')
    if ($LASTEXITCODE -ne 0) { throw 'Could not write the database script.' }
}
finally {
    Pop-Location
}

Write-Output "Wrote the hand-over of $Version to $Output."
