<#
.SYNOPSIS
Prints the Haki fingerprint of every tool in haki-tools.json, by the rule in H-01 section 6. Owned by the
tool fingerprint (P6), which applies the same rule before each launch.

.DESCRIPTION
Hashes every file in each tool's folders, skipping the folders bin, obj, __pycache__ and .pytest_cache and
any file ending in .log, and not following links. Writes one line per file as "sha256  relative/path", lower
case hex, forward slashes, sorted by path (ordinal). The SHA-256 of that UTF-8 text, lower case hex, is the
fingerprint. The value you put in haki-tools.json comes from your own run of this script, never from Haki.
The manifest root is used; a root set in Haki's Settings is not read here, so give -Root for that case.
Runs on Windows PowerShell 5.1 or later.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\haki-fingerprint.ps1

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\haki-fingerprint.ps1 -Root "D:\Tools\Example" -Folders "shell/publish,shell/wwwroot"

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\haki-fingerprint.ps1 -Register -Name "Quill ++" -Root "C:\Users\JohnP\Desktop\Quill ++" -Program "shell\publish\QuillPlusPlus.exe" -Icon "shell\Quill.ico" -Version "2.0.0"

Drop 3, -Register: writes Registrations\<Name>.haki-tool.json beside this script, for Settings, Haki Powered,
Add or update a tool (H-01 11.2). -Folders defaults to "shell/publish,shell/wwwroot". Nothing is written inside
the tool's own folder.
#>
[CmdletBinding()]
param(
    [string]$Manifest,
    [string]$Root,
    [string]$Folders,
    [switch]$Register,
    [string]$Name,
    [string]$Program,
    [string]$Icon,
    [string]$Version = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$SkippedFolders = @('bin', 'obj', '__pycache__', '.pytest_cache')

# Windows PowerShell 5.1 leaves $PSScriptRoot empty inside a param default, so the manifest beside the
# script is found here, in the body, where the script's own path is always known.
if (-not $Manifest) {
    $Manifest = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'haki-tools.json'
}

# Every file under the folder, hidden and system files included; links are neither followed nor hashed.
function Add-ToolFiles([System.IO.DirectoryInfo]$Folder, [System.Collections.Generic.List[System.IO.FileInfo]]$Into) {
    foreach ($file in $Folder.GetFiles()) {
        if (($file.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) {
            $Into.Add($file)
        }
    }
    foreach ($inner in $Folder.GetDirectories()) {
        if (($inner.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) {
            Add-ToolFiles $inner $Into
        }
    }
}

function Get-Fingerprint([string]$RootFolder, [string[]]$ToolFolders) {
    $rootFull = [System.IO.Path]::GetFullPath($RootFolder).TrimEnd('\')
    $lines = New-Object 'System.Collections.Generic.SortedDictionary[string,string]' ([System.StringComparer]::Ordinal)

    foreach ($toolFolder in $ToolFolders) {
        $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($rootFull, $toolFolder))
        if (-not [System.IO.Directory]::Exists($full)) {
            throw "The folder $toolFolder is not in $rootFull."
        }

        $files = New-Object 'System.Collections.Generic.List[System.IO.FileInfo]'
        Add-ToolFiles (New-Object System.IO.DirectoryInfo $full) $files
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($rootFull.Length + 1).Replace('\', '/')
            $parts = $relative.Split('/')
            if ($parts[$parts.Length - 1].EndsWith('.log', [System.StringComparison]::OrdinalIgnoreCase)) {
                continue
            }

            $skip = $false
            for ($i = 0; $i -lt $parts.Length - 1; $i++) {
                if ($SkippedFolders -contains $parts[$i]) {
                    $skip = $true
                    break
                }
            }

            if ($skip -or $lines.ContainsKey($relative)) {
                continue
            }

            $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            $lines.Add($relative, "$hash  $relative`n")
        }
    }

    $text = [string]::Concat([string[]]@($lines.Values))
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($text))
    }
    finally {
        $sha.Dispose()
    }

    [pscustomobject]@{
        Files       = $lines.Count
        Fingerprint = -join ($bytes | ForEach-Object { $_.ToString('x2') })
    }
}

if ($Register) {
    if (-not $Name -or -not $Root -or -not $Program) {
        throw 'With -Register, give -Name, -Root and -Program, for example -Name "Quill ++" -Root "C:\Users\JohnP\Desktop\Quill ++" -Program "shell\publish\QuillPlusPlus.exe".'
    }

    if ($Name.Trim() -ne $Name -or $Name.Length -gt 40 -or $Name.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0) {
        throw "The name must be 1 to 40 characters with no path characters and no space at either end."
    }

    if (-not $Folders) {
        $Folders = 'shell/publish,shell/wwwroot'
    }

    $rootFull = [System.IO.Path]::GetFullPath($Root).TrimEnd('\')
    $toolFolders = @($Folders.Split(',') | ForEach-Object { $_.Trim().Replace('\', '/') } | Where-Object { $_ })
    if (-not [System.IO.File]::Exists([System.IO.Path]::Combine($rootFull, $Program))) {
        throw "The program $Program is not in $rootFull."
    }

    $iconPath = $null
    if ($Icon) {
        if (-not [System.IO.File]::Exists([System.IO.Path]::Combine($rootFull, $Icon))) {
            throw "The icon $Icon is not in $rootFull."
        }

        $iconPath = $Icon
    }

    $result = Get-Fingerprint $rootFull $toolFolders
    $registration = [ordered]@{
        format        = 'haki-tool'
        formatVersion = 1
        name          = $Name
        version       = $Version
        rootFolder    = $rootFull
        programPath   = $Program
        toolFolders   = $toolFolders
        iconPath      = $iconPath
        fingerprint   = $result.Fingerprint
        fileCount     = $result.Files
        madeAt        = (Get-Date).ToString('o')
    }

    $outFolder = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'Registrations'
    if (-not (Test-Path -LiteralPath $outFolder)) {
        New-Item -ItemType Directory -Path $outFolder | Out-Null
    }

    $outFile = Join-Path $outFolder ($Name + '.haki-tool.json')
    $json = ConvertTo-Json -InputObject $registration -Depth 3
    [System.IO.File]::WriteAllText($outFile, $json, (New-Object System.Text.UTF8Encoding $false))
    "Tool: $Name"
    "Root: $rootFull"
    "Files: $($result.Files)"
    "Fingerprint: $($result.Fingerprint)"
    "Written: $outFile"
    'Next: Haki Suite, Settings, Haki Powered, Add or update a tool, pick this file, then Import.'
    return
}

if ($Root) {
    if (-not $Folders) {
        throw 'With -Root, give -Folders too, for example -Folders "shell/publish,shell/wwwroot".'
    }

    $result = Get-Fingerprint $Root @($Folders.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    "Root: $Root"
    "Files: $($result.Files)"
    "Fingerprint: $($result.Fingerprint)"
    return
}

$list = Get-Content -LiteralPath $Manifest -Raw | ConvertFrom-Json
foreach ($tool in @($list.tools)) {
    ''
    "Tool: $($tool.name)"
    "Root: $($tool.rootFolder)"
    try {
        $result = Get-Fingerprint $tool.rootFolder @($tool.toolFolders)
        "Files: $($result.Files)"
        "Fingerprint: $($result.Fingerprint)"
    }
    catch {
        "Not computed: $($_.Exception.Message)"
    }
}
