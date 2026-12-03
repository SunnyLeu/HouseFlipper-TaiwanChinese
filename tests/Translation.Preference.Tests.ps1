# SYNTHETIC TEST ONLY. Every preference path is beneath the explicit output root.
param([string]$Root,[string]$OutputRoot)
. (Join-Path $Root 'scripts/Diagnostics.ps1')
. (Join-Path $Root 'scripts/Translation.PlayerPreferences.ps1')
if(Test-Path -LiteralPath $OutputRoot){throw 'PreferenceTestOutputAlreadyExists'}
Assert-NoReparsePath $OutputRoot
[void][IO.Directory]::CreateDirectory($OutputRoot)
$results=[Collections.Generic.List[object]]::new()
$entry=Join-Path $OutputRoot 'synthetic-entry.txt';[IO.File]::WriteAllText($entry,'SYNTHETIC ENTRY IDENTITY')
$controlSha='a'*64
$script:PreferenceFixturePath=''
# Redirect only the preference location to the current fixture. All journal, validation and
# restoration functions still use the product implementation.
function Get-TranslationPreferencePath { return $script:PreferenceFixturePath }
# Fail the current preference case with the supplied reason when its bytes, ownership or
# reported result differ.
function Assert([bool]$Value,[string]$Reason='PreferenceAssertion'){if(-not $Value){throw $Reason}}
# Run an expected refusal, retaining the original diagnostic. Fail if the operation succeeds or
# reports a different rejection.
function Reject([scriptblock]$Body,[string]$Expected){$diagnosticError=$null;try{& $Body|Out-Null}catch{$diagnosticError=$_;Write-HfFailure $_ 'EXPECTED_SYNTHETIC_PREFERENCE_REJECTION' (Join-Path $OutputRoot 'expected-errors.log')};Assert ($null -ne $diagnosticError -and $diagnosticError.Exception.ToString().Contains($Expected)) ('Expected:'+ $Expected)}
# Prepare a new case directory with the requested original presence or absence. The optional
# original uses deliberate formatting to verify byte-exact restoration.
function Seed([string]$Name,[bool]$Present=$true){
    $run=Join-Path $OutputRoot $Name;[void][IO.Directory]::CreateDirectory($run)
    $script:PreferenceFixturePath=Join-Path $run 'local/HF1TW/preferences.json'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($script:PreferenceFixturePath))
    if($Present){[IO.File]::WriteAllText($script:PreferenceFixturePath,"{`r`n`"fontId`":`"previous-font`",`"fontEnabled`":true,`"translationEnabled`":true,`"schemaVersion`":1}`r`n",[Text.UTF8Encoding]::new($false))}
    return $run
}
# Record each preference scenario independently and retain its complete ErrorRecord when
# validation fails.
function Case([string]$Name,[scriptblock]$Body){try{& $Body;$results.Add([pscustomobject]@{name=$Name;status='PASS'})}catch{Write-HfFailure $_ $Name (Join-Path $OutputRoot 'failures.original.log');$results.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}}
# Construct process-bound preference evidence for the currently observed fixture bytes, varying
# save and UI state to exercise the real checkpoint reader.
function SavedRuntime([bool]$Saved=$true,[string]$Ui='Absent',[string]$Stage='Language'){
    $observed=Read-TranslationPreferenceObservation $script:PreferenceFixturePath;$value=Read-HfStrictJson $script:PreferenceFixturePath 2
    $state=[pscustomobject]@{bound=$true;saved=$Saved;sha256=$observed.sha256;fontId=$value.fontId;translationEnabled=$value.translationEnabled;fontEnabled=$value.fontEnabled;ui=$Ui;stage=$Stage;line=1;processId=4242;processStartUtc='2026-01-01T00:00:00Z'}
    [pscustomobject]@{first=$state;last=$state;current=@($state);errors=@()}
}
Case 'missing reset authorization writes neither preferences nor transaction' {
    $run=Seed 'unauthorized' $false
    Reject {Initialize-PreferenceTransaction $run $controlSha $entry $false} 'NotAuthorized'
    Assert (-not (Test-Path -LiteralPath $script:PreferenceFixturePath) -and -not (Test-Path -LiteralPath (Get-TranslationPreferenceStatePath $run)))
}
Case 'original exact bytes survive player changes and authorized restoration' {
    $run=Seed 'existing';$original=Get-Sha256 $script:PreferenceFixturePath
    [void](Initialize-PreferenceTransaction $run $controlSha $entry $true)
    $defaults=Read-HfStrictJson $script:PreferenceFixturePath;Assert (-not $defaults.translationEnabled -and -not $defaults.fontEnabled -and $defaults.fontId -ceq 'jhenghei-ui')
    [IO.File]::WriteAllText($script:PreferenceFixturePath,'{"schemaVersion":1,"translationEnabled":true,"fontEnabled":true,"fontId":"jhenghei-ui"}')
    [void](Save-TranslationPreferenceCheckpoint $run $controlSha $entry 'Observation' (SavedRuntime) $true)
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
    Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $original)
    [void](Assert-TranslationPreferencesRestored $run $controlSha $entry)
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
}
Case 'original absence removes only the created preference file' {
    $run=Seed 'absent' $false;$other=Join-Path ([IO.Path]::GetDirectoryName($script:PreferenceFixturePath)) 'other.json';[IO.File]::WriteAllText($other,'SYNTHETIC OTHER CONTENT');$otherSha=Get-Sha256 $other
    [void](Initialize-PreferenceTransaction $run $controlSha $entry $true)
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
    Assert (-not (Test-Path -LiteralPath $script:PreferenceFixturePath) -and (Get-Sha256 $other) -ceq $otherSha)
}
Case 'restore authorization is independent and absence refuses without writes' {
    $run=Seed 'restore-authorization';[void](Initialize-PreferenceTransaction $run $controlSha $entry $true);$hash=Get-Sha256 $script:PreferenceFixturePath
    Reject {Restore-TranslationPreferenceTest $run $controlSha $entry $false} 'NotAuthorized';Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $hash)
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
}
Case 'changed entry control and backup cannot restore another transaction' {
    $run=Seed 'identity';[void](Initialize-PreferenceTransaction $run $controlSha $entry $true);$hash=Get-Sha256 $script:PreferenceFixturePath
    Reject {Restore-TranslationPreferenceTest $run ('b'*64) $entry $true} 'TransactionIdentity'
    $other=Join-Path $run 'other-entry.txt';[IO.File]::WriteAllText($other,'SYNTHETIC DIFFERENT ENTRY')
    Reject {Restore-TranslationPreferenceTest $run $controlSha $other $true} 'TransactionIdentity'
    $backup=Join-Path $run 'preferences-test/before.original.bin';$bytes=[IO.File]::ReadAllBytes($backup);[IO.File]::WriteAllText($backup,'SYNTHETIC CORRUPT BACKUP')
    Reject {Restore-TranslationPreferenceTest $run $controlSha $entry $true} 'BackupChanged';[IO.File]::WriteAllBytes($backup,$bytes)
    Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $hash);[void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
}
Case 'observed write and restore drift preserve the newer preference bytes' {
    $run=Seed 'drift';[void](Initialize-PreferenceTransaction $run $controlSha $entry $true);$seen=Read-TranslationPreferenceObservation $script:PreferenceFixturePath
    [IO.File]::WriteAllText($script:PreferenceFixturePath,'{"schemaVersion":1,"translationEnabled":true,"fontEnabled":false,"fontId":"jhenghei-ui"}');$changed=Get-Sha256 $script:PreferenceFixturePath
    Reject {Write-PreferenceFile $script:PreferenceFixturePath $seen $seen.bytes $true} 'ObservationDrift'
    $state=Read-TranslationPreferenceState $run $controlSha $entry;$state.status='RestoreObserved';$state.observedRestoreSha256=$seen.sha256;Write-TranslationPreferenceState (Get-TranslationPreferenceStatePath $run) $state
    Reject {Restore-TranslationPreferenceTest $run $controlSha $entry $true} 'RestoreObservationDrift';Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $changed)
}
Case 'interruption after default write recovers the Prepared transaction' {
    $run=Seed 'prepared';$original=Get-Sha256 $script:PreferenceFixturePath;[void](Initialize-PreferenceTransaction $run $controlSha $entry $true)
    $state=Read-TranslationPreferenceState $run $controlSha $entry;$state.status='Prepared';Write-TranslationPreferenceState (Get-TranslationPreferenceStatePath $run) $state
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true);Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $original)
}
Case 'later changes after successful restoration are never overwritten' {
    $run=Seed 'restored-drift';[void](Initialize-PreferenceTransaction $run $controlSha $entry $true);[void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
    [IO.File]::WriteAllText($script:PreferenceFixturePath,'{"schemaVersion":1,"translationEnabled":false,"fontEnabled":true,"fontId":"jhenghei-ui"}');$changed=Get-Sha256 $script:PreferenceFixturePath
    Reject {Restore-TranslationPreferenceTest $run $controlSha $entry $true} 'ChangedAfterRestore';Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $changed)
}
Case 'unknown fields duplicate fields noninteger and BOM are not taken over' {
    $n=0
    foreach($text in @('{"schemaVersion":1.0,"translationEnabled":false,"fontEnabled":false,"fontId":"x"}','{"schemaVersion":1,"translationEnabled":false,"translationEnabled":true,"fontEnabled":false,"fontId":"x"}','{"schemaVersion":1,"translationEnabled":false,"fontEnabled":false,"fontId":"x","other":true}',([string][char]0xfeff+'{"schemaVersion":1,"translationEnabled":false,"fontEnabled":false,"fontId":"x"}'))){
        $run=Seed ('invalid-'+(++$n));[IO.File]::WriteAllText($script:PreferenceFixturePath,$text,[Text.UTF8Encoding]::new($false));$hash=Get-Sha256 $script:PreferenceFixturePath
        $rejected=$false;try{[void](Initialize-PreferenceTransaction $run $controlSha $entry $true)}catch{$rejected=$true;Write-HfFailure $_ 'EXPECTED_SYNTHETIC_INVALID_PREFERENCE' (Join-Path $OutputRoot 'expected-errors.log')}
        Assert ($rejected -and (Get-Sha256 $script:PreferenceFixturePath) -ceq $hash -and -not (Test-Path -LiteralPath (Get-TranslationPreferenceStatePath $run)))
    }
}
Case 'one preference lease excludes another controller and can reopen' {
    [void](Seed 'lease');$lease=Open-TranslationPreferenceLease
    try{Reject {Open-TranslationPreferenceLease} 'OtherControllerActive'}finally{$lease.Dispose()}
    $lease=Open-TranslationPreferenceLease;$lease.Dispose()
}
Case 'An unsaved or unbound state cannot publish a checkpoint' {
    $run=Seed 'unsaved';[void](Initialize-PreferenceTransaction $run $controlSha $entry $true)
    [IO.File]::WriteAllText($script:PreferenceFixturePath,'{"schemaVersion":1,"translationEnabled":true,"fontEnabled":true,"fontId":"iansui"}')
    $hash=Get-Sha256 $script:PreferenceFixturePath
    Reject {Save-TranslationPreferenceCheckpoint $run $controlSha $entry 'Observation' (SavedRuntime $false) $true} 'SaveFailure'
    Assert ((Read-TranslationPreferenceState $run $controlSha $entry).checkpoints.Count -eq 0 -and (Get-Sha256 $script:PreferenceFixturePath) -ceq $hash)
    Reject {Restore-TranslationPreferenceTest $run $controlSha $entry $true} 'UnobservedDrift'
}
Case 'runtime preference reader binds process generation and retains malformed evidence' {
    $sha='b'*64;$id=[Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes('iansui'))
    $text='[HF1TW.Workshop] status=PreferenceState processId=7 processStartUtc=2026-01-01T00:00:00.0000000Z stage=Language translationEnabled=true fontEnabled=true fontIdBase64='+$id+' preferenceSha256='+$sha+' saved=true ui=Absent'
    $run=@{processId=7;processStartUtc=[DateTime]'2026-01-01T00:00:00Z'};$good=Get-WorkshopPreferenceEvidence $text $run
    Assert ($good.current.Count -eq 1 -and $good.first.saved -and $good.first.fontId -ceq 'iansui')
    $run.processStartUtc=$null;Assert ((Get-WorkshopPreferenceEvidence $text $run).current.Count -eq 0)
    $bad=Get-WorkshopPreferenceEvidence ($text.Replace($id,'%%%')) $null
    Assert ($bad.errors.Count -eq 1 -and $bad.errors[0].diagnostic.Contains('Base64'))
}
Case 'timeout Recovery observes only original process saved bytes before authorized restore' {
    $run=Seed 'timeout-observed';$original=Get-Sha256 $script:PreferenceFixturePath
    [void](Initialize-PreferenceTransaction $run $controlSha $entry $true)
    [IO.File]::WriteAllText($script:PreferenceFixturePath,'{"schemaVersion":1,"translationEnabled":true,"fontEnabled":true,"fontId":"iansui"}')
    $hash=Get-Sha256 $script:PreferenceFixturePath;$stateHash=Get-Sha256 (Get-TranslationPreferenceStatePath $run)
    $record=Join-Path $run 'records-SYNTHETIC';[void][IO.Directory]::CreateDirectory($record)
    Write-NewJson (Join-Path $record 'summary.json') ([pscustomobject]@{action='Test';identitySha256=$controlSha;launches=@([pscustomobject]@{run=[pscustomobject]@{gameObserved=$true;processId=7;processStartUtc='2026-01-01T00:00:00Z'}})})
    $game=Join-Path $run 'game';[void][IO.Directory]::CreateDirectory((Join-Path $game 'BepInEx'))
    $font=[Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes('iansui'))
    $line='[HF1TW.Workshop] status=PreferenceState processId=7 processStartUtc=2026-01-01T00:00:00Z stage=Selection translationEnabled=true fontEnabled=true fontIdBase64='+$font+' preferenceSha256='+$hash+' saved=true ui=AdapterReady'
    $initial='[HF1TW.Workshop] status=PreferenceState processId=7 processStartUtc=2026-01-01T00:00:00Z stage=Language translationEnabled=false fontEnabled=false fontIdBase64=amhlbmdoZWktdWk= preferenceSha256='+(Read-TranslationPreferenceState $run $controlSha $entry).initialSha256+' saved=true ui=Absent'
    $reset='[HF1TW.Workshop] status=PreferenceState processId=7 processStartUtc=2026-01-01T00:00:00Z stage=Translation translationEnabled=true fontEnabled=false fontIdBase64=amhlbmdoZWktdWk= preferenceSha256='+('c'*64)+' saved=true ui=AdapterReady'
    $enabled=$reset.Replace('stage=Translation','stage=Font').Replace('fontEnabled=false','fontEnabled=true').Replace(('c'*64),('d'*64))
    $line=$initial+"`n"+$reset+"`n"+$enabled+"`n"+$line
    $log=Join-Path $game 'BepInEx/LogOutput.log';[IO.File]::WriteAllText($log,$line,[Text.Encoding]::ASCII)
    $evidence=Get-TranslationPreferenceRecoveryEvidence $run $controlSha $entry $game
    Assert ($evidence.needsObservation -and (Get-Sha256 (Get-TranslationPreferenceStatePath $run)) -ceq $stateHash -and (Get-Sha256 $script:PreferenceFixturePath) -ceq $hash)
    Reject {Confirm-TranslationPreferenceRecoveryObservation $run $controlSha $entry $evidence $false} 'NotAuthorized'
    [IO.File]::WriteAllText($log,$line.Replace('processId=7','processId=8'),[Text.Encoding]::ASCII)
    Reject {Get-TranslationPreferenceRecoveryEvidence $run $controlSha $entry $game} 'UnobservedDrift'
    [IO.File]::WriteAllText($log,$line,[Text.Encoding]::ASCII)
    Confirm-TranslationPreferenceRecoveryObservation $run $controlSha $entry $evidence $true
    [void](Restore-TranslationPreferenceTest $run $controlSha $entry $true)
    Assert ((Get-Sha256 $script:PreferenceFixturePath) -ceq $original)
}
$failed=@($results|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{schema='HF1TW.PreferenceTests/1';boundary='SYNTHETIC TEST ONLY; original production transaction; fixed isolated preference path';total=$results.Count;passed=$results.Count-$failed;failed=$failed;results=@($results.ToArray());sourceSha256=(Get-Sha256 (Join-Path $Root 'scripts/Translation.PlayerPreferences.ps1'))})
Write-Output ('Preference transactions: '+($results.Count-$failed)+'/'+$results.Count)
if($failed){exit 1}
