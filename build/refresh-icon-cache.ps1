[CmdletBinding()]
param(
    [switch]$NoExplorerRestart
)

$ErrorActionPreference = 'Continue'
$legacyCache = Join-Path $env:LOCALAPPDATA 'IconCache.db'
$explorerCacheDir = Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Explorer'

$explorerWasRunning = [bool](Get-Process -Name 'explorer' -ErrorAction SilentlyContinue)
$shouldRestartExplorer = $explorerWasRunning -and (-not $NoExplorerRestart)

if ($shouldRestartExplorer) {
    Write-Host ' - Stopping explorer.exe to release icon cache locks...'
    Stop-Process -Name 'explorer' -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}

$removed = @()
$failed = @()

try {
    if (Test-Path -LiteralPath $legacyCache) {
        try {
            Remove-Item -LiteralPath $legacyCache -Force -ErrorAction Stop
            $removed += 'IconCache.db'
        } catch {
            $failed += "IconCache.db ($($_.Exception.Message))"
        }
    }

    if (Test-Path -LiteralPath $explorerCacheDir) {
        Get-ChildItem -LiteralPath $explorerCacheDir -Filter 'iconcache_*.db' -Force -ErrorAction SilentlyContinue | ForEach-Object {
            try {
                Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop
                $removed += $_.Name
            } catch {
                $failed += "$($_.Name) ($($_.Exception.Message))"
            }
        }
    }
} finally {
    if ($shouldRestartExplorer) {
        Write-Host ' - Restarting explorer.exe...'
        Start-Process -FilePath 'explorer.exe'
        Start-Sleep -Seconds 2
    }
}

$ie4uinit = Join-Path $env:WINDIR 'System32\ie4uinit.exe'
if (Test-Path -LiteralPath $ie4uinit) {
    Start-Process -FilePath $ie4uinit -ArgumentList '-show' -Wait -WindowStyle Hidden -ErrorAction SilentlyContinue
}

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class GammaSandboxShellNotify {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
"@
# SHCNE_ASSOCCHANGED (0x08000000) / SHCNF_IDLIST (0x0000)
[GammaSandboxShellNotify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host " - Icon cache files removed: $($removed.Count)"
if ($failed.Count -gt 0) {
    Write-Warning "Could not remove $($failed.Count) icon cache file(s): $($failed -join '; ')"
}
if ($shouldRestartExplorer) {
    $expNow = Get-Process -Name 'explorer' -ErrorAction SilentlyContinue
    Write-Host " - explorer.exe running: $([bool]$expNow)"
}
exit 0
