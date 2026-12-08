# Runs the automated test suite.
. "$PSScriptRoot\common.ps1"
$dotnet = Get-Dotnet
& $dotnet test (Join-Path $Root 'tests\Notchify.Tests\Notchify.Tests.csproj') --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
