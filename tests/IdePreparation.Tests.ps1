# Exercise the normal IDE restore in a disposable checkout. Use actual project
# references and SDK restore. Inject an unavailable package only in that checkout.
param([string]$GameRoot,[string]$DependencyRoot,[string]$OutputRoot)
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $source 'scripts/Common.ps1')
if (-not $GameRoot -or -not $DependencyRoot -or -not $OutputRoot) { throw 'Specify -GameRoot, -DependencyRoot and -OutputRoot.' }
$output = [IO.Path]::GetFullPath($OutputRoot)
Assert-ArtifactPath $output
foreach ($inputRoot in @($source,$GameRoot,$DependencyRoot)) {
    $protected = [IO.Path]::GetFullPath($inputRoot).TrimEnd('\')
    if ($output -ieq $protected -or $output.StartsWith($protected+'\',[StringComparison]::OrdinalIgnoreCase)) {
        throw ('IDE test output overlaps input: '+$output)
    }
}
if (Test-Path -LiteralPath $output) { throw ('New IDE test output required: '+$output) }
$fixture = Join-Path $output 'checkout'
$ide = Join-Path $output 'ide'
$files = @('Build.ps1','Test.ps1','Package.ps1','global.json','NuGet.Config','README.md','Directory.Build.props','Directory.Build.targets',
    'scripts/Prepare-Ide.ps1','scripts/Common.ps1','scripts/FailureText.ps1','data/compatibility-baseline.json','data/player/third-party.json','src/HF1TW.Core/ModuleIdentity.cs')
$files += Get-HfSourceFile $source | Where-Object { $_.EndsWith('.csproj') }
foreach ($relative in $files) {
    $target = Join-Path $fixture $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy((Join-Path $source $relative),$target)
}
$names = @('DOTNET_CLI_HOME','DOTNET_CLI_TELEMETRY_OPTOUT','DOTNET_GENERATE_ASPNET_CERTIFICATE','DOTNET_ADD_GLOBAL_TOOLS_TO_PATH','DOTNET_CLI_USE_MSBUILD_SERVER','DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE','NUGET_HTTP_CACHE_PATH','NUGET_SCRATCH','NUGET_PLUGINS_CACHE_PATH')
$initial = [Environment]::GetEnvironmentVariables('Process')
# Include absent, empty and non-empty caller values. Check in the same pwsh process.
try {
    [Environment]::SetEnvironmentVariable('DOTNET_CLI_HOME',(Join-Path $output 'caller-home'),'Process')
    [Environment]::SetEnvironmentVariable('NUGET_SCRATCH',[NullString]::Value,'Process')
    [Environment]::SetEnvironmentVariable('NUGET_HTTP_CACHE_PATH','','Process')
    $expected = [Environment]::GetEnvironmentVariables('Process')
    $results = foreach ($stage in @('Success','RestoreFailure')) {
        if ($stage -ceq 'RestoreFailure') {
            $project = Join-Path $fixture 'src/HF1TW.Core/HF1TW.Core.csproj'
            $xml = [xml][IO.File]::ReadAllText($project)
            $ref = $xml.CreateElement('PackageReference')
            $ref.SetAttribute('Include','HF1TW.Synthetic.Unavailable')
            $ref.SetAttribute('Version','1.0.0')
            [void]$xml.Project.AppendChild($xml.CreateElement('ItemGroup')).AppendChild($ref)
            $xml.Save($project)
        }
        $failure = $null
        try { & (Join-Path $fixture 'scripts/Prepare-Ide.ps1') -GameRoot $GameRoot -DependencyRoot $DependencyRoot -IdeRoot $ide | Out-Host }
        catch { $failure = $_; Write-HfFailure $_ $stage (Join-Path $output ($stage+'.log')) }
        if (($stage -ceq 'Success' -and $failure) -or ($stage -ceq 'RestoreFailure' -and (!$failure -or !$failure.Exception.Message.Contains('IDE restore failed')))) {
            if ($failure) { throw $failure }
            throw ('Expected a real restore failure at '+$project)
        }
        $actual = [Environment]::GetEnvironmentVariables('Process')
        foreach ($name in $names) {
            if ($actual.ContainsKey($name) -ne $expected.ContainsKey($name) -or $actual[$name] -cne $expected[$name]) {
                throw ("Caller environment changed in $stage for $name expected=[$($expected[$name])] observed=[$($actual[$name])]")
            }
        }
        [pscustomobject]@{stage=$stage;status='PASS';variables=$names;error=if($failure){$failure.Exception.Message}else{$null}}
    }
    Write-NewJson (Join-Path $output 'results.json') @($results)
} finally {
    foreach ($name in $names) {
        if ($initial.ContainsKey($name)) {[Environment]::SetEnvironmentVariable($name,$initial[$name],'Process')}
        else {[Environment]::SetEnvironmentVariable($name,[NullString]::Value,'Process')}
    }
}
