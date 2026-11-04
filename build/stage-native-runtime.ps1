param(
    [Parameter(Mandatory = $true)][string]$WorkerPath,
    [Parameter(Mandatory = $true)][string]$RuntimeDirectory,
    [Parameter(Mandatory = $true)][string]$Destination
)

$ErrorActionPreference = 'Stop'
$dumpbin = (Get-Command dumpbin.exe -CommandType Application -ErrorAction Stop).Source
$worker = (Get-Item -LiteralPath $WorkerPath).FullName
$runtime = (Get-Item -LiteralPath $RuntimeDirectory).FullName
$null = New-Item -ItemType Directory -Path $Destination -Force
$pending = [System.Collections.Generic.Queue[string]]::new()
$visited = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$pending.Enqueue($worker)

# Inspect direct and delay-load imports recursively. Prefer supplied runtimes;
# Windows system DLLs and API-set contracts remain provided by Windows.
while ($pending.Count -gt 0) {
    $binary = $pending.Dequeue()
    if (-not $visited.Add($binary)) { continue }
    $imports = & $dumpbin /nologo /dependents $binary 2>&1
    if ($LASTEXITCODE -ne 0) { throw "dumpbin failed for ${binary}: $imports" }
    foreach ($line in $imports) {
        if ($line -notmatch '^\s+([^\s]+\.dll)\s*$') { continue }
        $name = $Matches[1]
        $dependency = Join-Path $runtime $name
        if (-not (Test-Path -LiteralPath $dependency -PathType Leaf)) {
            $dependency = Join-Path (Split-Path -Parent $worker) $name
        }
        if (Test-Path -LiteralPath $dependency -PathType Leaf) {
            if (-not $visited.Contains($dependency)) {
                Copy-Item -LiteralPath $dependency -Destination $Destination -Force
                $pending.Enqueue($dependency)
            }
        } elseif ($name -match '^(api-ms-win-|ext-ms-win-)' -or
            (Test-Path -LiteralPath (Join-Path $env:SystemRoot "System32\$name") -PathType Leaf)) {
            continue
        } else {
            throw "Unresolved runtime dependency '$name' imported by '$binary'."
        }
    }
}
Write-Host "Staged $($visited.Count - 1) runtime DLLs required by $([IO.Path]::GetFileName($worker))."
