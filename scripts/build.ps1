# Builds the whole solution (Debug by default).
param([ValidateSet('Debug', 'Release')] [string]$Configuration = 'Debug')
. "$PSScriptRoot\common.ps1"
$dotnet = Get-Dotnet
& $dotnet build (Join-Path $Root 'Notchify.sln') -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
