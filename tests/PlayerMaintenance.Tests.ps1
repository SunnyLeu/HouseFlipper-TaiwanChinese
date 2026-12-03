# This file uses the existing Windows CLI fixture and command capture. Each archive is
# reopened independently of the publisher, including exports that legitimately have no files.
function Read-TestExport($Fixture,$Result) {
    $path=Join-Path $Fixture.root ('LocalData/HF1TW/Player/exports/'+$Result.summary.operation+'.zip')
    $archive=[IO.Compression.ZipFile]::OpenRead($path)
    try{
        $indexEntry=$archive.GetEntry('export-index.json')
        $reader=[IO.StreamReader]::new($indexEntry.Open(),[Text.UTF8Encoding]::new($false,$true))
        try{$index=$reader.ReadToEnd()|ConvertFrom-Json}finally{$reader.Dispose()}
        Check ($archive.Entries.Count -eq (1+$index.files.Count)) 'unexpected export member set'
        $digests=@{}
        foreach($file in $index.files){
            $entry=$archive.GetEntry($file.path)
            Check ($null -ne $entry -and $entry.Length -eq $file.bytes -and -not $digests.ContainsKey($file.path)) ('missing, duplicate or truncated '+$file.path)
            $stream=$entry.Open();$digest=[Security.Cryptography.SHA256]::Create()
            try{$digests[$file.path]=[Convert]::ToHexString($digest.ComputeHash($stream)).ToLowerInvariant()}finally{$stream.Dispose();$digest.Dispose()}
            Check ($digests[$file.path] -ceq $file.sha256) ('member bytes differ from index: '+$file.path)
        }
        return [pscustomobject]@{path=$path;index=$index;members=$digests}
    }finally{$archive.Dispose()}
}
Case 'diagnostic export with no host or historical sources contains only its index' {
    $f=Initialize-PlayerFixture -NoHost
    $result=Invoke-Cli $f Export
    Check ($result.exitCode -eq 0 -and -not [IO.Directory]::Exists($f.game)) 'empty export required a host'
    $export=Read-TestExport $f $result
    Check ($export.members.Count -eq 0 -and $export.index.installation.Count -eq 0 -and $export.index.sourceFailures.Count -eq 0) 'empty export invented a source'
    Check ($export.index.currentSession -ceq 'UNKNOWN' -and $export.index.rawLog -ceq 'MISSING_CURRENT_SESSION_UNKNOWN') 'empty export claimed game loading'
}
Case 'diagnostic export after game removal retains linked WER, Unity, dump and generations' {
    $f=Initialize-PlayerFixture -NoHost
    $local=Join-Path $f.root 'LocalData'
    $wer=Join-Path $f.root 'ProgramData/Microsoft/Windows/WER/ReportArchive/AppCrash_HouseFlipper.exe_fixture'
    $unity=Join-Path $f.root 'LocalLow/Empyrean/House Flipper Game'
    $dump=Join-Path $local 'CrashDumps/HouseFlipper.exe.47.dmp'
    $reportId='96a7df3d-fc03-4ec5-9cda-b9608da43d21'
    $exe=Join-Path $f.game 'HouseFlipper.exe'
    $incident=[DateTime]::UtcNow.AddHours(-2)
    Write-Text (Join-Path $wer 'Report.wer') ("EventType=APPCRASH"+[Environment]::NewLine+"AppPath=$exe"+[Environment]::NewLine+"EventTime="+$incident.ToFileTimeUtc()+[Environment]::NewLine+"ReportIdentifier=$reportId")
    Write-Text $dump 'SYNTHETIC TEST ONLY: not a real dump'
    [IO.File]::Copy($dump,(Join-Path $wer 'memory.hdmp'))
    Write-Text (Join-Path $local 'CrashDumps/AnotherGame.exe.47.dmp') 'SYNTHETIC UNRELATED'
    Write-Text (Join-Path $unity 'Player.log') 'SYNTHETIC CURRENT UNITY'
    Write-Text (Join-Path $unity 'Player-prev.log') 'SYNTHETIC PREVIOUS GENERATION'
    Write-Text (Join-Path $unity 'Crashes/Incident/error.log') 'SYNTHETIC STACK'
    foreach($id in @(21,22,23)){
        $appPath=if($id -eq 23){Join-Path $f.root 'other/HouseFlipper.exe'}else{$exe}
        $escaped=[Security.SecurityElement]::Escape($appPath)
        $xml="<Event><System><Provider Name='Application Error'/><EventID>1000</EventID><EventRecordID>$id</EventRecordID><TimeCreated SystemTime='$($incident.AddSeconds($id).ToString('o'))'/></System><EventData><Data Name='AppName'>HouseFlipper.exe</Data><Data Name='AppPath'>$escaped</Data><Data Name='ProcessId'>47</Data><Data Name='ProcessCreationTime'>$id</Data></EventData></Event>"
        Write-Text (Join-Path $f.root ('ProgramData/fixture-events/'+$id+'.xml')) $xml
    }
    $history=Join-Path $local 'HF1TW/Player/logs/a-before-crash'
    Json (Join-Path $history 'summary.json') @{schema='HF1TW.PlayerOperation/1';action='Install';game=@{root=$f.game};startedUtc=$incident.AddMinutes(-4).ToString('o');endedUtc=$incident.AddMinutes(-3).ToString('o')}
    foreach($id in 1..6){Write-Text (Join-Path $local ('HF1TW/Player/logs/z'+$id+'/operation.jsonl')) 'SYNTHETIC NEWER OPERATION'}
    $result=Invoke-Cli $f Export
    Check ($result.exitCode -eq 0) 'export required a current host or plugin'
    $export=Read-TestExport $f $result
    Check ($export.index.schema -ceq 'HF1TW.PlayerExport/2' -and $export.index.sourceFailures.Count -eq 0) 'unexpected export schema or failed probe'
    $dumps=@($export.index.probes|Where-Object {$_.source -ceq $dump -or $_.source -ceq (Join-Path $wer 'memory.hdmp')})
    Check ($dumps.Count -eq 2 -and $dumps[0].member -ceq $dumps[1].member -and $export.members[$dumps[0].member] -ceq (Hash $dump)) 'dump bytes or source aliases lost'
    Check ($export.members.ContainsKey('a-before-crash/summary.json') -and $export.members['unity/Player-prev.log'] -ceq (Hash (Join-Path $unity 'Player-prev.log'))) 'historical transaction or rotated log lost'
    Check ($export.members.ContainsKey('windows/Application-21.xml') -and $export.members.ContainsKey('windows/Application-22.xml') -and -not $export.members.ContainsKey('windows/Application-23.xml')) 'same-PID generations merged or wrong executable included'
    Check (-not @($export.index.files|Where-Object {$_.source -like '*AnotherGame*'}).Count) 'unrelated dump included'
}
Case 'diagnostic export rejects a redirected app.info product and keeps verified HF1 evidence' {
    $f=Initialize-PlayerFixture
    $correct=Join-Path $f.root 'LocalLow/Empyrean/House Flipper Game/Player.log'
    $unrelated=Join-Path $f.root 'LocalLow/Other Studio/Other Product/Crashes/Report/other.dmp'
    Write-Text (Join-Path $f.game 'HouseFlipper_Data/app.info') ('Other Studio'+[Environment]::NewLine+'Other Product')
    Write-Text $correct 'SYNTHETIC REAL PRODUCT IDENTITY'
    Write-Text $unrelated 'SYNTHETIC UNRELATED SOURCE'
    $result=Invoke-Cli $f Export
    $export=Read-TestExport $f $result
    Check ($result.exitCode -eq 0 -and $export.index.sourceCompleteness -ceq 'PARTIAL') 'identity conflict lost or all collection blocked'
    Check ($export.members['unity/Player.log'] -ceq (Hash $correct) -and -not @($export.index.probes|Where-Object {$_.source -like '*Other Product*'}).Count) 'foreign crash directory accessed or verified game log lost'
    Check (@($export.index.sourceFailures|Where-Object stage -CEQ 'Player.Export.UnityIdentity').Count -eq 1) 'identity refusal lacks original evidence'
}
Case 'diagnostic export archives verified partial bytes after a mid-stream source read failure' {
    $f=Initialize-PlayerFixture -NoHost
    $unity=Join-Path $f.root 'LocalLow/Empyrean/House Flipper Game'
    $log=Join-Path $unity 'Player.log'
    Write-Text $log ([string]::new([char]'A',196608))
    $held=[IO.File]::Open($log,'Open','ReadWrite',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try{
        $held.Lock(131072,65536)
        $result=Invoke-Cli $f Export
    }finally{$held.Dispose()}
    Check ($result.exitCode -eq 0 -and $result.summary.exportCompleteness -ceq 'PARTIAL') 'partial source prevented export or reported complete'
    $export=Read-TestExport $f $result
    $probe=@($export.index.probes|Where-Object source -CEQ $log)
    $row=@($export.index.files|Where-Object source -CEQ $log)
    Check ($probe.Count -eq 1 -and $probe[0].status -ceq 'PARTIAL_READ' -and $probe[0].member -ceq 'unity/Player.log.partial') 'truncated bytes identified as complete original'
    Check ($row.Count -eq 1 -and $row[0].bytes -eq 131072 -and $row[0].readStartBytes -eq 196608 -and $export.members.ContainsKey($row[0].path)) 'partial byte range or member missing'
}
foreach($blocked in @('LoaderLog','HistoricalRecord')){
    Case ('diagnostic export preserves other originals when a source is locked: '+$blocked) {
        $f=Initialize-PlayerFixture
        $raw=Join-Path $f.game 'BepInEx/LogOutput.log'
        $old=Join-Path $f.root 'LocalData/HF1TW/Player/logs/saved/failure.original.log'
        Write-Text $old ('SYNTHETIC HISTORY '+[char]0x932f+$f.root)
        [IO.File]::WriteAllBytes($raw,[byte[]]@(0,255,13,10,129,3))
        $locked=if($blocked -ceq 'LoaderLog'){$raw}else{$old}
        $retained=if($blocked -ceq 'LoaderLog'){$old}else{$raw}
        $retainedMember=if($blocked -ceq 'LoaderLog'){'saved/failure.original.log'}else{'LogOutput.original.log'}
        $absentMember=if($blocked -ceq 'LoaderLog'){'LogOutput.original.log'}else{'saved/failure.original.log'}
        $expected=Hash $retained
        $lease=[IO.File]::Open($locked,'Open','Read','None')
        try{$result=Invoke-Cli $f Export}finally{$lease.Dispose()}
        Check ($result.exitCode -eq 0 -and $result.summary.exportCompleteness -ceq 'PARTIAL' -and $result.stdout.Contains($messages.exportPartial)) 'verified partial export was not identified'
        $export=Read-TestExport $f $result
        $failures=@($export.index.sourceFailures)
        Check ($export.index.sourceCompleteness -ceq 'PARTIAL' -and $export.index.currentSession -ceq 'UNKNOWN' -and $failures.Count -eq 1) 'partial attribution or failed source count'
        Check ($failures[0].source -ceq $locked -and $failures[0].error.Contains('System.IO.IOException') -and $failures[0].stage -ceq 'Player.Export.SourceOpen') 'source identity or native cause was lost'
        $expectedRaw=if($blocked -ceq 'LoaderLog'){'READ_FAILED_CURRENT_SESSION_UNKNOWN'}else{'OBSERVED_BYTES_UNCLASSIFIED_CURRENT_SESSION_UNKNOWN'}
        Check ($export.index.rawLog -ceq $expectedRaw -and $export.members[$retainedMember] -ceq $expected -and -not $export.members.ContainsKey($absentMember)) 'unreadable source was published or readable bytes lost'
        $errorPath=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation+'/failure.original.log')
        $detail=[IO.File]::ReadAllText($errorPath)
        Check ($export.members['export-diagnostics.original.log'] -ceq (Hash $errorPath) -and $detail.Contains($locked) -and $detail.Contains('ScriptStackTrace=') -and $detail.Contains('System.IO.IOException')) 'raw source failure did not reach the archive'
        Assert-PreservedFile $f
    }
}
Case 'diagnostic export refuses an obstructed archive and preserves independently acquired bytes' {
    $f=Initialize-PlayerFixture -NoHost
    $old=Join-Path $f.root 'LocalData/HF1TW/Player/logs/saved/failure.original.log'
    Write-Text $old ('SYNTHETIC ARCHIVE SOURCE '+$f.root)
    $result=Invoke-Cli $f Export -BlockExportArchive
    $stage=Join-Path $f.root ('LocalData/HF1TW/Player/exports/'+$result.summary.operation)
    $cause=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation+'/failure.original.log')
    Check ($result.exitCode -eq 1 -and $result.summary.status -ceq 'FAILED' -and [IO.Directory]::Exists($stage+'.zip') -and -not [IO.File]::Exists($stage+'.zip')) 'obstruction reported as a verified archive'
    Check ((Hash (Join-Path $stage 'saved/failure.original.log')) -ceq (Hash $old) -and [IO.File]::Exists((Join-Path $stage 'export-index.json'))) 'staged source or index missing after archive failure'
    Check ([IO.File]::ReadAllText($cause).Contains($stage+'.zip') -and -not $result.stdout.Contains($messages.exported)) 'archive cause missing or success displayed'
}
Case 'diagnostic export refuses changed member bytes on actual ZIP readback' {
    $f=Initialize-PlayerFixture -NoHost
    $history=Join-Path $f.root 'LocalData/HF1TW/Player/logs/saved'
    $first=Join-Path $history 'operation.jsonl'
    Write-Text $first '{"fixture":"original operation"}'
    Write-Text (Join-Path $history 'summary.json') '{"fixture":"second source"}'
    $last=Join-Path $history 'failure.original.log'
    Write-Text $last ('SYNTHETIC EXPORT READBACK WINDOW'+[Environment]::NewLine+[string]::new([char]'X',524288))
    $result=Invoke-Cli $f Export -ChangeExportMember
    $stage=Join-Path $f.root ('LocalData/HF1TW/Player/exports/'+$result.summary.operation)
    $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation)
    Check ($result.exitCode -eq 1 -and $result.summary.primaryFailure -ceq 'PlayerExportArchiveHash' -and -not $result.stdout.Contains($messages.exported)) 'actual archive readback ignored changed member bytes'
    $archive=[IO.Compression.ZipFile]::OpenRead($stage+'.zip')
    try{
        $reader=[IO.StreamReader]::new($archive.GetEntry('saved/operation.jsonl').Open())
        try{Check ($reader.ReadToEnd() -ceq 'SYNTHETIC EXTERNAL STAGING CHANGE') 'failed ZIP lacks the observed foreign contents'}finally{$reader.Dispose()}
    }finally{$archive.Dispose()}
    $index=Get-Content -Raw -LiteralPath (Join-Path $stage 'export-index.json')|ConvertFrom-Json
    $member=@($index.files|Where-Object path -CEQ 'saved/operation.jsonl')
    $raw=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
    Check ($member.Count -eq 1 -and $member[0].sha256 -ceq (Hash $first) -and $raw.Contains((Hash $first)) -and $raw.Contains((Hash (Join-Path $stage 'saved/operation.jsonl')))) 'acquired, archived and rejected identities are not distinguishable'
}
# Exercise the release digest through each actual removal entry. A changed revision
# must fail before asking for consent. Every changed inventory must leave the original
# installation and a same-category, unlisted fixture file untouched.
foreach($entryKind in @('Extracted','Persistent')){
    Case ('removal policy release identity '+$entryKind) {
        $f=Initialize-PlayerFixture
        $bundle=Copy-TestBundle
        $first=Invoke-Cli $f Install -Bundle $bundle
        Check ($first.exitCode -eq 0) 'fixture installation failed'
        if($entryKind -ceq 'Persistent'){$bundle=Split-Path -Parent $first.summary.uninstall}
        $file=Join-Path $bundle 'tools/removal-list.json'
        $original=[IO.File]::ReadAllBytes($file)
        $text=[Text.Encoding]::UTF8.GetString($original)
        $fixed=@(($text|ConvertFrom-Json).files|ForEach-Object {
            $path=Join-Path $f.game $_.path
            @{path=$path;sha256=(Hash $path)}
        })
        $extra='BepInEx/core/PolicyFixture.dll'
        $unlisted=Join-Path $f.game $extra
        Write-Text $unlisted 'SYNTHETIC TEST ONLY; unlisted entry'
        $unlistedDigest=Hash $unlisted
        foreach($variant in @('Revision','Missing','Added','Replaced','Category')){
            $policy=$text|ConvertFrom-Json
            switch($variant){
                'Revision' {$policy.revision++}
                'Missing' {$policy.files=@($policy.files|Select-Object -Skip 1)}
                'Added' {$policy.files+=@([pscustomobject]@{path=$extra;category='SharedLoader'})}
                'Replaced' {$row=@($policy.files|Where-Object category -CEQ 'SharedLoader')[-1];$row.path=$extra}
                'Category' {$policy.files[0].category='Receipt'}
            }
            Json $file $policy
            $answer=if($variant -ceq 'Revision'){'N'}else{'Y'}
            $result=Invoke-Cli $f Uninstall -Bundle $bundle -Answer $answer
            Check ($result.exitCode -eq 1 -and $result.summary.primaryFailure -ceq 'PlayerRemovalPolicyIdentity' -and $result.summary.deletedCount -eq 0 -and $result.summary.gameMutationState -ceq 'UNCHANGED') ('policy identity accepted or reported the wrong reason: '+$variant)
            foreach($row in $fixed){Check ((Hash $row.path) -ceq $row.sha256) ('listed bytes changed: '+$row.path)}
            Assert-PreservedFile $f;Check ((Hash $unlisted) -ceq $unlistedDigest) 'unlisted bytes changed'
        }
        [IO.File]::WriteAllBytes($file,$original)
        $result=Invoke-Cli $f Uninstall -Bundle $bundle -Answer Y
        Check ($result.exitCode -eq 0 -and $result.summary.fixedListSha256 -ceq (Hash $file) -and $result.summary.deletedCount -eq $fixed.Count) 'valid fixed policy could not remove installed files'
        Check ((Hash $unlisted) -ceq $unlistedDigest) 'unlisted file lost after valid removal'
    }
}
Case 'library discovery preserves independent installations' {
    $bad=Initialize-PlayerFixture;$valid=Initialize-PlayerFixture;$second=Initialize-PlayerFixture
    Write-Text $bad.manifest '"appid" "0"'
    $records=Join-Path $bad.root 'discovery'
    [void][IO.Directory]::CreateDirectory($records)
    $context=[pscustomobject]@{records=$records}
    $badLib=Join-Path $bad.root 'Steam';$goodLib=Join-Path $valid.root 'Steam'
    $vdf=Join-Path $badLib 'steamapps/libraryfolders.vdf'
    Write-Text $vdf ('"path" "'+$goodLib.Replace('\','\\')+'"')
    . (Join-Path $CandidateRoot 'tools/PlayerEngine.ps1')
    if(-not ('HF1TW.Player.NativeFile' -as [type])){Add-Type -Path (Join-Path $CandidateRoot 'tools/PlayerSupport.cs')}
    $environment=[pscustomobject]@{steam=@($badLib);selected=$null}
    $games=@(Find-PlayerInstallation $environment $context)
    Check ($games.Count -eq 1 -and $games[0].root -ceq $valid.game) 'earlier bad manifest hid the later valid installation'
    $environment.steam=@($goodLib,$badLib)
    $games=@(Find-PlayerInstallation $environment $context)
    Check ($games.Count -eq 1 -and $games[0].root -ceq $valid.game) 'later bad manifest invalidated an earlier valid installation'
    $environment.steam+=@(Join-Path $second.root 'Steam')
    Check (@(Find-PlayerInstallation $environment $context).Count -eq 2) 'multiple valid installations merged'
    $original=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
    Check ($original.Contains('Player.Discovery.AppManifest') -and $original.Contains('PlayerSteamAppId') -and $original.Contains($bad.manifest)) 'original manifest error not retained'
    $environment.selected=$bad.game
    $cause=$null;try{[void](Find-PlayerInstallation $environment $context)}catch{$cause=$_}
    Check ($null -ne $cause -and $cause.Exception.Message.Contains('PlayerSteamAppId')) 'explicit invalid selection silently changed'
    [IO.File]::Delete($vdf)
    $environment.selected=$null;$environment.steam=@($badLib)
    Check (@(Find-PlayerInstallation $environment $context).Count -eq 0) 'all invalid yielded a usable location'
}
# Make one earlier tool distribution by changing a comment in a tool and rebinding its real
# manifest and checksums. Every module byte and the package manifest are left identical.
function Get-TestToolBundle {
    $root=Join-Path $testRoot 'prior-tools'
    if([IO.Directory]::Exists($root)){return $root}
    Copy-Item -LiteralPath $CandidateRoot -Destination $root -Recurse
    $tool=Join-Path $root 'tools/PlayerConsole.ps1'
    [IO.File]::AppendAllText($tool,([Environment]::NewLine+'# Synthetic earlier tool distribution.'+[Environment]::NewLine),[Text.Encoding]::ASCII)
    $path=Join-Path $root 'player-manifest.json'
    $data=Get-Content -LiteralPath $path -Raw -Encoding UTF8|ConvertFrom-Json
    $row=@($data.files|Where-Object path -CEQ 'tools/PlayerConsole.ps1')
    Check ($row.Count -eq 1) 'missing tool inventory row'
    $row[0].sha256=Hash $tool;$row[0].bytes=([IO.FileInfo]$tool).Length
    Json $path $data
    [IO.File]::WriteAllLines((Join-Path $root 'SHA256SUMS.txt'),[string[]](@($data.files|ForEach-Object {$_.sha256+'  '+$_.path})+@((Hash $path)+'  player-manifest.json')),[Text.UTF8Encoding]::new($false))
    Check ((Hash (Join-Path $root 'package/manifest.json')) -ceq (Hash (Join-Path $CandidateRoot 'package/manifest.json')) -and (Hash $path) -cne (Hash (Join-Path $CandidateRoot 'player-manifest.json'))) 'test distributions do not have the required identities'
    return $root
}
Case 'module reuse independently restores an absent shared loader' {
    $f=Initialize-PlayerFixture
    $first=Invoke-Cli $f Install -Bundle (Get-TestToolBundle)
    Check ($first.exitCode -eq 0) 'old maintenance distribution failed to install'
    $moduleBefore=Get-InstalledFileState $f
    $rows=(Get-Content -LiteralPath (Join-Path $CandidateRoot 'player-manifest.json') -Raw|ConvertFrom-Json).loader
    foreach($row in $rows){[IO.File]::Delete((Join-Path $f.game $row.destination))}
    $result=Invoke-Cli $f Install
    Check ($result.exitCode -eq 0 -and $result.summary.reusedModule) 'intact module was not reused'
    foreach($row in $rows){Check ((Hash (Join-Path $f.game $row.destination)) -ceq $row.sha256) ('success without loader readback: '+$row.destination)}
    Check (@($result.summary.sharedInstalledFiles).Count -eq $rows.Count -and $first.summary.uninstall -cne $result.summary.uninstall) 'actual shared creations or new tool locator missing'
    Assert-InstalledFileState $f $moduleBefore;Assert-PreservedFile $f
    $again=Invoke-Cli $f Install
    Check ($again.exitCode -eq 0 -and $again.summary.reusedModule -and -not $again.summary.sharedInstalled -and @($again.summary.sharedInstalledFiles).Count -eq 0) 'complete module and loader could not be reused without writing'
    Assert-InstalledFileState $f $moduleBefore;Assert-PreservedFile $f
}
Case 'shared loader retries only its current interrupted installation' {
    $f=Initialize-PlayerFixture
    $first=Invoke-Cli $f Install -Bundle (Get-TestToolBundle)
    Check ($first.exitCode -eq 0) 'earlier installation failed'
    $prior=Split-Path -Parent $first.summary.uninstall
    $journal=Join-Path (Split-Path -Parent $prior) 'shared-loader.json'
    $old=[IO.File]::ReadAllBytes($journal)
    Check ((Invoke-Cli $f Uninstall -Bundle $prior -Answer Y).exitCode -eq 0) 'earlier removal failed'
    $manifest=[IO.File]::ReadAllBytes($f.manifest)
    try{$stop=Invoke-Cli $f Install -InterruptShared}finally{[IO.File]::WriteAllBytes($f.manifest,$manifest)}
    $files=@($stop.summary.sharedInstalledFiles)
    $rows=(Get-Content -LiteralPath (Join-Path $CandidateRoot 'player-manifest.json') -Raw|ConvertFrom-Json).loader
    Check ($stop.exitCode -eq 1 -and $files.Count -gt 0 -and $files.Count -lt $rows.Count) 'no measured interrupted publication'
    $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$stop.summary.operation)
    $previous=Join-Path $records 'rollback/shared-loader.original.json'
    Check ((Hash $previous) -cne (Hash $journal) -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($previous)) -ceq [Convert]::ToBase64String($old)) 'previous journal preimage lost'
    $pending=[IO.File]::ReadAllBytes($journal)
    $data=Get-Content -Raw -LiteralPath $journal|ConvertFrom-Json
    Check ($data.operation -ceq $stop.summary.operation -and $data.bundleId -ceq (Hash (Join-Path $CandidateRoot 'player-manifest.json'))) 'pending transaction not bound to this operation and distribution'
    $locator=Join-Path (Split-Path -Parent $prior) 'active.json'
    $locatorBefore=Hash $locator
    [IO.File]::WriteAllBytes($journal,$old)
    $invalid=Invoke-Cli $f Install
    Check ($invalid.exitCode -eq 1 -and $invalid.summary.gameMutationState -ceq 'UNCHANGED' -and (Hash $locator) -ceq $locatorBefore) 'another generation authorized resume'
    [IO.File]::WriteAllBytes($journal,$pending)
    $path=Join-Path $f.game $files[0].destination
    $saved=$path+'.fixture-original';[IO.File]::Move($path,$saved)
    try{
        [IO.File]::Copy($saved,$path)
        $invalid=Invoke-Cli $f Install
        Check ($invalid.exitCode -eq 1 -and $invalid.summary.primaryFailure -ceq 'PlayerSharedResumePublication' -and $invalid.summary.gameMutationState -ceq 'UNCHANGED') 'equal external bytes authorized resume'
        Write-Text $path 'SYNTHETIC EXTERNAL LOADER'
        $invalid=Invoke-Cli $f Install
        Check ($invalid.exitCode -eq 1 -and $invalid.summary.primaryFailure -ceq 'PlayerSharedLoaderMismatch' -and (Hash $locator) -ceq $locatorBefore) 'different external bytes authorized resume'
    }finally{[IO.File]::Delete($path);[IO.File]::Move($saved,$path)}
    $result=Invoke-Cli $f Install
    Check ($result.exitCode -eq 0 -and @($result.summary.sharedInstalledFiles).Count+$files.Count -eq $rows.Count) 'valid pending transaction did not resume'
    foreach($row in $rows){Check ((Hash (Join-Path $f.game $row.destination)) -ceq $row.sha256) ('missing shared destination '+$row.destination)}
    [IO.File]::Delete((Join-Path $f.game $rows[-1].destination))
    $invalid=Invoke-Cli $f Install
    Check ($invalid.exitCode -eq 1 -and $invalid.summary.primaryFailure -ceq 'PlayerSharedResumeNotPending' -and $invalid.summary.gameMutationState -ceq 'UNCHANGED') 'completed transaction authorized unrelated partial state'
    Assert-PreservedFile $f
}
foreach($boundary in @('AfterSharedMove','BeforeSharedMove')){
    Case ('abrupt shared file publication '+$boundary) {
        $f=Initialize-PlayerFixture
        $stop=Invoke-Cli $f Install -LocatorReadback $boundary
        Check ($stop.exitCode -eq 86 -and [IO.File]::ReadAllText((Join-Path $stop.records 'shared-boundary.txt')) -ceq $boundary) 'isolated tool did not reach the intended boundary'
        $first=Join-Path $f.game '.doorstop_version'
        $instance=@(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Directory)[0].FullName
        $journal=Join-Path $instance 'shared-loader.json'
        $id=(Get-Content -Raw -LiteralPath $journal|ConvertFrom-Json).operation
        $staged=$first+'.hf1tw-'+$id+'.tmp'
        Check (-not [IO.File]::Exists((Join-Path $instance 'active.json'))) 'unfinished loader published a locator'
        Check ([IO.File]::Exists($first) -eq ($boundary -ceq 'AfterSharedMove')) 'unexpected destination at interruption'
        if($boundary -ceq 'BeforeSharedMove'){
            $original=$staged+'.fixture-original';[IO.File]::Move($staged,$original)
            try{
                [IO.File]::Copy($original,$staged)
                $bad=Invoke-Cli $f Install
                Check ($bad.exitCode -eq 1 -and $bad.summary.gameMutationState -ceq 'UNCHANGED' -and -not [IO.File]::Exists($first)) 'unrelated staged file adopted'
            }finally{[IO.File]::Delete($staged);[IO.File]::Move($original,$staged)}
        }
        $again=Invoke-Cli $f Install
        Check ($again.exitCode -eq 0 -and (Get-Content -Raw -LiteralPath $journal|ConvertFrom-Json).operation -ceq $id -and -not [IO.File]::Exists($staged)) 'proved interrupted transaction could not finish in place'
        Assert-PreservedFile $f
    }
}
Case 'verified shared marker denies delete access through publication' {
    $f=Initialize-PlayerFixture
    $result=Invoke-Cli $f Install -LocatorReadback SharedDeleteAccess
    $observation=Get-Content -Raw -LiteralPath (Join-Path $result.records 'shared-boundary.txt')|ConvertFrom-Json
    Check ($result.exitCode -eq 0 -and $observation.disposition -ceq 'ERROR_SHARING_VIOLATION') 'stage did not retain exclusive ownership through publication'
    $marker='.doorstop_version'
    $instance=Split-Path -Parent (Split-Path -Parent $result.summary.uninstall)
    $journal=Get-Content -Raw -LiteralPath (Join-Path $instance 'shared-loader.json')|ConvertFrom-Json
    $proof=Get-Content -Raw -LiteralPath (Join-Path $instance ('loader-'+$journal.operation+'/'+$marker+'.json'))|ConvertFrom-Json
    $published=@($result.summary.sharedInstalledFiles|Where-Object destination -CEQ $marker)
    $target=Join-Path $f.game $marker
    Check ($published.Count -eq 1 -and $published[0].operation -ceq $journal.operation -and $proof.operation -ceq $journal.operation -and $proof.destination -ceq $marker -and $proof.identity -and $published[0].identity -ceq $proof.identity) 'published marker differed from the proved file'
    Check ($observation.stage -ceq ($target+'.hf1tw-'+$journal.operation+'.tmp') -and -not [IO.File]::Exists($observation.stage) -and (Hash $target) -ceq $proof.sha256) 'marker readback or stage disposition differed'
    Assert-PreservedFile $f
}
Case 'occupied shared publication retains external file and reports actual staging bytes' {
    $f=Initialize-PlayerFixture
    $stop=Invoke-Cli $f Install -LocatorReadback SharedOccupied
    $first=Join-Path $f.game '.doorstop_version'
    Check ($stop.exitCode -eq 1 -and $stop.summary.pendingSharedStage -and [IO.File]::Exists($stop.summary.pendingSharedStage) -and $stop.summary.gameMutationState -ceq 'PARTIAL_OR_UNCONFIRMED') 'retained staging bytes reported as unchanged'
    Check ([IO.File]::ReadAllText($first) -ceq 'SYNTHETIC EXTERNAL FILE' -and $stop.summary.sharedInstalledFiles.Count -eq 0) 'foreign destination was changed or reported as installed'
    [IO.File]::Delete($first)
    $again=Invoke-Cli $f Install
    Check ($again.exitCode -eq 0 -and -not [IO.File]::Exists($stop.summary.pendingSharedStage)) 'proved stage could not resume after the external occupant left'
    Assert-PreservedFile $f
}
foreach($markerState in @('Present','Absent')){
    Case ('complete loader retires pending authority with marker '+$markerState) {
        $f=Initialize-PlayerFixture
        $stop=Invoke-Cli $f Install -LocatorReadback BeforeSharedCompletion
        Check ($stop.exitCode -eq 86 -and [IO.File]::Exists((Join-Path $stop.records 'shared-boundary.txt'))) 'tool did not stop before loader transaction completion'
        $instance=@(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Directory)[0].FullName
        $journal=Get-Content -LiteralPath (Join-Path $instance 'shared-loader.json') -Raw|ConvertFrom-Json
        $marker=Join-Path $f.game '.doorstop_version'
        if($markerState -ceq 'Absent'){[IO.File]::Delete($marker)}
        $end=Join-Path $instance ('loader-'+$journal.operation+'/complete.json')
        Check (-not [IO.File]::Exists($end)) 'transaction already completed before retry'
        $again=Invoke-Cli $f Install
        Check ($again.exitCode -eq 0 -and [IO.File]::Exists($end) -and $again.summary.sharedInstalledFiles.Count -eq 0 -and [IO.File]::Exists($marker) -eq ($markerState -ceq 'Present')) 'borrowed installation lost optional marker state or left pending authority'
        $target=Join-Path $f.game 'winhttp.dll'
        $staged=$target+'.hf1tw-'+$journal.operation+'.tmp';[IO.File]::Move($target,$staged)
        $bad=Invoke-Cli $f Install
        Check ($bad.exitCode -eq 1 -and $bad.summary.primaryFailure -ceq 'PlayerSharedResumeNotPending' -and [IO.File]::Exists($staged) -and -not [IO.File]::Exists($target)) 'retired transaction adopted a later external relocation'
        Assert-PreservedFile $f
    }
}
Case 'interrupted loader repair preserves the reusable module and locator' {
    $f=Initialize-PlayerFixture
    $first=Invoke-Cli $f Install -Bundle (Get-TestToolBundle)
    Check ($first.exitCode -eq 0) 'earlier installation failed'
    $locator=Join-Path (Split-Path -Parent (Split-Path -Parent $first.summary.uninstall)) 'active.json'
    $locatorBefore=Hash $locator;$moduleBefore=Get-InstalledFileState $f
    $rows=(Get-Content -LiteralPath (Join-Path $CandidateRoot 'player-manifest.json') -Raw|ConvertFrom-Json).loader
    foreach($row in $rows){[IO.File]::Delete((Join-Path $f.game $row.destination))}
    $manifest=[IO.File]::ReadAllBytes($f.manifest)
    try{$stop=Invoke-Cli $f Install -InterruptShared}finally{[IO.File]::WriteAllBytes($f.manifest,$manifest)}
    $written=@($stop.summary.sharedInstalledFiles)
    Check ($stop.exitCode -eq 1 -and $written.Count -gt 0 -and $written.Count -lt $rows.Count -and (Hash $locator) -ceq $locatorBefore) 'incomplete loader changed locator or returned success'
    $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$stop.summary.operation)
    Check ((Hash (Join-Path $records 'rollback/active.original.json')) -ceq $locatorBefore) 'actual locator preimage was not preserved'
    Assert-InstalledFileState $f $moduleBefore;Assert-PreservedFile $f
    $again=Invoke-Cli $f Install
    Check ($again.exitCode -eq 0 -and $again.summary.reusedModule -and $again.summary.sharedInstalledFiles.Count+$written.Count -eq $rows.Count) 'loader retry did not finish independently of the intact module'
    Assert-InstalledFileState $f $moduleBefore;Assert-PreservedFile $f
}
Case 'same version changed module manifest still requires interactive repair' {
    $f=Initialize-PlayerFixture
    $first=Invoke-Cli $f Install
    Check ($first.exitCode -eq 0) 'same-version fixture installation failed'
    $bundle=Copy-TestBundle
    $module=Join-Path $bundle 'package/manifest.json'
    [IO.File]::AppendAllText($module,[Environment]::NewLine,[Text.Encoding]::ASCII)
    $manifest=Join-Path $bundle 'player-manifest.json'
    $contents=Get-Content -Raw -LiteralPath $manifest|ConvertFrom-Json
    $contents.moduleManifestSha256=Hash $module
    $row=@($contents.files|Where-Object path -CEQ 'package/manifest.json')[0]
    $row.bytes=([IO.FileInfo]$module).Length;$row.sha256=$contents.moduleManifestSha256
    Json $manifest $contents
    [IO.File]::WriteAllLines((Join-Path $bundle 'SHA256SUMS.txt'),[string[]](@($contents.files|ForEach-Object {$_.sha256+'  '+$_.path})+@((Hash $manifest)+'  player-manifest.json')),[Text.UTF8Encoding]::new($false))
    $before=Get-InstalledFileState $f
    $result=Invoke-Cli $f Install -Bundle $bundle
    Check ($result.exitCode -eq 1 -and $result.summary.primaryFailure -ceq 'PlayerSameVersionDifferentContent' -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'changed manifest authorized an unconfirmed same-version write'
    Assert-InstalledFileState $f $before
    $result=Invoke-Cli $f Install -Bundle $bundle -Answer Y
    $receipt=Get-Content -Raw -LiteralPath (Get-ModuleReceiptPath $f)|ConvertFrom-Json
    Check ($result.exitCode -eq 0 -and $result.summary.installDecision.kind -ceq 'Repair' -and $receipt.manifestSha256 -ceq $contents.moduleManifestSha256) 'confirmed repair failed to bind the new manifest'
    Assert-PreservedFile $f
}
foreach($mode in @('Normal','Locked','ForeignContent','ForeignDeletion','ForeignIdentity','Original','InitiallyAbsent','CompletionLog')){
    Case ('maintenance locator real publication and readback: '+$mode) {
        $f=Initialize-PlayerFixture
        $beforePath=Join-Path $f.root 'locator-before.json'
        if($mode -cne 'InitiallyAbsent'){
            $first=Invoke-Cli $f Install -Bundle (Get-TestToolBundle)
            Check ($first.exitCode -eq 0) 'earlier tool distribution failed its real installation'
            $instance=Split-Path -Parent (Split-Path -Parent $first.summary.uninstall)
            $locator=Join-Path $instance 'active.json'
            [IO.File]::Copy($locator,$beforePath)
        }
        $gameBefore=Get-InstalledFileState $f
        $fault=if($mode -ceq 'InitiallyAbsent'){'Locked'}elseif($mode -cne 'Normal'){$mode}else{''}
        $result=Invoke-Cli $f Install -LocatorReadback $fault
        $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation)
        if($mode -ceq 'InitiallyAbsent'){
            $instance=@(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Directory)[0].FullName
            $locator=Join-Path $instance 'active.json'
        }else{
            Check ($result.summary.reusedModule -and $result.summary.installDecision.kind -ceq 'Reinstall' -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'same module did not take the reuse branch'
        }
        if($mode -in @('Normal','CompletionLog')){
            Check ($result.exitCode -eq 0 -and (Hash $locator) -cne (Hash $beforePath)) 'successful same-module reuse did not publish its new tool locator'
            if($mode -ceq 'CompletionLog'){
                $detail=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
                Check ($detail.Contains('Player.Install.CompletionLog.Secondary') -and $detail.Contains('operation.jsonl') -and $null -eq $result.summary.primaryFailure -and -not [IO.File]::Exists((Join-Path $records 'rollback-result.json'))) 'progress log failure undid a verified publication or lost the original error'
            }
            $published=$locator
        }else{
            $published=Join-Path $result.records 'published-locator.json'
            Check ([IO.File]::Exists($published) -and $result.exitCode -eq 1 -and $result.summary.rollbackReport -ceq 'VERIFIED') 'no observed publication, failure or verified rollback report'
            $undo=Get-Content -Raw -LiteralPath (Join-Path $records 'rollback-result.json')|ConvertFrom-Json
            $item=@($undo.results|Where-Object path -CEQ $locator)
            Check ($item.Count -eq 1 -and $item[0].published) 'missing observed locator transaction'
            if($mode -cne 'InitiallyAbsent'){Check ($undo.results.Count -eq 1 -and (Hash (Join-Path $records 'rollback/active.original.json')) -ceq (Hash $beforePath)) 'reuse touched another destination or lost its preimage'}
            if(-not $undo.complete){Check ($result.stdout.Contains($messages.locatorUnconfirmed)) 'unconfirmed locator restoration was missing from player output'}
            switch($mode){
                'Locked' {Check ($undo.complete -and $item[0].status -ceq 'RestoredVerifiedOriginal' -and (Hash $locator) -ceq (Hash $beforePath)) 'verified postimage was not reversed'}
                'InitiallyAbsent' {Check ($undo.complete -and $item[0].status -ceq 'RestoredVerifiedOriginal' -and -not [IO.File]::Exists($locator)) 'new locator did not return to absence'}
                'ForeignContent' {Check (-not $undo.complete -and $item[0].status -ceq 'PreservedForReview' -and [IO.File]::ReadAllText($locator) -ceq 'SYNTHETIC EXTERNAL LOCATOR') 'foreign locator content was overwritten'}
                'ForeignIdentity' {Check (-not $undo.complete -and $item[0].status -ceq 'PreservedForReview' -and $item[0].reason -ceq 'PlayerLocatorIdentityDrift' -and (Hash $locator) -ceq (Hash $published)) 'byte-identical external replacement acquired rollback authority'}
                'ForeignDeletion' {Check (-not $undo.complete -and $item[0].status -ceq 'PreservedForReview' -and -not [IO.File]::Exists($locator)) 'foreign locator deletion was reversed'}
                'Original' {
                    $expectedTime=([datetimeoffset]'2001-02-03T04:05:06Z').UtcDateTime
                    Check ($undo.complete -and $item[0].status -ceq 'AlreadyOriginal' -and (Hash $locator) -ceq (Hash $beforePath) -and [IO.File]::GetLastWriteTimeUtc($locator) -eq $expectedTime) 'original locator was rewritten'
                }
            }
            $detail=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
            Check ($detail.Contains('Player.Install.Primary') -and $detail.Contains($locator) -and $detail.Contains('ScriptStackTrace=') -and $detail.Contains($result.summary.primaryFailure)) 'published locator failure lost its original location or cause'
        }
        $newLocator=Get-Content -Raw -LiteralPath $published|ConvertFrom-Json
        Check ($newLocator.bundleId -ceq (Hash (Join-Path $CandidateRoot 'player-manifest.json'))) 'observed locator did not belong to the tested tool bundle'
        Assert-InstalledFileState $f $gameBefore
        Assert-PreservedFile $f
        Json (Join-Path $f.root 'locator-readback.json') @{mode=$mode;path=$locator;before=$(if([IO.File]::Exists($beforePath)){Hash $beforePath});published=(Hash $published);after=$(if([IO.File]::Exists($locator)){Hash $locator});command=$result.records;records=$records;gameBefore=$gameBefore;gameAfter=@(Get-InstalledFileState $f)}
    }
}
Case 'rollback report obstruction preserves the actual install failure and independent reversals' {
    $f=Initialize-PlayerFixture
    Check ((Invoke-Cli $f Install).exitCode -eq 0) 'report obstruction setup failed'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
    Write-Text $target 'SYNTHETIC PREIMAGE FOR REPORT FAILURE'
    [IO.File]::Delete((Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json'))
    $before=Get-InstalledFileState $f
    $f|Add-Member operationNames @(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/logs') -Directory|ForEach-Object Name)
    $result=Invoke-Cli $f Install -Answer Y -BlockMaintenance -BlockRollbackReport
    $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation)
    $report=Join-Path $records 'rollback-result.json'
    $original=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
    Check ($result.exitCode -eq 1 -and $result.summary.rollbackComplete -and $result.summary.rollbackReport -ceq 'UNAVAILABLE_OR_UNVERIFIED' -and [IO.Directory]::Exists($report) -and -not [IO.File]::Exists($report)) 'report gap or actual rollback outcome was misrepresented'
    Check ($result.stdout.Contains($messages.moduleRestored) -and $result.stdout.Contains($messages.rollbackReportMissing)) 'player output did not distinguish actual rollback from unavailable report'
    $start=$original.IndexOf('[HF1TW.PowerShell.Failure] stage=Player.Install.Primary')
    $end=$original.IndexOf('[HF1TW.PowerShell.Failure.End] stage=Player.Install.Primary')
    Check ($start -ge 0 -and $end -gt $start -and $original.Substring($start,$end-$start).Contains($result.summary.primaryFailure) -and -not $result.summary.primaryFailure.Contains('rollback-result.json')) 'secondary error replaced the actual installation cause'
    Check ($original.Contains('Player.Rollback.Report.Secondary') -and $original.Contains($report) -and $original.Contains('rollbackResults') -and $original.Contains('RestoredVerifiedOriginal')) 'independent secondary diagnostic or actual reversal details were lost'
    Assert-InstalledFileState $f $before
    Assert-PreservedFile $f
    Json (Join-Path $f.root 'report-readback.json') @{records=$records;command=$result.records;before=$before;after=@(Get-InstalledFileState $f);primary=$result.summary.primaryFailure;report=$result.summary.rollbackReport}
}
