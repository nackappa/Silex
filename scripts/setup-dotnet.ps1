# Installs the .NET 10 SDK for the current user only (no administrator rights),
# using Microsoft's official installer script from https://dot.net.
$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$script = Join-Path $env:TEMP 'dotnet-install.ps1'

Write-Host "Baixando o instalador oficial do .NET (dot.net)..."
Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script
Write-Host "Instalando o SDK do .NET 10 em $installDir ..."
& $script -Channel 10.0 -InstallDir $installDir -NoPath
& (Join-Path $installDir 'dotnet.exe') --list-sdks
Write-Host "Pronto. Os scripts do Notchify encontram este SDK automaticamente."
