# Compare maintained release pins with upstream metadata. This read-only job lists
# candidates in the workflow log and fails visibly when a maintenance review is due.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path -Parent $PSScriptRoot
$pins = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'engineering-tools.json') -Raw | ConvertFrom-Json
$sdk = (Get-Content -LiteralPath (Join-Path $projectRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
$rights = Get-Content -LiteralPath (Join-Path $projectRoot 'data/player/third-party.json') -Raw | ConvertFrom-Json

# A version alone cannot identify an integrity change to the selected loader ZIP.
# Reuse the same pin that is checked when assembling the player bundle.
$release = Invoke-RestMethod -Uri 'https://api.github.com/repos/BepInEx/BepInEx/releases/latest'
$loader = @($release.assets | Where-Object name -match '^BepInEx_win_x64_.+\.zip$')
if ($loader.Count -ne 1) {
    throw "Review the loader asset layout for $($release.html_url). Matching Windows x64 archives: $($loader.Count)"
}
$updates = [Collections.Generic.List[string]]::new()
if ($loader[0].digest -ne ('sha256:' + $rights.loaderArchiveSha256)) {
    $updates.Add("BepInEx Windows x64 $($release.tag_name) $($release.html_url) expected=$($rights.loaderArchiveSha256) upstream=$($loader[0].digest)")
}

# Microsoft publishes the latest stable SDK in each channel. A newer stable channel
# is a review candidate even if the pinned channel still receives servicing.
$index = Invoke-RestMethod -Uri 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json'
$latestSdk = @($index.'releases-index' | ForEach-Object { $_.'latest-sdk' } |
    Where-Object { $_ -match '^\d+\.\d+\.\d+$' } | Sort-Object { [version]$_ } -Descending)[0]
if (!$latestSdk) { throw 'No stable SDK entry in the Microsoft release index.' }
if ([version]$latestSdk -gt [version]$sdk) { $updates.Add(".NET SDK $sdk -> $latestSdk") }
foreach ($tool in @(
    @{repository='PowerShell/PowerShell'; version=$pins.powerShell.version}
    @{repository='PowerShell/PSScriptAnalyzer'; version=$pins.scriptAnalyzer.version}
)) {
    $upstream = Invoke-RestMethod -Uri ('https://api.github.com/repos/' + $tool.repository + '/releases/latest')
    $stable = $upstream.tag_name.TrimStart('v')
    if ([version]$stable -gt [version]$tool.version) { $updates.Add("$($tool.repository) $($tool.version) -> $stable $($upstream.html_url)") }
}
if ($updates.Count -gt 0) {
    $updates | Write-Output
    throw "Dependency review required for $($updates.Count) update(s)."
}
Write-Output "No newer direct tool release found. SDK=$sdk PowerShell=$($pins.powerShell.version) PSScriptAnalyzer=$($pins.scriptAnalyzer.version) loader=$($release.tag_name)"
