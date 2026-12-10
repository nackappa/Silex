# Runs the automated test suite.
. "$PSScriptRoot\common.ps1"
$dotnet = Get-Dotnet
& $dotnet test (Join-Path $Root 'tests\Silex.Tests\Silex.Tests.csproj') --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
