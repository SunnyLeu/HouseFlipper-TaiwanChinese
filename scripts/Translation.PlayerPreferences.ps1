# Engineering preference transaction. Production uninstall never calls this explicit test transaction.
# Locate the current user's workshop preference file. Reject an unavailable or relative profile
# root before planning any temporary preference transaction.
function Get-TranslationPreferencePath {
    $local=$env:LOCALAPPDATA
    if([string]::IsNullOrWhiteSpace($local) -or -not [IO.Path]::IsPathFullyQualified($local)){throw 'FormalPreferenceLocalDataUnavailable'}
    return [IO.Path]::GetFullPath((Join-Path $local 'HF1TW/preferences.json'))
}

# Return original existence, bytes and digest after validating the live preference schema. An
# absent file differs from a malformed or unreadable one.
function Read-TranslationPreferenceObservation {
    param([string]$Path)
    Assert-NoReparsePath $Path
    if(-not (Test-Path -LiteralPath $Path -ErrorAction Stop)){return [pscustomobject]@{exists=$false;bytes=[byte[]]@();sha256=$null}}
    $bytes=[IO.File]::ReadAllBytes($Path)
    $value=Read-HfStrictJson $Path 2
    $fields=@($value.PSObject.Properties.Name|Sort-Object)
    if(($fields -join '|') -cne 'fontEnabled|fontId|schemaVersion|translationEnabled' -or $value.schemaVersion.GetType().Name -cnotin @('Int32','Int64') -or $value.schemaVersion -ne 1 -or $value.translationEnabled -isnot [bool] -or $value.fontEnabled -isnot [bool] -or $value.fontId -isnot [string] -or [string]::IsNullOrWhiteSpace($value.fontId)){throw 'FormalPreferenceUnknownStructure'}
    $hash=Get-ByteSha256 $bytes
    if((Get-Sha256 $Path) -cne $hash){throw 'FormalPreferenceChangedDuringObservation'}
    return [pscustomobject]@{exists=$true;bytes=$bytes;sha256=$hash}
}

# Locate the journal inside this transaction's external run directory. Never derive its location
# from a path stored in player data.
function Get-TranslationPreferenceStatePath {
    param([string]$RunRoot)
    return Resolve-SafeDestination $RunRoot 'preferences-test/state.json'
}

# Atomically publish the preference journal and verify its readback. Preserve temporary-write
# failures without masking the original diagnostic.
function Write-TranslationPreferenceState {
    param([string]$Path,[object]$State,[object]$Guard)
    Assert-NoReparsePath $Path
    if ($Guard -and $Guard.restoreClaim) {
        $prior=Get-CoreFileSha $Path $null
        if ($prior -cne $Guard.restoreClaim.preferenceStateSha256) { throw ("CorePreferenceJournalDrift: path=$Path expected="+$Guard.restoreClaim.preferenceStateSha256+" observed="+$prior) }
    }
    $temporary=$Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    $bytes=[Text.UTF8Encoding]::new($false).GetBytes(($State|ConvertTo-Json -Depth 12))
    $stream=[IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
    [IO.File]::Move($temporary,$Path,$true)
    $written=Get-ByteSha256 $bytes
    if((Get-Sha256 $Path) -cne $written){throw 'FormalPreferenceStateReadback'}
    if ($Guard -and $Guard.restoreClaim) { $Guard.restoreClaim.preferenceStateSha256=$written }
}

# Check the journal's owner, entry, control, original bytes and checkpoint chain against this
# run. Refuse a journal from another installation or entry.
function Read-TranslationPreferenceState {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[object]$Scope)
    $statePath=Get-TranslationPreferenceStatePath $RunRoot
    $state=Read-HfStrictJson $statePath 12
    $path=Get-TranslationPreferencePath
    if($state.schema -cne 'HF1TW.PreferenceTest/1' -or $state.owner -cne $script:ModuleOwner -or $state.controlSha256 -cne $IdentitySha256 -or $state.entrySha256 -cne (Get-DeploymentSha256 $EntryPath $Scope) -or $state.preferencePath -cne $path -or $state.beforeExists -isnot [bool] -or $state.status -cnotin @('Prepared','Active','RestoreObserved','Restored')){throw 'FormalPreferenceTransactionIdentity'}
    $backup=Resolve-SafeDestination $RunRoot 'preferences-test/before.original.bin'
    if((Get-Sha256 $backup) -cne $state.backupSha256 -or ($state.beforeExists -and $state.beforeSha256 -cne $state.backupSha256)){throw 'FormalPreferenceBackupChanged'}
    if($state.PSObject.Properties.Name -contains 'checkpoints'){
        $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $priorSha=$state.initialSha256;$phaseIndex=0
        foreach($checkpoint in $state.checkpoints){
            if($checkpoint.phase -cnotin @('Observation') -or -not $seen.Add($checkpoint.phase) -or $checkpoint.controlSha256 -cne $IdentitySha256 -or $checkpoint.entrySha256 -cne $state.entrySha256 -or (Get-ByteSha256 ([Convert]::FromBase64String($checkpoint.bytesBase64))) -cne $checkpoint.sha256){throw 'FormalPreferenceCheckpointIdentity'}
            if($checkpoint.phase -cne @('Observation')[$phaseIndex] -or $checkpoint.previousSha256 -cne $priorSha){
                $causeError=[InvalidOperationException]::new('FormalPreferenceCheckpointChainBroken');$causeError.Data['checkpoint.phase']=$checkpoint.phase;$causeError.Data['expected.phase']=@('Observation')[$phaseIndex];$causeError.Data['expected.previousSha256']=$priorSha;$causeError.Data['observed.previousSha256']=$checkpoint.previousSha256;throw $causeError
            }
            $priorSha=$checkpoint.sha256;$phaseIndex++
        }
        $expected=if($state.checkpoints.Count){$state.checkpoints[-1].sha256}else{$state.initialSha256}
        if($state.expectedCurrentSha256 -cne $expected){throw 'FormalPreferenceCheckpointHead'}
    }
    return $state
}

# Acquire a per-user preference transaction lease without waiting for keyboard input. The caller
# releases it after the test or recovery attempt.
function Open-TranslationPreferenceLease {
    $name='Local\HF1TW.Workshop.Preferences.'+(Get-ByteSha256 ([Text.UTF8Encoding]::new($false).GetBytes((Get-TranslationPreferencePath).ToLowerInvariant())))
    $created=$false
    $lease=[Threading.Semaphore]::new(0,1,$name,[ref]$created)
    if(-not $created){$lease.Dispose();throw 'FormalPreferenceOtherControllerActive'}
    return $lease
}

# Apply a known preference image or restore original absence. Recheck observed content and host
# protection at replacement, preserving a concurrent player's changes.
function Write-PreferenceFile {
    param([string]$Path,[object]$Observed,[byte[]]$Bytes,[bool]$Present,[object]$Guard,[object]$Scope)
    $current=Read-TranslationPreferenceObservation $Path
    if($current.exists -ne $Observed.exists -or $current.sha256 -cne $Observed.sha256){throw 'FormalPreferenceObservationDrift'}
    # The controller binds this optional gate to its original installation.
    # Reobserve the game at the preference filesystem boundary as well.
    if ($Guard) { Assert-TranslationProtection $Guard $Scope }
    if($Present){
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path));Assert-NoReparsePath $Path
        $temporary=$Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
        try{
            $stream=[IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try{$stream.Write($Bytes,0,$Bytes.Length)}finally{$stream.Dispose()}
            if ($Guard) { Assert-TranslationProtection $Guard $Scope }
            $latest=Read-TranslationPreferenceObservation $Path
            if ($latest.exists -ne $Observed.exists -or $latest.sha256 -cne $Observed.sha256) {
                throw ("FormalPreferenceObservationDrift: path=$Path expected="+$Observed.sha256+" observed="+$latest.sha256)
            }
            if($Observed.exists){[IO.File]::Replace($temporary,$Path,[NullString]::Value)}else{[IO.File]::Move($temporary,$Path,$false)}
            if((Get-Sha256 $Path) -cne (Get-ByteSha256 $Bytes)){throw 'FormalPreferenceWriteReadback'}
        }catch{
            $primary=$_
            try{if(Test-Path -LiteralPath $temporary -ErrorAction Stop){Remove-Item -LiteralPath $temporary -Force -Confirm:$false -ErrorAction Stop}}
            catch{$primary.Exception.Data['PreferenceTemporaryCleanup']=Format-HfFailure $_ 'PreferenceTemporaryCleanup';Write-HfFailure $_ 'PreferenceTemporaryCleanup'}
            throw $primary
        }
    }elseif($Observed.exists){
        Remove-Item -LiteralPath $Path -Force -Confirm:$false -ErrorAction Stop
        if(Test-Path -LiteralPath $Path -ErrorAction Stop){throw 'FormalPreferenceAbsenceReadback'}
    }
}

# With explicit authorization, back up original bytes or absence and publish a journal before
# applying temporary defaults and verifying the new state.
function Initialize-PreferenceTransaction {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[bool]$Authorized,[object]$Guard,[object]$Scope)
    if(-not $Authorized){throw 'FormalPreferenceResetAndRestoreNotAuthorized'}
    $statePath=Get-TranslationPreferenceStatePath $RunRoot
    if(Test-Path -LiteralPath $statePath){throw 'FormalPreferenceExistingTransactionRequiresRecovery'}
    $path=Get-TranslationPreferencePath
    $before=Read-TranslationPreferenceObservation $path
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($statePath))
    $backup=Resolve-SafeDestination $RunRoot 'preferences-test/before.original.bin'
    [IO.File]::WriteAllBytes($backup,$before.bytes)
    $defaults=[Text.UTF8Encoding]::new($false).GetBytes('{"schemaVersion":1,"translationEnabled":false,"fontEnabled":false,"fontId":"jhenghei-ui"}'+"`n")
    $state=[pscustomobject]@{schema='HF1TW.PreferenceTest/1';owner=$script:ModuleOwner;controlSha256=$IdentitySha256;entrySha256=(Get-Sha256 $EntryPath);preferencePath=$path;beforeExists=$before.exists;beforeSha256=$before.sha256;backupSha256=(Get-Sha256 $backup);initialSha256=(Get-ByteSha256 $defaults);observedRestoreSha256=$null;status='Prepared';expectedCurrentSha256=(Get-ByteSha256 $defaults);checkpoints=@()}
    Write-TranslationPreferenceState $statePath $state
    [void](Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath)
    Write-PreferenceFile $path $before $defaults $true $Guard $Scope
    $state.status='Active';Write-TranslationPreferenceState $statePath $state
    return $state
}

# Compare process-bound saved events with the starting and final preference images. Return
# evidence of whether each change agrees with its action and resulting digest.
function Get-TranslationPreferenceSaveChain {
    param([object]$Previous,[object]$Current,[object]$Value,[AllowNull()][object]$RuntimeEvidence)
    $first=if($null -ne $RuntimeEvidence){$RuntimeEvidence.first}else{$null}
    $last=if($null -ne $RuntimeEvidence){$RuntimeEvidence.last}else{$null}
    $rows=@(if($null -ne $RuntimeEvidence){$RuntimeEvidence.current})
    $errors=@(if($null -ne $RuntimeEvidence){$RuntimeEvidence.errors})
    $anchored=$null -ne $first -and $first.bound -and $first.saved -and $first.sha256 -ceq $Previous.sha256 -and $first.fontId -ceq $Previous.fontId -and $first.translationEnabled -eq $Previous.translationEnabled -and $first.fontEnabled -eq $Previous.fontEnabled
    $exitKnown=$null -ne $last -and $last.bound -and $last.saved -and $last.sha256 -ceq $Current.sha256 -and $last.fontId -ceq $Value.fontId -and $last.translationEnabled -eq $Value.translationEnabled -and $last.fontEnabled -eq $Value.fontEnabled -and $errors.Count -eq 0
    $events=[Collections.Generic.List[object]]::new();$changes=0;$unknown=-not $anchored
    $reasons=[Collections.Generic.List[string]]::new()
    if(-not $anchored){$reasons.Add('InitialSavedStateDoesNotMatchTransactionCheckpoint')}
    if(-not $exitKnown){$reasons.Add('LastSavedStateDoesNotMatchCurrentBytesAndValuesOrLogErrors')}
    if($null -ne $first -and $RuntimeEvidence.PSObject.Properties.Name -contains 'states' -and @($RuntimeEvidence.states|Where-Object {-not $_.bound -and $_.line -ge $first.line}).Count){$unknown=$true;$reasons.Add('ForeignProcessStateInsideCurrentLogWindow')}
    for($index=1;$index -lt $rows.Count;$index++){
        $before=$rows[$index-1];$after=$rows[$index]
        $different=$before.sha256 -cne $after.sha256 -or $before.fontId -cne $after.fontId -or $before.translationEnabled -ne $after.translationEnabled -or $before.fontEnabled -ne $after.fontEnabled
        $stage=if($after.PSObject.Properties.Name -contains 'stage'){$after.stage}else{'unknown'}
        $kind='NoChange';$reason='SameValuesAndSha; duplicate notification or same-value action'
        if($different){
            $changes++
            $sameTranslation=$before.translationEnabled -eq $after.translationEnabled;$sameFont=$before.fontEnabled -eq $after.fontEnabled;$sameId=$before.fontId -ceq $after.fontId
            $shape=switch -CaseSensitive ($stage){
                'Selection' {$sameTranslation -and $sameFont -and $after.fontEnabled -and -not $sameId -and $after.fontId -cin @('jhenghei-ui','source-han-sans-tc','noto-sans-cjk-tc','genyo-gothic-tw','gensen-rounded-tw','jf-openhuninn','iansui')}
                'Translation' {-not $sameTranslation -and $sameFont -and $sameId}
                'Font' {$sameTranslation -and -not $sameFont -and $sameId}
                'Reset' {-not $after.translationEnabled -and -not $after.fontEnabled -and $after.fontId -ceq 'jhenghei-ui'}
                default {$false}
            }
            $sameProcess=$before.processId -eq $after.processId -and $before.processStartUtc -ceq $after.processStartUtc
            $controlled=$before.bound -and $after.bound -and $sameProcess -and $before.saved -and $after.saved -and $after.ui -ceq 'AdapterReady' -and $before.sha256 -cne $after.sha256 -and $shape
            $kind=if($controlled){if($stage -ceq 'Selection'){'ControlledFontSelection'}else{'Controlled'+$stage}}else{'UnknownChange'}
            $reason=if($controlled){'OriginalProcessSaved; stage-specific field changes and changed SHA verified'}else{'StageFieldShapeOrProcessOrSavedEvidenceMismatch'}
            if(-not $controlled){$unknown=$true;$reasons.Add('line='+$after.line+' stage='+$stage+' reason='+$reason)}
        }
        if(-not $after.bound -or -not $after.saved -or $before.processId -ne $after.processId -or $before.processStartUtc -cne $after.processStartUtc){$unknown=$true;$reasons.Add('line='+$after.line+' reason=UnsavedOrDifferentProcessGeneration')}
        $events.Add([pscustomobject]@{line=$after.line;stage=$stage;kind=$kind;reason=$reason;before=[pscustomobject]@{fontId=$before.fontId;sha256=$before.sha256;translationEnabled=$before.translationEnabled;fontEnabled=$before.fontEnabled;saved=$before.saved};after=[pscustomobject]@{fontId=$after.fontId;sha256=$after.sha256;translationEnabled=$after.translationEnabled;fontEnabled=$after.fontEnabled;saved=$after.saved}})
    }
    [pscustomobject]@{trusted=$anchored -and $exitKnown -and -not $unknown;anchored=$anchored;exitKnown=$exitKnown;unknownChange=$unknown;effectiveChanges=$changes;events=@($events.ToArray());reasons=@($reasons.ToArray());first=$first;last=$last;logErrors=$errors;boundary='Preference provenance only; independent authorization, receipt, process exit, Steam and removal safety still required'}
}

# Persist observed saved bytes only if the runtime event, process binding, values and digest
# agree. Otherwise leave the previous trusted checkpoint in force.
function Save-TranslationPreferenceCheckpoint {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[string]$Phase,[object]$RuntimeEvidence,[bool]$Authorized)
    if(-not $Authorized){throw 'FormalPreferenceCheckpointNotAuthorized'}
    if($Phase -cnotin @('Observation')){throw 'FormalPreferenceCheckpointPhase'}
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
    if($state.status -cne 'Active' -or $state.PSObject.Properties.Name -notcontains 'checkpoints' -or @($state.checkpoints|Where-Object phase -ceq $Phase).Count){throw 'FormalPreferenceCheckpointState'}
    $expectedPhase=@('Observation')[$state.checkpoints.Count]
    if($Phase -cne $expectedPhase){throw 'FormalPreferenceCheckpointOrder'}
    if($state.checkpoints.Count -and -not $state.checkpoints[-1].ready){throw 'FormalPreferencePreviousCheckpointNotReady'}
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    if(-not $current.exists){throw 'FormalPreferenceMissingDuringTest'}
    $value=Read-HfStrictJson $state.preferencePath 2
    $last=if($null -ne $RuntimeEvidence){$RuntimeEvidence.last}else{$null}
    $trusted=$null -ne $last -and $last.bound -and $last.saved -and $last.sha256 -ceq $current.sha256 -and $last.fontId -ceq $value.fontId -and $last.translationEnabled -eq $value.translationEnabled -and $last.fontEnabled -eq $value.fontEnabled -and $RuntimeEvidence.errors.Count -eq 0
    if(-not $trusted){
        $causeError=[InvalidOperationException]::new('FormalPreferenceUnobservedDriftOrSaveFailure')
        $causeError.Data['phase']=$Phase;$causeError.Data['path']=$state.preferencePath;$causeError.Data['expected.knownSha256']=$state.expectedCurrentSha256;$causeError.Data['observed.sha256']=$current.sha256
        $causeError.Data['runtime']=$RuntimeEvidence|ConvertTo-Json -Depth 8
        throw $causeError
    }
    $previous=$state.expectedCurrentSha256
    $checkpoint=[pscustomobject]@{phase=$Phase;controlSha256=$IdentitySha256;entrySha256=$state.entrySha256;exists=$true;bytesBase64=[Convert]::ToBase64String($current.bytes);sha256=$current.sha256;previousSha256=$previous;translationEnabled=$value.translationEnabled;fontEnabled=$value.fontEnabled;fontId=$value.fontId;runtimeSaved=$trusted;ready=$trusted;visual='VISUAL_UNVERIFIED'}
    $state.checkpoints=@($state.checkpoints)+@($checkpoint);$state.expectedCurrentSha256=$current.sha256
    Write-TranslationPreferenceState (Get-TranslationPreferenceStatePath $RunRoot) $state
    # The atomic ledger already contains the bytes if evidence export is interrupted.
    $bytesPath=Resolve-SafeDestination $RunRoot ('preferences-test/'+$Phase+'.original.bin')
    $stream=[IO.File]::Open($bytesPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($current.bytes,0,$current.bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
    if((Get-Sha256 $bytesPath) -cne $checkpoint.sha256){throw 'FormalPreferenceCheckpointReadback'}
    Write-NewJson (Resolve-SafeDestination $RunRoot ('preferences-test/'+$Phase+'.json')) $checkpoint
    return $checkpoint
}

# Read the recorded checkpoint, archived bytes and current file and reject any mismatch before
# using that checkpoint to make a transaction decision.
function Assert-TranslationPreferenceCheckpoint {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[string]$Phase)
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
    $checkpoint=@($state.checkpoints|Where-Object phase -ceq $Phase)
    if($checkpoint.Count -ne 1 -or -not $checkpoint[0].ready){throw 'FormalPreferenceCheckpointNotReady'}
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    if(-not $current.exists -or $current.sha256 -cne $checkpoint[0].sha256){throw 'FormalPreferenceCheckpointDrift'}
    return $checkpoint[0]
}

# Distinguish original or previously tracked bytes from unexplained changes. Only a save
# attributed to the observed process can authorize restoration after drift.
function Get-TranslationPreferenceRecoveryEvidence {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[string]$GameRoot,[object]$Scope,[object]$RootEvidence)
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath $Scope
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    $original=$current.exists -eq $state.beforeExists -and $current.sha256 -ceq $state.beforeSha256
    if($state.status -ceq 'Restored' -and -not $original){throw 'FormalPreferenceChangedAfterRestore'}
    if($state.status -ceq 'RestoreObserved' -and -not $original -and $current.sha256 -cne $state.observedRestoreSha256){throw 'FormalPreferenceRestoreObservationDrift'}
    if($original -or $state.status -ceq 'Restored' -or $state.status -ceq 'RestoreObserved' -or $current.sha256 -ceq $state.expectedCurrentSha256){return [pscustomobject]@{needsObservation=$false;sha256=$current.sha256;runtime=$null}}
    # A failed/timeout session may have saved after the last checkpoint. Only
    # that original observed process and matching saved bytes can authorize an
    # observation, never merely the fact that current JSON has the right shape.
    $prior=if ($RootEvidence) {
        # The first verified generation can be used in the running Test. On
        # Recovery only the same original transaction's saved observation is read.
        $witness=$RootEvidence.witness
        if ($null -eq $witness -and $RootEvidence.path -and [IO.File]::Exists($RootEvidence.path)) {
            $witness=Read-HfStrictJson $RootEvidence.path 8
        }
        if ($null -ne $witness) {
            if ($witness.schema -cne 'HF1TW.ObservedRoot/1' -or $witness.binding -cne $RootEvidence.binding -or
                $witness.relation -cne 'FIRST_ROOT' -or $witness.processId -le 0 -or !$witness.processStartUtc -or
                [string]::IsNullOrWhiteSpace($witness.path) -or $witness.path -ine $witness.expectedPath) { throw 'CoreObservedRootBindingMismatch' }
            $witness
        }
    } else {
        @(foreach($record in Get-ChildItem -LiteralPath $RunRoot -Directory -Filter 'records-*'){
        $summaryPath=Join-Path $record.FullName 'summary.json'
        if(Test-Path -LiteralPath $summaryPath){$summary=Read-HfStrictJson $summaryPath 32;if($summary.action -ceq 'Test' -and $summary.identitySha256 -ceq $IdentitySha256){foreach($launch in $summary.launches){if($launch.run.gameObserved -and $null -ne $launch.run.processId -and $null -ne $launch.run.processStartUtc){$launch.run}}}}
    })
    }
    $snapshot=Read-HfLogSnapshot (Join-Path $GameRoot 'BepInEx/LogOutput.log')
    $trusted=$null
    foreach($observed in $prior){
        $run=@{processId=$observed.processId;processStartUtc=$observed.processStartUtc}
        $evidence=Get-WorkshopPreferenceEvidence $snapshot.text $run
        if(-not $evidence.errors.Count -and $null -ne $evidence.last -and $evidence.last.saved -and $evidence.last.sha256 -ceq $current.sha256){
            $anchor=if($state.checkpoints.Count){$state.checkpoints[-1]}else{[pscustomobject]@{sha256=$state.initialSha256;fontId='jhenghei-ui';translationEnabled=$false;fontEnabled=$false}}
            $value=[Text.UTF8Encoding]::new($false,$true).GetString($current.bytes)|ConvertFrom-Json -Depth 2
            $chain=Get-TranslationPreferenceSaveChain $anchor $current $value $evidence
            if($chain.trusted){$trusted=$chain}
        }
    }
    if($null -eq $trusted){$causeError=[InvalidOperationException]::new('FormalPreferenceRecoveryUnobservedDrift');$causeError.Data['path']=$state.preferencePath;$causeError.Data['expected.knownSha256']=$state.expectedCurrentSha256;$causeError.Data['observed.sha256']=$current.sha256;throw $causeError}
    return [pscustomobject]@{needsObservation=$true;sha256=$current.sha256;runtime=$trusted}
}

# Record a verified recovery observation under the original journal and explicit preference
# authorization before replacing a player's saved state.
function Confirm-TranslationPreferenceRecoveryObservation {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[object]$Evidence,[bool]$Authorized,[object]$Guard)
    if(-not $Authorized){throw 'FormalPreferenceRecoveryObservationNotAuthorized'}
    if(-not $Evidence.needsObservation){return}
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    if(-not $current.exists -or $current.sha256 -cne $Evidence.sha256){throw 'FormalPreferenceRecoveryObservationDrift'}
    $state.status='RestoreObserved';$state.observedRestoreSha256=$current.sha256
    Write-TranslationPreferenceState (Get-TranslationPreferenceStatePath $RunRoot) $state $Guard
}

# Use the original transaction and recovered save evidence to restore pre-test bytes or absence.
# A newer unverified preference remains untouched with a diagnostic.
function Restore-TranslationPreferenceTest {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath,[bool]$Authorized,[object]$Guard,[object]$Scope)
    if(-not $Authorized){throw 'FormalPreferenceRestoreNotAuthorized'}
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
    $statePath=Get-TranslationPreferenceStatePath $RunRoot
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    $alreadyOriginal=$current.exists -eq $state.beforeExists -and $current.sha256 -ceq $state.beforeSha256
    if($state.status -ceq 'Restored'){
        if(-not $alreadyOriginal){throw 'FormalPreferenceChangedAfterRestore'}
        return $state
    }
    if($state.status -ceq 'Prepared' -and -not $alreadyOriginal -and $current.sha256 -cne $state.initialSha256){throw 'FormalPreferencePreparedStateDrift'}
    if($state.status -ceq 'RestoreObserved' -and -not $alreadyOriginal -and $current.sha256 -cne $state.observedRestoreSha256){throw 'FormalPreferenceRestoreObservationDrift'}
    if($state.status -ceq 'Active' -and -not $alreadyOriginal -and $state.PSObject.Properties.Name -contains 'expectedCurrentSha256' -and $current.sha256 -cne $state.expectedCurrentSha256){throw 'FormalPreferenceUnobservedDrift; newer preference bytes preserved'}
    if(-not $alreadyOriginal){
        if(-not $current.exists){throw 'FormalPreferenceMissingDuringTest'}
        $state.observedRestoreSha256=$current.sha256;$state.status='RestoreObserved'
        $observed=Resolve-SafeDestination $RunRoot 'preferences-test/after-game.original.bin'
        if(-not (Test-Path -LiteralPath $observed)){[IO.File]::WriteAllBytes($observed,$current.bytes)}
        Write-TranslationPreferenceState $statePath $state $Guard
        $backup=[IO.File]::ReadAllBytes((Resolve-SafeDestination $RunRoot 'preferences-test/before.original.bin'))
        $backupSha=Get-ByteSha256 $backup
        if ($backupSha -cne $state.backupSha256) { throw ("FormalPreferenceBackupChanged: expected="+$state.backupSha256+" observed="+$backupSha) }
        Write-PreferenceFile $state.preferencePath $current $backup $state.beforeExists $Guard $Scope
    }
    $state.status='Restored';Write-TranslationPreferenceState $statePath $state $Guard
    return $state
}

# Verify final existence and digest against the original journal. Missing evidence or a changed
# file cannot qualify as a successful restore.
function Assert-TranslationPreferencesRestored {
    param([string]$RunRoot,[string]$IdentitySha256,[string]$EntryPath)
    $state=Read-TranslationPreferenceState $RunRoot $IdentitySha256 $EntryPath
    $current=Read-TranslationPreferenceObservation $state.preferencePath
    if($state.status -cne 'Restored' -or $current.exists -ne $state.beforeExists -or $current.sha256 -cne $state.beforeSha256){throw 'FormalPreferenceRestoreReadback'}
    return $state
}
