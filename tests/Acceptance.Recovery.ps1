# Read exact file state for a bounded test-owned transaction. Detect directory
# substitutions and access errors separately from a genuinely missing file.
function Get-RecoveryTestState([string[]]$Paths) {
    foreach($path in $Paths | Sort-Object -Unique){
        Assert-NoReparsePath $path
        if(Test-Path -LiteralPath $path -ErrorAction Stop){
            $item=Get-Item -LiteralPath $path -ErrorAction Stop
            if($item.PSIsContainer){throw "Fixture expected a regular file: $path"}
            [ordered]@{path=$path;exists=$true;sha256=(Get-Sha256 $path)}
        }else{[ordered]@{path=$path;exists=$false;sha256=$null}}
    }
}

# Reopen the actual Test or Recovery return ZIP. Every original evidence member
# must be present exactly once and byte-identical to the record directory.
function Assert-RecoveryTestArchive([string]$Records,[string]$Outcome) {
    $index=Read-HfStrictJson (Join-Path $Records 'archive-readback.json')
    $path=Join-Path $Records 'return-summary.zip'
    if($index.archive -ine $path -or $index.operationOutcome -cne $Outcome -or $index.sha256 -cne (Get-Sha256 $path)){throw "Archive identity: $Records"}
    $files=@(Get-ChildItem -LiteralPath $Records -Recurse -File | Where-Object {$_.FullName -notin @($path,(Join-Path $Records 'archive-readback.json'))})
    $archive=[IO.Compression.ZipFile]::OpenRead($path)
    try{
        if($archive.Entries.Count -ne $files.Count){throw "Unexpected evidence archive count: $path"}
        foreach($file in $files){
            $relative=[IO.Path]::GetRelativePath($Records,$file.FullName).Replace('\','/')
            $member=$archive.GetEntry($relative)
            if($null -eq $member){throw "Missing evidence member: $relative"}
            $stream=$member.Open()
            try{$actual=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}
            finally{$stream.Dispose()}
            if($actual -cne (Get-Sha256 $file.FullName)){throw "Evidence member changed: $relative"}
        }
    }finally{$archive.Dispose()}
    return $index.sha256
}

# Obtain a genuine installed ownership receipt through the candidate BAT. The
# test host borrows that installation and temporarily lacks the shared loader.
# Only the captured, hash-checked fixture loader files are relocated by the harness.
function Test-IsolatedRecoveryWrite {
    $evidence=Join-Path $root 'recovery-evidence'
    [void][IO.Directory]::CreateDirectory($evidence)
    $priorLocal=$env:LOCALAPPDATA;$priorGame=$env:HF1TW_GAME_ROOT
    try{
        $env:LOCALAPPDATA=$local;$env:HF1TW_GAME_ROOT=$game
        Push-Location -LiteralPath $CandidateRoot
        try{$setup=Invoke-HfNative (Join-Path ([Environment]::SystemDirectory) 'cmd.exe') @('/d','/c','install.bat','--non-interactive') $evidence}
        finally{Pop-Location}
        if($setup.exitCode){throw "Original fixture installation failed: $($setup.exitCode)"}
    }finally{$env:LOCALAPPDATA=$priorLocal;$env:HF1TW_GAME_ROOT=$priorGame}
    $manifest=Read-HfStrictJson (Join-Path $CandidateRoot 'package/manifest.json')
    $receiptPath=Resolve-SafeDestination $game $script:ReceiptRelative
    $originalReceipt=Read-HfStrictJson $receiptPath
    if($originalReceipt.phase -cne 'Complete' -or $originalReceipt.manifestSha256 -cne (Get-Sha256 (Join-Path $CandidateRoot 'package/manifest.json'))){throw 'Player receipt does not identify the installed candidate'}
    foreach($file in $manifest.sharedLoaderFiles){
        $from=Resolve-SafeDestination $game $file.destination
        $to=Resolve-SafeDestination $evidence ('original-loader/'+$file.destination)
        if((Get-Sha256 $from) -cne $file.sha256){throw "Unexpected test-owned loader preimage: $from"}
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Move($from,$to)
    }
    $other=Resolve-SafeDestination $game 'BepInEx/plugins/Unrelated/other.txt'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($other))
    [IO.File]::WriteAllText($other,'SYNTHETIC UNOWNED DATA',$utf8)
    $owned=@($manifest.moduleFiles.destination)+@($manifest.sharedLoaderFiles.destination)
    $paths=@($owned|ForEach-Object {Resolve-SafeDestination $game $_})+@($receiptPath,$prefs,$other,$manifestPath,$workerPath)
    $paths+=@(Get-ChildItem -LiteralPath (Join-Path $game 'HouseFlipper_Data') -Recurse -File|ForEach-Object FullName)
    $before=@(Get-RecoveryTestState $paths)
    Write-NewJson (Join-Path $evidence 'before.json') $before
    $preparedRecovery=Join-Path $root 'prepared-recovery'
    & $hostPath -NoProfile -NonInteractive -File $prepare -CandidateRoot $CandidateRoot -DependencyRoot $DependencyRoot -GameRoot $game -OutputRoot $preparedRecovery -ObservationPlan $plan -LaunchTimeoutSeconds 10
    if($LASTEXITCODE){throw "Recovery fixture preparation failed: $LASTEXITCODE"}
    $entry=Join-Path $preparedRecovery 'Observe.ps1';$given=Get-Sha256 $entry
    $run=Join-Path $root 'incomplete'
    Invoke-IsolatedEntry 'incomplete-test' Test $run -Approved -ManualEvent -BlockAutomaticRestore -ExpectedCode 2
    $origin=@(Get-ChildItem -LiteralPath $run -Directory -Filter 'records-*')
    if($origin.Count -ne 1){throw 'Expected one original Test record'}
    $origin=$origin[0].FullName
    $proof=Read-HfStrictJson (Join-Path $origin 'restore-preview.json') 32
    $journalPath=Join-Path $run 'persistent/state.json'
    $state=Read-HfStrictJson $journalPath
    $installed=Read-HfStrictJson $receiptPath
    if($state.status -cne 'Installed' -or $state.cursor -le 0 -or $proof.transaction -cne $state.binding -or
       $installed.engineeringTransaction -cne $state.binding -or (Get-Sha256 $receiptPath) -cne $proof.observedReceipt -or
       (Get-Sha256 (Join-Path $run ('persistent/original/'+$script:ReceiptRelative))) -cne $installed.originalReceiptSha256 -or
       $installed.originalReceiptSha256 -cne ($before|Where-Object path -ceq $receiptPath).sha256 -or
       (Get-Sha256 $prefs) -ceq $prefHash){throw 'The original transaction was not demonstrably pending'}
    $testArchive=Assert-RecoveryTestArchive $origin 'FAILED'
    $chain=Test-AcceptanceExecutionChain $entry (Join-Path $run 'package') (Join-Path $repo 'scripts/Deployment.Identity.cs')
    if($chain.status -cne 'PASS'){throw 'Recovery entry transitive graph failed'}
    Write-NewJson (Join-Path $evidence 'static-chain.json') $chain

    # Check all mutation destinations and the complete originating transaction on
    # both sides of the no-authority preview, including preference and journal state.
    $originalRunFiles=@(Get-ChildItem -LiteralPath $run -Recurse -File -Force|ForEach-Object FullName)
    $pending=@(Get-RecoveryTestState ($paths+$originalRunFiles))
    Write-NewJson (Join-Path $evidence 'pending.json') $pending
    Invoke-IsolatedEntry 'incomplete-preview' Recovery $run -ExpectedCode 0
    $previewFiles=@(Get-ChildItem -LiteralPath $run -Recurse -File -Force|ForEach-Object FullName)
    $preview=@(Get-RecoveryTestState ($paths+$previewFiles))
    if((ConvertTo-Json $pending -Compress) -cne (ConvertTo-Json $preview -Compress)){throw 'Read-only preview changed transaction or host state'}
    Invoke-IsolatedEntry 'authorized-recovery' Recovery $run -RecoveryWrite -ExpectedCode 0
    $after=@(Get-RecoveryTestState $paths)
    if((ConvertTo-Json $before -Compress) -cne (ConvertTo-Json $after -Compress)){throw 'Recovery did not restore original files, absence, preferences or protected inputs'}
    $restored=Read-HfStrictJson $journalPath
    $records=@(Get-ChildItem -LiteralPath $run -Directory -Filter 'records-*' | Where-Object FullName -ne $origin)
    if($records.Count -ne 1 -or $restored.status -cne 'Restored' -or $restored.cursor -ne 0 -or $restored.pending -cne 'None' -or
       $restored.binding -cne $state.binding -or $restored.baselineSha256 -cne $state.baselineSha256){throw 'Recovery did not close the same authenticated journal'}
    $summary=Read-HfStrictJson (Join-Path $records[0].FullName 'summary.json') 32 -ReportNumbers
    if($summary.action -cne 'Recovery' -or $summary.removal -cne 'PASS' -or $summary.preferences -cne 'RESTORED'){throw 'Recovery record failed'}
    $recoveryArchive=Assert-RecoveryTestArchive $records[0].FullName 'COMPLETE'
    Write-NewJson (Join-Path $evidence 'after.json') $after
    Write-NewJson (Join-Path $evidence 'verified.json') ([ordered]@{entry=$entry;entrySha256=$given;run=$run;binding=$state.binding;
        originalReceipt=$installed.originalReceiptSha256;originalPreference=$prefHash;originalTestArchive=$testArchive;
        recoveryArchive=$recoveryArchive;initialCursor=$state.cursor;finalCursor=$restored.cursor;previewUnchanged=$true;stdin='Closed';realGame='NOT_EXECUTED'})
}
