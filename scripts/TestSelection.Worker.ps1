# Execute one configuration from the scheduler without waiting for console input.
param([string]$Configuration)
if (!$Configuration) { throw 'Supply the scheduler-owned configuration path.' }
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Common.ps1')
$commands=[Collections.Generic.List[object]]::new();$failure=$null;$suiteName='unknown';$configurationHash=$null
$evidenceDirectory=[IO.Path]::GetDirectoryName($Configuration)
try {
    $configurationHash=Get-Sha256 $Configuration
    $config=[IO.File]::ReadAllText($Configuration)|ConvertFrom-Json -Depth 30
    $suiteName=$config.suite
    . (Join-Path $config.workspace 'scripts/TestSelection.ps1')
    if (@($config.binaryRows).Count) { Initialize-LocalEnvironment }
    Push-Location $config.workspace
    try {
        $suite=(Get-HfTestCatalog)[$config.suite]
        Invoke-HfSelectedSuite $suite $config.workspace $config.runRoot $config.gameRoot $commands
        foreach($report in $suite.reports){$result=[IO.File]::ReadAllText((Join-Path $config.workspace ('artifacts/'+$report)))|ConvertFrom-Json;if($result.failed -ne 0 -or $result.total -le 0 -or $result.passed -ne $result.total){throw ('SelectedSuiteFailed: '+$config.suite)}}
    } finally {Pop-Location}
}catch{$failure=$_;Write-HfFailure $_ ('Worker/'+$suiteName) (Join-Path $evidenceDirectory 'failure-details.log')}
finally {Write-NewJson (Join-Path $evidenceDirectory 'worker-result.json') ([pscustomobject]@{suite=$suiteName;status=if($failure){'failed'}else{'executed'};commands=@($commands.ToArray());diagnostic=if($failure){Format-HfFailure $failure ('Worker/'+$suiteName)}else{$null};configurationSha256=$configurationHash})}
if($failure){exit 1}
