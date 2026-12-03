param([string]$Root,[string]$OutputRoot,[string]$WriterRoot,[string]$FontEvidenceRoot)
if(-not $Root -or -not $OutputRoot){throw 'Specify -Root and an external -OutputRoot'}
$ErrorActionPreference='Stop'
. (Join-Path $Root 'scripts/Diagnostics.ps1')
. (Join-Path $Root 'scripts/TranslationRuntimeTest.ps1')
Assert-ArtifactPath $OutputRoot
if(Test-Path -LiteralPath $OutputRoot){throw 'Diagnostic test output already exists'}
$taskEvidence=$OutputRoot
[void][IO.Directory]::CreateDirectory($taskEvidence)
$taskResults=[Collections.Generic.List[object]]::new()
# Fail the current diagnostic scenario if the original bytes, error identity, native process
# result or final archive readback is incomplete.
function Assert-FailureTest([bool]$Value){if(-not $Value){throw 'SYNTHETIC TEST ONLY assertion failed'}}
# Record one diagnostic scenario and preserve any original ErrorRecord. Later independent cases
# still test the rest of the export chain.
function Case([string]$Name,[scriptblock]$Body){
    try{& $Body;$taskResults.Add([pscustomobject]@{name=$Name;status='PASS';boundary='SYNTHETIC TEST ONLY'})}
    catch{Write-HfFailure $_ $Name (Join-Path $taskEvidence 'test-failures.log');$taskResults.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}
}
Case 'ErrorRecord preserves original multiline cause and stack' {
    $taskInner=[IO.IOException]::new("SYNTHETIC $taskEvidence\`u{539f}`u{4ef6}.txt" + "`r`n" + ("`u{9577}"*6000))
    try{throw [AggregateException]::new('SYNTHETIC root',[Exception[]]@($taskInner,[InvalidOperationException]::new('second branch')))}catch{$taskRecord=$_}
    $taskText=Format-HfFailure $taskRecord 'terminal'
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'powershell-original.log'),$taskText)
    Assert-FailureTest ($taskText.Contains($taskInner.Message) -and $taskText.Contains('second branch') -and $taskText.Contains('ScriptStackTrace=') -and $taskText.Contains($PSCommandPath) -and $taskText.Contains('InvocationInfo.ScriptLineNumber='))
}
Case 'Nonterminating and parameter binding errors retain location' {
    $taskNonTerm=@();Write-Error 'SYNTHETIC nonterminating' -ErrorAction Continue -ErrorVariable +taskNonTerm
    Assert-FailureTest ($taskNonTerm.Count -eq 1 -and (Format-HfFailure $taskNonTerm[0] 'nonterminal').Contains('nonterminating'))
    # Require an integer so an intentionally invalid argument creates a real PowerShell
    # parameter-binding error with source location.
    function Invoke-SyntheticBinding([int]$Count){return $Count}
    try{Invoke-SyntheticBinding -Count 'invalid';throw 'missing expected binding error'}catch{$taskBinding=$_}
    Assert-FailureTest ((Format-HfFailure $taskBinding 'binding').Contains('ParameterBinding'))
}
Case 'Native output and error streams retain actual exit code' {
    $taskChild=Join-Path $taskEvidence 'native-child.ps1'
    [IO.File]::WriteAllText($taskChild,'[Console]::Out.Write("SYNTHETIC STDOUT " + ("O" * 90000));[Console]::Error.Write("SYNTHETIC STDERR " + (([string][char]0x932f) * 90000));exit 23',[Text.UTF8Encoding]::new($false))
    $taskNative=Invoke-HfNative -FilePath (Join-Path $PSHOME 'pwsh.exe') -Arguments @('-NoProfile','-NonInteractive','-File',$taskChild) -EvidenceDirectory $taskEvidence
    Assert-FailureTest ($taskNative.started -and $taskNative.exitCode -eq 23 -and $taskNative.stdout.EndsWith('O'*90000) -and $taskNative.stderr.EndsWith("`u{932f}"*90000))
    $taskStored=Get-ChildItem -LiteralPath $taskEvidence -Filter 'native-*.json'|Select-Object -First 1|Get-Content -Raw|ConvertFrom-Json
    Assert-FailureTest ($taskStored.stderr -ceq $taskNative.stderr -and $taskStored.exitCode -eq 23)
}
Case 'Native startup and diagnostic export failures propagate' {
    $taskRejected=$false
    try{Invoke-HfNative -FilePath (Join-Path $taskEvidence 'missing.exe')|Out-Null}catch{$taskRejected=$true;Assert-FailureTest ((Format-HfFailure $_ 'start').Contains('missing.exe'))}
    Assert-FailureTest $taskRejected
    $taskRejected=$false
    try{Invoke-HfNative -FilePath (Join-Path $PSHOME 'pwsh.exe') -Arguments @('-NoProfile','-NonInteractive','-Command','[Console]::Error.Write("SYNTHETIC export stderr");exit 7') -EvidenceDirectory (Join-Path $taskEvidence 'missing-directory')|Out-Null}catch{$taskRejected=$true;Write-HfFailure $_ 'expected export failure' (Join-Path $taskEvidence 'native-export-failure.log')}
    Assert-FailureTest $taskRejected
}
$taskSession='a'*32;$taskOld='b'*32
$taskFixture="[Info :Synthetic] [HF1TW.Font] status=Armed visual=VISUAL_UNVERIFIED session=$taskOld`n[Error :Synthetic] [HF1TW.Font] status=StartupRejected stage=Open visual=VISUAL_UNVERIFIED session=$taskSession`n[Error :Synthetic] [HF1TW.Failure] session=$taskSession stage=Open`nSystem.IO.IOException: SYNTHETIC C:\`u{4f86}`u{6e90}\`u{8cc7}`u{6599}.dll`n"+('X'*12000)+"`n   at Synthetic.Original() in C:\Synthetic\Source.cs:line 77`n[HF1TW.Failure.End] session=$taskSession`n[Info :Synthetic] [HF1TW.Font] status=FutureEvent extra=`u{4fdd}`u{7559} visual=VISUAL_UNVERIFIED session=$taskSession`n[Info :Synthetic] [HF1TW.Font] status=Disabled visual=VISUAL_UNVERIFIED session=$taskSession`n[Info :Synthetic] [HF1TW.Font] status=ExitTotals readiness=Armed visual=VISUAL_UNVERIFIED session=$taskOld"
Case 'Multiline BepInEx failure and unknown events remain traceable' {
    $taskParsed=Get-TaiwanFontLogEvidence $taskFixture
    Assert-FailureTest ($taskParsed.sessions.Count -eq 2 -and $taskParsed.session -ceq $taskSession -and $taskParsed.failed -and $taskParsed.failures.Count -eq 1 -and $taskParsed.failures[0].complete)
    Assert-FailureTest ((($taskFixture -split '\r?\n')[($taskParsed.failures[0].startLine-1)..($taskParsed.failures[0].endLine-1)] -join "`n").Contains('X'*12000))
    Assert-FailureTest (@($taskParsed.sessions[1].events|Where-Object state -ceq 'FutureEvent').Count -eq 1)
}
Case 'Byte-preserving log readback and line ranges' {
    $taskSource=Join-Path $taskEvidence 'BepInEx.synthetic.log';$taskCopy=Join-Path $taskEvidence 'LogOutput.original.log'
    [IO.File]::WriteAllText($taskSource,$taskFixture,[Text.UTF8Encoding]::new($false))
    $taskRaw=Read-HfLogSnapshot $taskSource $taskCopy
    $taskSummary=Get-TaiwanFontLogEvidence $taskRaw.text
    Write-NewJson (Join-Path $taskEvidence 'summary.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY';raw=($taskRaw|Select-Object * -ExcludeProperty text);summary=$taskSummary})
    Assert-FailureTest ((Get-Sha256 $taskCopy) -ceq $taskRaw.sha256 -and [IO.File]::ReadAllText($taskCopy) -ceq $taskFixture)
    $taskLines=[IO.File]::ReadAllLines($taskCopy);$taskFailure=$taskSummary.failures[0]
    Assert-FailureTest ($taskLines[$taskFailure.startLine-1].Contains('[HF1TW.Failure]') -and $taskLines[$taskFailure.endLine-1].Contains('[HF1TW.Failure.End]'))
}
Case 'Startup timing spans and reused process IDs remain subordinate to their font sessions' {
    $stamp='2026-01-02T03:04:05.0000000Z';$next='2026-01-02T03:05:05.0000000Z'
    $sample="[HF1TW.Font] status=SourceInitialization [HF1TW.Startup] component=FontAssets.one session=$('c'*32) processId=77 processStartUtc=$stamp stage=Begin visual=VISUAL_UNVERIFIED session=$taskOld`n[HF1TW.Font] status=SourceInitialization [HF1TW.Startup] component=FontAssets.two session=$('d'*32) processId=77 processStartUtc=$next stage=Begin visual=VISUAL_UNVERIFIED session=$taskSession"
    $parsed=Get-TaiwanFontLogEvidence $sample @{processId=77;processStartUtc=[datetime]$next} 'synthetic-original'
    Assert-FailureTest ($parsed.sessions.Count -eq 2 -and $parsed.source -ceq 'synthetic-original' -and
        $parsed.sessions[0].processAttribution -ceq 'DifferentProcess' -and $parsed.sessions[1].processAttribution -ceq 'MatchedObservedProcess' -and
        $parsed.sessions[0].initializations[0].initializationId -ceq ('c'*32) -and $parsed.session -ceq $taskSession)
}
Case 'Keep native bytes when decoding fails' {
    $taskBad=Join-Path $taskEvidence 'invalid-utf8.log';$taskSaved=Join-Path $taskEvidence 'invalid-utf8.original.log'
    [IO.File]::WriteAllBytes($taskBad,[byte[]]@(255,254,0,255));$taskRejected=$false
    try{Read-HfLogSnapshot $taskBad $taskSaved|Out-Null}catch{$taskRejected=$true}
    Assert-FailureTest ($taskRejected -and (Get-Sha256 $taskBad) -ceq (Get-Sha256 $taskSaved))
    $taskMissing=Read-HfLogSnapshot (Join-Path $taskEvidence 'missing.log')
    Assert-FailureTest (-not $taskMissing.exists -and $taskMissing.originalStatus -ceq 'Missing' -and (Get-TaiwanFontLogEvidence $null).evidence -ceq 'unknown')
}
Case 'Read exact Unity profile sources and keep native bytes on decode failure' {
    $priorLocal=$env:LOCALAPPDATA
    $native=Join-Path $taskEvidence 'native-sources'
    $game=Join-Path $native 'game';$record=Join-Path $native 'records'
    $env:LOCALAPPDATA=Join-Path $native 'profile/Local'
    try{
        $unity=Join-Path $native 'profile/LocalLow/Studio/Game'
        foreach($directory in @($unity,$record,(Join-Path $game 'HouseFlipper_Data'),(Join-Path $game 'BepInEx'))){[void][IO.Directory]::CreateDirectory($directory)}
        $info=Join-Path $game 'HouseFlipper_Data/app.info'
        [IO.File]::WriteAllLines($info,@('Studio','Game'))
        $bep=Join-Path $game 'BepInEx/LogOutput.log';[IO.File]::WriteAllText($bep,'SYNTHETIC BepInEx')
        $player=Join-Path $unity 'Player.log';$prev=Join-Path $unity 'Player-prev.log'
        [IO.File]::WriteAllText($player,'SYNTHETIC previous session')
        [IO.File]::WriteAllText($prev,'SYNTHETIC older session')
        $errors=[Collections.Generic.List[object]]::new()
        $before=Get-HfSessionLogCapture $game $record Before $errors
        Assert-FailureTest ($before.unityRoot -ceq $unity -and $before.sources.output_log.status -ceq 'MISSING' -and $errors.Count -eq 0)
        [IO.File]::Copy($player,$prev,$true)
        [IO.File]::WriteAllBytes($player,[byte[]]@(255,0,255,255))
        $after=Get-HfSessionLogCapture $game $record After $errors $before.unityRoot
        $change=Compare-HfSessionLog $before $after @{gameObserved=$false}
        Assert-FailureTest ($errors.Count -eq 1 -and $after.sources.Player.status -ceq 'FAILED' -and $after.sources.Player.diagnostic.Contains('DecoderFallbackException'))
        Assert-FailureTest ($after.sources.Player.snapshot.sha256 -ceq (Get-Sha256 (Join-Path $record 'Player.original.log')) -and $after.sources.Player.snapshot.bytes -eq 4)
        Assert-FailureTest ($after.sources.LogOutput.status -ceq 'CAPTURED' -and $after.loaderText -ceq 'SYNTHETIC BepInEx' -and $change.'Player-prev'.matchesRotatedPriorPlayerBytes -and $change.'Player-prev'.attribution -ceq 'UNKNOWN' -and $change.LogOutput.change -ceq 'Unchanged')
        # An untrusted company component must never select another profile.
        [IO.File]::WriteAllLines($info,@('../other','Game'))
        $bad=$null;try{[void](Get-HfUnityLogDirectory $game)}catch{$bad=$_}
        Assert-FailureTest ($bad -and $bad.Exception.Message.Contains('Invalid Unity path component'))
    }finally{$env:LOCALAPPDATA=$priorLocal}
}
Case 'A changed native source preserves raw bytes and fails strict provenance' {
    $script:changingLog=Join-Path $taskEvidence 'changing.synthetic.log'
    [IO.File]::WriteAllText($script:changingLog,'SYNTHETIC before')
    $copy=Join-Path $taskEvidence 'changing.original.log'
    $sourceFile=Join-Path $Root 'scripts/Diagnostics.ps1'
    $site=@(Select-String -LiteralPath $sourceFile -SimpleMatch '$row.readEndLength=$stream.Length')
    Assert-FailureTest ($site.Count -eq 1)
    # Inject a real append after bytes are retained and before the end metadata
    # is observed. The production reader and files are otherwise unchanged.
    $breakpoint=Set-PSBreakpoint -Script $sourceFile -Line $site[0].LineNumber -Action {
        if($Path -ceq $script:changingLog){[IO.File]::AppendAllText($script:changingLog,'+')}
    }
    try{
        $capture=@{};$row=Read-HfLogSnapshot $script:changingLog $copy $capture
        Assert-FailureTest ($row.sourceChangedDuringRead -and $row.readEndLength -gt $row.bytes -and $row.sha256 -ceq (Get-Sha256 $copy))
        $strictError=$null
        try{[void](Read-HfLogSnapshot $script:changingLog)}catch{$strictError=$_}
        Assert-FailureTest ($strictError -and $strictError.Exception.Message.Contains('changed during strict read'))
    }finally{Remove-PSBreakpoint -Breakpoint $breakpoint}
}
Case 'Incomplete failure blocks remain marked' {
    $taskParsed=Get-TaiwanFontLogEvidence ('[HF1TW.Failure] session='+$taskSession+"`nSYNTHETIC interrupted")
    Assert-FailureTest ($taskParsed.failures.Count -eq 1 -and -not $taskParsed.failures[0].complete)
}
Case 'Logger failure preserves the original error' {
    try{throw 'SYNTHETIC primary remains'}catch{$taskPrimary=$_}
    Write-HfFailure $taskPrimary 'export injection' (Join-Path $taskEvidence 'missing/error.log')
    Assert-FailureTest ([object]::ReferenceEquals($script:HfLastFailure,$taskPrimary) -and $null -ne $script:HfLastDiagnosticFailure)
}
if($WriterRoot){
Case 'Compiled writer failure survives final archive readback' {
    $taskCSharp=$WriterRoot
    $taskWriter=[IO.File]::ReadAllText((Join-Path $taskCSharp 'writer.log'))
    $taskParsed=Get-TaiwanFontLogEvidence $taskWriter
    $taskMessage=[IO.File]::ReadAllText((Join-Path $taskCSharp 'expected-message.txt'))
    $taskStack=[IO.File]::ReadAllText((Join-Path $taskCSharp 'expected-stack.txt'))
    $taskBlock=($taskWriter -split '\r?\n')[($taskParsed.failures[0].startLine-1)..($taskParsed.failures[0].endLine-1)] -join "`n"
    Assert-FailureTest ($taskParsed.failures.Count -eq 1 -and $taskParsed.failures[0].complete -and $taskBlock.Contains($taskMessage.Replace("`r`n","`n")) -and $taskBlock.Contains($taskStack.Replace("`r`n","`n")))
    foreach($taskToken in [IO.File]::ReadAllLines((Join-Path $taskCSharp 'expected-data-tokens.txt'))){Assert-FailureTest ($taskBlock.Contains($taskToken))}
    Write-NewJson (Join-Path $taskEvidence 'csharp-reader-summary.json') $taskParsed
    $taskExport=Join-Path $taskEvidence 'end-to-end-export'
    [void][IO.Directory]::CreateDirectory($taskExport)
    [void](Read-HfLogSnapshot (Join-Path $taskCSharp 'writer.log') (Join-Path $taskExport 'LogOutput.original.log'))
    Write-NewJson (Join-Path $taskExport 'summary.json') $taskParsed
    [IO.File]::Copy((Join-Path $taskEvidence 'native-export-failure.log'),(Join-Path $taskExport 'failure-details.log'),$false)
    $taskArchive=Export-TranslationReturn $taskExport
    $taskZip=[IO.Compression.ZipFile]::OpenRead($taskArchive)
    try{
        $taskEntry=$taskZip.GetEntry('LogOutput.original.log');$taskReader=[IO.StreamReader]::new($taskEntry.Open())
        try{$taskReadback=$taskReader.ReadToEnd()}finally{$taskReader.Dispose()}
        Assert-FailureTest ($taskReadback -ceq $taskWriter)
        $taskEntry=$taskZip.GetEntry('failure-details.log');$taskReader=[IO.StreamReader]::new($taskEntry.Open())
        try{$taskReadback=$taskReader.ReadToEnd()}finally{$taskReader.Dispose()}
        Assert-FailureTest ($taskReadback.Contains('SYNTHETIC export stderr') -and $taskReadback.Contains('nativeExitCode') -and $taskReadback.Contains('=7') -and $taskReadback.Contains('ScriptLineNumber'))
    }finally{$taskZip.Dispose()}
    $taskRejected=$false
    try{Export-TranslationReturn $taskExport|Out-Null}catch{$taskRejected=$true;Write-HfFailure $_ 'SYNTHETIC repeat export fails' (Join-Path $taskEvidence 'zip-export-failure.log')}
    Assert-FailureTest $taskRejected
}
}
if($FontEvidenceRoot){
Case 'SYNTHETIC/actual adapter restore error and lifecycle metadata reach reader summary and archive' {
    $taskAdapterSource=Join-Path $FontEvidenceRoot 'lifecycle-failure-chain.synthetic.log'
    $taskAdapterRaw=[IO.File]::ReadAllText($taskAdapterSource)
    $taskAdapterParsed=Get-TaiwanFontLogEvidence $taskAdapterRaw
    Assert-FailureTest ($taskAdapterParsed.failures.Count -ge 1 -and @($taskAdapterParsed.failures|Where-Object {-not $_.complete}).Count -eq 0)
    foreach($required in @('System.InvalidOperationException','System.IO.IOException','SYNTHETIC restore mesh root','SYNTHETIC inner source','ForceMeshUpdate','TmpFontAdapter.Restore','stack=')){Assert-FailureTest ($taskAdapterRaw.Contains($required))}
    $taskQuotaRaw=[IO.File]::ReadAllText((Join-Path $FontEvidenceRoot 'lifecycle-quota.synthetic.log'))
    $taskQuotaParsed=Get-TaiwanFontLogEvidence $taskQuotaRaw
    Assert-FailureTest ($taskQuotaParsed.sessions[0].lifecycle.Count -eq 9)
    $taskAdapterExport=Join-Path $taskEvidence 'adapter-end-to-end-export';[void][IO.Directory]::CreateDirectory($taskAdapterExport)
    [void](Read-HfLogSnapshot $taskAdapterSource (Join-Path $taskAdapterExport 'LogOutput.original.log'))
    Write-NewJson (Join-Path $taskAdapterExport 'summary.json') ([pscustomobject]@{font=$taskAdapterParsed;lifecycle=$taskQuotaParsed})
    $taskAdapterArchive=Export-TranslationReturn $taskAdapterExport
    $taskAdapterZip=[IO.Compression.ZipFile]::OpenRead($taskAdapterArchive)
    try{
        $taskReader=[IO.StreamReader]::new($taskAdapterZip.GetEntry('LogOutput.original.log').Open())
        try{Assert-FailureTest ($taskReader.ReadToEnd() -ceq $taskAdapterRaw)}finally{$taskReader.Dispose()}
    }finally{$taskAdapterZip.Dispose()}
}
}
$taskFailed=@($taskResults|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY';writerEvidenceExecuted=[bool]$WriterRoot;fontAdapterEvidenceExecuted=[bool]$FontEvidenceRoot;total=$taskResults.Count;passed=$taskResults.Count-$taskFailed;failed=$taskFailed;tests=@($taskResults);gameRuntime='NOT_EXECUTED'})
if($taskFailed){throw "PowerShell failure trace checks failed: $taskFailed"}
Write-Output ("`u{932f}`u{8aa4}`u{8ffd}`u{8e64} PowerShell `u{5408}`u{6210}`u{9a57}`u{8b49}`u{ff1a}"+$taskResults.Count+" `u{9805}`u{901a}`u{904e}`u{3002}")
