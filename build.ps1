# Builds PoE2PriceOverlay.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1          (overlay)
#         powershell -ExecutionPolicy Bypass -File build.ps1 -Test    (also builds the console test)
param([switch]$Test)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$out = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $out | Out-Null

$refs = @('/r:System.Web.Extensions.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll')
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

& $csc /nologo /optimize+ /target:winexe /main:Poe2Overlay.Program "/out:$out\PoE2PriceOverlay.exe" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Host "Zbudowano: $out\PoE2PriceOverlay.exe"

if ($Test) {
    $tests = Get-ChildItem (Join-Path $root 'tests') -Filter *.cs | ForEach-Object { $_.FullName }
    & $csc /nologo /target:exe /main:Poe2Overlay.Tests "/out:$out\PoE2PriceOverlay.Tests.exe" $refs $src $tests
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    Write-Host "Zbudowano: $out\PoE2PriceOverlay.Tests.exe"
}
