#requires -Version 7.4
# SYNTHETIC TEST ONLY. Real pwsh children; no Steam or game executable is started.
param([string]$Root,[string]$OutputRoot)
if(-not $Root -or -not $OutputRoot){throw 'Specify a source root and a new external output directory'}
$ErrorActionPreference='Stop'
. (Join-Path $Root 'scripts/Diagnostics.ps1')
. (Join-Path $Root 'scripts/GameProcess.ps1')
Assert-ArtifactPath $OutputRoot
if(Test-Path -LiteralPath $OutputRoot){throw 'Process test output already exists'}
$script:ProcessScratch=Join-Path $OutputRoot 'observations'
[void][IO.Directory]::CreateDirectory($script:ProcessScratch)
$script:FontControlErrors=[Collections.Generic.List[object]]::new()
$results=[Collections.Generic.List[object]]::new()
# Record a failure when the observed PID generations, handles or wait outcome differ from the
# fixture expectation.
function Assert([bool]$Value,[string]$Message='SYNTHETIC_PROCESS_ASSERTION'){if(-not $Value){throw $Message}}
# Run and record a named process scenario. Preserve full error details without allowing one
# timeout or failed observation to suppress later cases.
function Case([string]$Name,[scriptblock]$Body){
    try{& $Body;$results.Add([pscustomobject]@{name=$Name;status='PASS';boundary='SYNTHETIC TEST ONLY'})}
    catch{Write-HfFailure $_ $Name;$results.Add([pscustomobject]@{name=$Name;status='FAIL';boundary='SYNTHETIC TEST ONLY';diagnostic=(Format-HfFailure $_ $Name)})}
}
$worker=Join-Path $script:ProcessScratch 'worker.ps1'
$workerText=@'
param([string]$Root,[double]$Seconds=3,[double]$ChildSeconds=0)
$ErrorActionPreference='Stop'
if(-not [IO.File]::Exists((Join-Path $Root 'SYNTHETIC_TEST_ONLY'))){throw 'SYNTHETIC_SCOPE_REQUIRED'}
[IO.File]::WriteAllText((Join-Path $Root ($PID.ToString()+'.observed')),'SYNTHETIC TEST ONLY')
if($ChildSeconds -gt 0){
    Start-Sleep -Milliseconds 500
    $info=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $info.UseShellExecute=$false;$info.CreateNoWindow=$true
    foreach($arg in @('-NoProfile','-File',$PSCommandPath,'-Root',$Root,'-Seconds',[string]$ChildSeconds)){[void]$info.ArgumentList.Add($arg)}
    $child=[Diagnostics.Process]::Start($info);$child.Dispose()
}
Start-Sleep -Milliseconds ([int]($Seconds*1000))
'@
[IO.File]::WriteAllText($worker,$workerText,[Text.Encoding]::ASCII)
# Start only the test-owned PowerShell wait worker in the marked directory, with an optional
# child lifetime to exercise parent and child exit ordering.
function Invoke-SyntheticWorker([string]$Directory,[double]$Seconds,[double]$ChildSeconds=0){
    if(-not $Directory.StartsWith($script:ProcessScratch+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'SYNTHETIC_ROOT_REQUIRED'}
    $info=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $info.UseShellExecute=$false;$info.CreateNoWindow=$true
    foreach($arg in @('-NoProfile','-File',$worker,'-Root',$Directory,'-Seconds',[string]$Seconds,'-ChildSeconds',[string]$ChildSeconds)){[void]$info.ArgumentList.Add($arg)}
    [Diagnostics.Process]::Start($info)
}
# Enumerate only test worker PIDs associated with this fixture so unrelated PowerShell processes
# cannot become observed game sessions.
function Get-ObservedGameProcess {
    if(-not $script:ActiveSyntheticRoot.StartsWith($script:ProcessScratch+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'SYNTHETIC_ENUMERATION_BOUNDARY'}
    $ids=@(Get-ChildItem -LiteralPath $script:ActiveSyntheticRoot -Filter '*.observed' -File|ForEach-Object{[int]$_.BaseName})
    if($ids.Count){Get-Process -ErrorAction Stop|Where-Object{$_.Id -in $ids}}
}
# Create an independent marked directory and initial observation record for one worker scenario.
# The marker keeps the worker confined to test state.
function Initialize-SyntheticRun([string]$Name){
    $script:ActiveSyntheticRoot=Join-Path $script:ProcessScratch $Name
    [void][IO.Directory]::CreateDirectory($script:ActiveSyntheticRoot)
    [IO.File]::WriteAllText((Join-Path $script:ActiveSyntheticRoot 'SYNTHETIC_TEST_ONLY'),'No game or Steam processes')
    @{gameObserved=$false;launchesObserved=0;processId=$null;processStartUtc=$null;processExitedUtc=$null;normalExitConfirmed='USER_REPORT_REQUIRED'}
}
# Run the product process wait against the test worker executable and bounded scenario timeouts,
# preserving the actual observed generation records.
function Read-SyntheticRun([hashtable]$Run){
    Wait-FontSingleManualLaunch -GameRoot $script:ActiveSyntheticRoot -Run $Run -ExpectedExecutable (Join-Path $PSHOME 'pwsh.exe') -LaunchTimeoutSeconds 5 -SessionTimeoutSeconds 15 -PollMilliseconds 50 -ExitQuietMilliseconds 300
}
# Persist the process observer results for this case, including failed reads and the distinction
# between a process exit and a reported normal exit.
function Save-SyntheticRun([hashtable]$Run){Write-NewJson (Join-Path $script:ActiveSyntheticRoot 'observations.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY';run=$Run;errors=@($script:FontControlErrors.ToArray())})}
# Wait for the test-owned worker to finish naturally and release its process resource. The test
# does not force a game or Steam exit.
function Wait-SyntheticChild {
    $deadline=[DateTime]::UtcNow.AddSeconds(20)
    while(@(Get-ObservedGameProcess).Count -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 50}
    Assert (@(Get-ObservedGameProcess).Count -eq 0) 'SYNTHETIC_CHILD_DID_NOT_SELF_EXIT'
}
Case 'SYNTHETIC/null StartTime is retained and bounded reobservation recovers identity' {
    $run=Initialize-SyntheticRun 'null-start-recovery';$script:NullReads=0
    # Return the same synthetic PID first without a start time and then with one, exercising
    # bounded re-observation without discarding the first failure.
    function Get-ObservedGameProcess {
        $script:NullReads++
        [pscustomobject]@{Id=424242;SafeHandle=[pscustomobject]@{IsClosed=$false};Path=(Join-Path $PSHOME 'pwsh.exe');HasExited=$false;StartTime=$(if($script:NullReads -gt 1){[DateTime]::UtcNow.AddMinutes(-1)})}
    }
    Assert ((Read-GameProcessGeneration $run (Join-Path $PSHOME 'pwsh.exe')) -eq 1)
    Assert ((Read-GameProcessGeneration $run (Join-Path $PSHOME 'pwsh.exe')) -eq 1)
    Assert ($script:NullReads -eq 2 -and $run.processObservationFailures.Count -eq 1 -and $run.processObservationFailures[0].identityError.Contains('ControlProcessStartTimeUnavailable') -and $run.gameObserved)
    Assert ($run.launchAssessment -ceq 'UNVERIFIED' -and -not $run.processIdentityVerified -and $run.normalExitConfirmed -ceq 'USER_REPORT_REQUIRED')
    Save-SyntheticRun $run
}
Case 'SYNTHETIC/unknown identity never becomes verified exit or removal permission' {
    $run=Initialize-SyntheticRun 'null-start-refused'
    # This uint32 sentinel cannot be a positive signed Process.Id. The real CIM
    # provider returns no current row for the generated name-enumeration sample.
    $fake=[pscustomobject]@{Id=[uint32]::MaxValue;SafeHandle=[pscustomobject]@{IsClosed=$false};StartTime=$null;Path=$null;HasExited=$true}
    # Return only this controlled incomplete process record to verify that a missing generation
    # cannot authorize exit or restoration.
    function Get-ObservedGameProcess {$fake}
    Assert ((Read-GameProcessGeneration $run (Join-Path $PSHOME 'pwsh.exe')) -eq 1)
    Assert ($run.processObservationFailures.Count -eq 1 -and -not $run.processIdentityVerified)
    Assert (-not $run.gameObserved -and $run.processIdentities.Count -eq 0 -and !$run.processObservationFailures[0].exited)
    Assert ($run.unverifiedPidReadbacks[[string]$fake.Id].outcome -ceq 'NO_CURRENT_ROW' -and $run.unverifiedPidReadbacks[[string]$fake.Id].originalGeneration -ceq 'UNVERIFIED')
    # With a real detached Process, the CLR getter supplies its original inner
    # exception. The adapted property alone yields null on the same object.
    $detached=[Diagnostics.Process]::new()
    try {
        $detail=Get-FontProcessObservation $detached $null
        Assert ($detail.identityError.Contains('get_StartTime') -and $detail.identityError.Contains('System.InvalidOperationException') -and $null -eq $detail.startUtc)
    } finally { $detached.Dispose() }
    Save-SyntheticRun $run
}
Case 'SYNTHETIC/exited verified lease preserves original identity and property-read failure' {
    $run=Initialize-SyntheticRun 'null-start-lease'
    $known=[pscustomobject]@{id=42;startUtc=[DateTime]::UtcNow.AddMinutes(-1);path=(Join-Path $PSHOME 'pwsh.exe');parentId=7;parentStartUtc=$null;parentStatus='UNKNOWN'}
    $fake=[pscustomobject]@{Id=42;SafeHandle=[pscustomobject]@{IsClosed=$false};StartTime=$null;Path=$null;HasExited=$true}
    $row=Get-FontProcessObservation $fake $known -VerifiedLease $true
    Assert ($row.exited -and -not $row.identityError -and $row.startUtc -eq $known.startUtc -and $row.path -ceq $known.path -and $row.propertyReadFailure.Contains('ControlProcessStartTimeUnavailable'))
    Save-SyntheticRun $run
}
Case 'PROCESS/one real launch and exit retains USER_REPORT_REQUIRED' {
    $run=Initialize-SyntheticRun 'single';$child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 3
    try{Read-SyntheticRun $run;Assert ($run.allProcessesExited -and $run.processIdentityVerified -and $run.launchesObserved -eq 1 -and $run.normalExitConfirmed -ceq 'USER_REPORT_REQUIRED')}
    finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
}
Case 'PROCESS/verified root exit survives repeated unverified exit claims on another PID' {
    $run=Initialize-SyntheticRun 'different-pid-exit-claims'
    $child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 3
    $script:UnknownSamples=0;$caught=$null
    # The known root really runs and exits. A synthetic name sample uses the
    # test HOST's PID with missing generation fields and a contrary exit claim.
    # Independent CIM can see this live test host, but cannot bind the sample.
    function Get-ObservedGameProcess {
        if(!$child.HasExited){[Diagnostics.Process]::GetProcessById($child.Id)}
        if($run.gameObserved -and $script:UnknownSamples -lt 7){
            $script:UnknownSamples++
            [pscustomobject]@{Id=$PID;SafeHandle=$null;StartTime=$null;Path=$null;HasExited=$true}
        }
    }
    try{
        try{Read-SyntheticRun $run}catch{$caught=$_}
        Assert ($null -ne $caught -and $caught.Exception.Message -ceq 'ControlProcessIdentity' -and $caught.Exception.Data['firstPID'] -eq $PID)
        Assert ($run.processObservationFailures.Count -eq 7 -and @($run.processObservationFailures|Where-Object {$_.id -ne $PID -or $_.exited -or !$_.observedHasExited -or $_.startUtc -or $_.path -or !$_.identityError.Contains('ControlProcessStartTimeUnavailable')}).Count -eq 0)
        $probe=$run.unverifiedPidReadbacks[[string]$PID]
        Assert ($run.unverifiedPidReadbacks.Count -eq 1 -and $probe.outcome -ceq 'CURRENT_ROW' -and $probe.originalGeneration -ceq 'UNVERIFIED' -and $probe.path -ieq (Join-Path $PSHOME 'pwsh.exe') -and $probe.startUtc)
        Assert ($run.firstRootIdentityVerified -and $run.firstRootExit.id -eq $child.Id -and $run.firstRootExit.startUtc -eq $run.processStartUtc -and $run.firstRootExit.evidence -ceq 'HeldHandleSignaled' -and $caught.Exception.Data['verifiedRootPID'] -eq $child.Id)
        Assert ($run.launchesObserved -eq 1 -and $run.processIdentities.Count -eq 1 -and $run.launchAssessment -ceq 'UNVERIFIED' -and !$run.processIdentityVerified -and $run.allProcessesExited -and $run.normalExitConfirmed -ceq 'USER_REPORT_REQUIRED')
    }finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
}
Case 'PROCESS/observed executable outside the expected path cannot establish a root' {
    $run=Initialize-SyntheticRun 'unexpected-path'
    # Only the current test host is enumerated. Its real path differs from the
    # expected synthetic executable, despite readable creation time and PID.
    function Get-ObservedGameProcess {[Diagnostics.Process]::GetCurrentProcess()}
    $expected=Join-Path $script:ActiveSyntheticRoot 'HouseFlipper.exe'
    Assert ((Read-GameProcessGeneration $run $expected) -eq 1)
    $first=$run.processObservationFailures[0]
    Assert ($first.id -eq $PID -and $first.path -ieq (Join-Path $PSHOME 'pwsh.exe') -and $first.startUtc -and $first.identityError.Contains('ControlProcessPathMismatch') -and $first.identityError.Contains($expected))
    Assert (!$run.gameObserved -and !$run.processIdentityVerified -and $run.launchAssessment -ceq 'UNVERIFIED')
    Save-SyntheticRun $run
}
Case 'PROCESS/verified handle survives exit between enumeration and identity read' {
    $run=Initialize-SyntheticRun 'exit-handle';$child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 3
    $observer=${function:Get-FontProcessObservation}
    $script:HandleFirstProcess=$null;$script:HandleSaved=$null;$script:HandleDelayed=$false
    # Delay the follow-up read until the worker exits and verify the real observer still
    # receives the original retained process object.
    function Get-FontProcessObservation {
        param([object]$Process,[AllowNull()][object]$KnownIdentity,[bool]$VerifiedLease=$false)
        if($null -eq $script:HandleFirstProcess){$script:HandleFirstProcess=$Process}
        else{Assert ([object]::ReferenceEquals($script:HandleFirstProcess,$Process)) 'VERIFIED_PROCESS_HANDLE_WAS_REOPENED'}
        if($null -ne $KnownIdentity -and -not $script:HandleDelayed){$script:HandleDelayed=$true;Start-Sleep -Milliseconds 4000}
        $row=& $observer $Process $KnownIdentity -VerifiedLease $VerifiedLease
        if(-not $row.identityError){$script:HandleSaved=$Process.SafeHandle}
        return $row
    }
    try{
        Read-SyntheticRun $run
        Assert ($script:HandleDelayed -and $run.allProcessesExited -and $run.processIdentityVerified -and $script:HandleSaved.IsClosed) 'RETAINED_HANDLE_EXIT_OR_DISPOSAL_NOT_PROVED'
    }finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
}
Case 'PROCESS/first PID exits while observed same-name child remains' {
    $run=Initialize-SyntheticRun 'residual';$child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 2 4
    try{Read-SyntheticRun $run;Assert ($run.allProcessesExited -and $run.launchesObserved -eq 1 -and @($run.processIdentities|Where-Object relation -ceq 'OBSERVED_CHILD').Count -eq 1)}
    finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
}
Case 'PROCESS/independent second launch is rejected with both identities' {
    $run=Initialize-SyntheticRun 'second'
    $first=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 3
    # A separate delayed driver starts the second root, never a child of the first.
    $driverPath=Join-Path $script:ActiveSyntheticRoot 'driver.ps1'
    $driverText=@'
param([string]$Worker,[string]$Root)
Start-Sleep -Milliseconds 1600
$i=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'));$i.UseShellExecute=$false;$i.CreateNoWindow=$true
foreach($a in @('-NoProfile','-File',$Worker,'-Root',$Root,'-Seconds','2')){[void]$i.ArgumentList.Add($a)}
$p=[Diagnostics.Process]::Start($i);$p.WaitForExit();$p.Dispose()
'@
    [IO.File]::WriteAllText($driverPath,$driverText,[Text.Encoding]::ASCII)
    $info=[Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'));$info.UseShellExecute=$false;$info.CreateNoWindow=$true
    foreach($arg in @('-NoProfile','-File',$driverPath,'-Worker',$worker,'-Root',$script:ActiveSyntheticRoot)){[void]$info.ArgumentList.Add($arg)}
    $driver=[Diagnostics.Process]::Start($info);$caught=$null
    try{try{Read-SyntheticRun $run}catch{$caught=$_};Assert ($null -ne $caught -and $caught.Exception.Message -ceq 'ControlAdditionalLaunch' -and $run.launchesObserved -eq 2 -and $run.allProcessesExited)}
    finally{Wait-SyntheticChild;[void]$driver.WaitForExit(10000);$driver.Dispose();$first.Dispose();Save-SyntheticRun $run}
}
Case 'PROCESS/no launch has bounded timeout' {
    $run=Initialize-SyntheticRun 'no-launch';$clock=[Diagnostics.Stopwatch]::StartNew();$caught=$null
    try{Wait-FontSingleManualLaunch $script:ActiveSyntheticRoot $run -ExpectedExecutable (Join-Path $PSHOME 'pwsh.exe') -LaunchTimeoutSeconds 0.2 -PollMilliseconds 20}catch{$caught=$_}
    Assert ($caught.Exception.Message -ceq 'ControlLaunchNotObserved' -and $clock.Elapsed.TotalSeconds -lt 3 -and -not $run.gameObserved)
    Save-SyntheticRun $run
}
foreach($field in @('id','path','startUtc')){
    $currentField=$field
    Case ('PROCESS/unreadable '+$currentField+' cannot claim one verified launch') {
        $run=Initialize-SyntheticRun ('unreadable-'+$currentField);$child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 2
        $observer=${function:Get-FontProcessObservation}
        # Return the real observation with the selected identity field made unavailable so that
        # the product cannot promote an incomplete generation.
        function Get-FontProcessObservation {
            param([object]$Process)
            $row=& $observer $Process;$row.$currentField=$null
            try{throw [IO.IOException]::new('SYNTHETIC getter failure: '+$currentField)}catch{Write-FontControlFailure $_ 'InjectedProcessGetter';$row.identityError=Format-HfFailure $_ 'InjectedProcessGetter'}
            $row
        }
        $caught=$null
        try{try{Read-SyntheticRun $run}catch{$caught=$_};Assert ($caught.Exception.Message -ceq 'ControlProcessIdentity' -and -not $run.processIdentityVerified)}
        finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
    }
}
Case 'PROCESS/session wait is bounded and never terminates its child' {
    $run=Initialize-SyntheticRun 'session-timeout';$child=Invoke-SyntheticWorker $script:ActiveSyntheticRoot 3;$caught=$null
    try{
        try{Wait-FontSingleManualLaunch $script:ActiveSyntheticRoot $run -ExpectedExecutable (Join-Path $PSHOME 'pwsh.exe') -LaunchTimeoutSeconds 5 -SessionTimeoutSeconds 0.2 -PollMilliseconds 20}catch{$caught=$_}
        Assert ($caught.Exception.Message -ceq 'ControlSessionTimeout' -and -not $run.allProcessesExited -and -not $child.HasExited)
    }finally{Wait-SyntheticChild;$child.Dispose();Save-SyntheticRun $run}
}
Case 'SYNTHETIC/reused PID with different start time cannot reuse identity' {
    $run=Initialize-SyntheticRun 'pid-reuse';$script:IdentityStep=0
    # Return the reused PID without assigning its identity; the separate observation fixture
    # supplies differing generation timestamps.
    function Get-ObservedGameProcess {[pscustomobject]@{Id=42}}
    # Return a new start time for each observation of the same numerical PID to exercise the
    # generation and ownership boundaries.
    function Get-FontProcessObservation {
        param([object]$Process,[object]$KnownIdentity)
        Assert ($Process.Id -eq 42 -and ($null -eq $KnownIdentity -or $KnownIdentity.id -eq 42)) 'unexpected synthetic identity'
        $script:IdentityStep++
        $start=[DateTime]::UtcNow.AddSeconds($script:IdentityStep)
        [pscustomobject]@{id=42;startUtc=$start;path=(Join-Path $PSHOME 'pwsh.exe');parentId=7;parentStartUtc=$start.AddMinutes(-1);parentStatus='OBSERVED';observedUtc=$start;identityError=$null;exited=$false}
    }
    [void](Read-GameProcessGeneration $run (Join-Path $PSHOME 'pwsh.exe'))
    [void](Read-GameProcessGeneration $run (Join-Path $PSHOME 'pwsh.exe'))
    Assert ($run.processIdentities.Count -eq 2 -and $run.launchesObserved -eq 2)
    Save-SyntheticRun $run
}
Case 'SYNTHETIC/retired verified lease is not retained or lent to a reused PID' {
    $run=Initialize-SyntheticRun 'retired-lease'
    $retired=[Diagnostics.Process]::GetCurrentProcess()
    $retiredHandle=$retired.SafeHandle
    $leases=@{$retired.Id=$retired}
    $expectedPath=Join-Path $PSHOME 'pwsh.exe'
    $oldStart=$retired.StartTime.ToUniversalTime()
    $firstSeen=[DateTime]::UtcNow
    $nextStart=$firstSeen.AddSeconds(1)
    $script:RetiredStep=0
    # A retained handle belongs to an already observed root. Seed the same PID,
    # creation time and path that the first (exit) sample must identify.
    $run.gameObserved=$true
    $run.processId=$retired.Id
    $run.processStartUtc=$oldStart
    $run.firstObservedUtc=$firstSeen
    $run.launchesObserved=1
    $run.launchAssessment='ONE_ROOT_OBSERVED'
    $run.processIdentities=[Collections.Generic.List[object]]::new()
    $run.processIdentities.Add([pscustomobject]@{
        id=$retired.Id;startUtc=$oldStart;path=$retired.Path;parentId=7;parentStartUtc=$oldStart.AddMinutes(-1)
        parentStatus='OBSERVED';relation='FIRST_ROOT';firstObservedUtc=$firstSeen;lastObservedUtc=$firstSeen;afterExit=$false
    })
    # Expose the active test generation to verify that a retired handle is not lent to its
    # successor.
    function Get-ObservedGameProcess {[Diagnostics.Process]::GetCurrentProcess()}
    # Model the old and replacement generations separately and detect accidental reuse of an
    # already retired process handle.
    function Get-FontProcessObservation {
        param([object]$Process,[object]$KnownIdentity,[bool]$VerifiedLease=$false)
        [void]$Process.SafeHandle
        $script:RetiredStep++
        $exitSample=$script:RetiredStep -eq 1
        Assert ($null -ne $KnownIdentity -and $KnownIdentity.id -eq $Process.Id -and $KnownIdentity.startUtc -eq $oldStart -and $KnownIdentity.path -ieq $expectedPath) 'previous root identity must match its retained handle'
        Assert ($VerifiedLease -eq $exitSample -and [object]::ReferenceEquals($Process,$retired) -eq $exitSample) 'only the original exit sample may borrow the verified handle'
        $start=if($exitSample){$oldStart}else{$nextStart}
        $observed=if($exitSample){$firstSeen.AddMilliseconds(1)}else{$nextStart.AddMilliseconds(1)}
        [pscustomobject]@{id=$Process.Id;startUtc=$start;path=$expectedPath;parentId=7;parentStartUtc=$oldStart.AddMinutes(-1);parentStatus='OBSERVED';observedUtc=$observed;identityError=$null;exited=$exitSample}
    }
    try{
        [void](Read-GameProcessGeneration $run $expectedPath -ProcessLeases $leases)
        Assert ($leases.Count -eq 0 -and $retiredHandle.IsClosed)
        Assert ($run.verifiedExits.Count -eq 1 -and $run.verifiedExits[0].id -eq $PID -and $run.verifiedExits[0].startUtc -eq $oldStart -and $run.processIdentities.Count -eq 1 -and $run.launchesObserved -eq 1)
        [void](Read-GameProcessGeneration $run $expectedPath -ProcessLeases $leases)
        Assert ($leases.Count -eq 1 -and -not [object]::ReferenceEquals($leases[$PID],$retired) -and $run.processIdentities.Count -eq 2 -and $run.launchesObserved -eq 2)
        Assert ($run.processIdentities[1].id -eq $PID -and $run.processIdentities[1].startUtc -eq $nextStart -and $run.processIdentities[1].relation -ceq 'ADDITIONAL_ROOT' -and $run.verifiedExits.Count -eq 1)
    }finally{foreach($lease in $leases.Values){$lease.Dispose()};$retired.Dispose();Save-SyntheticRun $run}
}
$failed=@($results|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{total=$results.Count;passed=($results.Count-$failed);failed=$failed;results=@($results.ToArray());realProcessWaitExecuted=$true;sourceSha256=(Get-Sha256 $PSCommandPath);observerSha256=(Get-Sha256 (Join-Path $Root 'scripts/GameProcess.ps1'));realGameExecuted=$false;SteamWrites=0;boundary='SYNTHETIC TEST ONLY; production observer/wait logic with real pwsh child processes and exact test-owned PID filtering'})
if($failed){exit 1}
