<#
.SYNOPSIS
Puts the new Scanner Whacker ++ icon in place, the one approved exception to "tools are untouched" (H-02 R24).

.DESCRIPTION
Run by the operator from the Haki Suite 1.0 working folder, never by Haki. Changes one file in Scanner
Whacker ++, shell\ScannerWhacker.ico, which its project uses for the exe, the window and the taskbar. Steps:
1. checks the new icon's SHA-256 and stops if it differs
2. stops if Scanner Whacker ++ is running
3. copies the old icon to the Scanner Whacker ++ Archive folder, with the date and time in its name
4. puts the new icon in place and checks its hash there
5. publishes Scanner Whacker ++ to shell\publish, as its own build does
6. points the Desktop shortcut's icon at the new exe
7. writes the registration file for Haki with haki-fingerprint.ps1 -Register
Then import Registrations\Scanner Whacker ++.haki-tool.json in Haki Suite, Settings, Haki Powered.
Runs on Windows PowerShell 5.1 or later.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\sw-icon-swap.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$here      = Split-Path -Parent $MyInvocation.MyCommand.Path
$newIcon   = Join-Path $here 'IconSwap\ScannerWhacker.ico'
$want      = '820727EE122E780D5F0864EEDFA3A1A98112615EA6F2C0AAD24B583A730A1CFB'
$swRoot    = 'C:\Users\JohnP\Desktop\Scanner Whacker ++'
$swShell   = Join-Path $swRoot 'shell'
$swIcon    = Join-Path $swShell 'ScannerWhacker.ico'
$swArchive = 'C:\Users\JohnP\Desktop\Scanner Whacker ++ Archive'
$shortcut  = 'C:\Users\JohnP\Desktop\Scanner Whacker ++.lnk'
$swExe     = Join-Path $swShell 'publish\ScannerWhacker.exe'

Write-Host '1. New icon hash'
if (-not (Test-Path -LiteralPath $newIcon)) { throw "The new icon is not at $newIcon." }
$got = (Get-FileHash -LiteralPath $newIcon -Algorithm SHA256).Hash
if ($got -ne $want) { throw "The new icon's hash is $got, not the approved one. Nothing was changed." }

Write-Host '2. Scanner Whacker ++ closed'
if (Get-Process -Name 'ScannerWhacker' -ErrorAction SilentlyContinue) {
    throw 'Scanner Whacker ++ is running. Close it, then run this again. Nothing was changed.'
}
if (-not (Test-Path -LiteralPath $swIcon)) { throw "Scanner Whacker's icon is not at $swIcon. Nothing was changed." }

Write-Host '3. Old icon archived'
if (-not (Test-Path -LiteralPath $swArchive)) { New-Item -ItemType Directory -Path $swArchive | Out-Null }
$kept = Join-Path $swArchive ('ScannerWhacker-' + (Get-Date).ToString('yyyyMMdd-HHmmss') + '.ico')
Copy-Item -LiteralPath $swIcon -Destination $kept
Write-Host "   kept as $kept"

Write-Host '4. New icon in place'
Copy-Item -LiteralPath $newIcon -Destination $swIcon -Force
if ((Get-FileHash -LiteralPath $swIcon -Algorithm SHA256).Hash -ne $want) { throw 'The icon in Scanner Whacker ++ does not match after the copy.' }

Write-Host '5. Publish'
Push-Location $swShell
try {
    dotnet publish -c Release -o publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE). The old icon is in $kept." }
}
finally {
    Pop-Location
}

Write-Host '6. Desktop shortcut'
if (Test-Path -LiteralPath $shortcut) {
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.TargetPath = $swExe
    $link.WorkingDirectory = Split-Path -Parent $swExe
    $link.IconLocation = "$swExe,0"
    $link.Save()
    Write-Host "   $shortcut now carries the new icon"
    try { Start-Process -FilePath 'ie4uinit.exe' -ArgumentList '-show' -WindowStyle Hidden -Wait } catch { Write-Host '   Windows icon cache not refreshed; a sign out and in refreshes it' }
}
else {
    Write-Host "   no shortcut at $shortcut, skipped"
}

Write-Host '7. Registration for Haki'
& (Join-Path $here 'haki-fingerprint.ps1') -Register -Name 'Scanner Whacker ++' -Root $swRoot -Program 'shell\publish\ScannerWhacker.exe' -Folders 'shell/publish,shell/wwwroot,backend' -Icon 'shell\ScannerWhacker.ico' -Version '0.16'
Write-Host 'Done. Next: Haki Suite, Settings, Haki Powered, Add or update a tool, pick Registrations\Scanner Whacker ++.haki-tool.json, then Import.'
