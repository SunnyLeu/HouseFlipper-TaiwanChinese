# Local engineering transaction for a verified, already installed module.
# The original and temporary receipts identify separate owners of the same paths.
# Only these module destinations can be written. No shared loader is installed.
function Get-CoreFileSha {
    param([string]$Path,[object]$Scope)
    Assert-NoReparsePath $Path
    if ([IO.Directory]::Exists($Path)) { throw ("CoreFileExpected: "+$Path+" observed=directory") }
    if (-not [IO.File]::Exists($Path)) { return $null }
    return Get-DeploymentSha256 $Path $Scope
}

# Release only the file about to be atomically replaced; all large, unaffected
# official references and payloads retain their validation leases for this phase.
function Close-CoreFileLease {
    param([string]$Path,[object]$Scope)
    if ($Scope.Files.ContainsKey($Path)) {
        $Scope.Files[$Path].stream.Dispose()
        [void]$Scope.Files.Remove($Path)
    }
}

# Derive both directions from the authenticated package and the original receipt.
# A candidate-only destination must originally be absent. Recovery obtains the
# original receipt from the backup, never from the current installation.
function Get-CoreInstallationPlan {
    param([string]$RunRoot,[string]$GameRoot,[string]$EntryPath,[string]$IdentitySha256,[object]$Identity,[object]$Manifest,[bool]$Recovery)
    $root=Resolve-SafeDestination $RunRoot 'persistent'
    $package=Resolve-SafeDestination $RunRoot 'package'
    $target=Resolve-SafeDestination $GameRoot $script:ReceiptRelative
    $original=if ($Recovery) { Resolve-SafeDestination $root ('original/'+$script:ReceiptRelative) } else { $target }
    $receiptSha=Get-CoreFileSha $original $null
    if ($receiptSha -cne $Identity.hostBinding.receiptSha256) {
        throw ("CoreOriginalReceiptIdentity: path="+$original+" expected="+$Identity.hostBinding.receiptSha256+" observed="+$receiptSha)
    }
    $expected=@(Get-PackageDestination $Manifest)
    $owned=@{}
    if($receiptSha){
        $receipt=Read-HfStrictJson $original
        if ($receipt.owner -cne $script:ModuleOwner -or $receipt.schema -cne 'HF1TW.Ownership/3' -or $receipt.phase -cne 'Complete' -or
            $receipt.manifestSha256 -cne $Identity.hostBinding.originalManifestSha256 -or $receipt.sharedLoaderPolicy -cne 'NeverRemove') {
            throw ("Original receipt mismatch: path="+$original+" observed="+($receipt|ConvertTo-Json -Depth 8 -Compress))
        }
        foreach($row in $receipt.files){
            if($row.destination -cnotin $expected -or $owned.ContainsKey($row.destination) -or $row.sha256 -cnotmatch '^[0-9a-f]{64}$'){
                throw ('Unexpected original receipt destination: '+$row.destination)
            }
            $owned.Add($row.destination,$row.sha256)
        }
        if(-not $owned.Count){throw 'Original module receipt is empty'}
    }
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($loader in $Identity.hostBinding.sharedLoaderFiles) {
        $absentMarker=$loader.path -ceq '.doorstop_version' -and $null -eq $loader.sha256
        if (-not $seen.Add($loader.path) -or (-not $absentMarker -and $loader.sha256 -cnotmatch '^[0-9a-f]{64}$') -or
            $loader.path -cnotmatch '^(BepInEx/core/[A-Za-z0-9._-]+\.dll|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$') {
            throw ("CoreHostBindingInvalid: observed="+($loader|ConvertTo-Json -Compress))
        }
    }
    if($seen.Count -and -not $seen.SetEquals([string[]]@($Manifest.sharedLoaderFiles.destination))){
        throw ('Incomplete borrowed loader binding: expected='+($Manifest.sharedLoaderFiles.destination -join ', ')+' observed='+($Identity.hostBinding.sharedLoaderFiles.path -join ', '))
    }
    # A fully absent loader can be staged from this run's verified player
    # material. The journal owns those creations only; pre-existing files are
    # observed separately and are never acquired by this transaction.
    $initial=[ordered]@{}
    $initial[$script:ReceiptRelative]=$receiptSha
    $rows=@(foreach ($file in $Manifest.moduleFiles) {
        $initial[$file.destination]=$owned[$file.destination]
        $payload=$file
        [pscustomobject]@{destination=$file.destination;sha256=$payload.sha256;source=(Resolve-SafeDestination $package $payload.source)}
    })
    $temporaryLoader=@()
    if($seen.Count -eq 0){
        foreach($file in $Manifest.sharedLoaderFiles){
            $initial[$file.destination]=$null
            $temporaryLoader += [pscustomobject]@{destination=$file.destination;sha256=$file.sha256;source=(Resolve-SafeDestination $package ('loader/'+$file.destination))}
        }
    }
    $binding=Get-ByteSha256 ([Text.UTF8Encoding]::new($false).GetBytes(($RunRoot+'|'+$GameRoot+'|'+$IdentitySha256+'|'+(Get-Sha256 $EntryPath))))
    $claim=[ordered]@{schema='HF1TW.Ownership/3';owner=$script:ModuleOwner;phase='Installing';manifestSha256=$Identity.manifestSha256;sharedLoaderPolicy='NeverRemove';engineeringTransaction=$binding;originalReceiptSha256=$receiptSha;files=@($rows|Select-Object destination,sha256)}
    $claimBytes=[Text.UTF8Encoding]::new($false).GetBytes(($claim|ConvertTo-Json -Depth 8 -Compress))
    $claim.phase='Complete'
    $completeBytes=[Text.UTF8Encoding]::new($false).GetBytes(($claim|ConvertTo-Json -Depth 8 -Compress))
    $claimPath=Resolve-SafeDestination $root 'claim.json'
    $completePath=Resolve-SafeDestination $root 'candidate.json'
    $originalReceipt=Resolve-SafeDestination $root ('original/'+$script:ReceiptRelative)
    $stagingSha=Get-ByteSha256 $claimBytes
    $steps=@([pscustomobject]@{destination=$script:ReceiptRelative;before=$receiptSha;after=$stagingSha;backup=$originalReceipt;source=$claimPath})
    foreach ($row in (@($temporaryLoader)+@($rows|Sort-Object {$_.destination.EndsWith('/HF1TW.Plugin.dll')}))) {
        if ($initial[$row.destination] -cne $row.sha256) {
            $steps+=[pscustomobject]@{destination=$row.destination;before=$initial[$row.destination];after=$row.sha256;backup=(Resolve-SafeDestination $root ('original/'+$row.destination));source=$row.source}
        }
    }
    $steps+=[pscustomobject]@{destination=$script:ReceiptRelative;before=$stagingSha;after=(Get-ByteSha256 $completeBytes);backup=$claimPath;source=$completePath}
    return [pscustomobject]@{root=$root;game=$GameRoot;initial=$initial;steps=$steps;binding=$binding;claim=$claimBytes;complete=$completeBytes;state=(Resolve-SafeDestination $root 'state.json');stage=(Resolve-SafeDestination $GameRoot ('.hf1tw-'+$binding+'.tmp'))}
}

# Ensure every original byte can be recovered, including the unmodified receipt.
# Backups and candidate receipts are written and read back before the first write.
function Initialize-CoreInstallation {
    param([object]$Plan,[object]$Guard,[object]$Scope)
    if ([IO.Directory]::Exists($Plan.root)) { throw ("CoreExistingTransaction: "+$Plan.root) }
    Assert-TranslationProtection $Guard $Scope
    [void][IO.Directory]::CreateDirectory($Plan.root)
    foreach ($destination in $Plan.initial.Keys) {
        $from=Resolve-SafeDestination $Plan.game $destination
        $observed=Get-CoreFileSha $from $Scope
        if ($observed -cne $Plan.initial[$destination]) { throw ("CoreOriginalContent: "+$from+" expected="+$Plan.initial[$destination]+" observed="+$observed) }
        if ($null -ne $observed) {
            $backup=Resolve-SafeDestination $Plan.root ('original/'+$destination)
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($backup))
            [IO.File]::Copy($from,$backup,$false)
        }
    }
    [IO.File]::WriteAllBytes((Resolve-SafeDestination $Plan.root 'claim.json'),$Plan.claim)
    [IO.File]::WriteAllBytes((Resolve-SafeDestination $Plan.root 'candidate.json'),$Plan.complete)
    $state=[pscustomobject]@{schema='HF1TW.CoreInstallation/1';binding=$Plan.binding;baselineSha256=(Get-ByteSha256 ([Text.UTF8Encoding]::new($false).GetBytes(($Guard.record|ConvertTo-Json -Depth 12 -Compress))));cursor=0;pending='None';status='Prepared'}
    Assert-CoreBackup $Plan $Scope
    if ([IO.File]::Exists($Plan.stage)) { throw ("CoreStagingFileAlreadyExists: "+$Plan.stage) }
    Write-TranslationPreferenceState $Plan.state $state
    return $state
}

# Check the authority of each source for forward and reverse transitions.
function Assert-CoreBackup {
    param([object]$Plan,[object]$Scope)
    foreach ($destination in $Plan.initial.Keys) {
        $backup=Resolve-SafeDestination $Plan.root ('original/'+$destination)
        $observed=Get-CoreFileSha $backup $Scope
        if ($observed -cne $Plan.initial[$destination]) { throw ("CoreBackupDrift: "+$backup+" expected="+$Plan.initial[$destination]+" observed="+$observed) }
    }
    foreach ($step in $Plan.steps) {
        $observed=Get-CoreFileSha $step.source $Scope
        if ($observed -cne $step.after) { throw ("CoreCandidateDrift: "+$step.source+" expected="+$step.after+" observed="+$observed) }
    }
}

# The cursor describes the current transaction paths; only the single journaled
# in-flight atomic replacement can legally be on either side of its transition.
function Get-CoreObservedCursor {
    param([object]$Plan,[object]$State,[object]$Scope,[object]$Inventory)
    if ($State.schema -cne 'HF1TW.CoreInstallation/1' -or $State.binding -cne $Plan.binding -or $State.cursor -lt 0 -or
        $State.cursor -gt $Plan.steps.Count -or $State.status -cnotin @('Prepared','Installed','Restored') -or
        ($State.status -ceq 'Restored' -and ($State.cursor -ne 0 -or $State.pending -cne 'None')) -or $State.pending -cnotin @('None','Install','Restore') -or
        ($State.pending -ceq 'Install' -and $State.cursor -eq $Plan.steps.Count) -or ($State.pending -ceq 'Restore' -and $State.cursor -eq 0)) {
        throw ("CoreTransactionIdentity: "+$Plan.state+" observed="+($State|ConvertTo-Json -Compress))
    }
    $expected=@{}
    foreach ($key in $Plan.initial.Keys) { $expected[$key]=$Plan.initial[$key] }
    for ($i=0;$i -lt $State.cursor;$i++) { $s=$Plan.steps[$i];$expected[$s.destination]=$s.after }
    $pending=$null;$observedCursor=$State.cursor
    if ($State.pending -ceq 'Install') { $pending=$Plan.steps[$State.cursor];$alternate=$pending.after;$next=$State.cursor+1 }
    if ($State.pending -ceq 'Restore') { $pending=$Plan.steps[$State.cursor-1];$alternate=$pending.before;$next=$State.cursor-1 }
    foreach ($key in @($expected.Keys | Sort-Object)) {
        $path=Resolve-SafeDestination $Plan.game $key
        $observed=Get-CoreFileSha $path $Scope
        if ($null -ne $Inventory) { $Inventory.Add([pscustomobject]@{path=$key;sha256=$observed}) }
        if ($observed -ceq $expected[$key]) { continue }
        if ($null -ne $pending -and $key -ceq $pending.destination -and $observed -ceq $alternate) { $observedCursor=$next;continue }
        throw ("CoreDestinationDrift: "+$path+" cursor="+$State.cursor+" expected="+$expected[$key]+" observed="+$observed)
    }
    return $observedCursor
}

# Apply a single exact file transition. The staging file is on the same game
# volume. Unknown staged bytes remain in place for diagnosis after interruption.
function Write-CoreDestination {
    param([object]$Plan,[object]$Step,[bool]$Forward,[object]$Guard,[object]$Scope)
    Assert-TranslationProtection $Guard $Scope
    $target=Resolve-SafeDestination $Plan.game $Step.destination
    $source=if ($Forward) { $Step.source } else { $Step.backup }
    $before=if ($Forward) { $Step.before } else { $Step.after }
    $after=if ($Forward) { $Step.after } else { $Step.before }
    $observed=Get-CoreFileSha $target $Scope
    if ($observed -cne $before) { throw ("CoreWriteConflict: "+$target+" expected="+$before+" observed="+$observed) }
    $observedId=if ($null -ne $observed) { $Scope.Files[$target].identity }
    if ($null -eq $after) {
        Assert-TranslationProtection $Guard $Scope
        Close-CoreFileLease $target $Scope
        Invoke-VerifiedDestinationRemoval $target $observedId $before
    } else {
        Assert-NoReparsePath $Plan.stage
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy($source,$Plan.stage,$false)
        if ((Get-Sha256 $Plan.stage) -cne $after) { throw ("CoreStagedCopyMismatch: "+$Plan.stage+" source="+$source) }
        Assert-TranslationProtection $Guard $Scope
        Close-CoreFileLease $target $Scope
        $observed=Get-CoreFileSha $target $null
        if ($observed -cne $before) { throw ("CoreAtomicTargetConflict: "+$target+" expected="+$before+" observed="+$observed) }
        if ($null -eq $before) { [IO.File]::Move($Plan.stage,$target,$false) }
        else { [IO.File]::Replace($Plan.stage,$target,[NullString]::Value) }
    }
    $actual=Get-CoreFileSha $target $Scope
    if ($actual -cne $after) { throw ("CoreDestinationReadback: "+$target+" expected="+$after+" observed="+$actual) }
}

# An interrupted replacement can leave only the bytes named by the recorded
# direction and cursor. Validate it in the preview before restoring preferences.
function Get-CoreStagedDigest {
    param([object]$Plan,[object]$State)
    $staged=Get-CoreFileSha $Plan.stage $null
    if ($null -eq $staged) { return $null }
    $expected=if ($State.pending -ceq 'Install') { $Plan.steps[$State.cursor].after } elseif ($State.pending -ceq 'Restore') { $Plan.steps[$State.cursor-1].before }
    if ($null -eq $expected -or $staged -cne $expected) { throw ("CoreUnknownStagingFile: "+$Plan.stage+" expected="+$expected+" observed="+$staged) }
    return $staged
}

# Persist intent before mutation, then atomically advance after readback. Recovery
# resumes exactly this transaction and rolls back in the inverse installation order.
function Invoke-CoreTransition {
    param([object]$Plan,[object]$State,[object]$Guard,[object]$Scope,[bool]$Forward)
    Assert-TranslationProtection $Guard $Scope
    Assert-CoreBackup $Plan $Scope
    $cursor=Get-CoreObservedCursor $Plan $State $Scope
    if ($State.baselineSha256 -cne (Get-ByteSha256 ([Text.UTF8Encoding]::new($false).GetBytes(($Guard.record|ConvertTo-Json -Depth 12 -Compress))))) { throw 'CoreOriginalProtectionRecordChanged' }
    $staged=Get-CoreStagedDigest $Plan $State
    if ($staged) { [IO.File]::Delete($Plan.stage) }
    if ($State.pending -cne 'None' -or $State.cursor -ne $cursor) {
        # Reconcile the last atomic write against the disk before checking the
        # next journal boundary. No game or preference write occurs here.
        $State.cursor=$cursor;$State.pending='None'
        Write-TranslationPreferenceState $Plan.state $State
    }
    $end=if ($Forward) { $Plan.steps.Count } else { 0 }
    while ($State.cursor -ne $end) {
        Assert-TranslationProtection $Guard $Scope
        [void](Get-CoreObservedCursor $Plan $State $Scope)
        $index=if ($Forward) { $State.cursor } else { $State.cursor-1 }
        $State.pending=if ($Forward) { 'Install' } else { 'Restore' }
        Write-TranslationPreferenceState $Plan.state $State
        Write-CoreDestination $Plan $Plan.steps[$index] $Forward $Guard $Scope
        $State.cursor=if ($Forward) { $index+1 } else { $index }
        $State.pending='None'
        Write-TranslationPreferenceState $Plan.state $State
    }
    $State.status=if ($Forward) { 'Installed' } else { 'Restored' }
    Write-TranslationPreferenceState $Plan.state $State
    [void](Get-CoreObservedCursor $Plan $State $Scope)
}

# Exercise the same reverse plan validation as Recovery, including the actual
# Complete receipt on disk and every retained original payload or original absence.
function Assert-CoreRestorePreview {
    param([object]$Plan,[object]$State,[object]$Guard,[object]$Scope)
    Assert-TranslationProtection $Guard $Scope
    Assert-CoreBackup $Plan $Scope
    $cursor=Get-CoreObservedCursor $Plan $State $Scope
    if ($State.status -cne 'Installed' -or $State.pending -cne 'None' -or $cursor -ne $Plan.steps.Count) { throw ("CoreRestorePreviewNotInstalled: cursor="+$cursor+" state="+$State.status) }
    $receipt=Read-HfStrictJson (Resolve-SafeDestination $Plan.game $script:ReceiptRelative)
    if ($receipt.phase -cne 'Complete' -or $receipt.engineeringTransaction -cne $Plan.binding) { throw ("CoreRestorePreviewReceiptMismatch: "+$Plan.binding) }
}

# Check the live journal against the in-memory plan. The original protected
# inventory is authenticated before preference restoration as well as file rollback.
function Assert-CoreJournal {
    param([object]$Plan,[object]$State,[object]$Guard)
    $disk=Read-HfStrictJson $Plan.state
    $expected=$State|ConvertTo-Json -Depth 12 -Compress
    $observed=$disk|ConvertTo-Json -Depth 12 -Compress
    $original=Get-ByteSha256 ([Text.Encoding]::UTF8.GetBytes(($Guard.record|ConvertTo-Json -Depth 12 -Compress)))
    if ($expected -cne $observed -or $disk.baselineSha256 -cne $original) {
        throw ("CoreJournalDrift: path="+$Plan.state+" original="+$original+" expected="+$expected+" observed="+$observed)
    }
}

# Called at mutation boundaries after the stable pair. The journal advances only
# through the existing write-ahead transaction; the preference may change only
# from its authorized session bytes back to its recorded original.
function Assert-CoreRestoreOwner {
    param([object]$Guard,[object]$Scope)
    $claim=$Guard.restoreClaim
    Assert-CoreJournal $claim.plan $claim.state $Guard
    Assert-CoreBackup $claim.plan $Scope
    [void](Get-CoreObservedCursor $claim.plan $claim.state $Scope)
    $prefJournal=Get-CoreFileSha (Get-TranslationPreferenceStatePath $Guard.record.runRoot) $null
    if ($prefJournal -cne $claim.preferenceStateSha256) {
        throw ("CorePreferenceJournalDrift: expected="+$claim.preferenceStateSha256+" observed="+$prefJournal)
    }
    $pref=Read-TranslationPreferenceObservation $claim.preferencePath
    if ($pref.sha256 -cne $claim.preferenceSha256) {
        throw ("CorePreferenceBoundaryDrift: "+$claim.preferencePath+" expected="+$claim.preferenceSha256+" observed="+$pref.sha256)
    }
}

# Return one independent point-in-time observation. Game-only leases can be
# reused only within this ready phase. Steam updates provide no file evidence.
function Get-CoreRestoreObservation {
    param([object]$Plan,[object]$State,[object]$Guard,[object]$Scope)
    $game=Read-GameObservation $Plan.game $Scope
    if ($game.Running -or $game.BuildId -cne $Guard.buildId) {
        throw ("TranslationUnsafeObservation: expectedNoProcess=true expectedBuild="+$Guard.buildId+" observed="+($game|ConvertTo-Json -Depth 8 -Compress))
    }
    if ($game.Updating) {
        return [pscustomobject]@{ready=$false;reason='SteamUpdating';steam=$game.ManifestSha256;game=$game;signature=$null}
    }
    Assert-TranslationProtection $Guard $Scope $game -ObserveNewPhase
    Assert-CoreJournal $Plan $State $Guard
    Assert-CoreBackup $Plan $Scope
    $files=[Collections.Generic.List[object]]::new()
    $cursor=Get-CoreObservedCursor $Plan $State $Scope $files
    $run=$Guard.record.runRoot
    $prefPath=Get-TranslationPreferencePath
    $prefState=Get-TranslationPreferenceStatePath $run
    $prefStateSha=$null
    if ([IO.File]::Exists($prefState)) {
        $prefStateSha=Get-Sha256 $prefState
        $evidence=Get-TranslationPreferenceRecoveryEvidence $run $Guard.record.controlSha256 $Guard.entryPath $Plan.game $Scope $Guard.rootEvidence
        $prefSha=$evidence.sha256
    } elseif ($State.status -cne 'Prepared' -or $cursor -ne 0) {
        throw ("CorePreferenceJournalMissing: "+$prefState+" status="+$State.status+" cursor="+$cursor)
    } else { $prefSha=(Read-TranslationPreferenceObservation $prefPath).sha256 }
    # Protection validation above proved these actual inventories equal to the original;
    # exclude observation timestamps and include actual owned path hashes and absences.
    $details=[ordered]@{steam=$game.ManifestSha256;build=$game.BuildId;official=$game.Hashes;protected=$State.baselineSha256;transaction=$State.binding;journal=$State;cursor=$cursor;owned=$files.ToArray();staged=(Get-CoreStagedDigest $Plan $State);prefState=$prefStateSha;preference=$prefSha}
    # A lengthy first verification can straddle a Steam change. Do not count a
    # torn observation as a ready sample. Unchanged official bytes use held leases.
    $end=Read-GameObservation $Plan.game $Scope
    if ($end.Running -or $end.BuildId -cne $Guard.buildId) {
        throw ("TranslationUnsafeObservation: expectedNoProcess=true expectedBuild="+$Guard.buildId+" observed="+($end|ConvertTo-Json -Depth 8 -Compress))
    }
    if ($end.Updating -or $end.ManifestSha256 -cne $game.ManifestSha256) {
        return [pscustomobject]@{ready=$false;reason='SteamChangedDuringObservation';steam=$end.ManifestSha256;game=$end;signature=$null}
    }
    if (-not $end.BaselineAvailable) { throw ("CoreOfficialObservationDrift: "+($end|ConvertTo-Json -Depth 8 -Compress)) }
    $signature=Get-ByteSha256 ([Text.Encoding]::UTF8.GetBytes(($details|ConvertTo-Json -Depth 12 -Compress)))
    return [pscustomobject]@{ready=$true;reason='Ready';steam=$game.ManifestSha256;signature=$signature;details=$details;preferencePath=$prefPath;preferenceSha256=$prefSha}
}

# Two matching observations five seconds apart authorize one restore only.
# An updating library or a changed ready signature starts a new sequence.
function Wait-CoreRestoreStable {
    param([object]$Plan,[object]$State,[object]$Guard,[object]$Scope,[string]$Records,[double]$TimeoutSeconds=180,[int]$PollMilliseconds=5000)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $last=$null;$observation=$null;$attempt=0
    $log=Join-Path $Records 'restore-observations.jsonl'
    while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $attempt++
        try { $observation=Get-CoreRestoreObservation $Plan $State $Guard $Scope }
        catch {
            $first=$_
            Write-HfFailure $first 'CoreRestoreObservation' (Join-Path $Records 'restore-observation-failure.log')
            throw $first
        }
        $pair=$observation.ready -and $null -ne $last -and $last -ceq $observation.signature
        $reason=if (!$observation.ready) {$observation.reason} elseif ($pair) {'StablePair'} elseif ($last) {'ChangedSignature'} else {'FirstReady'}
        $row=[ordered]@{poll=$attempt;elapsedMs=$watch.ElapsedMilliseconds;reason=$reason;originalSteam=$Guard.steamSha256;observation=$observation}
        [IO.File]::AppendAllText($log,($row|ConvertTo-Json -Depth 14 -Compress)+[Environment]::NewLine)
        if ($pair -and $watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            $Guard.phaseManifestSha256=$observation.steam
            $Guard.restoreClaim=[pscustomobject]@{plan=$Plan;state=$State;preferenceStateSha256=$observation.details.prefState;preferencePath=$observation.preferencePath;preferenceSha256=$observation.preferenceSha256}
            return
        }
        $last=$observation.signature
        Write-Information ("[Stable] restore poll="+$attempt+" state="+$reason+" elapsedMs="+$watch.ElapsedMilliseconds) -InformationAction Continue
        $remaining=[Math]::Floor($TimeoutSeconds*1000-$watch.Elapsed.TotalMilliseconds)
        if ($remaining -lt $PollMilliseconds) {
            if ($remaining -gt 0) { Start-Sleep -Milliseconds ([int]$remaining) }
            break
        }
        Start-Sleep -Milliseconds $PollMilliseconds
    }
    $timeout=[TimeoutException]::new("CoreRestoreNotStable: no matching ready pair within "+$TimeoutSeconds+" seconds; log="+$log)
    $timeout.Data['lastObservation']=$observation|ConvertTo-Json -Depth 14 -Compress
    $timeout.Data['polls']=$attempt
    throw $timeout
}

# Run the named one-launch scenario through the existing entry, process monitor,
# evidence readers and validated return archive. Recovery never adopts a new
# ownership or preference baseline from current files.
function Invoke-ManualObservationControl {
    param([string]$Action,[string]$RunRoot,[string]$GameRoot,[string]$EntryPath,[string]$IdentitySha256,
          [object]$Identity,[object]$Manifest,[object]$Scope,[bool]$RecoveryAuthorized,[bool]$PreferencesAuthorized)
    $recovery=$Action -ceq 'Recovery'
    $plan=Get-CoreInstallationPlan $RunRoot $GameRoot $EntryPath $IdentitySha256 $Identity $Manifest $recovery
    $guard=Get-TranslationOriginalGuard $Action $RunRoot $GameRoot $EntryPath $IdentitySha256 $Identity $Manifest $Scope
    $rootPath=if ($recovery) { Resolve-SafeDestination $guard.originalRecords 'launch-1/verified-root.json' }
    $guard|Add-Member -NotePropertyName rootEvidence -NotePropertyValue @{binding=$plan.binding;path=$rootPath;witness=$null}
    if ($recovery) {
        $state=Read-HfStrictJson $plan.state
        if (-not $RecoveryAuthorized) {
            $preview=Get-CoreRestoreObservation $plan $state $guard $Scope
            if (-not $preview.ready) { throw ("TranslationUnsafeObservation: "+($preview|ConvertTo-Json -Depth 12 -Compress)) }
        }
    } else {
        [void](Read-TranslationPreferenceObservation (Get-TranslationPreferencePath))
        $initial=[pscustomobject]@{schema='HF1TW.CoreInstallation/1';binding=$plan.binding;cursor=0;pending='None';status='Prepared'}
        [void](Get-CoreObservedCursor $plan $initial $Scope)
    }
    if ($Action -ceq 'Preflight' -or ($recovery -and -not $RecoveryAuthorized)) {
        return [pscustomobject]@{status='PreflightReady';classification=$Identity.classification;gameWrites=0;preferenceWrites=0;plannedLaunches=1;visual='NOT_EXECUTED';identitySha256=$IdentitySha256;scenario='ManualObservation'}
    }
    $records=Resolve-SafeDestination $RunRoot ('records-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
    [void][IO.Directory]::CreateDirectory($records)
    Write-TranslationLocation ('Records: '+$records)
    $summary=[ordered]@{schema='HF1TW.TranslationControlResult/1';classification=$Identity.classification;scenario='ManualObservation';action=$Action;identitySha256=$IdentitySha256;records=$records;launches=@();monitor='NOT_EXECUTED';sessionEvidence='NOT_EXECUTED';restoreAssessment='NOT_STARTED';steamCloud='NOT_INSPECTED';removal='NOT_EXECUTED';preferences='NOT_PREPARED';normalExitConfirmed='USER_REPORT_REQUIRED';visual='VISUAL_UNVERIFIED';failure=$null;cleanupFailures=@()}
    $performance=[Collections.Generic.List[object]]::new()
    $phase=Measure-TransactionPhase 'CoreTransaction'
    $failure=$null;$lease=$null;$evidenceErrors=$null
    try {
        $lease=Open-TranslationPreferenceLease
        if (-not $recovery) {
            Write-NewJson (Join-Path $records 'protection.json') $guard.record
            $card=[IO.File]::ReadAllLines((Resolve-SafeDestination $RunRoot 'package/observation-plan.md'),[Text.UTF8Encoding]::new($false,$true))
            foreach ($line in $card) { Write-Output $line | Out-Host }
            $state=Initialize-CoreInstallation $plan $guard $Scope
            [void](Get-CoreObservedCursor $plan $state $Scope)
            Assert-TranslationProtection $guard $Scope
            [void](Initialize-PreferenceTransaction $RunRoot $IdentitySha256 $EntryPath $PreferencesAuthorized $guard $scope)
            $summary.preferences='ACTIVE'
            Invoke-CoreTransition $plan $state $guard $Scope $true
            Assert-CoreRestorePreview $plan $state $guard $Scope
            Write-NewJson (Join-Path $records 'restore-preview.json') ([pscustomobject]@{status='PASS';transaction=$plan.binding;observedReceipt=(Get-Sha256 (Resolve-SafeDestination $GameRoot $script:ReceiptRelative));restoreSteps=$plan.steps;originalState=$plan.initial;sharedLoaderAction='PreserveObserved';plannedLaunches=1})
            $record=Join-Path $records 'launch-1';[void][IO.Directory]::CreateDirectory($record)
            $evidenceErrors=[Collections.Generic.List[object]]::new()
            $beforeLogs=$null
            # Preserve the baseline independently of manual process observation.
            try{
                $beforeLogs=Get-HfSessionLogCapture $GameRoot $record Before $evidenceErrors
                Write-NewJson (Join-Path $record 'native-logs.before.json') $beforeLogs.sources
            }
            catch{$evidenceErrors.Add([pscustomobject]@{stage='CoreBeforeLogExport';error=$_})}
            Close-DeploymentValidationScope $Scope
            Complete-TranslationPhase $phase $performance $Scope
            $Scope=$null
            $phase=Measure-TransactionPhase 'CoreManualLaunchAndExit' 'OperatorWait'
            $guard.rootEvidence.path=Resolve-SafeDestination $record 'verified-root.json'
            $run=@{rootEvidence=$guard.rootEvidence;gameObserved=$false;launchesObserved=0;processId=$null;processStartUtc=$null;processExitedUtc=$null}
            $launchFailure=$null
            try {
                Wait-FontSingleManualLaunch -GameRoot $GameRoot -Run $run -LaunchTimeoutSeconds $Identity.launchTimeoutSeconds -Instructions @('Start the game manually from Steam when ready. Observe the approved plan and exit normally.')
                $summary.monitor='PASS'
            } catch {
                $launchFailure=$_;$summary.monitor='FAILED'
                $detail=Format-HfFailure $_ 'CoreManualLaunch'
                if ($null -eq $failure) { $failure=$_;$summary.failure=$detail } else { $summary.cleanupFailures+=$detail }
                $summary['monitorFailure']=$detail
                Write-HfFailure $_ 'CoreManualLaunch' (Join-Path $record 'failure-details.log')
            }
            Complete-TranslationPhase $phase $performance $null $(if ($launchFailure) { 'Failed' } else { 'Complete' })
            $phase=Measure-TransactionPhase 'CoreEvidenceAndRestore'
            $Scope=Open-DeploymentValidationScope $GameRoot (Resolve-SafeDestination $RunRoot 'package') 'CoreAfterExit'
            $summary.launches+= [pscustomobject]@{number=1;run=$run;record=$record}
            # Raw capture and optional readers are evidence duties. They do not
            # grant or revoke restore authority, which is evaluated below.
            try {
                Write-NewJson (Join-Path $record 'process.json') ([pscustomobject]@{run=$run;normalExitConfirmed='USER_REPORT_REQUIRED'})
            } catch {
                $detail=Format-HfFailure $_ 'CoreProcessExport'
                if ($null -eq $failure) { $failure=$_;$summary.failure=$detail } else { $summary.cleanupFailures+=$detail }
                Write-HfFailure $_ 'CoreProcessExport' (Join-Path $record 'evidence-failure.log')
            }
            $preferences=$null;$translation=$null;$font=$null
            try{
                $boundDirectory=if($beforeLogs){$beforeLogs.unityRoot}else{$null}
                $afterLogs=Get-HfSessionLogCapture $GameRoot $record After $evidenceErrors $boundDirectory
                $comparison=$null;$beforeSources=$null
                if($beforeLogs){$beforeSources=$beforeLogs.sources}
                $allSources=@($afterLogs.sources.Values)
                if($beforeSources){$allSources+=@($beforeSources.Values)}
                $complete=@($allSources|Where-Object status -ceq 'CAPTURED').Count
                $failedReaders=@()
                # Preference provenance is an independent BepInEx reader. A failure
                # in either feature reader or a Unity log cannot discard its result.
                if($afterLogs.sources.LogOutput.status -ceq 'CAPTURED'){
                    try{$preferences=Get-WorkshopPreferenceEvidence $afterLogs.loaderText $run}
                    catch{$failedReaders+='Preferences';$evidenceErrors.Add([pscustomobject]@{stage='CorePreferenceEvidence';error=$_})}
                    try{$translation=Get-TranslationLogEvidence $afterLogs.loaderText $run}
                    catch{$failedReaders+='Translation';$evidenceErrors.Add([pscustomobject]@{stage='CoreTranslationEvidence';error=$_})}
                    try{$font=Get-TaiwanFontLogEvidence $afterLogs.loaderText $run $afterLogs.sources.LogOutput.sourcePath}
                    catch{$failedReaders+='Font';$evidenceErrors.Add([pscustomobject]@{stage='CoreFontEvidence';error=$_})}
                }elseif($afterLogs.sources.LogOutput.status -ceq 'MISSING'){
                    try{throw ('No native session log available: '+$afterLogs.sources.LogOutput.sourcePath)}
                    catch{$evidenceErrors.Add([pscustomobject]@{stage='CoreSessionEvidence';error=$_})}
                }
                if($beforeLogs){
                    try{$comparison=Compare-HfSessionLog $beforeLogs $afterLogs $run}
                    catch{$failedReaders+='Comparison';$evidenceErrors.Add([pscustomobject]@{stage='CoreLogComparison';error=$_})}
                }
                $missing=@($allSources|Where-Object status -ceq 'MISSING').Count
                $failed=@($allSources|Where-Object status -ceq 'FAILED').Count
                $summary.sessionEvidence=if(-not $complete){
                    if($missing -eq 8){'MISSING'}else{'FAILED'}
                }elseif($complete -lt $allSources.Count -or $evidenceErrors.Count){'PARTIAL'}else{'CAPTURED'}
                $native=[pscustomobject]@{before=$beforeSources;after=$afterLogs.sources;comparison=$comparison}
                $summary['nativeLogEvidence']=[pscustomobject]@{status=$summary.sessionEvidence;captured=$complete;missing=$missing;failed=$failed;failedReaders=$failedReaders;changedDuringRead=@($allSources|Where-Object {$_.snapshot -and $_.snapshot.sourceChangedDuringRead}|ForEach-Object {$_.phase+' '+$_.sourcePath});record=$null;export='NOT_VERIFIED'}
                $bep=$afterLogs.sources.LogOutput.snapshot;$priorBep=if($beforeSources){$beforeSources.LogOutput.snapshot}else{$null}
                Write-NewJson (Join-Path $record 'session.json') ([pscustomobject]@{run=$run;translation=$translation;font=$font;preferences=$preferences;rawLogSha256=if($bep){$bep.sha256}else{$null};beforeLogSha256=if($priorBep){$priorBep.sha256}else{$null};nativeLogs=$native;status=$summary.sessionEvidence;failedReaders=$failedReaders;visual='VISUAL_UNVERIFIED'})
                $summary.nativeLogEvidence.record=Join-Path $record 'session.json'
                $summary.nativeLogEvidence.export='WRITTEN'
            }catch{
                $summary.sessionEvidence='FAILED'
                $evidenceErrors.Add([pscustomobject]@{stage='CoreSessionExport';error=$_})
            }
            # Preserve the normal session checkpoint. A diagnostic export failure
            # still permits the independent live ownership check in the restore path.
            if ($preferences -and $guard.rootEvidence.witness -and $summary.monitor -ceq 'PASS') {
                try {
                    $prefs=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
                    $current=Read-TranslationPreferenceObservation $prefs.preferencePath
                    if ($current.sha256 -cne $prefs.expectedCurrentSha256) {
                        $anchor=[pscustomobject]@{sha256=$prefs.initialSha256;fontId='jhenghei-ui';fontEnabled=$false;translationEnabled=$false}
                        $value=Read-HfStrictJson $prefs.preferencePath 2
                        $chain=Get-TranslationPreferenceSaveChain $anchor $current $value $preferences
                        if ($chain.trusted) { [void](Save-TranslationPreferenceCheckpoint $RunRoot $IdentitySha256 $EntryPath 'Observation' $preferences $PreferencesAuthorized) }
                    }
                } catch {
                    $detail=Format-HfFailure $_ 'CorePreferenceCheckpoint'
                    if ($null -eq $failure) { $failure=$_;$summary.failure=$detail } else { $summary.cleanupFailures+=$detail }
                    Write-HfFailure $_ 'CorePreferenceCheckpoint' (Join-Path $record 'evidence-failure.log')
                }
            }
        }
        $summary.restoreAssessment='CHECKING'
        Wait-CoreRestoreStable $plan $state $guard $Scope $records
        Assert-CoreBackup $plan $Scope
        if ([IO.File]::Exists((Get-TranslationPreferenceStatePath $RunRoot))) {
            $observation=Get-TranslationPreferenceRecoveryEvidence $RunRoot $IdentitySha256 $EntryPath $GameRoot $Scope $guard.rootEvidence
            Confirm-TranslationPreferenceRecoveryObservation $RunRoot $IdentitySha256 $EntryPath $observation $PreferencesAuthorized $guard
            Assert-TranslationProtection $guard $Scope
            [void](Get-CoreObservedCursor $plan $state $Scope)
            [void](Get-CoreStagedDigest $plan $state)
            [void](Restore-TranslationPreferenceTest $RunRoot $IdentitySha256 $EntryPath $PreferencesAuthorized $guard $scope)
            [void](Assert-TranslationPreferencesRestored $RunRoot $IdentitySha256 $EntryPath)
            $guard.restoreClaim.preferenceSha256=(Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath $Scope).beforeSha256
            $summary.preferences='RESTORED'
        }
        Invoke-CoreTransition $plan $state $guard $Scope $false
        Assert-TranslationProtection $guard $Scope
        $summary.removal='PASS';$summary.restoreAssessment='RESTORED'
        Write-NewJson (Join-Path $records 'after.json') ([pscustomobject]@{steam=[ordered]@{status='READY';manifestBytes=$(if($guard.steamSha256 -ceq $guard.phaseManifestSha256){'Unchanged'}else{'Changed'});originalSha256=$guard.steamSha256;observedSha256=$guard.phaseManifestSha256;buildId=$guard.buildId};official='PASS';sharedLoader='PASS';otherModules='PASS';persistent='RESTORED';preferences=$summary.preferences;protection=$guard.before;originalState=$plan.initial;state=$state;postRemovalLaunch='NOT_EXECUTED';steamCloud='NOT_INSPECTED'})
    } catch {
        $detail=Format-HfFailure $_ 'ManualObservationControl'
        if ($summary.restoreAssessment -ceq 'CHECKING') { $summary.restoreAssessment='BLOCKED';$summary['restoreFailure']=$detail }
        if ($null -eq $failure) { $failure=$_;$summary.failure=$detail } else { $summary.cleanupFailures+=$detail }
        Write-HfFailure $_ 'ManualObservationControl' (Join-Path $records 'failure-details.log')
    } finally {
        try {
            if ($lease) { $lease.Dispose() }
            if ($null -ne $Scope -and $Scope.Active) { Close-DeploymentValidationScope $Scope }
        } catch {
            $summary.cleanupFailures+=Format-HfFailure $_ 'CoreRelease'
            Write-HfFailure $_ 'CoreRelease' (Join-Path $records 'release-failure.log')
            if ($null -eq $failure) { $failure=$_;$summary.failure=Format-HfFailure $_ 'CoreRelease' }
        }
        # An actual install, monitor or recovery failure remains primary. Evidence
        # faults are still individually serialized and fail the evidence operation.
        foreach($item in $evidenceErrors){
            $detail=Format-HfFailure $item.error $item.stage
            if($null -eq $failure){$failure=$item.error;$summary.failure=$detail}else{$summary.cleanupFailures+=$detail}
            Write-HfFailure $item.error $item.stage (Join-Path $records 'evidence-failure.log')
        }
        try {
            Complete-TranslationPhase $phase $performance $Scope $(if ($failure) { 'Failed' } else { 'Complete' })
            Write-NewJson (Join-Path $records 'performance.json') ([pscustomobject]@{phases=$performance.ToArray()})
        } catch {
            $detail=Format-HfFailure $_ 'CorePerformanceExport';$summary.cleanupFailures+=$detail
            if ($null -eq $failure) { $failure=$_;$summary.failure=$detail }
            Write-HfFailure $_ 'CorePerformanceExport' (Join-Path $records 'export-failure.log')
        }
        try { Write-NewJson (Join-Path $records 'summary.json') ([pscustomobject]$summary) }
        catch {
            $detail=Format-HfFailure $_ 'CoreSummaryExport';$summary.cleanupFailures+=$detail
            if ($null -eq $failure) { $failure=$_;$summary.failure=$detail }
            Write-HfFailure $_ 'CoreSummaryExport' (Join-Path $records 'export-failure.log')
        }
        try {
            $archive=Export-TranslationReturn $records
            $indexPath=Join-Path $records 'archive-readback.json'
            $index=[ordered]@{status='PASS';operationOutcome=$(if ($failure) { 'FAILED' } else { 'COMPLETE' });archive=$archive;sha256=(Get-Sha256 $archive)}
            Write-NewJson $indexPath $index
            $written=Read-HfStrictJson $indexPath
            if($written.status -cne $index.status -or $written.operationOutcome -cne $index.operationOutcome -or
                $written.archive -cne $archive -or $written.sha256 -cne $index.sha256){
                throw ('Archive receipt readback mismatch: path='+$indexPath+' expected='+($index|ConvertTo-Json -Compress)+' observed='+($written|ConvertTo-Json -Compress))
            }
            Write-TranslationLocation ('Operation: '+$index.operationOutcome+'; verified return archive: '+$archive)
            Write-TranslationLocation ('Archive readback: '+$indexPath)
        } catch {
            if ($null -eq $failure) { $failure=$_ }
            Write-HfFailure $_ 'CoreEvidenceExport' (Join-Path $records 'export-failure.log')
            Write-TranslationLocation ('Return archive incomplete or unverified. Retain raw records: '+$records+'; retain transaction RunRoot: '+$RunRoot)
        }
    }
    if ($failure) { throw $failure }
    return [pscustomobject]$summary
}
