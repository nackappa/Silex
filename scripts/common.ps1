# Shared helpers for the Notchify scripts.
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot

function Get-Dotnet {
    $candidates = @(
        (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'),
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    ) | Where-Object { $_ -and (Test-Path $_) }

    foreach ($c in $candidates) {
        $sdks = & $c --list-sdks 2>$null
        if ($sdks -match '^10\.') { return $c }
    }
    throw "O SDK do .NET 10 não foi encontrado. Rode primeiro: powershell -ExecutionPolicy Bypass -File scripts\setup-dotnet.ps1"
}
