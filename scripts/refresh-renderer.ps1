<#
.SYNOPSIS
Copies the renderer from a tagged html-json-form-app release into Web, and its
form schema into the tests.

.DESCRIPTION
The default of -Tag is the release Tracker is pinned to. To move the pin,
change that default and run the script again.
#>
param(
    [string]$Tag = 'renderer-v1.3.0',
    [string]$Source = (Join-Path $PSScriptRoot '..\..\html-json-form-app')
)

$ErrorActionPreference = 'Stop'

git -C $Source rev-parse --verify --quiet "refs/tags/$Tag" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "There is no tag '$Tag' in $Source." }

$folder = Join-Path $PSScriptRoot '..\src\Dabbler.Tracker.Web\wwwroot\renderer'
New-Item -ItemType Directory -Force $folder | Out-Null
$target = Join-Path $folder 'index.html'

# cmd redirects the bytes as they are; Windows PowerShell would re-encode them.
cmd /c "git -C ""$Source"" cat-file blob ""refs/tags/${Tag}:renderer/index.html"" > ""$target"""
if ($LASTEXITCODE -ne 0) { throw "Could not copy renderer/index.html from '$Tag'." }

$schema = Join-Path $PSScriptRoot '..\tests\Dabbler.Tracker.Tests\form-schema.json'
cmd /c "git -C ""$Source"" cat-file blob ""refs/tags/${Tag}:schemas/form-schema.json"" > ""$schema"""
if ($LASTEXITCODE -ne 0) { throw "Could not copy schemas/form-schema.json from '$Tag'." }

Write-Output "Pinned the renderer from $Tag."
