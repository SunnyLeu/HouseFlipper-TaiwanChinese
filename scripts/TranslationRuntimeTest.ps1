#requires -Version 7.4
param([ValidateSet('Preflight','Test','Recovery')][string]$Action='Preflight',[string]$RunRoot,[string]$GameRoot,[string]$DependencyRoot=$env:HF1TW_DEPENDENCY_ROOT,[string]$IdentitySha256,[switch]$AuthorizeTemporaryInstallAndRestore,[switch]$AuthorizeRecoveryRemoval,[switch]$SafeTestSaveConfirmed,[string]$EntryPath,[switch]$AuthorizePlayerPreferenceResetAndRestore)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Diagnostics.ps1')
. (Join-Path $PSScriptRoot 'Translation.PlayerPreferences.ps1')
. (Join-Path $PSScriptRoot 'Translation.Persistent.ps1')
. (Join-Path $PSScriptRoot 'GameProcess.ps1')

# Observe the prepared official files, borrowed loader and other modules. Exclude only paths
# covered by this transaction's own independent rollback inventory.
function Get-TranslationProtection {
    param([string]$GameRoot,[object]$Identity,[object]$Manifest,[object]$ValidationScope)
    $protected=@(foreach($file in $Identity.officialFiles){$hash=Get-DeploymentSha256 (Resolve-SafeDestination $GameRoot $file.path) $ValidationScope;if($hash -cne $file.sha256){throw ('TranslationOfficialDrift:'+ $file.path+' expected='+$file.sha256+' observed='+$hash)};[pscustomobject]@{path=$file.path;sha256=$hash;kind='Official'}})
    $loader=@($Identity.hostBinding.sharedLoaderFiles)
    foreach ($file in $loader) {
        $target=Resolve-SafeDestination $GameRoot $file.path
        # A borrowed marker bound as absent must remain absent, including after each
        # phase transition. The safe path helper refuses redirection and directory conflicts.
        $hash=Get-CoreFileSha $target $ValidationScope
        if ($hash -cne $file.sha256) { throw ("TranslationSharedLoaderDrift: "+$target+" expected="+$file.sha256+" observed="+$hash) }
        $protected+=[pscustomobject]@{path=$file.path;sha256=$hash;kind='SharedNeverRemove'}
    }
    $own=@(Get-PackageDestination $Manifest)+@($script:ReceiptRelative)
    if(-not $loader.Count){$own+=@($Manifest.sharedLoaderFiles.destination)}

    # A fresh loader has no borrowed rows. Enumerating them explicitly leaves
    # unrelated modules eligible for protection even when the set is empty.
    $borrowedPaths=@(foreach($row in $loader){$row.path})
    foreach ($sub in @('BepInEx/plugins','BepInEx/patchers','BepInEx/core')) {
        $directory=Resolve-SafeDestination $GameRoot $sub
        if (-not [IO.Directory]::Exists($directory)) { continue }
        # Check directory links as well as leaf files. Re-enumerate at write
        # boundaries so that a newly added patcher cannot hide behind a cached SHA.
        foreach ($item in Get-ChildItem -LiteralPath $directory -Recurse -Force -ErrorAction Stop) {
            Assert-NoReparsePath $item.FullName
            if ($item.PSIsContainer) { continue }
            $relative=[IO.Path]::GetRelativePath($GameRoot,$item.FullName).Replace('\','/')
            if ($relative -cin $own -or $relative -cin $borrowedPaths) { continue }
            $protected+=[pscustomobject]@{path=$relative;sha256=(Get-DeploymentSha256 $item.FullName $ValidationScope);kind='OtherModule'}
        }
    }
    return @($protected|Sort-Object path)
}

# Compare the live state with the original test transaction before any write.
# The caller owns the bounded hash leases; no lease survives a manual launch.
function Assert-TranslationProtection {
    param([object]$Guard,[object]$ValidationScope,[object]$Observation,[switch]$ObserveNewPhase)
    # A write is bound to its approved phase. Only a separate read-only preview
    # may observe a different Steam digest while retaining all original file claims.
    $game=if ($null -ne $Observation) { $Observation } else { Read-GameObservation $Guard.game $ValidationScope }
    if ($game.Running -or $game.Updating -or -not $game.BaselineAvailable -or
        $game.GameRoot -ine $Guard.game -or $game.BuildId -cne $Guard.buildId -or
        (-not $ObserveNewPhase -and $game.ManifestSha256 -cne $Guard.phaseManifestSha256)) {
        throw ("TranslationUnsafeObservation: originalSteam="+$Guard.steamSha256+" approvedPhaseSteam="+$Guard.phaseManifestSha256+" expectedBuild="+$Guard.buildId+" observed="+($game|ConvertTo-Json -Depth 8 -Compress))
    }
    $actual=@(Get-TranslationProtection $Guard.game $Guard.identity $Guard.manifest $ValidationScope)
    $expectedText=ConvertTo-Json -InputObject @($Guard.before) -Depth 8 -Compress
    $actualText=ConvertTo-Json -InputObject $actual -Depth 8 -Compress
    if ($expectedText -cne $actualText) { throw ("TranslationProtectedFilesChanged: expected="+$expectedText+" observed="+$actualText) }
    if (!$ObserveNewPhase -and $Guard.restoreClaim) { Assert-CoreRestoreOwner $Guard $ValidationScope }
}

# Recovery selects only the originating Test record, including its executable,
# checkout-independent run identity, Steam observation and protected inventory.
function Get-TranslationOriginalGuard {
    param([string]$Action,[string]$RunRoot,[string]$GameRoot,[string]$EntryPath,[string]$IdentitySha256,[object]$Identity,[object]$Manifest,[object]$Scope)
    $originalRecords=$null
    $known=if ($Action -ceq 'Recovery') {
        foreach ($dir in Get-ChildItem -LiteralPath $RunRoot -Directory -Filter 'records-*' | Sort-Object Name -Descending) {
            $path=Resolve-SafeDestination $dir.FullName 'protection.json'
            if ([IO.File]::Exists($path)) {
                $record=Read-HfStrictJson $path 12
                if ($record.action -ceq 'Test') { $originalRecords=$dir.FullName;$record; break }
            }
        }
    }
    if ($Action -ceq 'Recovery') {
        if ($null -eq $known -or $known.controlSha256 -cne $IdentitySha256 -or $known.entrySha256 -cne (Get-Sha256 $EntryPath) -or
            $known.game -ine $GameRoot -or $known.runRoot -ine $RunRoot) { throw 'TranslationRecoveryOriginalProtectionUnavailableOrChanged' }
    } else {
        $game=Read-GameObservation $GameRoot $Scope
        if ($game.Running -or $game.Updating -or -not $game.BaselineAvailable) {
            throw ("TranslationUnsafeObservation: Test requires a ready verified host; observed="+($game|ConvertTo-Json -Depth 8 -Compress))
        }
        $known=[pscustomobject]@{action=$Action;buildId=$game.BuildId;game=$GameRoot;runRoot=$RunRoot;entrySha256=(Get-Sha256 $EntryPath);controlSha256=$IdentitySha256;steamSha256=$game.ManifestSha256;before=@(Get-TranslationProtection $GameRoot $Identity $Manifest $Scope)}
    }
    $guard=[pscustomobject]@{game=$GameRoot;identity=$Identity;manifest=$Manifest;before=$known.before;steamSha256=$known.steamSha256;record=$known;originalRecords=$originalRecords;entryPath=$EntryPath;restoreClaim=$null;buildId=$known.buildId;phaseManifestSha256=$known.steamSha256}
    if ($Action -ceq 'Recovery') {
        # Persistent Recovery validates the original journal and all current inputs
        # together in its read-only restore preview (and again before actual writes).
        return $guard
    } else { Assert-TranslationProtection $guard $Scope }
    return $guard
}

# Start an elapsed-time measurement tagged as automatic work or operator wait and display its
# actual starting stage.
function Measure-TransactionPhase {
    param([string]$Name,[string]$Kind='Automatic')
    Write-Information ('[Phase/start] '+$Name+'; kind='+$Kind) -InformationAction Continue
    [pscustomobject]@{name=$Name;kind=$Kind;startUtc=[DateTime]::UtcNow.ToString('o');watch=[Diagnostics.Stopwatch]::StartNew()}
}

# Append timing, file reads, invalidations and final status for the current phase, keeping
# waiting time distinguishable from automatic work.
function Complete-TranslationPhase {
    param([object]$Phase,[object]$Results,[object]$ValidationScope,[string]$Status='Complete')
    $row=[pscustomobject]@{name=$Phase.name;kind=$Phase.kind;startUtc=$Phase.startUtc;endUtc=[DateTime]::UtcNow.ToString('o');elapsedMs=$Phase.watch.Elapsed.TotalMilliseconds;status=$Status;hashes=if($null -ne $ValidationScope){@($ValidationScope.Hashes.ToArray())}else{@()};invalidations=if($null -ne $ValidationScope){@($ValidationScope.Invalidations.ToArray())}else{@()}}
    $Results.Add($row)
    Write-Information ('[Phase/end] '+$row.name+'; status='+$Status+'; elapsedSeconds='+[Math]::Round($row.elapsedMs/1000,3)) -InformationAction Continue
}

# Display a transaction location independently of the operation outcome. When stdout
# is unavailable the existing failure formatter retains the reporting error on stderr.
function Write-TranslationLocation {
    param([string]$Message)
    try { Write-Information $Message -InformationAction Continue }
    catch { Write-HfFailure $_ ('Acceptance.LocationNotice: '+$Message) }
}

# Create the local evidence archive, reopen it and compare every member with its original bytes.
# Propagate archive or readback failure independently of restoration.
function Export-TranslationReturn {
    param([string]$RecordRoot)
    $zipPath=Join-Path $RecordRoot 'return-summary.zip'
    $files=@(Get-ChildItem -LiteralPath $RecordRoot -Recurse -File|ForEach-Object{Assert-NoReparsePath $_.FullName;[pscustomobject]@{path=[IO.Path]::GetRelativePath($RecordRoot,$_.FullName).Replace('\','/');sha256=(Get-Sha256 $_.FullName)}})
    $zip=[IO.Compression.ZipFile]::Open($zipPath,[IO.Compression.ZipArchiveMode]::Create)
    try{foreach($file in $files){[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $RecordRoot $file.path),$file.path)}}finally{$zip.Dispose()}
    $zip=[IO.Compression.ZipFile]::OpenRead($zipPath)
    try{if($zip.Entries.Count -ne $files.Count){throw 'TranslationReturnArchiveCount'};foreach($entry in $zip.Entries){$stream=$entry.Open();try{$hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}finally{$stream.Dispose()};if($hash -cne ($files|Where-Object path -ceq $entry.FullName).sha256){throw 'TranslationReturnArchiveReadback'}}}finally{$zip.Dispose()}
    return $zipPath
}

if($MyInvocation.InvocationName -eq '.'){return}

# Only the verified outer entry can supply the current control identity. Verify
# it again on Recovery before reading any originals or replaying a transaction.
try {
    if(-not $DependencyRoot -or -not $RunRoot -or -not $GameRoot -or -not $EntryPath){throw 'Missing transaction paths'}
    if($Action -ceq 'Test' -and (-not $AuthorizeTemporaryInstallAndRestore -or -not $SafeTestSaveConfirmed -or -not $AuthorizePlayerPreferenceResetAndRestore)){throw 'Missing installation, preference or safe-save authorization'}
    if($Action -ceq 'Recovery' -and $AuthorizeRecoveryRemoval -and -not $AuthorizePlayerPreferenceResetAndRestore){throw 'Missing preference restoration authorization'}
    $control=Resolve-SafeDestination $RunRoot 'control.json'
    if((Get-Sha256 $control) -cne $IdentitySha256){throw ('Changed transaction identity: '+$control)}
    $identity=Read-HfStrictJson $control
    $package=Resolve-SafeDestination $RunRoot 'package'
    $scope=Open-DeploymentValidationScope $GameRoot $package 'Preflight'
    try {
        $manifest=Read-Package $package $scope
        if($identity.schema -cne 'HF1TW.Acceptance/1' -or $manifest.ManifestSha256 -cne $identity.manifestSha256){throw 'Candidate manifest changed'}
        $result=Invoke-ManualObservationControl $Action $RunRoot $GameRoot $EntryPath $IdentitySha256 $identity $manifest.Manifest $scope ([bool]$AuthorizeRecoveryRemoval) ([bool]$AuthorizePlayerPreferenceResetAndRestore)
        if($result.PSObject.Properties.Name -notcontains 'records'){Write-TranslationLocation 'Preflight complete. No new operation records or return archive.'}
    } finally {if($scope.Active){Close-DeploymentValidationScope $scope}}
} catch { Write-HfFailure $_ 'Acceptance.Controller';exit 2 }
