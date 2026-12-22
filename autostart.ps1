# Adds (or with -Remove removes) a shortcut to PoE2 Price Overlay in the Windows Startup folder,
# so the overlay starts together with Windows.
param([switch]$Remove)

$exe = Join-Path $PSScriptRoot "bin\PoE2PriceOverlay.exe"
$startup = [Environment]::GetFolderPath("Startup")
$lnk = Join-Path $startup "PoE2 Price Overlay.lnk"

if ($Remove) {
    if (Test-Path $lnk) { Remove-Item $lnk; "Usunięto z autostartu: $lnk" } else { "Nie było w autostarcie." }
    return
}

if (-not (Test-Path $exe)) { "Brak pliku $exe - najpierw zbuduj program (build.ps1)."; exit 1 }

$shell = New-Object -ComObject WScript.Shell
$s = $shell.CreateShortcut($lnk)
$s.TargetPath = $exe
$s.WorkingDirectory = Split-Path $exe
$s.Description = "PoE2 Price Overlay - wycena przedmiotów (Ctrl+D)"
$s.Save()
"Dodano do autostartu: $lnk"
