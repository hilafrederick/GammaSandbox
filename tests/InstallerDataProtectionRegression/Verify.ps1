param(
    [string]$CompilerPath = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("GammaSandbox-InstallerRegression-" + [guid]::NewGuid().ToString('N'))
$app = Join-Path $fixture 'installed app'
$backup = Join-Path $fixture 'backups'
$stage = Join-Path $fixture 'staging'
$appId = [guid]::NewGuid().ToString().ToUpperInvariant()
$appName = "GammaSandbox Installer Regression $appId"

function Assert-True($condition, [string]$message) {
    if (-not $condition) { throw $message }
}

function Write-FixtureFile([string]$root, [string]$relativePath, [string]$content) {
    $path = Join-Path $root $relativePath
    New-Item -ItemType Directory -Path (Split-Path $path) -Force | Out-Null
    Set-Content -LiteralPath $path -Value $content -NoNewline
}

function Compile-Fixture([string]$script, [string]$name, [string]$version) {
    $scriptPath = Join-Path $fixture "$name.iss"
    Set-Content -LiteralPath $scriptPath -Value $script
    & $CompilerPath /Q "/DSourceDir=$stage" "/DMyAppVersion=$version" "/O$fixture" "/F$name" $scriptPath
    Assert-True ($LASTEXITCODE -eq 0) "Could not compile $name."
}

function Invoke-Fixture([string]$exe, [string]$name, [switch]$Install, [switch]$ExpectFailure) {
    $log = Join-Path $fixture "$name.log"
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"")
    if ($Install) { $arguments += "/DIR=`"$app`"" }
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($ExpectFailure) {
        Assert-True ($process.ExitCode -ne 0) "$name unexpectedly succeeded. See $log."
    } else {
        Assert-True ($process.ExitCode -eq 0) "$name failed with exit code $($process.ExitCode). See $log."
    }
}

function Assert-Content([string]$path, [string]$expected) {
    Assert-True (Test-Path -LiteralPath $path -PathType Leaf) "Missing preserved file: $path"
    Assert-True ((Get-Content -LiteralPath $path -Raw) -ceq $expected) "Unexpected contents: $path"
}

function Get-Backups {
    if (Test-Path -LiteralPath $backup -PathType Container) {
        Get-ChildItem -LiteralPath $backup -Directory
    }
}

New-Item -ItemType Directory -Path $stage -Force | Out-Null
try {
    # Use the real release data and installer logic with a unique, unprivileged
    # test identity, no shortcuts, no app launches, and a private backup folder.
    $stagedData = Join-Path $stage 'data'
    New-Item -ItemType Directory -Path $stagedData | Out-Null
    foreach ($relativePath in @('presets', 'examples', 'radionuclides.json')) {
        Copy-Item -LiteralPath (Join-Path $repo "GammaSandbox\data\$relativePath") -Destination $stagedData -Recurse
    }
    Write-FixtureFile $stage 'GammaSandbox.exe' 'fixture executable'
    Write-FixtureFile $stage 'engine\runtime.dll' 'fixture DLL'
    Write-FixtureFile $stage 'config\fixture.json' 'must not be installed'

    $script = Get-Content -LiteralPath (Join-Path $repo 'build\InnoSetup.iss') -Raw
    $script = $script.Replace('8B3F2A41-7C6B-4819-A350-FD7B2D270FE1', $appId)
    $script = $script.Replace('#define MyAppName "GammaSandbox"', "#define MyAppName `"$appName`"")
    $script = $script.Replace('PrivilegesRequired=admin', 'PrivilegesRequired=lowest')
    $script = $script.Replace('DefaultDirName={autopf}\{#MyAppName}', "DefaultDirName=$app")
    $script = $script.Replace('ChangesAssociations=yes', 'ChangesAssociations=no')
    $script = $script.Replace('..\GammaSandbox\Assets\', ((Join-Path $repo 'GammaSandbox\Assets') + '\'))
    $script = $script.Replace('InstallerLicenses.txt', (Join-Path $repo 'build\InstallerLicenses.txt'))
    $script = $script.Replace('..\LICENSE', (Join-Path $repo 'LICENSE'))
    $script = $script.Replace('..\THIRD-PARTY-NOTICES.txt', (Join-Path $repo 'THIRD-PARTY-NOTICES.txt'))
    $script = $script.Replace('{commonappdata}\GammaSandbox\catalog-backups', $backup.Replace("'", "''"))
    $script = [regex]::Replace($script, '(?ms)^\[Icons\].*?(?=^\[Code\])', '')

    # Model an earlier installation with the original broad uninstall entries.
    $legacy = $script.Substring(0, $script.IndexOf('[Code]')).Replace('UninstallLogMode=overwrite', 'UninstallLogMode=append')
    $legacy += @'
[UninstallDelete]
Type: filesandordirs; Name: "{app}\engine"
Type: filesandordirs; Name: "{app}\data"
Type: files; Name: "{app}\*.log"
Type: files; Name: "{app}\*.tmp"
Type: files; Name: "{app}\*.json"
'@
    Compile-Fixture $legacy 'legacy' '1.0'
    Compile-Fixture $script 'current' '2.0'

    Invoke-Fixture (Join-Path $fixture 'legacy.exe') 'legacy-install' -Install
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $app 'config\fixture.json'))) 'Install included staged portable config.'

    $userFiles = @('experiment.json', 'session.log', 'notes.tmp', 'data\presets\my-custom.json',
        'data\examples\my-model.gsx.json', 'engine\notes.txt', 'config\templates\saved.json')
    foreach ($file in $userFiles) { Write-FixtureFile $app $file "User data: $file" }
    $detector = 'data\presets\detectors.json'
    $source = 'data\presets\source_presets.json'
    Write-FixtureFile $app $detector 'legacy customized detectors'
    Invoke-Fixture (Join-Path $fixture 'current.exe') 'legacy-upgrade' -Install
    $legacyBackups = @(Get-Backups)
    Assert-True ($legacyBackups.Count -eq 1) 'Legacy upgrade did not create exactly one backup.'
    Assert-Content (Join-Path $legacyBackups[0].FullName $detector) 'legacy customized detectors'
    Assert-True (Test-Path -LiteralPath (Join-Path $legacyBackups[0].FullName $source)) 'Legacy data was not conservatively backed up.'
    Assert-True ((Get-FileHash (Join-Path $app $detector)).Hash -eq (Get-FileHash (Join-Path $stage $detector)).Hash) 'Upgrade did not install the shipped catalog.'

    # A repair with untouched catalogs needs no backup. Upgrade with new shipped
    # data backs up only user edits, using the previous release hashes.
    Invoke-Fixture (Join-Path $fixture 'current.exe') 'unchanged-repair' -Install
    Assert-True (@(Get-Backups).Count -eq 1) 'Unmodified data was unnecessarily backed up.'
    Write-FixtureFile $app $source 'customized source presets'
    Add-Content -LiteralPath (Join-Path $stage $detector) -Value ' '
    Compile-Fixture $script 'next' '3.0'
    Invoke-Fixture (Join-Path $fixture 'next.exe') 'customized-upgrade' -Install
    $nextBackup = @(Get-Backups | Where-Object FullName -ne $legacyBackups[0].FullName)
    Assert-True ($nextBackup.Count -eq 1) 'Expected a new backup for the customized catalog.'
    Assert-Content (Join-Path $nextBackup[0].FullName $source) 'customized source presets'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $nextBackup[0].FullName $detector))) 'A catalog changed only by the new release was backed up.'
    Assert-True ((Get-FileHash (Join-Path $app $detector)).Hash -eq (Get-FileHash (Join-Path $stage $detector)).Hash) 'New release catalog was not installed.'

    # A failed backup must leave the customized file intact.
    $example = 'data\examples\detector-nai.gsx.json'
    Write-FixtureFile $app $example 'edited example model'
    $savedBackups = Join-Path $fixture 'saved-backups'
    Move-Item -LiteralPath $backup -Destination $savedBackups
    Set-Content -LiteralPath $backup -Value 'block folder creation'
    Invoke-Fixture (Join-Path $fixture 'next.exe') 'failed-backup-upgrade' -Install -ExpectFailure
    Assert-Content (Join-Path $app $example) 'edited example model'
    $uninstaller = (Get-ChildItem -LiteralPath $app -Filter 'unins*.exe' | Select-Object -First 1).FullName
    Invoke-Fixture $uninstaller 'failed-backup-uninstall' -ExpectFailure
    Assert-Content (Join-Path $app $example) 'edited example model'
    Remove-Item -LiteralPath $backup
    Move-Item -LiteralPath $savedBackups -Destination $backup

    Invoke-Fixture $uninstaller 'uninstall'
    $uninstallBackup = @(Get-Backups | Where-Object Name -like '*-uninstall*')
    Assert-True ($uninstallBackup.Count -eq 1) 'Uninstall backup missing.'
    Assert-Content (Join-Path $uninstallBackup[0].FullName $example) 'edited example model'
    Assert-Content (Join-Path $nextBackup[0].FullName $source) 'customized source presets'
    foreach ($file in $userFiles) { Assert-Content (Join-Path $app $file) "User data: $file" }
    foreach ($file in @('GammaSandbox.exe', 'engine\runtime.dll', $detector, $source, $example)) {
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $app $file))) "Installer-managed file remained: $file"
    }

    # Reinstall after the uninstall, keeping the user's existing directory.
    # Fresh shipped data needs no backup on either install or uninstall.
    $backupCount = @(Get-Backups).Count
    Invoke-Fixture (Join-Path $fixture 'next.exe') 'fresh-install' -Install
    $uninstaller = (Get-ChildItem -LiteralPath $app -Filter 'unins*.exe' | Select-Object -First 1).FullName
    Invoke-Fixture $uninstaller 'fresh-uninstall'
    Assert-True (@(Get-Backups).Count -eq $backupCount) 'Fresh installation created unnecessary backups.'
    foreach ($file in $userFiles) { Assert-Content (Join-Path $app $file) "User data: $file" }

    # Only remove the unique fixture tree created by this script.
    $resolvedFixture = (Resolve-Path -LiteralPath $fixture).Path
    Assert-True ($resolvedFixture -eq $fixture) 'Unexpected fixture path.'
    Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
    Write-Host 'Installer data protection regression passed.'
} catch {
    Write-Host "Fixture and logs retained for diagnosis: $fixture"
    throw
}
