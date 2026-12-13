param([Parameter(Mandatory = $true)][string]$AssemblyPath)

$ErrorActionPreference = 'Stop'
$assembly = Get-Item -LiteralPath $AssemblyPath
$bytes = [IO.File]::ReadAllBytes($assembly.FullName)
$metadata = [Text.Encoding]::ASCII.GetString($bytes)
foreach ($marker in 'CompiledAvaloniaXaml', '!XamlLoader', '!AvaloniaResources', '!XamlIlPopulate') {
    if (-not $metadata.Contains($marker)) {
        throw "Missing compiled Avalonia XAML marker '$marker' in $($assembly.FullName)"
    }
}
