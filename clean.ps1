<#
.SYNOPSIS
    Deletes the build output of the server plugin.

.DESCRIPTION
    Removes ServerPlugin/bin and ServerPlugin/obj. The Windows counterpart of clean.sh.

.EXAMPLE
    ./clean.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
foreach ($folder in @('ServerPlugin/bin', 'ServerPlugin/obj')) {
    $path = Join-Path $PSScriptRoot $folder
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
