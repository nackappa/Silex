# Builds the Windows installer (artifacts\installer\Notchify-Setup-<version>.exe) with Inno Setup 6.
# Inno Setup is free: https://jrsoftware.org/isinfo.php  (or: winget install JRSoftware.InnoSetup)
. "$PSScriptRoot\common.ps1"

& "$PSScriptRoot\publish.ps1"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$iscc = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) {
    Write-Warning "Inno Setup 6 não encontrado. Instale com 'winget install JRSoftware.InnoSetup' e rode este script novamente."
    Write-Host "A versão portátil já está pronta em artifacts\publish (basta executar Notchify.exe)."
    exit 1
}

& $iscc (Join-Path $Root 'installer\Notchify.iss')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Instalador gerado em artifacts\installer"
