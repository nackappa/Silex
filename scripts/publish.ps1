# Produces a self-contained build in artifacts\publish (runs on any Windows 10/11 x64, no .NET needed).
. "$PSScriptRoot\common.ps1"
$dotnet = Get-Dotnet
$out = Join-Path $Root 'artifacts\publish'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
& $dotnet publish (Join-Path $Root 'src\Notchify.App\Notchify.App.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false `
    -o $out --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Publicado em $out"
