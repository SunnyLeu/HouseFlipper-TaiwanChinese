# Exercise maintained checks that do not require licensed game assemblies.
# Use a fresh external output root and an explicitly supplied pinned analyzer.
[CmdletBinding()]
param([string]$ArtifactRoot,[string]$AnalyzerManifest)

. (Join-Path $PSScriptRoot 'Common.ps1')
# An interactive developer can call this entry in their current PowerShell session.
# Restore absent, empty and populated process variables on every exit.
$previousEnvironment = [Environment]::GetEnvironmentVariables('Process')
$localSettings = @{}

try {
    if (!$ArtifactRoot -or !$AnalyzerManifest) { throw 'Supply -ArtifactRoot and -AnalyzerManifest.' }
    $output = [IO.Path]::GetFullPath($ArtifactRoot)
    Assert-ArtifactPath $output
    $source = [IO.Path]::GetFullPath($script:ProjectRoot).TrimEnd('\','/')
    if ($output -eq $source -or $output.StartsWith($source + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
        throw "CI output must be outside the source tree. Path=$output"
    }
    $null = New-Item -Path $output -ItemType Directory -ErrorAction Stop
    $pins = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'engineering-tools.json') -Raw | ConvertFrom-Json
    if ($PSVersionTable.PSVersion.ToString() -ne $pins.powerShell.version) {
        throw "Expected PowerShell $($pins.powerShell.version), observed $($PSVersionTable.PSVersion)."
    }
    $analyzer = Import-Module -Name $AnalyzerManifest -PassThru -ErrorAction Stop
    if ($analyzer.Version.ToString() -ne $pins.scriptAnalyzer.version) {
        throw "Expected PSScriptAnalyzer $($pins.scriptAnalyzer.version), observed $($analyzer.Version)."
    }

    # Preserve analyzer records at their original source locations. A diagnostic
    # does not prevent collecting the independent synthetic behavior result.
    $issues = @(foreach ($relative in Get-HfSourceFile $source) {
        if ([IO.Path]::GetExtension($relative) -ne '.ps1') { continue }
        Invoke-ScriptAnalyzer -Path (Join-Path $source $relative) -Severity Warning,Error |
            Select-Object ScriptPath,Line,Column,RuleName,Message,Severity
    })
    Write-NewJson (Join-Path $output 'analysis.json') @{count=$issues.Count;issues=$issues}
    if ($issues.Count) { $issues | Format-Table -Wrap | Out-Host }
    $pwsh = Join-Path $PSHOME 'pwsh.exe'
    $scan = Invoke-HfNative $pwsh @('-NoProfile','-NonInteractive','-File',(Join-Path $PSScriptRoot 'Verify-Repository.ps1'),'-OutputPath',(Join-Path $output 'source.json')) $output

    # An empty NuGet source is sufficient for the framework-only test project.
    # Its generated font fixtures contain no vendor fonts or game binaries.
    $feed = (New-Item -ItemType Directory -Path (Join-Path $output 'feed')).FullName
    $localSettings = @{
        DOTNET_CLI_HOME = Join-Path $output 'cli-home'
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
        DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
        NUGET_PACKAGES = Join-Path $output 'packages'
        NUGET_SCRATCH = Join-Path $output 'nuget-scratch'
        NUGET_HTTP_CACHE_PATH = Join-Path $output 'http-cache'
        NUGET_PLUGINS_CACHE_PATH = Join-Path $output 'plugins-cache'
        HF1TW_LOCAL_FEED = $feed
    }
    foreach ($name in $localSettings.Keys) { [Environment]::SetEnvironmentVariable($name,$localSettings[$name],'Process') }
    $project = Join-Path $source 'tests/HF1TW.Font.SyntheticTests/HF1TW.Font.SyntheticTests.csproj'
    $build = Invoke-HfNative 'dotnet' @('build',$project,'-c','Release','--disable-build-servers',"-p:HfStandaloneTestRoot=$output","-p:RestoreSources=$feed") $output
    if ($build.exitCode) { throw "Isolated test build failed. Exit code=$($build.exitCode)." }
    $runner = Join-Path $output 'tests/HF1TW.Font.SyntheticTests/bin/Release/net11.0/HF1TW.Font.SyntheticTests.dll'
    $test = Invoke-HfNative 'dotnet' @($runner,(Join-Path $output 'font-fixtures'),(Join-Path $output 'font-results')) $output
    if ($scan.exitCode -or $test.exitCode -or $issues.Count) {
        throw "CI checks require review. Source exit=$($scan.exitCode), synthetic exit=$($test.exitCode), analyzer findings=$($issues.Count)."
    }
} catch {
    Write-HfFailure $_ 'ContinuousIntegration'
    exit 1
} finally {
    foreach ($name in $localSettings.Keys) {
        if ($previousEnvironment.ContainsKey($name)) { [Environment]::SetEnvironmentVariable($name,$previousEnvironment[$name],'Process') }
        else { [Environment]::SetEnvironmentVariable($name,[NullString]::Value,'Process') }
    }
}
