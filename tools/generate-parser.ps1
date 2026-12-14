#!/usr/bin/env pwsh
# Regenerates the ANTLR C# parser from grammar/Mangle.g4.
# Requires Java; downloads tools/antlr-4.13.1-complete.jar if needed.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$jar = Join-Path $PSScriptRoot 'antlr-4.13.1-complete.jar'
if (-not (Test-Path $jar)) {
    Write-Host "Downloading ANTLR 4.13.1..."
    Invoke-WebRequest -Uri 'https://www.antlr.org/download/antlr-4.13.1-complete.jar' -OutFile $jar
}
Push-Location $root
try {
    java -jar $jar -Dlanguage=CSharp -visitor -o src/Mangle/Parse/Gen grammar/Mangle.g4
    Get-ChildItem src/Mangle/Parse/Gen/*.cs | ForEach-Object {
        $text = [System.IO.File]::ReadAllText($_.FullName)
        if ($text -notmatch '(?m)^namespace Mangle\.Parse\.Gen;') {
            [System.IO.File]::WriteAllText($_.FullName, "namespace Mangle.Parse.Gen;`n`n$text")
        }
    }
}
finally {
    Pop-Location
}
