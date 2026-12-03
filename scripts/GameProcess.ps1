# Windows process observation for a manually started Steam game.
# Retain the original error under the observation stage, using the shared formatter or stderr
# during bootstrap. Reporting does not grant permission to continue a write.
function Write-FontControlFailure {
    param([object]$Record,[string]$Stage)
    if(Get-Variable -Name FontControlErrors -Scope Script -ErrorAction Ignore){
        $taskFullText=if(Get-Command Format-HfFailure -ErrorAction Ignore){Format-HfFailure $Record $Stage}else{$Record.Exception.ToString()+"`n"+$Record.ScriptStackTrace+"`n"+$Record.InvocationInfo.PositionMessage}
        $script:FontControlErrors.Add([pscustomobject]@{stage=$Stage;observedUtc=[DateTime]::UtcNow.ToString('o');detail=$taskFullText})
    }
    $taskRecordVariable=Get-Variable -Name taskRecord -ErrorAction Ignore
    $taskFailurePath=if($taskRecordVariable -and $taskRecordVariable.Value){Join-Path $taskRecordVariable.Value 'failure-details.log'}else{$null}
    if(Get-Command Write-HfFailure -ErrorAction Ignore){Write-HfFailure -Record $Record -Stage $Stage -Path $taskFailurePath}
    else{
        # The bundle may fail validation before its diagnostic helpers can be loaded.
        $script:FontControlLastFailure=$Record
        try{[Console]::Error.WriteLine($Record.Exception.ToString()+"`n"+$Record.ScriptStackTrace+"`n"+$Record.InvocationInfo.PositionMessage)}
        catch{$script:FontControlLoggerFailure=$_}
    }
}

# Enumerate game processes without launching or stopping them. The caller checks executable
# paths and creation times before attributing a session.
function Get-ObservedGameProcess {
    @(Get-Process -ErrorAction Stop|Where-Object{$_.ProcessName -match '^(HouseFlipper|HouseFlipper\.exe)$'})
}

# Describe one process generation and its parent when available. On a termination race, only a
# previously verified live handle can substantiate the original identity.
function Get-FontProcessObservation {
    param([object]$Process,[AllowNull()][object]$KnownIdentity,[bool]$VerifiedLease=$false)
    # Initialize unknown attributes explicitly. A missing creation time or executable path
    # prevents this observation from authorizing a process generation.
    $row=[ordered]@{id=$null;startUtc=$null;path=$null;parentId=$null;parentStartUtc=$null;parentStatus='UNKNOWN';observedUtc=[DateTime]::UtcNow;identityError=$null;exited=$false}
    try{
        $row.id=$Process.Id
        $handle=$Process.SafeHandle
        $row['observedHandleStatus']=if($null -eq $handle){'UNAVAILABLE'}elseif($handle.IsClosed){'CLOSED'}else{'OPEN'}
        # The adapted StartTime property can return null when the Windows getter
        # throws. Invoke that getter directly on actual Process instances to keep
        # the original exception; test observations may supply a nullable value.
        $start=if($Process -is [Diagnostics.Process]){$Process.get_StartTime()}else{$Process.StartTime}
        if($null -eq $start){throw [InvalidOperationException]::new('ControlProcessStartTimeUnavailable')}
        $row.startUtc=$start.ToUniversalTime()
        if($VerifiedLease -and $null -ne $KnownIdentity -and $row.startUtc -eq $KnownIdentity.startUtc){
            $row.path=$KnownIdentity.path;$row.parentId=$KnownIdentity.parentId;$row.parentStartUtc=$KnownIdentity.parentStartUtc;$row.parentStatus=$KnownIdentity.parentStatus
            $row.exited=$Process.HasExited
            return [pscustomobject]$row
        }
        $row.path=$Process.Path
        $row.exited=$Process.HasExited -eq $true
        if($null -eq $row.id -or $null -eq $row.startUtc -or [string]::IsNullOrWhiteSpace($row.path)){throw 'ControlProcessIdentityUnreadable'}
    }catch{
        Write-FontControlFailure $_ 'ProcessIdentityObservation'
        $row.identityError=Format-HfFailure $_ ('ProcessIdentityObservation PID='+$row.id)
        # Only the exact retained, previously verified process handle can prove
        # exit when a property races with termination. A PID alone cannot.
        if($VerifiedLease -and $null -ne $KnownIdentity -and $row.id -eq $KnownIdentity.id){
            try{
                if(-not $Process.SafeHandle.IsClosed){
                    $ended=$Process.HasExited
                    if ($ended -isnot [bool]) { throw 'ControlLeaseExitStateUnavailable' }
                    $row.startUtc=$KnownIdentity.startUtc;$row.path=$KnownIdentity.path
                    $row.parentId=$KnownIdentity.parentId;$row.parentStartUtc=$KnownIdentity.parentStartUtc;$row.parentStatus=$KnownIdentity.parentStatus
                    $row.exited=$ended
                    $row['propertyReadFailure']=$row.identityError;$row.identityError=$null
                }
            }catch{Write-FontControlFailure $_ 'ProcessLeaseExitObservation';$row['leaseExitError']=Format-HfFailure $_ 'ProcessLeaseExitObservation'}
        }
    }
    if($row.identityError){
        # Preserve independently readable properties without treating an unknown
        # generation as an exited verified process.
        try{$row.path=$Process.Path}catch{Write-FontControlFailure $_ 'ProcessPathObservation';$row['pathError']=Format-HfFailure $_ 'ProcessPathObservation'}
        try{$row['observedHasExited']=$Process.HasExited}catch{Write-FontControlFailure $_ 'ProcessExitObservation';$row['exitError']=Format-HfFailure $_ 'ProcessExitObservation'}
        $row.exited=$false
    }
    if(-not $row.identityError){try{
        $cim=Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId = '+$row.id) -ErrorAction Stop
        if($null -ne $cim -and $null -ne $cim.CreationDate -and [Math]::Abs(($cim.CreationDate.ToUniversalTime()-$row.startUtc).TotalMilliseconds) -lt 2){
            $row.parentId=[int]$cim.ParentProcessId
            try{
                $parent=[Diagnostics.Process]::GetProcessById($row.parentId)
                try{$parentStart=$parent.StartTime;if($null -eq $parentStart){throw 'ControlParentStartTimeUnavailable'};$row.parentStartUtc=$parentStart.ToUniversalTime()}finally{$parent.Dispose()}
                if($row.parentStartUtc -le $row.startUtc){$row.parentStatus='OBSERVED'}
            }catch{Write-FontControlFailure $_ 'ProcessParentObservation'}
        }
    }catch{Write-FontControlFailure $_ 'ProcessParentObservation'}}
    [pscustomobject]$row
}

# Keep raw observation failures separate from verified PID generations. A later
# empty enumeration can establish quiescence but cannot fill this evidence gap.
function Add-FontObservationFailure {
    param([hashtable]$Run,[object]$Row)
    if (!$Run.ContainsKey('processObservationFailures')) { $Run.processObservationFailures=[Collections.Generic.List[object]]::new() }
    $Run.processObservationFailures.Add($Row)
    $Run.processIdentityVerified=$false
    if ($Run.launchesObserved -le 1) { $Run.launchAssessment='UNVERIFIED' }
}

# Independently sample an unidentified PID reporting exit. One targeted CIM query
# per numerical PID per run is diagnostic only: it cannot bind a later Windows
# process (or its absence) to an earlier observation without a generation.
function Save-UnverifiedPidObservation {
    param([hashtable]$Run,[object]$Row)
    if (!$Run.ContainsKey('unverifiedPidReadbacks')) { $Run.unverifiedPidReadbacks=@{} }
    $key=[string]$Row.id
    if ($Run.unverifiedPidReadbacks.ContainsKey($key)) { return }
    $check=[ordered]@{id=$Row.id;originalObservedUtc=$Row.observedUtc;queriedUtc=[DateTime]::UtcNow;
        outcome='NO_CURRENT_ROW';startUtc=$null;path=$null;name=$null;parentId=$null;originalGeneration='UNVERIFIED';error=$null}
    try {
        $current=Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId = '+$Row.id) -Property ProcessId,Name,CreationDate,ExecutablePath,ParentProcessId -OperationTimeoutSec 1 -ErrorAction Stop
        if ($null -ne $current) {
            $check.outcome='CURRENT_ROW';$check.name=$current.Name;$check.path=$current.ExecutablePath
            $check.parentId=$current.ParentProcessId
            if ($null -ne $current.CreationDate) { $check.startUtc=$current.CreationDate.ToUniversalTime() }
        }
    } catch {
        $check.outcome='READ_FAILED';$check.error=Format-HfFailure $_ ('IndependentProcessReadback PID='+$key)
        Write-FontControlFailure $_ 'IndependentProcessReadback'
    }
    $Run.unverifiedPidReadbacks[$key]=[pscustomobject]$check
}

# Attach a signaled held handle only to the verified generation it belonged to.
# A later observation failure on another PID does not revoke this evidence.
function Add-VerifiedProcessExit {
    param([hashtable]$Run,[int]$Id,[DateTime]$StartUtc,[DateTime]$ObservedUtc)
    $exitRow=[pscustomobject]@{id=$Id;startUtc=$StartUtc;evidence='HeldHandleSignaled';observedUtc=$ObservedUtc}
    if (!$Run.ContainsKey('verifiedExits')) { $Run.verifiedExits=@() }
    $Run.verifiedExits+=$exitRow
    if ($Run.processId -eq $Id -and $Run.processStartUtc -eq $StartUtc) { $Run.firstRootExit=$exitRow }
}

# Release a retained process handle and record cleanup failure beside the primary monitoring
# result. Never terminate the observed process.
function Close-FontObservedProcess {
    param([object]$Process,[hashtable]$Run)
    if ($Process -is [IDisposable]) {
        try { $Process.Dispose() }
        catch {
            $detail=Format-HfFailure $_ 'ProcessObservationLeaseDispose'
            Write-FontControlFailure $_ 'ProcessObservationLeaseDispose'
            if (!$Run.ContainsKey('observationCleanupFailures')) { $Run.observationCleanupFailures=@() }
            $Run.observationCleanupFailures+=$detail
        }
    }
}

# Merge a fresh process enumeration with retained generations and the run's observations. PID
# reuse, uncertain paths or an independent root cannot count as a verified single launch.
function Read-GameProcessGeneration {
    param([hashtable]$Run,[string]$ExpectedExecutable,[switch]$AfterExit,[AllowNull()][hashtable]$ProcessLeases=$null)
    if(-not $Run.ContainsKey('processIdentities')){$Run.processIdentities=[Collections.Generic.List[object]]::new()}
    $seen=@{}
    # Re-enumerate once per bounded polling interval. Never retry the same
    # unverified Process instance or borrow an exited handle for a reused PID.
    $observed=@(foreach($process in @(Get-ObservedGameProcess)){
        $retained=$false
        try {
            try { $id=$process.Id }
            catch {
                [pscustomobject]@{id=$null;startUtc=$null;path=$null;observedUtc=[DateTime]::UtcNow;identityError=(Format-HfFailure $_ 'EnumeratedProcessId');exited=$false}
                continue
            }
            $prior=if ($null -ne $id) { @($Run.processIdentities|Where-Object id -eq $id)|Select-Object -Last 1 }
            $held=$null -ne $id -and $null -ne $ProcessLeases -and $ProcessLeases.ContainsKey($id)
            if ($null -ne $id) { $seen[$id]=$true }
            $selected=if ($held) {$ProcessLeases[$id]} else {$process}
            $row=Get-FontProcessObservation $selected $prior -VerifiedLease $held
            if (!$held -and $null -ne $id -and $row.identityError -and
                $row.PSObject.Properties.Name -contains 'observedHasExited' -and $row.observedHasExited -eq $true) {
                Save-UnverifiedPidObservation $Run $row
            }
            if ($held -and $row.exited) {
                $ProcessLeases.Remove($id)
                # This sample is still nonempty. Never reopen the disappearing
                # generation. A later independent snapshot must identify any reused PID.
                Add-VerifiedProcessExit $Run $row.id $row.startUtc $row.observedUtc
                if (![object]::ReferenceEquals($process,$selected)) { Close-FontObservedProcess $selected $Run }
            } elseif (!$held -and $null -ne $ProcessLeases -and !$row.identityError -and !$row.exited -and $row.path -ieq $ExpectedExecutable -and $process -is [Diagnostics.Process]) {
                $ProcessLeases.Add($row.id,$process)
                $retained=$true
            } elseif ($held) { $retained=[object]::ReferenceEquals($selected,$process) }
            $row
        } finally { if (!$retained) { Close-FontObservedProcess $process $Run } }
    })
    # An empty name lookup cannot overrule a live, verified handle. Retire an
    # omitted generation only after its own handle reports termination.
    $omittedAlive=0
    if ($null -ne $ProcessLeases) {
        foreach ($id in @($ProcessLeases.Keys)) {
            if ($seen.ContainsKey($id)) { continue }
            $held=$ProcessLeases[$id]
            try {
                if ($held.SafeHandle.IsClosed) { throw 'ControlRetainedHandleClosed' }
                if (!$held.HasExited) { $omittedAlive++;continue }
                $generation=@($Run.processIdentities|Where-Object id -eq $id)[-1]
                Add-VerifiedProcessExit $Run $id $generation.startUtc ([DateTime]::UtcNow)
                $ProcessLeases.Remove($id);Close-FontObservedProcess $held $Run
            } catch {
                $omittedAlive++
                Add-FontObservationFailure $Run ([pscustomobject]@{id=$id;observedUtc=[DateTime]::UtcNow;identityError=(Format-HfFailure $_ 'RetainedExitObservation')})
            }
        }
    }
    foreach($row in @($observed|Sort-Object startUtc)){
        if ($row.identityError -or $row.path -ine $ExpectedExecutable) {
            if (!$row.identityError) { $row.identityError="ControlProcessPathMismatch: PID="+$row.id+" expected="+$ExpectedExecutable+" observed="+$row.path }
            Add-FontObservationFailure $Run $row
            continue
        }
        if ($row.PSObject.Properties.Name -contains 'propertyReadFailure') {
            if (!$Run.ContainsKey('leaseReadRaces')) { $Run.leaseReadRaces=@() }
            $Run.leaseReadRaces+=$row
        }
        $known=@($Run.processIdentities|Where-Object{$_.id -eq $row.id -and $_.startUtc -eq $row.startUtc -and $_.path -ieq $row.path})
        if($known.Count){$known[0].lastObservedUtc=$row.observedUtc;continue}
        $parents=@($Run.processIdentities|Where-Object{$_.id -eq $row.parentId -and $_.startUtc -eq $row.parentStartUtc -and $_.startUtc -le $row.startUtc})
        $relation=if(-not $Run.gameObserved){'FIRST_ROOT'}elseif($parents.Count -eq 1){'OBSERVED_CHILD'}elseif($row.parentStatus -ceq 'OBSERVED' -and $row.startUtc -gt $Run.firstObservedUtc){'ADDITIONAL_ROOT'}else{'RELATION_UNVERIFIED'}
        $entry=[pscustomobject]@{id=$row.id;startUtc=$row.startUtc;path=$row.path;parentId=$row.parentId;parentStartUtc=$row.parentStartUtc;parentStatus=$row.parentStatus;relation=$relation;firstObservedUtc=$row.observedUtc;lastObservedUtc=$row.observedUtc;afterExit=[bool]$AfterExit}
        $Run.processIdentities.Add($entry)
        if(-not $Run.gameObserved){
            $Run.gameObserved=$true;$Run.firstRootIdentityVerified=$true;$Run.processId=$row.id;$Run.processStartUtc=$row.startUtc;$Run.firstObservedUtc=$row.observedUtc
            $Run.launchesObserved=1;$Run.launchAssessment='ONE_ROOT_OBSERVED'
            if ($Run.ContainsKey('rootEvidence')) {
                # Record the verified root immediately. A later identity failure or
                # interrupted session need not invent a successful Test summary.
                $context=$Run.rootEvidence
                $context.witness=[pscustomobject]@{schema='HF1TW.ObservedRoot/1';binding=$context.binding;processId=$entry.id;processStartUtc=$entry.startUtc.ToString('o');path=$entry.path;expectedPath=$ExpectedExecutable;relation=$relation}
                try { Write-NewJson $context.path $context.witness }
                catch {
                    $Run.rootEvidenceExportFailure=Format-HfFailure $_ 'VerifiedRootExport'
                    Write-FontControlFailure $_ 'VerifiedRootExport'
                }
            }
        }elseif($relation -ceq 'ADDITIONAL_ROOT'){$Run.launchesObserved++;$Run.launchAssessment='MULTIPLE_ROOTS_OBSERVED'}
        elseif($relation -ceq 'RELATION_UNVERIFIED'){$Run.launchAssessment='UNVERIFIED'}
    }
    if ($Run.launchesObserved -gt 1) { $Run.launchAssessment='MULTIPLE_ROOTS_OBSERVED' }
    elseif ($Run.ContainsKey('processObservationFailures')) { $Run.launchAssessment='UNVERIFIED' }
    $count=$observed.Count+$omittedAlive
    if ($AfterExit -and $count) {
        $Run.allProcessesExited=$false;$Run.processIdentityVerified=$false
        throw 'ControlLaunchAfterExit'
    }
    return $count
}

# Wait for an independently started game and the subsequent quiet exit interval. Preserve
# timeout and identity failures, then dispose every observation lease.
function Wait-FontSingleManualLaunch {
    param([string]$GameRoot,[hashtable]$Run,[string]$ExpectedExecutable=(Join-Path $GameRoot 'HouseFlipper.exe'),
          [ValidateRange(0.1,300)][double]$LaunchTimeoutSeconds=300,[ValidateRange(0.1,14400)][double]$SessionTimeoutSeconds=14400,
          [ValidateRange(10,1000)][int]$PollMilliseconds=1000,[ValidateRange(20,5000)][int]$ExitQuietMilliseconds=2000,[string[]]$Instructions)
    foreach($line in $Instructions){Write-Information $line -InformationAction Continue}
    $Run.normalExitConfirmed='USER_REPORT_REQUIRED';$Run.allProcessesExited=$false;$Run.processIdentityVerified=$false
    $Run.firstRootIdentityVerified=$false;$Run.firstRootExit=$null
    $Run.processIdentities=[Collections.Generic.List[object]]::new();$Run.launchAssessment='NOT_OBSERVED'
    $Run.observationBoundary='PID/start/path/parent observations at bounded polling intervals; unobserved short-lived processes are not excluded.'
    # The launch deadline, session deadline and quiet exit interval measure different events.
    # Retain verified handles across short observation gaps.
    $clock=[Diagnostics.Stopwatch]::StartNew();$emptySince=$null;$emptySamples=0;$launchAt=$null;$processLeases=@{}
    try{
    while($true){
        $count=Read-GameProcessGeneration $Run ([IO.Path]::GetFullPath($ExpectedExecutable)) -ProcessLeases $processLeases
        if($Run.gameObserved -and $null -eq $launchAt){$launchAt=$clock.Elapsed.TotalSeconds}
        if($count){$emptySince=$null;$emptySamples=0}
        elseif($Run.gameObserved -or $Run.ContainsKey('processObservationFailures')){
            $emptySamples++
            if($null -eq $emptySince){$emptySince=$clock.Elapsed.TotalMilliseconds}
            if($clock.Elapsed.TotalMilliseconds-$emptySince -ge $ExitQuietMilliseconds){break}
        }
        if(-not $Run.gameObserved -and $clock.Elapsed.TotalSeconds -ge $LaunchTimeoutSeconds){throw 'ControlLaunchNotObserved'}
        if($null -ne $launchAt -and $clock.Elapsed.TotalSeconds-$launchAt -ge $SessionTimeoutSeconds){throw 'ControlSessionTimeout'}
        Start-Sleep -Milliseconds $PollMilliseconds
    }
    $Run.allProcessesExited=$true;$Run.processExitedUtc=[DateTime]::UtcNow
    $Run.exitEvidence=[pscustomobject]@{source='FreshEmptyEnumerationsAndRetainedHandles';samples=$emptySamples;quietMilliseconds=[long]($clock.Elapsed.TotalMilliseconds-$emptySince);unseenShortLivedProcesses='UNKNOWN'}
    if($Run.launchesObserved -gt 1){throw 'ControlAdditionalLaunch'}
    if ($Run.ContainsKey('processObservationFailures')) { throw 'ControlProcessIdentity' }
    if($Run.launchAssessment -cne 'ONE_ROOT_OBSERVED'){throw 'ControlLaunchMultiplicityUnverified'}
    $Run.processIdentityVerified=$true
    } catch {
        if ($Run.ContainsKey('processObservationFailures')) {
            if ($Run.launchesObserved -le 1) { $Run.launchAssessment='UNVERIFIED' }
            $first=$Run.processObservationFailures[0]
            $fault=[InvalidOperationException]::new('ControlProcessIdentity',$_.Exception)
            $fault.Data['firstPID']=$first.id
            $fault.Data['firstObservation']=$first.identityError
            $fault.Data['monitorOutcome']=$_.Exception.Message
            $fault.Data['expectedExecutable']=$ExpectedExecutable
            $fault.Data['observationFailures']=$Run.processObservationFailures.Count
            $fault.Data['launchAssessment']=$Run.launchAssessment
            if ($Run.firstRootIdentityVerified) {
                $fault.Data['verifiedRootPID']=$Run.processId
                $fault.Data['verifiedRootStartUtc']=$Run.processStartUtc.ToString('o')
                $fault.Data['verifiedRootExit']=$Run.firstRootExit|ConvertTo-Json -Compress
            }
            if ($Run.ContainsKey('unverifiedPidReadbacks')) {
                $fault.Data['independentPidReadbacks']=$Run.unverifiedPidReadbacks|ConvertTo-Json -Depth 4 -Compress
            }
            throw $fault
        }
        throw
    } finally { foreach($process in $processLeases.Values){ Close-FontObservedProcess $process $Run } }
    if ($Run.ContainsKey('rootEvidenceExportFailure')) { throw ('ControlProcessEvidenceExportFailed: '+$Run.rootEvidenceExportFailure) }
    if ($Run.ContainsKey('observationCleanupFailures')) { throw ('ControlProcessCleanupFailure: '+($Run.observationCleanupFailures -join ' | ')) }
}

