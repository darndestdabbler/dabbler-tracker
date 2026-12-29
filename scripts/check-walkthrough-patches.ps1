<#
.SYNOPSIS
Checks that the patches of the walk-through's kit do what they are for.

.DESCRIPTION
Applies them in their order to a fresh copy of samples/csv-parser. After each
it runs the sample's tests, and the program with a file for each defect. After
the first patch a doubled quote must still be read wrongly, because that is what
the walk-through's failed test round finds. It is a suite of its own in
dabbler.yaml, because it builds, and no test starts a build.
#>
$ErrorActionPreference = 'Stop'

$samples = Join-Path $PSScriptRoot '../samples'
$header = 'id,first name,last name,dob'
$inputs = @{
    quoted  = "$header`n1,Ada,`"Lovelace, Countess`",1815-12-10"
    doubled = "$header`n1,`"Ada `"`"Countess`"`" Byron`",Lovelace,1815-12-10"
    blank   = "$header`n1,Ada,Lovelace,1815-12-10`n`n"
}
$right = @{
    quoted  = '1: Ada Lovelace, Countess (1815-12-10)'
    doubled = '1: Ada "Countess" Byron Lovelace (1815-12-10)'
    blank   = '1: Ada Lovelace (1815-12-10)'
}
$json = '[{"id":1,"firstName":"Ada","lastName":"Lovelace, Countess","dateOfBirth":"1815-12-10"}]'
# What is read right after each patch. The rest must still be wrong.
$patches = [ordered]@{
    'quoted-comma'        = @('quoted')
    'doubled-quotes'      = @('quoted', 'doubled')
    'json-and-blank-line' = @('quoted', 'doubled', 'blank')
}

# Otherwise a build server keeps files of the copy open.
$env:MSBUILDDISABLENODEREUSE = '1'
$copy = Join-Path ([IO.Path]::GetTempPath()) "walkthrough-patches-$([guid]::NewGuid().ToString('N'))"
try {
    foreach ($file in git -C "$samples/csv-parser" ls-files --cached --others --exclude-standard) {
        $null = New-Item -ItemType Directory -Force (Split-Path "$copy/$file")
        Copy-Item -LiteralPath "$samples/csv-parser/$file" "$copy/$file"
    }
    git -C $copy init --quiet
    foreach ($name in $inputs.Keys) { Set-Content -LiteralPath "$copy/$name.csv" $inputs[$name] -NoNewline }

    foreach ($patch in $patches.Keys) {
        git -C $copy apply (Resolve-Path "$samples/csv-walkthrough/patches/$patch.patch").Path
        if ($LASTEXITCODE -ne 0) { throw "$patch.patch does not apply." }

        dotnet test "$copy/CsvParser.slnx" --nologo --blame-hang-timeout 1m
        if ($LASTEXITCODE -ne 0) { throw "The sample's tests fail after $patch.patch." }

        $program = "$copy/CsvParser.Console/bin/Debug/net10.0/CsvParser.Console.dll"
        foreach ($name in $inputs.Keys) {
            $isRight = "$(dotnet $program "$copy/$name.csv" 2>&1)" -ceq $right[$name]
            if ($isRight -ne ($name -in $patches[$patch])) {
                throw "After $patch.patch, $name.csv is read $($isRight ? 'right, and should not be yet' : 'wrongly')."
            }
        }
    }

    if ("$(dotnet $program "$copy/quoted.csv" --format json 2>&1)" -cne $json) { throw '--format json does not write the JSON.' }
    Write-Output 'The patches apply in order, the tests pass after each, and each repairs only what it is for.'
}
finally {
    if (Test-Path -LiteralPath $copy) { Remove-Item -LiteralPath $copy -Recurse -Force }
}
