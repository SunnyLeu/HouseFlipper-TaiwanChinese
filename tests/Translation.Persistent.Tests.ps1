# SYNTHETIC TEST ONLY. Uses the production transaction and real local files.
# The process, Steam state and game log are controlled by this test script only.
param([string]$Root,[string]$OutputRoot)
if (-not $Root -or -not $OutputRoot) { throw 'Specify -Root and a new external -OutputRoot.' }
$Root=[IO.Path]::GetFullPath($Root)
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
. (Join-Path $Root 'scripts/TranslationRuntimeTest.ps1')
Assert-ArtifactPath $OutputRoot
if ($OutputRoot.StartsWith($Root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { Assert-IsolatedWorkspace }
if (Test-Path -LiteralPath $OutputRoot) { throw 'CoreTransactionTestOutputExists' }
[void][IO.Directory]::CreateDirectory($OutputRoot)
$results=[Collections.Generic.List[object]]::new()
$script:ProbeDestination='BepInEx/plugins/HF1TW/zh-TW.json'
$script:actualWrite=(Get-Command Write-CoreDestination).ScriptBlock
$script:actualWait=(Get-Command Wait-CoreRestoreStable).ScriptBlock
$script:actualObserve=(Get-Command Get-CoreRestoreObservation).ScriptBlock
# Observe the actual destination/staging and preference filesystem primitives in
# these two modules. Receipt/content readback separately detects partial writes.
$script:writeEvidence=[Collections.Generic.List[object]]::new()
$breakpoints=@(foreach ($sourceName in @('Translation.Persistent.ps1','Translation.PlayerPreferences.ps1')) {
    $source=Join-Path $Root ('scripts/'+$sourceName)
    $writeSites=Select-String -LiteralPath $source -Pattern '\[IO\.File\]::(Copy\(\$source,\$Plan\.stage|Replace\(\$Plan\.stage|Move\(\$Plan\.stage|Replace\(\$temporary,\$Path)|^\s*Invoke-VerifiedDestinationRemoval \$target|^\s*Remove-Item -LiteralPath \$Path'
    foreach ($hit in $writeSites) {
        Set-PSBreakpoint -Script $source -Line $hit.LineNumber -Action { if ($null -ne $script:postFaultState) { $script:postFaultWrites++ } }
    }
})
if (!$breakpoints.Count) { throw 'SyntheticWriteObserverNotInstalled' }
$script:actualPrefRestore=(Get-Command Restore-TranslationPreferenceTest).ScriptBlock
$script:entry=$PSCommandPath

# Create the fixture parent and write the specified bytes, including deliberately damaged inputs
# used by the restoration checks.
function Write-FixtureFile([string]$Path,[byte[]]$Bytes) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllBytes($Path,$Bytes)
}
# Write ASCII sentinel contents so the fixture can compare original and changed files without
# machine-dependent encoding differences.
function Write-FixtureText([string]$Path,[string]$Text) { Write-FixtureFile $Path ([Text.Encoding]::ASCII.GetBytes($Text)) }
# Raise a scenario-specific test failure when observed ownership or restored state differs from
# the expected state.
function Assert-Fixture([bool]$Value,[string]$Reason) { if (-not $Value) { throw ("SYNTHETIC assertion: "+$Reason) } }
# Snapshot the candidate destinations, receipt and preferences as a compact comparable record of
# actual fixture bytes or absence.
function Get-FixtureOwnedState {
    $observed=[ordered]@{}
    foreach ($path in @($script:destinations)+@($script:ReceiptRelative)) { $observed[$path]=Get-CoreFileSha (Join-Path $script:game $path) $null }
    $observed['preferences']=Get-CoreFileSha $script:prefs $null
    return ($observed|ConvertTo-Json -Compress)
}
$script:actualTranslationReader=(Get-Command Get-TranslationLogEvidence).ScriptBlock
# Delegate to the product log parser unless this case injects the specific evidence-export
# failure. Restoration must remain independently assessable.
function Get-TranslationLogEvidence($Text,$Run) {
    if ($script:fault -ceq 'SessionExport') { throw [IO.IOException]::new('SYNTHETIC optional translation evidence unavailable') }
    & $script:actualTranslationReader $Text $Run
}
# Redirect the preference transaction exclusively to the active fixture path so journal and
# recovery code operate on synthetic user data.
function Get-TranslationPreferencePath { return $script:prefs }
# Return controlled Steam and process observations for this selected fixture. Exercise the same
# lease invalidation boundary when simulated state changes.
function Read-GameObservation([string]$GameRoot,[object]$ValidationScope) {
    if ($GameRoot -cne $script:game) { throw ("SYNTHETIC game escaped: "+$GameRoot) }
    if ($null -ne $ValidationScope) {
        if ($script:unsafe -or ($ValidationScope.ManifestSha256 -and $ValidationScope.ManifestSha256 -cne $script:steamHash)) {
            Clear-DeploymentReadLease $ValidationScope 'Synthetic observation boundary' -GameOnly
        }
        $ValidationScope.ManifestSha256=$script:steamHash
    }
    return [pscustomobject]@{GameRoot=$GameRoot;BuildId=$script:buildId;Running=($script:unsafe -ceq 'Process');Updating=($script:unsafe -ceq 'Steam');BaselineAvailable=$true;ManifestSha256=$script:steamHash;Hashes=@{}}
}
$script:realManualWait=(Get-Command Wait-FontSingleManualLaunch).ScriptBlock
# Drive the fixture-selected observation, timeout, session-export or ownership-drift scenario
# while keeping the real transaction and restore code intact.
function Wait-FontSingleManualLaunch([string]$GameRoot,[hashtable]$Run,[string[]]$Instructions) {
    if ($script:fault -cin @('IdentityGap','IdentityStillLive','SessionExport','NativeCaptureRace')) {
        # Reproduce the observed root, then three independently enumerated
        # unreadable generations. The monitor must obtain the quiet interval itself.
        $script:processPoll=0
        $start=[DateTime]::UtcNow.AddSeconds(-1)
        $exe=Join-Path $GameRoot 'HouseFlipper.exe'
        Set-Item function:local:Get-ObservedGameProcess -Value {
            $script:processPoll++
            if ($script:processPoll -eq 1) {
                return [pscustomobject]@{Id=55376;SafeHandle=@{IsClosed=$false};StartTime=$start;Path=$exe;HasExited=$false}
            }
            if ($script:processPoll -eq 2) {
                $pidText='processId=55376 processStartUtc='+$start.ToString('o')
                $initial=Get-Sha256 $script:prefs
                $font=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('jhenghei-ui'))
                Write-FixtureText $script:prefs '{"schemaVersion":1,"translationEnabled":true,"fontEnabled":false,"fontId":"jhenghei-ui"}'
                $saved=Get-Sha256 $script:prefs
                $script:postFaultState=Get-FixtureOwnedState;$script:postFaultWrites=0
                $lines=@("[HF1TW.Workshop] status=PreferenceState $pidText stage=Language translationEnabled=false fontEnabled=false fontIdBase64=$font preferenceSha256=$initial saved=true ui=Absent",
                    "[HF1TW.Workshop] status=PreferenceState $pidText stage=Translation translationEnabled=true fontEnabled=false fontIdBase64=$font preferenceSha256=$saved saved=true ui=AdapterReady")
                [IO.File]::WriteAllLines((Join-Path $GameRoot 'BepInEx/LogOutput.log'),$lines)
            }
            if ($script:fault -ceq 'IdentityStillLive') { $script:unsafe='Process' }
            if ($script:fault -ceq 'IdentityStillLive' -or ($script:fault -ceq 'IdentityGap' -and $script:processPoll -ge 2 -and $script:processPoll -le 4)) {
                return [pscustomobject]@{Id=55120;SafeHandle=@{IsClosed=$false};StartTime=$null;Path=$null;HasExited=$null}
            }
        }
        & $script:realManualWait -GameRoot $GameRoot -Run $Run -ExpectedExecutable $exe -LaunchTimeoutSeconds 2 -SessionTimeoutSeconds $(if($script:fault -ceq 'IdentityStillLive'){0.25}else{4}) -PollMilliseconds 25 -ExitQuietMilliseconds 100
        return
    }
    $Run.gameObserved=$true;$Run.launchesObserved=1;$Run.processId=17;$Run.processStartUtc='2026-11-26T01:00:00.0000000Z';$Run.processExitedUtc='2026-11-26T01:01:00.0000000Z'
    $script:launchState=Get-FixtureOwnedState
    switch ($script:fault) {
        MetadataChanged { $script:steamHash='8'*64 }
        Build { $script:buildId='200002' }
        Official { Write-FixtureText (Join-Path $GameRoot 'official') 'changed official bytes' }
        Loader { Write-FixtureText (Join-Path $GameRoot 'winhttp.dll') 'changed loader bytes' }
        Preference { Write-FixtureText $script:prefs '{"schemaVersion":1,"translationEnabled":true,"fontEnabled":true,"fontId":"unknown"}' }
        Receipt { Write-FixtureText (Join-Path $GameRoot $script:ReceiptRelative) 'foreign receipt' }
        Backup { Write-FixtureText (Join-Path $script:run ('persistent/original/'+$script:ProbeDestination)) 'changed backup' }
        Journal { $p=Join-Path $script:run 'persistent/state.json';$j=Read-HfStrictJson $p;$j.cursor=0;Write-TranslationPreferenceState $p $j }
        Plugin { Write-FixtureText $script:other 'external plugin changed by test' }
        Patcher { Write-FixtureText (Join-Path $GameRoot 'BepInEx/patchers/Other/new.dll') 'external patcher added by test' }
        Destination { Write-FixtureText (Join-Path $GameRoot $script:ProbeDestination) 'unknown external config' }
        Process { $script:unsafe='Process' }
        Steam { $script:unsafe='Steam' }
        Timeout { throw [TimeoutException]::new('SYNTHETIC manual wait timeout') }
    }
    $script:postFaultState=Get-FixtureOwnedState
    $script:postFaultWrites=0
}
# Exercise the real polling loop, using shortened intervals only for synthetic tests.
function Wait-CoreRestoreStable($Plan,$State,$Guard,$Scope,$Records) {
    $limit=if($script:fault -ceq 'Steam'){0.6}else{15}
    & $script:actualWait $Plan $State $Guard $Scope $Records -TimeoutSeconds $limit -PollMilliseconds 30
}
# Inject the scheduled busy/changed observations, then call the real preview so a stable result
# requires independent matching observations.
function Get-CoreRestoreObservation($Plan,$State,$Guard,$Scope) {
    if ($script:fault -ceq 'BusyThenChanged') {
        $script:poll++
        $script:unsafe=if ($script:poll -eq 1){'Steam'}else{''}
        if($script:poll -eq 3){$script:steamHash='7'*64}
    }
    & $script:actualObserve $Plan $State $Guard $Scope
}
# Change the protected evidence at the selected restoration boundary and delegate to the actual
# preference restore for its write/no-write decision.
function Restore-TranslationPreferenceTest($RunRoot,$IdentitySha256,$EntryPath,$Authorized,$Guard,$Scope) {
    if ($script:fault -ceq 'BeforePreference') { $script:steamHash='6'*64 }
    & $script:actualPrefRestore $RunRoot $IdentitySha256 $EntryPath $Authorized $Guard $Scope
}
# Exercise a controlled interruption or drift immediately around a real destination write. Keep
# actual before and after state available for Recovery assertions.
function Write-CoreDestination($Plan,$Step,[bool]$Forward,$Guard,$Scope) {
    if ($script:fault -ceq 'RestoreWrite' -and -not $Forward -and $Step.destination -ceq $script:ProbeDestination) {
        throw [IO.IOException]::new('SYNTHETIC rollback destination write failure')
    }
    if (-not $Forward -and $script:fault -ceq 'BetweenWrites' -and $Step.destination -ceq $script:ProbeDestination) {
        $script:steamHash='5'*64;$script:postFaultState=Get-FixtureOwnedState;$script:postFaultWrites=0
    }
    & $script:actualWrite $Plan $Step $Forward $Guard $Scope
    if ($script:fault -ceq 'InstallInterrupt' -and $Forward -and $Step.destination -ceq $script:ProbeDestination) {
        throw [IO.IOException]::new('SYNTHETIC interrupted after atomic install before checkpoint')
    }
}
# Construct an isolated installation, known loader, product manifest, original receipt and
# external state. Selected cases preserve original absence or set a specific failure boundary.
function Initialize-Fixture([string]$Name,[bool]$Absent) {
    $scenario=Join-Path $OutputRoot $Name;$script:game=Join-Path $scenario 'game';$script:run=Join-Path $scenario 'run'
    $script:package=Join-Path $script:run 'package';$script:prefs=Join-Path $scenario 'appdata/HF1TW/preferences.json'
    # Bind native evidence to this synthetic profile and company/product only.
    $env:LOCALAPPDATA=Join-Path $scenario 'appdata'
    Write-FixtureText (Join-Path $script:game 'HouseFlipper_Data/app.info') "Fixture Studio`nFixture Product`n"
    $script:other=Join-Path $script:game 'BepInEx/plugins/Other/plugin.dll'
    $script:steamHash='9'*64;$script:buildId='200001';$script:poll=0;$script:postFaultWrites=0
    $script:fault='';$script:unsafe='';$script:postFaultState=$null;$script:launchState=$null
    $script:identityHash='a'*64
    $script:manifest=[pscustomobject]@{schema='HF1TW.Package/3';moduleFiles=@();sharedLoaderFiles=@()}
    $script:destinations=@(Get-PackageDestination $script:manifest)
    $originalFiles=@()
    foreach ($relative in $script:destinations) {
        $name=[IO.Path]::GetFileName($relative)
        $source='module/'+$name
        $file=Join-Path $script:package $source
        Write-FixtureText $file ('candidate '+$relative)
        $script:manifest.moduleFiles+=@([pscustomobject]@{destination=$relative;source=$source;sha256=(Get-Sha256 $file)})
        if ($Absent -and $name -ceq 'HF1TW.Compatibility.pdb') { continue }
        $target=Join-Path $script:game $relative
        Write-FixtureText $target ('original '+$relative)
        $originalFiles+=@([pscustomobject]@{destination=$relative;sha256=(Get-Sha256 $target)})
    }
    $receipt=Join-Path $script:game $script:ReceiptRelative
    $priorManifest='b'*64
    Write-FixtureText $receipt (([ordered]@{schema='HF1TW.Ownership/3';owner=$script:ModuleOwner;manifestSha256=$priorManifest;phase='Complete';files=$originalFiles;sharedLoaderPolicy='NeverRemove'})|ConvertTo-Json -Depth 6)
    $loader=@(foreach ($name in @('winhttp.dll','doorstop_config.ini','BepInEx/core/BepInEx.dll','BepInEx/core/0Harmony.dll')) {
        $path=Join-Path $script:game $name;Write-FixtureText $path ('alternate host '+$name)
        [pscustomobject]@{path=$name;sha256=(Get-Sha256 $path)}
    })
    $script:manifest.sharedLoaderFiles=@($loader|ForEach-Object {[pscustomobject]@{destination=$_.path;sha256=$_.sha256}})
    $official=Join-Path $script:game 'official';Write-FixtureText $official 'SYNTHETIC reference'
    Write-FixtureText $script:other 'SYNTHETIC third party'
    Write-FixtureText (Join-Path $script:game 'BepInEx/LogOutput.log') 'SYNTHETIC TEST ONLY'
    Write-FixtureText (Join-Path $script:package 'observation-plan.md') 'SYNTHETIC TEST ONLY'
    if (-not $Absent) { Write-FixtureText $script:prefs '{"schemaVersion":1, "translationEnabled":true, "fontEnabled":true, "fontId":"previous-font"}' }
    $script:identity=[pscustomobject]@{scenario='ManualObservation';launchTimeoutSeconds=10;classification='ManualObservation';manifestSha256=('c'*64);officialFiles=@([pscustomobject]@{path='official';sha256=(Get-Sha256 $official)});hostBinding=[pscustomobject]@{receiptSha256=(Get-Sha256 $receipt);originalManifestSha256=$priorManifest;sharedLoaderFiles=$loader}}
    $script:before=Get-FixtureOwnedState
}
# Execute the real observation controller with a fresh phase scope for this fixture; always
# release its handles on success or exception.
function Invoke-Fixture([string]$Mode,[bool]$RecoveryAuthorized=$false) {
    $scope=Open-DeploymentValidationScope $script:game $script:package 'Synthetic'
    try { return Invoke-ManualObservationControl $Mode $script:run $script:game $script:entry $script:identityHash $script:identity $script:manifest $scope $RecoveryAuthorized $true }
    finally { if ($scope.Active) { Close-DeploymentValidationScope $scope } }
}
# Capture the actual exception from a rejected operation and verify its cause against the
# selected case. A successful unguarded write fails the test.
function Assert-FixtureFailure([string]$Reason,[scriptblock]$Operation) {
    $caught=$null
    try { & $Operation | Out-Null } catch { $caught=$_ }
    if ($null -eq $caught -or -not $caught.Exception.Message.Contains($Reason)) {
        if ($caught) { throw $caught };throw ("SYNTHETIC expected refusal "+$Reason)
    }
    Write-HfFailure $caught $Reason (Join-Path $OutputRoot 'expected-failures.log') -Quiet
}
# Run one named restoration scenario, retaining its original failure and independent result so
# later cases can exercise their own recovery boundaries.
function Case([string]$Name,[scriptblock]$Operation) {
    try { & $Operation;$results.Add([pscustomobject]@{name=$Name;status='PASS'}) }
    catch { Write-HfFailure $_ $Name;$results.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)}) }
}
foreach ($caseName in @('Existing','OriginalAbsent','MetadataChanged','BusyThenChanged')) {
    Case $caseName {
        Initialize-Fixture $caseName ($caseName -ceq 'OriginalAbsent')
        $script:fault=$caseName
        $preflight=Invoke-Fixture Preflight
        Assert-Fixture ($preflight.gameWrites -eq 0 -and -not [IO.Directory]::Exists((Join-Path $script:run 'persistent'))) 'read-only preflight'
        $result=Invoke-Fixture Test
        Assert-Fixture ($result.removal -ceq 'PASS' -and $result.preferences -ceq 'RESTORED' -and (Get-FixtureOwnedState) -ceq $script:before) 'exact original state'
        Assert-Fixture ($script:launchState -cne $script:before -and [IO.File]::Exists((Join-Path $result.records 'return-summary.zip'))) 'temporary state observed and archived'
        Assert-Fixture ($script:postFaultWrites -gt 0) 'write observer saw normal restoration'
        $script:writeEvidence.Add(@{case=$caseName;operation='PositiveControl';writes=$script:postFaultWrites})
        $after=Read-HfStrictJson (Join-Path $result.records 'after.json')
        $polls=@(Get-Content (Join-Path $result.records 'restore-observations.jsonl')|ForEach-Object {$_|ConvertFrom-Json})
        Assert-Fixture ($polls[-1].reason -ceq 'StablePair' -and $polls[-2].observation.signature -ceq $polls[-1].observation.signature) 'independent ready signatures'
        if ($caseName -ceq 'BusyThenChanged') { Assert-Fixture (($polls.reason -join ',') -ceq 'SteamUpdating,FirstReady,ChangedSignature,StablePair') 'must restart ready sequence' }
        $change=if($caseName -in @('MetadataChanged','BusyThenChanged')){'Changed'}else{'Unchanged'}
        Assert-Fixture ($after.steam.status -ceq 'READY' -and $after.steam.manifestBytes -ceq $change -and $after.steamCloud -ceq 'NOT_INSPECTED') 'separate Steam and restore verdicts'

    }
}
foreach ($caseName in @('Plugin','Patcher','Destination','Process','Steam','Build','Official','Loader','Receipt','Backup','Journal','Preference','BeforePreference','BetweenWrites')) {
    Case $caseName {
        Initialize-Fixture $caseName $false;$script:fault=$caseName
        $reason=switch ($caseName) { Plugin {'TranslationProtectedFilesChanged'} Patcher {'TranslationProtectedFilesChanged'} Destination {'CoreDestinationDrift'} Steam {'CoreRestoreNotStable'} Official {'TranslationOfficialDrift'} Loader {'TranslationSharedLoaderDrift'} Receipt {'CoreDestinationDrift'} Backup {'CoreBackupDrift'} Journal {'CoreJournalDrift'} Preference {'FormalPreferenceRecoveryUnobservedDrift'} default {'TranslationUnsafeObservation'} }
        Assert-FixtureFailure $reason { Invoke-Fixture Test }
        Assert-Fixture ((Get-FixtureOwnedState) -ceq $script:postFaultState) 'no subsequent preference/module/receipt writes'
        $script:writeEvidence.Add(@{case=$caseName;operation='Test';postFaultWrites=$script:postFaultWrites})
        Assert-Fixture ($script:postFaultWrites -eq 0) 'zero completed preference and destination writes following refusal'
        if ($caseName -cin @('BeforePreference','BetweenWrites')) {
            $script:fault=''
            $result=Invoke-Fixture Recovery $true
            Assert-Fixture ($result.removal -ceq 'PASS' -and (Get-FixtureOwnedState) -ceq $script:before) 'later approved recovery may use changed stable metadata'
            return
        }
        if ($caseName -ceq 'Preference') { $reason='FormalPreferenceRecoveryUnobservedDrift' }
        if ($caseName -ceq 'Journal') { $reason='CoreDestinationDrift' }
        Assert-FixtureFailure $reason { Invoke-Fixture Recovery $true }
        $script:writeEvidence.Add(@{case=$caseName;operation='Recovery';postFaultWrites=$script:postFaultWrites})
        Assert-Fixture ($script:postFaultWrites -eq 0) 'refused recovery wrote zero files' 
        Assert-Fixture ((Get-FixtureOwnedState) -ceq $script:postFaultState) 'recovery did not adopt drift'
    }
}
Case 'IdentityGap' {
    Initialize-Fixture 'IdentityGap' $false
    $script:fault='IdentityGap'
    Assert-FixtureFailure 'ControlProcessIdentity' {Invoke-Fixture Test}
    $dir=Get-ChildItem -LiteralPath $script:run -Directory -Filter 'records-*'|Select-Object -Last 1
    $summary=Read-HfStrictJson (Join-Path $dir.FullName 'summary.json') 32
    $observation=$summary.launches[0].run
    Assert-Fixture ($summary.monitor -ceq 'FAILED' -and $summary.failure.Contains('ControlProcessStartTimeUnavailable') -and $summary.removal -ceq 'PASS' -and $summary.preferences -ceq 'RESTORED') 'first cause and independent recovery'
    Assert-Fixture ($observation.processId -eq 55376 -and $observation.processObservationFailures.Count -eq 3 -and $observation.allProcessesExited -and !$observation.processIdentityVerified -and $observation.launchAssessment -ceq 'UNVERIFIED') 'three fresh failures and independently empty process set'
    Assert-Fixture ($observation.firstRootIdentityVerified -and $null -eq $observation.firstRootExit -and $summary.failure.Contains('verifiedRootPID') -and $summary.failure.Contains('55376')) 'identified root remains explicit; synthetic name samples do not establish a held-handle exit'
    Assert-Fixture ($observation.exitEvidence.samples -ge 2 -and $observation.normalExitConfirmed -ceq 'USER_REPORT_REQUIRED' -and (Get-FixtureOwnedState) -ceq $script:before) 'trusted saved preference restored in original Test'
}
Case 'IdentityStillLive' {
    Initialize-Fixture 'IdentityStillLive' $false
    $script:fault='IdentityStillLive'
    Assert-FixtureFailure 'ControlProcessIdentity' {Invoke-Fixture Test}
    $dir=Get-ChildItem -LiteralPath $script:run -Directory -Filter 'records-*'|Select-Object -Last 1
    $summary=Read-HfStrictJson (Join-Path $dir.FullName 'summary.json') 32
    Assert-Fixture ($summary.failure.Contains('ControlProcessStartTimeUnavailable') -and $summary.restoreFailure.Contains('TranslationUnsafeObservation') -and $summary.removal -ceq 'NOT_EXECUTED' -and $summary.preferences -ceq 'ACTIVE') 'monitor and restore causes kept separately'
    Assert-Fixture ($script:postFaultWrites -eq 0 -and (Get-FixtureOwnedState) -ceq $script:postFaultState) 'no subsequent write while unknown generation remains'
    $script:writeEvidence.Add(@{case='IdentityStillLive';operation='Test';postFaultWrites=$script:postFaultWrites})
    $script:unsafe='';$script:fault=''
    $result=Invoke-Fixture Recovery $true
    Assert-Fixture ($result.removal -ceq 'PASS' -and (Get-FixtureOwnedState) -ceq $script:before) 'Recovery reads the genuine original root witness and save chain'
}
Case 'NativeCaptureRace' {
    Initialize-Fixture 'NativeCaptureRace' $false;$script:fault='NativeCaptureRace'
    $userRoot=[IO.Path]::GetDirectoryName($env:LOCALAPPDATA)
    $script:raceLog=Join-Path $userRoot 'LocalLow/Fixture Studio/Fixture Product/Player.log'
    Write-FixtureText $script:raceLog 'SYNTHETIC Unity log before a concurrent append'
    $reader=Join-Path $Root 'scripts/Diagnostics.ps1'
    $line=@(Select-String -LiteralPath $reader -SimpleMatch '$row.readEndLength=$stream.Length')
    Assert-Fixture ($line.Count -eq 1) 'one after-copy metadata boundary'
    $racePoint=Set-PSBreakpoint -Script $reader -Line $line[0].LineNumber -Action {
        if($Path -ceq $script:raceLog -and $SnapshotPath -like '*Player.original.log'){
            [IO.File]::AppendAllText($Path,'+')
        }
    }
    try{Assert-FixtureFailure 'Native log changed during copy' {Invoke-Fixture Test}}
    finally{Remove-PSBreakpoint -Breakpoint $racePoint}
    $dir=Get-ChildItem -LiteralPath $script:run -Directory -Filter 'records-*'|Select-Object -Last 1
    $summary=Read-HfStrictJson (Join-Path $dir.FullName 'summary.json') 32
    $session=Get-Content -LiteralPath $summary.nativeLogEvidence.record -Raw | ConvertFrom-Json -Depth 40
    $raw=$session.nativeLogs.after.Player.snapshot
    Assert-Fixture ($raw.sourceChangedDuringRead -and $raw.captureBoundary -and $raw.readEndLength -eq $raw.bytes+1 -and $raw.sha256 -ceq (Get-Sha256 $raw.snapshotPath)) 'exact observed bytes reached session'
    Assert-Fixture ($summary.nativeLogEvidence.changedDuringRead.Count -eq 1 -and $summary.sessionEvidence -ceq 'PARTIAL' -and $session.nativeLogs.before.Player.status -ceq 'CAPTURED' -and $session.nativeLogs.after.Player.status -ceq 'FAILED') 'distinguish change from stable baseline'
    Assert-Fixture ($summary.monitor -ceq 'PASS' -and $summary.preferences -ceq 'RESTORED' -and $session.preferences.last.bound -and $summary.removal -ceq 'PASS' -and (Get-FixtureOwnedState) -ceq $script:before) 'separate trusted BepInEx preference evidence and restoration'
    $archive=[IO.Compression.ZipFile]::OpenRead((Join-Path $dir.FullName 'return-summary.zip'))
    try{
        foreach($relative in @('launch-1/Player.original.log','launch-1/session.json','summary.json')){
            $stream=$archive.GetEntry($relative).Open()
            try{$hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}
            finally{$stream.Dispose()}
            Assert-Fixture ($hash -ceq (Get-Sha256 (Join-Path $dir.FullName $relative))) ('archive match '+$relative)
        }
    }finally{$archive.Dispose()}
}
Case 'SessionExport' {
    Initialize-Fixture 'SessionExport' $false;$script:fault='SessionExport'
    Assert-FixtureFailure 'SYNTHETIC optional translation evidence' {Invoke-Fixture Test}
    $dir=Get-ChildItem -LiteralPath $script:run -Directory -Filter 'records-*'|Select-Object -Last 1
    $summary=Read-HfStrictJson (Join-Path $dir.FullName 'summary.json') 32
    Assert-Fixture ($summary.monitor -ceq 'PASS' -and $summary.sessionEvidence -ceq 'PARTIAL' -and $summary.nativeLogEvidence.failedReaders -ccontains 'Translation' -and $summary.removal -ceq 'PASS' -and $summary.preferences -ceq 'RESTORED' -and (Get-FixtureOwnedState) -ceq $script:before) 'optional reader failed; genuine preference evidence remains independently available'
}
foreach ($caseName in @('InstallInterrupt','RestoreWrite','Timeout')) {
    Case $caseName {
        Initialize-Fixture $caseName $false;$script:fault=$caseName
        Assert-FixtureFailure 'SYNTHETIC' { Invoke-Fixture Test }
        if ($caseName -ceq 'Timeout') {
            $last=Get-ChildItem -LiteralPath $script:run -Directory -Filter 'records-*'|Select-Object -Last 1
            $summary=Read-HfStrictJson (Join-Path $last.FullName 'summary.json') 32
            Assert-Fixture ($summary.removal -ceq 'PASS' -and $summary.monitor -ceq 'FAILED' -and (Get-FixtureOwnedState) -ceq $script:before) 'safe automated timeout cleanup'
        }
        $pending=Get-FixtureOwnedState
        $origin=Get-ChildItem $script:run -Recurse -File -Filter protection.json|Select-Object -First 1
        $originalHash=Get-Sha256 $origin.FullName
        $script:steamHash='4'*64
        $script:fault='';$read=Invoke-Fixture Recovery
        Assert-Fixture ($read.gameWrites -eq 0 -and (Get-FixtureOwnedState) -ceq $pending) 'dry recovery preserves state'
        $result=Invoke-Fixture Recovery $true
        Assert-Fixture ((Get-Sha256 $origin.FullName) -ceq $originalHash) 'original protection evidence unchanged'
        Assert-Fixture ($result.removal -ceq 'PASS' -and (Get-FixtureOwnedState) -ceq $script:before) 'interrupted transaction restored from original'
    }
}
foreach ($caseName in @('MissingReceipt','DamagedReceipt','UnknownDestination','MissingOwned')) {
    Case $caseName {
        Initialize-Fixture $caseName ($caseName -ceq 'UnknownDestination')
        $receipt=Join-Path $script:game $script:ReceiptRelative
        switch ($caseName) {
            MissingReceipt { [IO.File]::Delete($receipt) }
            DamagedReceipt { Write-FixtureText $receipt 'unknown owner' }
            UnknownDestination { Write-FixtureText (Join-Path $script:game 'BepInEx/plugins/HF1TW/HF1TW.Compatibility.pdb') 'unknown destination' }
            MissingOwned { [IO.File]::Delete((Join-Path $script:game $script:ProbeDestination)) }
        }
        $beforeFailure=Get-FixtureOwnedState
        $reason=if ($caseName -in @('MissingReceipt','DamagedReceipt')) { 'CoreOriginalReceiptIdentity' } else { 'CoreDestinationDrift' }
        Assert-FixtureFailure $reason { Invoke-Fixture Test }
        Assert-Fixture ((Get-FixtureOwnedState) -ceq $beforeFailure) 'invalid original ownership caused zero writes'
    }
}
Remove-PSBreakpoint -Breakpoint $breakpoints
$failed=@($results|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{schema='HF1TW.CoreTransactionTests/1';boundary='SYNTHETIC TEST ONLY; no Steam or Unity';sourceSha256=(Get-Sha256 $PSCommandPath);transactionSha256=(Get-Sha256 (Join-Path $Root 'scripts/Translation.Persistent.ps1'));total=$results.Count;failed=$failed;passed=$results.Count-$failed;results=$results.ToArray();writeObservations=$script:writeEvidence.ToArray()})
Write-Output ('Core persistent transactions: '+($results.Count-$failed)+'/'+$results.Count)
if ($failed) { exit 1 }

