# Builds and starts Silex from source.
param([ValidateSet('Debug', 'Release')] [string]$Configuration = 'Release')
. "$PSScriptRoot\common.ps1"
$dotnet = Get-Dotnet
$project = Join-Path $Root 'src\Silex.App\Silex.App.csproj'
& $dotnet build $project -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = Join-Path $Root "src\Silex.App\bin\$Configuration\net10.0-windows10.0.19041.0\Silex.exe"
# A user-local SDK isn't registered globally; tell the app host where the runtime lives.
$env:DOTNET_ROOT = Split-Path -Parent $dotnet
Start-Process -FilePath $exe
Write-Host "Silex iniciado. Procure a cápsula no topo da tela e o ícone na bandeja."
