. (Join-Path $PSScriptRoot 'Deployment.ps1')

# Snapshot one actual file before UTF-8 decoding. The optional capture map exposes
# metadata and partial bytes already saved even if this strict reader must throw.
# Missing files and missing ancestors are ordinary absence; denied opens are errors.
function Read-HfLogSnapshot {
    param([Parameter(Mandatory)][string]$Path,[string]$SnapshotPath,[hashtable]$Capture)
    $row=[pscustomobject]@{
        exists=$null;sourcePath=$Path;snapshotPath=$null;sha256=$null;bytes=$null
        lastWriteUtc=$null;observedUtc=[DateTime]::UtcNow;fileIdentity=$null
        readStartLength=$null;readEndLength=$null;readStartWriteUtc=$null
        originalStatus='Unavailable';sourceChangedDuringRead=$null;text=$null
        captureBoundary='Observed bytes only; concurrent same-length writes and disk listener completeness are not excluded.'
    }
    if($null -ne $Capture){$Capture.row=$row}
    Assert-NoReparsePath $Path
    if($SnapshotPath){Assert-NoReparsePath $SnapshotPath}
    try{$stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)}
    catch [IO.FileNotFoundException],[IO.DirectoryNotFoundException]{
        $row.exists=$false;$row.originalStatus='Missing';$row.bytes=0
        return $row
    }
    $row.exists=$true
    $memory=[IO.MemoryStream]::new();$primary=$null
    try{
        # The handle permits ongoing writes but denies deletion during the short copy.
        # The deployment type is already loaded in an acceptance transaction.
        if('HF1TW.DeploymentIdentity' -as [type]){$row.fileIdentity=[HF1TW.DeploymentIdentity]::Read($stream)}
        $row.readStartLength=$stream.Length
        $row.readStartWriteUtc=[IO.File]::GetLastWriteTimeUtc($Path)
        try{$stream.CopyTo($memory)}
        catch{$primary=$_}
        $bytes=$memory.ToArray()
        $row.bytes=$bytes.Length;$row.sha256=Get-ByteSha256 $bytes
        if($SnapshotPath){
            $writer=[IO.File]::Open($SnapshotPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try{$writer.Write($bytes,0,$bytes.Length);$writer.Flush($true)}finally{$writer.Dispose()}
            $row.snapshotPath=$SnapshotPath
            if((Get-Sha256 $SnapshotPath) -cne $row.sha256){throw ('LogSnapshotReadbackMismatch '+$SnapshotPath)}
            $row.originalStatus=if($primary){'PartialReadBytesVerified'}else{'SnapshotReadbackVerified'}
        }else{$row.originalStatus='SourceOnlyMutable'}
        $row.readEndLength=$stream.Length
        $row.lastWriteUtc=[IO.File]::GetLastWriteTimeUtc($Path)
        $row.sourceChangedDuringRead=$row.readStartLength -ne $row.readEndLength -or $row.readStartWriteUtc -ne $row.lastWriteUtc -or $row.bytes -ne $row.readEndLength
    }catch{
        if($null -eq $primary){$primary=$_}else{Write-HfFailure $_ ('LogSnapshot.Secondary source='+$Path+' snapshot='+$SnapshotPath)}
    }finally{
        try{$stream.Dispose()}catch{if($null -eq $primary){$primary=$_}else{Write-HfFailure $_ ('LogRead.Close source='+$Path)}}
        $memory.Dispose()
    }
    if($null -ne $primary){throw $primary}
    # The original is verified on disk before decoding; the capture map also retains
    # its identity and change flag when strict decoding fails.
    if($row.sourceChangedDuringRead -and $null -eq $Capture){
        throw ("Native log changed during strict read: source=$Path snapshot=$SnapshotPath firstBytes="+$row.readStartLength+' observedBytes='+$row.bytes+' lastBytes='+$row.readEndLength)
    }
    $row.text=[Text.UTF8Encoding]::new($false,$true).GetString($bytes)
    return $row
}

# Resolve exactly the game's two app.info names beneath LocalLow adjacent to the
# selected user's LOCALAPPDATA. Do not enumerate profiles or read other game data.
function Get-HfUnityLogDirectory {
    param([string]$GameRoot)
    $appInfo=Resolve-SafeDestination $GameRoot 'HouseFlipper_Data/app.info'
    $names=[IO.File]::ReadAllLines($appInfo,[Text.UTF8Encoding]::new($false,$true))
    if($names.Count -ne 2){throw ("Invalid Unity company/product count: path=$appInfo expected=2 observed="+$names.Count)}
    foreach($name in $names){
        if([string]::IsNullOrWhiteSpace($name) -or $name -match '[/\\\x00-\x1f]' -or $name.Trim() -cne $name){throw ("Invalid Unity path component: path=$appInfo observed='$name'")}
    }
    $local=$env:LOCALAPPDATA
    if([string]::IsNullOrWhiteSpace($local) -or -not [IO.Path]::IsPathFullyQualified($local)){throw ("Unity log profile must be an absolute path: LOCALAPPDATA='$local'")}
    $local=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($local))
    Assert-NoReparsePath $local
    $parent=[IO.Path]::GetDirectoryName($local)
    if(-not $parent){throw ("Unity log profile must have a parent: LOCALAPPDATA='$local'")}
    return Resolve-SafeDestination $parent ('LocalLow/'+$names[0]+'/'+$names[1])
}

# Collect the four fixed sources independently. Each row reaches session evidence
# even when a sibling cannot be read. Keep only BepInEx text for the existing
# runtime parsers; Unity file contents never authorize a preference write.
function Get-HfSessionLogCapture {
    param([string]$GameRoot,[string]$RecordRoot,[ValidateSet('Before','After')][string]$Phase,[Collections.Generic.List[object]]$Errors,[string]$ExpectedUnityRoot)
    $sources=[ordered]@{}
    $baseError=$null;$unityRoot=$null;$loaderText=$null
    try{
        $unityRoot=Get-HfUnityLogDirectory $GameRoot
        if($ExpectedUnityRoot -and $unityRoot -ine $ExpectedUnityRoot){throw ("Unity source location changed: expected=$ExpectedUnityRoot observed=$unityRoot")}
    }catch{$baseError=$_}
    $suffix=if($Phase -ceq 'Before'){'before.log'}else{'original.log'}
    foreach($stem in @('LogOutput','Player','Player-prev','output_log')){
        $path=$null;$capture=@{};$row=$null;$fault=$null
        try{
            if($stem -ceq 'LogOutput'){$path=Resolve-SafeDestination $GameRoot 'BepInEx/LogOutput.log'}
            elseif($baseError){throw $baseError}
            else{
                $leaf=if($stem -ceq 'output_log'){'output_log.txt'}else{$stem+'.log'}
                $path=Resolve-SafeDestination $unityRoot $leaf
            }
            $destination=Resolve-SafeDestination $RecordRoot ($stem+'.'+$suffix)
            $row=Read-HfLogSnapshot $path $destination $capture
            if($row.sourceChangedDuringRead){throw ("Native log changed during copy: phase=$Phase source=$path firstBytes="+$row.readStartLength+' observedBytes='+$row.bytes+' lastBytes='+$row.readEndLength)}
            if($row.exists -and $stem -ceq 'LogOutput'){$loaderText=$row.text}
        }catch{
            $fault=$_;$row=$capture['row']
            if($stem -ceq 'LogOutput' -or -not $baseError -or $stem -ceq 'Player'){
                $Errors.Add([pscustomobject]@{stage=('NativeLog.'+$Phase+'.'+$stem);error=$fault})
            }
        }
        $status=if($fault){'FAILED'}elseif(-not $row.exists){'MISSING'}else{'CAPTURED'}
        $sources[$stem]=[pscustomobject]@{
            phase=$Phase;status=$status;sourcePath=$path;observedUtc=[DateTime]::UtcNow
            snapshot=if($row){$row|Select-Object * -ExcludeProperty text}else{$null}
            diagnostic=if($fault){Format-HfFailure $fault ('NativeLog.'+$Phase+'.'+$stem)}else{$null}
        }
    }
    return [pscustomobject]@{sources=$sources;loaderText=$loaderText;unityRoot=$unityRoot}
}

# Compare actual source paths, bytes and available handle identities separately
# from process attribution. A prior or unchanged file is never a new session.
function Compare-HfSessionLog {
    param([object]$Before,[object]$After,[hashtable]$Run)
    $comparison=[ordered]@{}
    foreach($name in $After.sources.Keys){
        $first=$Before.sources[$name];$last=$After.sources[$name]
        $a=$first.snapshot;$b=$last.snapshot
        $state=if($first.status -ceq 'FAILED' -or $last.status -ceq 'FAILED' -or $first.sourcePath -cne $last.sourcePath){'UNKNOWN'}
            elseif(-not $a.exists -and -not $b.exists){'Absent'}
            elseif(-not $a.exists){'Appeared'}
            elseif(-not $b.exists){'Disappeared'}
            elseif($a.fileIdentity -and $b.fileIdentity -and $a.fileIdentity -cne $b.fileIdentity){'Replaced'}
            elseif($a.sha256 -ceq $b.sha256){'Unchanged'}
            elseif($b.bytes -lt $a.bytes){'Shortened'}
            else{'Changed'}
        $rotated=$name -ceq 'Player-prev' -and $Before.sources.Player.status -ceq 'CAPTURED' -and $last.status -ceq 'CAPTURED' -and $state -cnotin @('UNKNOWN','Unchanged') -and $Before.sources.Player.snapshot.sha256 -ceq $b.sha256
        $comparison[$name]=[pscustomobject]@{
            change=$state;matchesRotatedPriorPlayerBytes=$rotated
            writeTimeInObservedProcessWindow=if($b -and $b.lastWriteUtc -and $Run.gameObserved -and $Run.processStartUtc -and $Run.processExitedUtc){
                $b.lastWriteUtc -ge ([DateTime]$Run.processStartUtc).ToUniversalTime() -and $b.lastWriteUtc -le ([DateTime]$Run.processExitedUtc).ToUniversalTime()
            }else{$null}
            observedGameProcess=[bool]$Run.gameObserved;attribution='UNKNOWN'
            boundary='File changes and matching prior bytes identify temporal evidence only. PID/start-bound BepInEx records are evaluated separately.'
        }
    }
    return $comparison
}

# Group font events and failure blocks by session identifier and source line. Keep incomplete
# blocks and unassociated records visible instead of treating them as success.
function Get-TaiwanFontLogEvidence {
    param([AllowNull()][string]$Text,[AllowNull()][hashtable]$Run,[string]$Source='unknown')
    $taskSessions=[ordered]@{};$taskUnassociated=[Collections.Generic.List[int]]::new();$taskLineNumber=0
    $taskFailures=[Collections.Generic.List[object]]::new();$taskBlock=$null
    # Unity can mix bare CR and CRLF in the same source. Follow TextReader line
    # semantics so an index addresses the actual original line in both channels.
    $reader=[IO.StringReader]::new([string]$Text)
    while($null -ne ($taskLine=$reader.ReadLine())){
        $taskLineNumber++
        if($taskLine -cmatch '\[HF1TW\.(?:Failure|IME\.Failure)\]'){
            if($null -ne $taskBlock){$taskBlock.complete=$false;$taskFailures.Add([pscustomobject]$taskBlock)}
            $taskFailureSession=if($taskLine -cmatch '(?:^| )session=([a-f0-9]{32})(?: |$)'){$Matches[1]}else{$null}
            $taskBlock=@{session=$taskFailureSession;startLine=$taskLineNumber;endLine=$taskLineNumber;complete=$false;lines=[Collections.Generic.List[string]]::new()}
        }
        if($null -ne $taskBlock){
            $taskBlock.lines.Add($taskLine);$taskBlock.endLine=$taskLineNumber
            if($taskLine -cmatch '\[HF1TW\.(?:Failure|IME\.Failure)\.End\]'){$taskBlock.complete=$true;$taskFailures.Add([pscustomobject]$taskBlock);$taskBlock=$null}
        }
        # FontDiagnostics owns the final session field. A SourceInitialization record
        # wraps a separate StartupTiming component/span with its own session field.
        if($taskLine -cnotmatch '\[HF1TW\.Font\] status=([^\s]+).* session=([a-f0-9]{32})\s*$'){continue}
        $taskState=$Matches[1];$taskId=$Matches[2]
        if(-not $taskSessions.Contains($taskId)){$taskSessions[$taskId]=[pscustomobject]@{session=$taskId;armed=$false;providerReadiness='unknown';exitTotalsObserved=$false;failed=$false;pipelines=@{};events=[Collections.Generic.List[object]]::new();lifecycle=[Collections.Generic.List[object]]::new();initializations=[Collections.Generic.List[object]]::new();providerGenerations=[ordered]@{};processAttribution='unknown'}}
        $taskSession=$taskSessions[$taskId]
        $taskSession.events.Add([pscustomobject]@{state=$taskState;line=$taskLineNumber})
        if($taskState -ceq 'SourceInitialization' -and $taskLine -cmatch '\[HF1TW\.Startup\] component=(\S+) session=([a-f0-9]{32}) processId=(\d+|unknown) processStartUtc=(\S+) '){
            $component=$Matches[1];$span=$Matches[2];$processIdText=$Matches[3];$startText=$Matches[4]
            $start=[DateTimeOffset]::MinValue
            $attribution=if($null -eq $Run -or -not $Run['processStartUtc'] -or -not $Run['processId'] -or $processIdText -ceq 'unknown' -or -not [DateTimeOffset]::TryParse($startText,[ref]$start)){'unknown'}
                elseif($processIdText -eq [string]$Run.processId -and [Math]::Abs(($start.UtcDateTime-([DateTime]$Run.processStartUtc).ToUniversalTime()).TotalMilliseconds) -lt 2){'MatchedObservedProcess'}else{'DifferentProcess'}
            $taskSession.initializations.Add([pscustomobject]@{line=$taskLineNumber;component=$component;initializationId=$span;processId=$processIdText;processStartUtc=$startText;attribution=$attribution})
        }
        if($taskState -ceq 'NativeFaceBoundary' -and $taskLine -cmatch ' activeGeneration=(?:none|\d+) subjectGeneration=(\d+) ' -and -not $taskSession.providerGenerations.Contains($Matches[1])){
            $taskSession.providerGenerations[$Matches[1]]=$taskLineNumber
        }
        # Preserve only fixed lifecycle metadata plus original line references, never input text.
        $taskLifecycle='(?:LanguageLifecycle phase=(?:BeforeWriter|AfterWriter|TickFallback) epoch=[0-9]+ depth=[0-9]+ language=(?:Taiwan|English|Simplified|Other) tmpLeases=[0-9]+ legacyLeases=[0-9]+ deferred=[0-9]+|LeaseLifecycle result=RebindReady epoch=[0-9]+ technology=(?:TmpUgui|Tmp3D) component=-?[0-9]+ original=-?[0-9]+ owned=-?[0-9]+)'
        if($taskLine -cmatch ('\[HF1TW\.Font\] status=('+ $taskLifecycle +') visual=VISUAL_UNVERIFIED session='+$taskId+'$')){
            $taskSession.lifecycle.Add([pscustomobject]@{line=$taskLineNumber;metadata=$Matches[1]})
        }
        if($taskState -ceq 'Armed'){$taskSession.armed=$true}
        if($taskState -cin @('StartupRejected','ConfigurationRejected','CoverageBlocked','OwnershipConflict','RollbackIncomplete')){$taskSession.failed=$true}
        if($taskLine -cmatch ' readiness=([^\s]+)'){$taskSession.providerReadiness=$Matches[1]}
        # State quotas can suppress the immediate rejection. Cumulative readiness is still failure evidence.
        if($taskState -cin @('Totals','DisableTotals','ExitTotals') -and
           $taskLine -cmatch '\[HF1TW\.Font\] status=(?:Totals|DisableTotals|ExitTotals) readiness=(StartupRejected|ConfigurationRejected|CoverageBlocked|OwnershipConflict|RollbackIncomplete) ' -and
           $taskLine -cmatch (' visual=VISUAL_UNVERIFIED session='+$taskId+'$')){$taskSession.failed=$true}
        if($taskState -ceq 'ExitTotals'){$taskSession.exitTotalsObserved=$true}
        if($taskState -ceq 'PipelineTotals' -and $taskLine -cmatch ' technology=([^\s]+) hits=([0-9]+) accepted=([0-9]+) bindings=([0-9]+) meshObserved=([0-9]+) restored=([0-9]+)(?: |$)'){
            $taskTech=$Matches[1];$taskValues=@($Matches[2],$Matches[3],$Matches[4],$Matches[5],$Matches[6]);$taskNums=[Collections.Generic.List[long]]::new();$taskValid=$true
            foreach($taskValue in $taskValues){$taskN=0L;if(-not [long]::TryParse($taskValue,[ref]$taskN)){$taskValid=$false;break};$taskNums.Add($taskN)}
            if($taskValid){$taskSession.pipelines[$taskTech]=[pscustomobject]@{hits=$taskNums[0];accepted=$taskNums[1];bindings=$taskNums[2];meshObserved=$taskNums[3];restored=$taskNums[4]}}
            else{$taskUnassociated.Add($taskLineNumber)}
        }
    }
    $reader.Dispose()
    if($null -ne $taskBlock){$taskFailures.Add([pscustomobject]$taskBlock)}
    foreach($taskFailure in $taskFailures){if($taskFailure.session -and $taskSessions.Contains($taskFailure.session)){$taskSessions[$taskFailure.session].failed=$true}}
    foreach($taskSession in $taskSessions.Values){
        $known=@($taskSession.initializations|Where-Object {$_.processId -cne 'unknown' -and $_.processStartUtc -cne 'unknown'})
        $identities=@($known|ForEach-Object {$_.processId+' '+$_.processStartUtc}|Sort-Object -Unique)
        if($identities.Count -gt 1){$taskSession.processAttribution='ConflictingProcessIdentities'}
        elseif($identities.Count -eq 1){$taskSession.processAttribution=$known[0].attribution}
    }
    $taskAll=@($taskSessions.Values);$taskLast=if($taskAll.Count){$taskAll[-1]}else{$null}
    $evidence=if(-not $taskLast){'unknown'}elseif($taskLast.processAttribution -ceq 'MatchedObservedProcess'){'ObservedProcessSession'}else{'HistoricalSessionOnly'}
    [pscustomobject]@{evidence=$evidence;session=if($taskLast){$taskLast.session}else{$null};armed=($null -ne $taskLast -and $taskLast.armed);providerReadiness=if($taskLast){$taskLast.providerReadiness}else{'unknown'};exitTotalsObserved=($null -ne $taskLast -and $taskLast.exitTotalsObserved);failed=($null -ne $taskLast -and $taskLast.failed);pipelines=if($taskLast){$taskLast.pipelines}else{@{}};source=$Source;sessions=$taskAll;failures=@($taskFailures|Select-Object session,startLine,endLine,complete);unparsedCounterLines=@($taskUnassociated);readLines=$taskLineNumber;visual='VISUAL_UNVERIFIED';currentProcess=if($taskLast){$taskLast.processAttribution}else{'unknown'};playerInputIncluded=$false;rawContent='Original log is unclassified; error text is read through line references'}
}

# Index translation status records by session and process generation. Return current-session
# evidence separately from older log events and their raw locations.
function Get-TranslationLogEvidence {
    param([AllowNull()][string]$Text,[AllowNull()][hashtable]$Run)
    $sessions=[ordered]@{};$line=0
    foreach($value in ($Text -split '\r?\n')){
        $line++
        if($value -cnotmatch '\[HF1TW\.Translation\] session=([a-f0-9]{32}) status=([A-Za-z]+)(?: |$)'){continue}
        $id=$Matches[1];$status=$Matches[2]
        if(-not $sessions.Contains($id)){$sessions[$id]=[pscustomobject]@{session=$id;processId=$null;processStartUtc=$null;bound=$false;states=[Collections.Generic.List[object]]::new()}}
        $session=$sessions[$id];$session.states.Add([pscustomobject]@{status=$status;line=$line})
        if($value -cmatch ' processId=([0-9]+) processStartUtc=([^ ]+)'){
            $session.processId=[int]$Matches[1];$session.processStartUtc=[DateTime]::Parse($Matches[2]).ToUniversalTime()
            if($null -ne $Run -and $session.processId -eq $Run.processId -and [Math]::Abs(($session.processStartUtc-$Run.processStartUtc).TotalMilliseconds) -lt 2){$session.bound=$true}
        }
    }
    $failures=Get-TaiwanFontLogEvidence $Text
    [pscustomobject]@{schema='HF1TW.TranslationLog/1';sessions=@($sessions.Values);currentSessions=@($sessions.Values|Where-Object bound);failures=$failures.failures;visual='USER_REPORT_REQUIRED';normalExit='USER_REPORT_REQUIRED';rawLog='UNCLASSIFIED ORIGINAL; local only';lines=$line}
}


# Decode saved preference observations and bind them to a PID and start time when supplied.
# Retain malformed lines and distinguish saved state from actual rendering.
function Get-WorkshopPreferenceEvidence {
    param([AllowNull()][string]$Text,[AllowNull()][hashtable]$Run)
    $states=[Collections.Generic.List[object]]::new();$errors=[Collections.Generic.List[object]]::new();$line=0
    foreach($value in ($Text -split '\r?\n')){
        $line++
        if($value -cnotmatch '\[HF1TW\.Workshop\] status=PreferenceState '){continue}
        try{
            $pattern='\[HF1TW\.Workshop\] status=PreferenceState processId=(\d+|unknown) processStartUtc=(\S+) stage=(\S+) translationEnabled=(true|false) fontEnabled=(true|false) fontIdBase64=(\S+) preferenceSha256=([0-9a-f]{64}|absent) saved=(true|false) ui=(\S+)'
            if($value -cnotmatch $pattern){throw 'WorkshopPreferenceLogShape'}
            $id=$Matches[1];$start=$Matches[2];$stage=$Matches[3];$translation=$Matches[4] -ceq 'true';$font=$Matches[5] -ceq 'true';$fontId=[Text.UTF8Encoding]::new($false,$true).GetString([Convert]::FromBase64String($Matches[6]));$sha=$Matches[7];$saved=$Matches[8] -ceq 'true';$ui=$Matches[9]
            $bound=$false
            if($null -ne $Run -and $null -ne $Run.processId -and $null -ne $Run.processStartUtc -and $id -cne 'unknown' -and $start -cne 'unknown'){
                $observed=[DateTime]::Parse($start).ToUniversalTime();$expected=[DateTime]$Run.processStartUtc
                $bound=[int]$id -eq $Run.processId -and [Math]::Abs(($observed-$expected.ToUniversalTime()).TotalMilliseconds) -lt 2
            }
            $states.Add([pscustomobject]@{line=$line;processId=$id;processStartUtc=$start;stage=$stage;translationEnabled=$translation;fontEnabled=$font;fontId=$fontId;sha256=$sha;saved=$saved;ui=$ui;bound=$bound})
        }catch{$errors.Add([pscustomobject]@{line=$line;diagnostic=(Format-HfFailure $_ 'WorkshopPreferenceLog')});Write-HfFailure $_ 'WorkshopPreferenceLog'}
    }
    $current=@($states|Where-Object bound)
    [pscustomobject]@{states=@($states.ToArray());current=$current;first=if($current.Count){$current[0]}else{$null};last=if($current.Count){$current[-1]}else{$null};errors=@($errors.ToArray());visual='VISUAL_UNVERIFIED';boundary='Runtime preference state is not UI or rendered-effect evidence'}
}

# Inspect the current installation and preserve undecoded BepInEx output. The
# last file on disk is not attributed to a running session without process evidence.
function Get-ExternalDiagnosis {
    param([string]$GameRoot,[string]$EvidenceDirectory)
    $checks=[Collections.Generic.List[object]]::new()
    # Validate output before the first read or catch block that could write a
    # failure log. An isolated build must also protect its original source.
    $failurePath=$null
    if ($EvidenceDirectory) {
        $EvidenceDirectory=[IO.Path]::GetFullPath($EvidenceDirectory)
        Assert-NoReparsePath $EvidenceDirectory
        $sourceRoot=$script:ProjectRoot
        $marker=Join-Path ([IO.Path]::GetDirectoryName($script:ProjectRoot)) 'isolation.json'
        if ([IO.File]::Exists($marker)) {
            $context=Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
            if ($context.schema -ceq 'HF1TW.ArtifactWorkspace/2' -and $context.workspace -ieq $script:ProjectRoot) {
                $sourceRoot=[IO.Path]::GetFullPath($context.sourceRoot)
            }
        }
        foreach ($boundary in @(
            @{path=$sourceRoot;reason='DiagnosticEvidenceMustBeOutsideSourceRoot'}
            @{path=$script:ProjectRoot;reason='DiagnosticEvidenceMustBeOutsideSourceRoot'}
            @{path=$GameRoot;reason='DiagnosticEvidenceMustBeOutsideGameRoot'}
        )) {
            $protected=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($boundary.path))
            if ([IO.Path]::TrimEndingDirectorySeparator($EvidenceDirectory) -ieq $protected -or
                $EvidenceDirectory.StartsWith($protected+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
                throw ($boundary.reason+' output='+$EvidenceDirectory+' protected='+$protected)
            }
        }
        for ($ancestor=$EvidenceDirectory;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)) {
            if (Test-Path -LiteralPath (Join-Path $ancestor '.git')) { throw ('DiagnosticEvidenceMustBeOutsideRepository: '+$ancestor) }
        }
        $failurePath=Resolve-SafeDestination $EvidenceDirectory 'diagnosis-failure.log'
    }
    $snapshot=$null;$game=$null
    try{
        $game=Read-GameObservation $GameRoot
        foreach($relative in @($script:ModuleDestinations)+@($script:ReceiptRelative,'winhttp.dll','doorstop_config.ini','BepInEx/core/BepInEx.dll','BepInEx/core/0Harmony.dll')){
            $file=Resolve-SafeDestination $GameRoot $relative
            $checks.Add([pscustomobject]@{path=$file;status=if([IO.File]::Exists($file)){'Present'}else{'Missing'}})
        }
        $log=Resolve-SafeDestination $GameRoot 'BepInEx/LogOutput.log'
        $copy=if($EvidenceDirectory){[void][IO.Directory]::CreateDirectory($EvidenceDirectory);Resolve-SafeDestination $EvidenceDirectory 'LogOutput.original.log'}
        $snapshot=Read-HfLogSnapshot $log $copy
        $translation=Get-TranslationLogEvidence $snapshot.text
        $font=Get-TaiwanFontLogEvidence $snapshot.text -Source $log
        $preference=Get-WorkshopPreferenceEvidence $snapshot.text
        $result=[pscustomobject]@{schema='HF1TW.ExternalDiagnosis/2';game=$game;files=$checks.ToArray();rawLog=($snapshot|Select-Object * -ExcludeProperty text);translation=$translation;font=$font;preferences=$preference;currentSession='UNKNOWN';visual='VISUAL_UNVERIFIED';gameLaunch='NOT_EXECUTED'}
        if($EvidenceDirectory){Write-NewJson (Join-Path $EvidenceDirectory 'diagnosis.json') $result}
        return $result
    }catch{
        Write-HfFailure $_ 'ExternalDiagnosis' $failurePath
        throw
    }
}
