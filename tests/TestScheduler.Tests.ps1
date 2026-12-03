# SYNTHETIC TEST ONLY. The exact owned pwsh workers never touch game or Steam.
param([string]$Root,[string]$OutputRoot)
if (!$Root -or !$OutputRoot) { throw 'Supply -Root and a fresh external -OutputRoot.' }
. (Join-Path $Root 'scripts/Common.ps1')
. (Join-Path $Root 'scripts/TestScheduler.ps1')
. (Join-Path $Root 'scripts/TestSelection.ps1')
Assert-ArtifactPath $OutputRoot
if(Test-Path -LiteralPath $OutputRoot){throw 'SchedulerTestOutputExists'}
[void][IO.Directory]::CreateDirectory($OutputRoot)
$rows=[Collections.Generic.List[object]]::new()
# A failed assertion is captured with its causal diagnostic by the case recorder.
function Assert([bool]$Value,[string]$Reason){if(-not $Value){throw ('SchedulerAssertion:'+ $Reason)}}
# Independent scheduler behaviors continue after a recorded assertion failure.
function Case([string]$Name,[scriptblock]$Body){try{& $Body;$rows.Add([pscustomobject]@{name=$Name;status='PASS'})}catch{Write-HfFailure $_ $Name (Join-Path $OutputRoot 'failure-details.log');$rows.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}}
$workerScript=Join-Path $OutputRoot 'synthetic-worker.ps1'
$workerText=@'
param([string]$Configuration)
$config=[IO.File]::ReadAllText($Configuration)|ConvertFrom-Json
. (Join-Path $config.source 'scripts/Common.ps1')
if($config.behavior -ceq 'disappear'){exit 0}
if($config.behavior -ceq 'fail'){
    try{throw [InvalidOperationException]::new('SYNTHETIC_WORKER_OUTER',[IO.IOException]::new('SYNTHETIC_WORKER_ORIGINAL'))}catch{Write-HfFailure $_ 'SYNTHETIC_WORKER_INJECTION';exit 7}
}
if($config.behavior -ceq 'timeout-child'){
    $child=Join-Path $config.directory 'owned-sleeper.ps1'
    [IO.File]::WriteAllText($child,'Start-Sleep -Seconds 20',[Text.Encoding]::ASCII)
    Invoke-HfNative -FilePath (Join-Path $PSHOME 'pwsh.exe') -Arguments @('-NoProfile','-NonInteractive','-File',$child) -EvidenceDirectory $config.directory|Out-Null
}
Start-Sleep -Milliseconds $config.delay
$result=[pscustomobject]@{name=$config.name;total=1;passed=1;failed=0}
if($config.behavior -ceq 'bad-report'){$result.failed=1;$result.passed=0}
Write-NewJson (Join-Path $config.directory 'result.json') $result
Write-Output ('SYNTHETIC_SUCCESS '+$config.name)
'@
[IO.File]::WriteAllText($workerScript,$workerText,[Text.Encoding]::ASCII)
# A node declares dependencies and exclusive writer resources for the actual scheduler.
function Get-ScheduleNode([string]$Name,[string[]]$Deps=@(),[string[]]$Resources=@()){
    [pscustomobject]@{name=$Name;deps=$Deps;resources=$Resources;serializationReason=if($Resources.Count){'SYNTHETIC same output writer resource'}else{'SYNTHETIC independent directories'}}
}
# Run actual owned child processes and collect their per-node evidence in an isolated directory.
function Schedule([string]$Name,[object[]]$Nodes,[hashtable]$Behaviors=@{},[int]$Timeout=20,[int]$Workers=2){
    $run=Join-Path $OutputRoot $Name;[void][IO.Directory]::CreateDirectory($run)
    $merged=[Collections.Generic.List[string]]::new()
    Invoke-HfTestSchedule -Nodes $Nodes -MaxWorkers $Workers -TimeoutSeconds $Timeout -ReportPath (Join-Path $run 'schedule.json') -Launch {
        param($name)
        $directory=Join-Path $run $name;[void][IO.Directory]::CreateDirectory($directory)
        $behavior=if($Behaviors.ContainsKey($name)){$Behaviors[$name]}else{'pass'}
        $configuration=Join-Path $directory 'configuration.json'
        Write-NewJson $configuration ([pscustomobject]@{name=$name;directory=$directory;source=$Root;behavior=$behavior;delay=if($behavior -in @('timeout','timeout-child')){10000}else{1200}})
        $handle=Open-HfTestWorker $workerScript $configuration $directory
        if($behavior -ceq 'cancel'){[IO.File]::WriteAllText((Join-Path $run 'schedule.cancel'),'SYNTHETIC CANCEL AFTER WORKER START',[Text.Encoding]::ASCII)}
        return $handle
    } -Collect {
        param($name,$native)
        if($native.exitCode -ne 0){$failureException=[InvalidOperationException]::new('SYNTHETIC_EXIT_FAILURE');$failureException.Data['exitCode']=$native.exitCode;$failureException.Data['stderr']=$native.stderr;throw $failureException}
        $result=[IO.File]::ReadAllText((Join-Path $run ($name+'/result.json')))|ConvertFrom-Json
        Assert ($result.total -eq $result.passed -and $result.failed -eq 0) 'Incomplete report cannot pass'
        $merged.Add($name)
    }
    return [IO.File]::ReadAllText((Join-Path $run 'schedule.json'))|ConvertFrom-Json -Depth 30
}
Case 'Independent real workers overlap and consumer waits for exact producer exit' {
    $result=Schedule 'overlap' @((Get-ScheduleNode 'A'),(Get-ScheduleNode 'B'),(Get-ScheduleNode 'C' @('A')))
    $a=$result.nodes|Where-Object name -ceq 'A';$b=$result.nodes|Where-Object name -ceq 'B';$c=$result.nodes|Where-Object name -ceq 'C'
    Assert ([DateTime]$b.startedUtc -lt [DateTime]$a.endedUtc) 'Independent nodes did not overlap'
    Assert ([DateTime]$c.startedUtc -ge [DateTime]$a.endedUtc) 'Consumer raced its producer'
    Assert (($result.mergeOrder -join '|') -ceq 'A|B|C') 'Merge order must be plan order'
}
Case 'A common output resource serializes independent nodes' {
    $result=Schedule 'shared-writer' @((Get-ScheduleNode 'A' @() @('shared-report')),(Get-ScheduleNode 'B' @() @('shared-report')))
    Assert ([DateTime]$result.nodes[1].startedUtc -ge [DateTime]$result.nodes[0].endedUtc) 'Shared writer ran concurrently'
}
Case 'Concurrency one preserves a measured sequential baseline' {
    $result=Schedule 'serial-baseline' @((Get-ScheduleNode 'A'),(Get-ScheduleNode 'B'),(Get-ScheduleNode 'C' @('A'))) @{} 20 1
    Assert ([DateTime]$result.nodes[1].startedUtc -ge [DateTime]$result.nodes[0].endedUtc) 'Worker bound not enforced'
}
foreach($kind in @('fail','timeout','timeout-child','cancel','disappear','bad-report')){
    Case ('Failure is explicit and original streams survive: '+$kind) {
        $caught=$null
        try{Schedule $kind @((Get-ScheduleNode 'A'),(Get-ScheduleNode 'Blocked' @('A'))) @{A=$kind} $(if($kind -in @('timeout','timeout-child')){2}else{20})|Out-Null}catch{$caught=$_;Write-HfFailure $_ ('Expected/'+$kind) (Join-Path $OutputRoot 'expected-failures.log')}
        Assert ($null -ne $caught) 'Failed worker was accepted'
        $report=[IO.File]::ReadAllText((Join-Path $OutputRoot ($kind+'/schedule.json')))|ConvertFrom-Json -Depth 30
        Assert ($report.status -ceq 'FAILED' -and $report.nodes[1].status -ceq 'not_run') 'Failure dispatch continued'
        if($kind -ceq 'fail'){
            $raw=[IO.File]::ReadAllBytes((Join-Path $OutputRoot 'fail/A/worker.stderr.original.bin'))
            $text=(Convert-HfNativeText $raw).text
            Assert ($text.Contains('SYNTHETIC_WORKER_ORIGINAL') -and $text.Contains('synthetic-worker.ps1') -and $text.Contains('ScriptLineNumber=')) 'Original causal chain or location lost'
            Assert ($report.nodes[0].worker.exitCode -eq 7) 'Native worker exit code lost'
        }
        if($kind -in @('timeout','timeout-child','cancel')){Assert (-not (Get-Process -Id $report.nodes[0].worker.processId -ErrorAction SilentlyContinue)) 'Stopped owned worker survived';Assert (@($report.secondaryFailures).Count -eq 0) 'Cancellation cleanup did not finish'}
    }
}
Case 'Dependency cycles fail without launching a worker' {
    $caught=$null
    try{Schedule 'cycle' @((Get-ScheduleNode 'A' @('B')),(Get-ScheduleNode 'B' @('A')))|Out-Null}catch{$caught=$_}
    Assert ($null -ne $caught -and $caught.Exception.Message -ceq 'TestDependencyCycleOrUnresolvedDependency') 'Cycle not refused'
}
# Use the real packaging gate on a sealed synthetic workspace. These tiny inputs
# exercise report ownership and drift checks and are never packaged or published.
Case 'Product gate requires every distinct report from the same build' {
    $fixture = Join-Path $OutputRoot 'report-fixture'
    $artifacts = (New-Item -ItemType Directory -Path (Join-Path $fixture 'artifacts') -Force).FullName
    $bound = foreach ($file in 'source.txt','binary.bin') {
        $path = Join-Path $fixture $file
        [IO.File]::WriteAllText($path, 'SYNTHETIC CONTRACT TEST ONLY')
        @{path=$file;sha256=(Get-Sha256 $path)}
    }
    $proofPath = Join-Path $artifacts 'built-files.json'
    $completion=Join-Path $artifacts 'build-result.json'
    Write-NewJson $completion @{success=$true;warnings=0;errors=0}
    Write-NewJson $proofPath @{snapshotRoot=$fixture;inputs=@($bound[0]);binaries=@($bound[1]);buildResultSha256=(Get-Sha256 $completion)}
    $required = Get-HfRequiredReport
    $reports = @(foreach ($path in $required.Keys) {
        $file = Join-Path $fixture $path
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
        Write-NewJson $file @{boundary='SYNTHETIC CONTRACT TEST ONLY';suite=$required[$path]}
        @{suite=$required[$path];path=$path;sha256=(Get-Sha256 $file)}
    })
    $summary = Join-Path $artifacts 'test-result.json'
    foreach ($kind in 'valid','missing','duplicate','wrong-suite','drift') {
        $rowsForCase = @($reports)
        if ($kind -eq 'missing') { $rowsForCase = @($reports | Select-Object -Skip 1) }
        if ($kind -eq 'duplicate') { $rowsForCase += $reports[0] }
        if ($kind -eq 'wrong-suite') { $rowsForCase[0] = $reports[0].Clone(); $rowsForCase[0].suite='SYNTHETIC_OTHER' }
        if ($kind -eq 'drift') { [IO.File]::AppendAllText((Join-Path $fixture $reports[0].path),'DRIFT') }
        $record = @{suite='Product';success=$true;buildSha256=(Get-Sha256 $proofPath);reports=$rowsForCase}
        [IO.File]::WriteAllText($summary,($record | ConvertTo-Json -Depth 8))
        $rejection = $null
        try { Assert-TestedBuild $fixture }
        catch { $rejection = $_; Write-HfFailure $_ ('SyntheticReport/'+$kind) (Join-Path $OutputRoot 'expected-failures.log') }
        if ($kind -eq 'valid' -and $rejection) { throw $rejection }
        if ($kind -ne 'valid') { Assert ($null -ne $rejection) ('Incorrect report accepted: '+$kind) }
    }
}
$failed=@($rows|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY; REAL OWNED PWSH; NO GAME OR STEAM';total=$rows.Count;passed=$rows.Count-$failed;failed=$failed;results=@($rows.ToArray());sourceSha256=(Get-Sha256 $PSCommandPath)})
Write-Output ('Scheduler tests: '+($rows.Count-$failed)+'/'+$rows.Count)
if($failed){exit 1}
