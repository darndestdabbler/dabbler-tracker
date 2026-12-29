<#
.SYNOPSIS
Starts Tracker for the walk-through, and says what only you can put right.

.DESCRIPTION
Checks what is installed and which keys are set, by name and never by value.
Then, in the repository of Tracker that walkthrough-tracker.txt names, it
writes docker/.env with a generated password when there is none, starts the
stack, and applies the Api's migration. It can be run again at any time, and
leaves what is there already as it is. The first time takes many minutes,
because it builds Tracker.
#>
$ErrorActionPreference = 'Stop'

$web = 'http://localhost:5010'
$volume = 'Dabbler.Tracker-sqlserver-data'
$tracker = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '../walkthrough-tracker.txt') -Raw).Trim()
$settings = Join-Path $tracker 'docker/.env'

function Test-Program($Name) { [bool](Get-Command $Name -ErrorAction Ignore) }

$wrong = [Collections.Generic.List[string]]::new()
if (-not (Test-Path -LiteralPath (Join-Path $tracker 'docker/docker-compose.app.yml'))) {
    $wrong.Add("Tracker's repository is not in $tracker. Write where it is in walkthrough-tracker.txt.")
}
# A later SDK builds for .NET 10 too, and then its runtime has to be there.
if (-not (Test-Program dotnet) -or
    -not (dotnet --list-sdks | Where-Object { $_ -match '^(\d+)\.' -and [int]$Matches[1] -ge 10 }) -or
    -not (dotnet --list-runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 10\.' })) {
    $wrong.Add('The .NET 10 SDK is not installed: https://dotnet.microsoft.com/download')
}
if (-not (Test-Program podman)) {
    $wrong.Add('Podman is not installed: https://podman.io')
}
else {
    $null = podman info 2>&1
    # On Windows and macOS its machine may only be stopped.
    if ($LASTEXITCODE -ne 0) { $null = podman machine start 2>&1 }
    if ($LASTEXITCODE -ne 0) {
        $wrong.Add('Podman does not run, and its machine could not be started. See what this says: podman machine start')
    }
    else {
        $null = podman compose version 2>&1
        if ($LASTEXITCODE -ne 0) {
            $wrong.Add('podman compose needs Docker Compose, the program docker-compose, which is not installed: https://github.com/docker/compose/releases')
        }
        if (-not (Test-Path -LiteralPath $settings)) {
            podman volume exists $volume
            if ($LASTEXITCODE -eq 0) {
                $wrong.Add("There is a database of Tracker already, but not the file with its password, $settings. Put that file back or, if nobody needs the database, delete it: podman volume rm $volume")
            }
        }
    }
}
if ($wrong.Count -gt 0) {
    throw "Tracker was not started. Only you can put this right:`n- $($wrong -join "`n- ")"
}

foreach ($key in 'DABBLER_ANTHROPIC_API_KEY', 'DABBLER_OPENAI_API_KEY', 'DABBLER_GEMINI_API_KEY') {
    Write-Output "$key is $([Environment]::GetEnvironmentVariable($key) ? 'set' : 'not set')."
}
if (-not $env:DABBLER_ANTHROPIC_API_KEY) {
    Write-Output 'Only you can put this right: Tracker writes the questions of step 7 with DABBLER_ANTHROPIC_API_KEY. Set it before session 3, and start VS Code again.'
}

if (-not (Test-Path -LiteralPath $settings)) {
    # The first letters meet SQL Server's rules, whatever follows them.
    $made = 'Aa1-' + [Security.Cryptography.RandomNumberGenerator]::GetHexString(32)
    Set-Content -LiteralPath $settings "MSSQL_SA_PASSWORD=$made"
    Write-Output "Wrote $settings with a new password for the database."
}
[string]$password = Get-Content -LiteralPath $settings |
    Where-Object { $_ -match '^\s*MSSQL_SA_PASSWORD\s*=\s*(.+?)\s*$' } |
    ForEach-Object { $Matches[1] -replace '^([''"])(.*)\1$', '$2' } | Select-Object -Last 1
if (-not $password) { throw "$settings gives no MSSQL_SA_PASSWORD. Only you can put this right." }

# The tool manifest and the projects are found from there.
Push-Location $tracker
try {
    podman compose -f docker/docker-compose.infra.yml up -d --wait
    if ($LASTEXITCODE -ne 0) { throw 'The database and the mail did not start. What podman said is above.' }
    podman compose -f docker/docker-compose.app.yml up --build -d --wait
    if ($LASTEXITCODE -ne 0) { throw 'Tracker did not start. What podman said is above.' }

    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Could not install dotnet-ef.' }
    # It quotes a password that holds a semicolon.
    $connection = [Data.Common.DbConnectionStringBuilder]::new()
    $connection['Server'] = '127.0.0.1,1433'
    $connection['Database'] = 'Dabbler.Tracker_Dev'
    $connection['User Id'] = 'sa'
    $connection['Password'] = $password
    $connection['TrustServerCertificate'] = 'True'
    dotnet ef database update --project src/Dabbler.Tracker.Api --context TrackerDbContext --connection $connection.ConnectionString
    if ($LASTEXITCODE -ne 0) { throw "The Api's migration was not applied. What dotnet said is above." }
}
finally {
    Pop-Location
}

Write-Output "Tracker runs: $web" 'Its mail is in Mailpit: http://localhost:8025' 'Sign in as admin@local.test. The link to sign in comes by mail.'
