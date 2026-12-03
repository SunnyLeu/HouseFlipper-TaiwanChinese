#requires -Version 7.4
<#
.SYNOPSIS
Runs the standalone engineering entry against a new isolated Steam layout.
.DESCRIPTION
The operator substitute is compiled from a short-lived test worker. It is started
only by this harness after the controller has completed its restore preview. The
controller process never receives console input. No actual game binary is copied.
#>
param([string]$OutputRoot,[string]$CandidateRoot,[string]$DependencyRoot,[string]$ExistingLoaderArchive)
$ErrorActionPreference='Stop'
if(-not $OutputRoot -or -not $CandidateRoot -or -not $DependencyRoot){throw 'Explicit isolated output, candidate and dependency directories are required'}
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'scripts/Deployment.ps1')
$root=[IO.Path]::GetFullPath($OutputRoot)
Assert-ArtifactPath $root
Assert-NoReparsePath $root
if(Test-Path -LiteralPath $root){throw ('Output must be new: '+$root)}
$game=Join-Path $root 'steam/steamapps/common/House Flipper'
$managed=Join-Path $game 'HouseFlipper_Data/Managed'
[void][IO.Directory]::CreateDirectory($managed)
$local=Join-Path $root 'LocalData'
$prefs=Join-Path $local 'HF1TW/preferences.json'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($prefs))
$utf8=[Text.UTF8Encoding]::new($false)
# Resolve the fixture's own Unity logs from its app.info and isolated profile.
[IO.File]::WriteAllText((Join-Path $game 'HouseFlipper_Data/app.info'),"Fixture Studio`nFixture Product`n",$utf8)
[IO.File]::WriteAllText($prefs,'{"schemaVersion":1,"translationEnabled":true,"fontEnabled":false,"fontId":"jhenghei-ui"}',$utf8)
$prefHash=Get-Sha256 $prefs
$manifestPath=Join-Path $root 'steam/steamapps/appmanifest_613100.acf'
$steam='"AppState" { "appid" "613100" "installdir" "House Flipper" "buildid" "345678" "StateFlags" "4" "TargetBuildID" "0" "BytesToDownload" "10000000000" "BytesDownloaded" "10000000000" "BytesToStage" "12500000000" "BytesStaged" "12500000000" }'
[IO.File]::WriteAllText($manifestPath,$steam,$utf8)
foreach($name in @('HouseFlipper_Data/resources.assets','HouseFlipper_Data/Managed/Assembly-CSharp.dll','HouseFlipper_Data/Managed/Assembly-CSharp-firstpass.dll','HouseFlipper_Data/Managed/Unity.TextMeshPro.dll','HouseFlipper_Data/Managed/UnityEngine.TextCoreModule.dll','HouseFlipper_Data/Managed/UnityEngine.UI.dll','HouseFlipper_Data/Managed/UnityEngine.CoreModule.dll')){
    [IO.File]::WriteAllText((Join-Path $game $name),'SYNTHETIC TEST ONLY '+$name,$utf8)
}
# Compile a wait-only synthetic process into this isolated Steam layout. Its start/exit markers
# and digest distinguish the test worker from a real game executable.
$workerSource=Join-Path $root 'WaitWorker.cs'
[IO.File]::WriteAllText($workerSource,@'
using System;
using System.IO;
using System.Threading;
internal static class WaitWorker
{
    private static void Main()
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        File.AppendAllText(Path.Combine(directory, "worker-observed.txt"), "started\n");
        Directory.CreateDirectory(Path.Combine(directory, "BepInEx"));
        File.WriteAllText(Path.Combine(directory, "BepInEx", "LogOutput.log"), "SYNTHETIC TEST ONLY; original worker log");
        Thread.Sleep(2500);
        File.AppendAllText(Path.Combine(directory, "worker-observed.txt"), "exited\n");
    }
}
'@,$utf8)
$workerPath=Join-Path $game 'HouseFlipper.exe'
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /target:exe "/out:$workerPath" $workerSource
if($LASTEXITCODE){throw ('Worker compiler failed: '+$LASTEXITCODE)}
$workerHash=Get-Sha256 $workerPath
$plan=Join-Path $root 'plan.md'
[IO.File]::WriteAllText($plan,'SYNTHETIC TEST ONLY. One harness-owned wait worker; no game, screens or saved state.',$utf8)
$prepared=Join-Path $root 'prepared'
$hostPath=Join-Path $PSHOME 'pwsh.exe'
$prepare=Join-Path $repo 'scripts/Prepare-Acceptance.ps1'
& $hostPath -NoProfile -NonInteractive -File $prepare -CandidateRoot $CandidateRoot -DependencyRoot $DependencyRoot -GameRoot $game -OutputRoot $prepared -ObservationPlan $plan -LaunchTimeoutSeconds 10
if($LASTEXITCODE){throw ('Standalone preparation failed: '+$LASTEXITCODE)}
$entry=Join-Path $prepared 'Observe.ps1'
$given=Get-Sha256 $entry
$results=[Collections.Generic.List[object]]::new()
# All delegated paths originate under the fresh fixture. The process created by
# the simulated operator is hash-bound to the sleep-only local compiler output.
function Invoke-IsolatedEntry([string]$Name,[string]$Action,[string]$Run,[switch]$Approved,[switch]$Declined,[switch]$ManualEvent,[switch]$BlockAutomaticRestore,[switch]$RecoveryWrite,[int]$ExpectedCode){
    $info=[Diagnostics.ProcessStartInfo]::new($hostPath)
    $info.UseShellExecute=$false;$info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true;$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
    $info.Environment['LOCALAPPDATA']=$local
    foreach($a in @('-NoLogo','-NoProfile','-NonInteractive','-File',$entry,'-Action',$Action,'-GameRoot',$game,'-DependencyRoot',$DependencyRoot,'-RunRoot',$Run)){[void]$info.ArgumentList.Add($a)}
    if($Approved){foreach($a in @('-AuthorizeTemporaryInstallAndRestore','-SafeTestSaveConfirmed','-AuthorizePlayerPreferenceResetAndRestore')){[void]$info.ArgumentList.Add($a)}}
    if($Declined){[void]$info.ArgumentList.Add('-AuthorizeTemporaryInstallAndRestore:$false')}
    if($RecoveryWrite){
        if($Action -cne 'Recovery' -or -not $Run.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Recovery test authorization requires its own isolated transaction'}
        foreach($a in @('-AuthorizeRecoveryRemoval','-AuthorizePlayerPreferenceResetAndRestore')){[void]$info.ArgumentList.Add($a)}
    }
    $process=[Diagnostics.Process]::new();$process.StartInfo=$info
    $streamOut=[IO.File]::Create((Join-Path $root ($Name+'.stdout.log')))
    $streamErr=[IO.File]::Create((Join-Path $root ($Name+'.stderr.log')))
    $marker=Join-Path $game 'worker-observed.txt'
    $initial=if([IO.File]::Exists($marker)){[IO.File]::ReadAllText($marker)}else{''}
    $launched=$false;$worker=$null;$heldReceipt=$null;$previewAt=$null;$manualAt=$null;$workerPid=$null;$workerExit=$null
    try{
        [void]$process.Start();$process.StandardInput.Close()
        $stdout=$process.StandardOutput.BaseStream.CopyToAsync($streamOut);$stderr=$process.StandardError.BaseStream.CopyToAsync($streamErr)
        $clock=[Diagnostics.Stopwatch]::StartNew()
        while(-not $process.WaitForExit(100)){
            if($clock.Elapsed.TotalSeconds -gt 190){throw ('Entry timeout; PID='+$process.Id)}
            if($ManualEvent -and -not $launched){
                $record=if([IO.Directory]::Exists($Run)){Get-ChildItem -LiteralPath $Run -Directory -Filter 'records-*'|Select-Object -First 1}
                if($record -and [IO.File]::Exists((Join-Path $record.FullName 'restore-preview.json'))){
                    if($null -eq $previewAt){$previewAt=$clock.ElapsedMilliseconds}
                    # Simulate an operator who waits briefly after the reverse preview. The
                    # ownership check below observes any earlier start independently.
                    if($clock.ElapsedMilliseconds-$previewAt -lt 750){continue}
                    if((Get-Sha256 $workerPath) -cne $workerHash -or -not $workerPath.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Isolated worker identity mismatch'}
                    if([IO.File]::Exists($marker) -and [IO.File]::ReadAllText($marker) -cne $initial){throw 'Worker started before operator event'}
                    if($BlockAutomaticRestore){
                        # The transaction really installed the temporary receipt. Hold it against
                        # automatic restoration, leaving its journal and the backed-up originals intact.
                        $receipt=Resolve-SafeDestination $game $script:ReceiptRelative
                        try{$heldReceipt=[IO.File]::Open($receipt,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)}
                        catch [IO.IOException]{if(($_.Exception.HResult -band 65535) -ne 32){throw};continue}
                    }
                    $start=[Diagnostics.ProcessStartInfo]::new($workerPath);$start.UseShellExecute=$false;$start.CreateNoWindow=$true
                    $manualAt=$clock.ElapsedMilliseconds
                    $worker=[Diagnostics.Process]::Start($start);$workerPid=$worker.Id;$launched=$true
                }
            }
        }
        [void]$stdout.GetAwaiter().GetResult();[void]$stderr.GetAwaiter().GetResult()
        $code=$process.ExitCode
        if($worker){
            if(-not $worker.HasExited){throw "Isolated worker still active after controller completion: $workerPid"}
            $workerExit=$worker.ExitCode
            if($workerExit -ne 0){throw "Unexpected isolated worker exit: pid=$workerPid code=$workerExit"}
        }
    }finally{if($null -ne $heldReceipt){$heldReceipt.Dispose()};$streamOut.Dispose();$streamErr.Dispose();$process.Dispose();if($worker){$worker.Dispose()}}
    # Compare worker markers and the controller exit independently. An extra launch, missing
    # natural exit or unexpected controller result fails the test.
    $after=if([IO.File]::Exists($marker)){[IO.File]::ReadAllText($marker)}else{''}
    $expected=$initial+$(if($ManualEvent){"started`nexited`n"}else{''})
    if($after -cne $expected -or $code -ne $ExpectedCode){throw ("Case=$Name expected=$ExpectedCode observed=$code worker="+$after)}
    if($Declined -and ((Test-Path -LiteralPath $Run) -or (Get-Sha256 $prefs) -cne $prefHash -or
        [IO.File]::Exists((Join-Path $game $script:ReceiptRelative)))){throw 'Declined isolated entry changed transaction state'}
    if((Get-Sha256 $entry) -cne $given){throw "Standalone entry changed during case: $Name"}
    $events=$after.Substring($initial.Length)
    $starts=[regex]::Matches($events,'(?m)^started$').Count
    $returns=[regex]::Matches($events,'(?m)^exited$').Count
    $results.Add([pscustomobject]@{name=$Name;runRoot=$Run;action=$Action;recoveryWriteAuthorized=[bool]$RecoveryWrite;exitCode=$code;operatorWorker=$launched;entrySha256=$given;stdin='Closed';elapsedSeconds=$clock.Elapsed.TotalSeconds
        executable=$hostPath;arguments=@($info.ArgumentList);fixtureSha256=$workerHash;workerPid=$workerPid;workerExit=$workerExit;previewMs=$previewAt;manualStartMs=$manualAt
        observedFixtureEvents=$events;unexpectedFixtureStarts=($starts-[int]$launched);fixtureStartsWithoutNaturalReturn=($starts-$returns)})
}
try{
    Invoke-IsolatedEntry 'refused' Test (Join-Path $root 'refused') -ExpectedCode 2
    Invoke-IsolatedEntry 'declined' Test (Join-Path $root 'declined') -Declined -ExpectedCode 2
    [IO.File]::WriteAllText($manifestPath,$steam.Replace('"StateFlags"','"UnknownState"'),$utf8)
    try{Invoke-IsolatedEntry 'unknown' Preflight (Join-Path $root 'unknown') -ExpectedCode 2}finally{[IO.File]::WriteAllText($manifestPath,$steam,$utf8)}
    Invoke-IsolatedEntry 'preflight' Preflight (Join-Path $root 'preflight') -ExpectedCode 0
    # The generated entry, extracted scripts and native identity helper must
    # match the reviewed graph. Counterexamples below are parsed, never run.
    . (Join-Path $PSScriptRoot 'AcceptanceChain.ps1')
    $chain=Test-AcceptanceExecutionChain $entry (Join-Path $root 'preflight/package') (Join-Path $repo 'scripts/Deployment.Identity.cs')
    Write-NewJson (Join-Path $root 'static-chain.json') $chain
    if($chain.status -cne 'PASS'){throw ('Unqualified entry graph: '+($chain.violations|ConvertTo-Json -Compress))}
    # An unrelated function's local name neither proves nor invalidates this read.
    $fileSample=Join-Path $root 'file-reader.ps1'
    [IO.File]::WriteAllText($fileSample,'function Other { $reader=$other };$reader=[IO.File]::OpenText("sample");try{$reader.ReadLine()}finally{$reader.Dispose()}',$utf8)
    $fileProof=Test-AcceptanceExecutionChain $fileSample $null $null
    Write-NewJson (Join-Path $root 'file-reader-chain.json') $fileProof
    if($fileProof.status -cne 'PASS' -or '$reader.ReadLine()' -notin $fileProof.calls.target){throw 'Local file reader was not verified'}
    $blocked=@(foreach($body in @('Read-Host','[Console]::ReadLine()','Start-Process HouseFlipper.exe','Stop-Process -Name Steam','& $target',
        '$reader=[Console]::In;$reader.ReadLine()', '$reader=$unknown;$reader.ReadLine()',
        'function Other { $reader=[IO.File]::OpenText("sample") };$reader.ReadLine()',
        '$reader.ReadLine();$reader=[IO.File]::OpenText("sample")',
        'if($flag){$reader=[IO.File]::OpenText("sample")};$reader.ReadLine()',
        '$reader=[IO.File]::OpenText("sample");$READER=$unknown;$reader.ReadLine()',
        '$reader=[IO.File]::OpenText("sample");$alias=[ref]$reader;$reader.ReadLine()',
        '$reader=[IO.File]::OpenText("sample");Write-Output $other -OutVariable reader;$reader.ReadLine()',
        '$reader=[IO.StringReader]::new("text");$READER=$unknown;$reader.ReadLine()',
        '$reader.ReadLine();$reader=[IO.StringReader]::new("text")',
        'if($flag){$reader=[IO.StringReader]::new("text")};$reader.ReadLine()',
        '$reader=[IO.StringReader]::new("text");$alias=[ref]$reader;$reader.ReadLine()',
        '$reader=[IO.StringReader]::new("text");Write-Output $other -OutVariable reader;$reader.ReadLine()',
        '$reader=[IO.StringReader]::new("text");1|ForEach-Object { $reader.ReadLine() }',
        'function Other { $reader=[IO.StringReader]::new("text") };$reader.ReadLine()',
        '$reader=[IO.StringReader]::new([Console]::ReadLine());$reader.ReadLine()',
        '$reader=[IO.StringReader]::new([string]$unknown);$reader.ReadLine()',
        '$reader=[IO.StringReader]::new();$reader.ReadLine()',
        '[DateTimeOffset]::TryParse()', '[DateTimeOffset]::Parse($unknown)')){
        $sample=Join-Path $root ('negative-'+[Guid]::NewGuid().ToString('N')+'.ps1')
        [IO.File]::WriteAllText($sample,$body,$utf8)
        $audit=Test-AcceptanceExecutionChain $sample $null $null
        if($audit.status -ne 'BLOCKED'){throw ('Static counterexample was accepted: '+$body)}
        [pscustomobject]@{code=$body;violations=$audit.violations}
    })
    Write-NewJson (Join-Path $root 'negative-chain.json') ([pscustomobject]@{status='PASS';samples=$blocked})
    $timed=Join-Path $root 'timed'
    Invoke-IsolatedEntry 'timeout' Test $timed -Approved -ExpectedCode 2
    $normal=Join-Path $root 'normal'
    Invoke-IsolatedEntry 'normal' Test $normal -Approved -ManualEvent -ExpectedCode 0
    Invoke-IsolatedEntry 'recovery-preview' Recovery $normal -ExpectedCode 0
    # Timeout must remain a failed observation even when restore succeeds. Both runs must
    # independently prove their original state and reopened archive.
    foreach($run in @($timed,$normal)){
        $record=Get-ChildItem -LiteralPath $run -Directory -Filter 'records-*'|Select-Object -First 1
        $summary=Read-HfStrictJson (Join-Path $record.FullName 'summary.json') 32 -ReportNumbers
        $archive=Read-HfStrictJson (Join-Path $record.FullName 'archive-readback.json')
        if($summary.removal -cne 'PASS' -or $archive.status -cne 'PASS' -or (Get-Sha256 $archive.archive) -cne $archive.sha256){throw ('Incomplete restoration evidence: '+$run)}
    }
    if((Get-Sha256 $prefs) -cne $prefHash){throw 'Original preference changed'}
    foreach($file in (Read-HfStrictJson (Join-Path $CandidateRoot 'tools/removal-list.json')).files){
        if([IO.File]::Exists((Join-Path $game $file.path))){throw ('Restoration left a new destination: '+$file.path)}
    }
    # Exercise an unfinished installation at the actual entry, separately from the
    # completed-run preview. The fixture's earlier clean restoration has been checked above.
    . (Join-Path $PSScriptRoot 'Acceptance.Recovery.ps1')
    Test-IsolatedRecoveryWrite
    . (Join-Path $PSScriptRoot 'ExistingLoader.Tests.ps1')
    Test-PreparedLoaderHost (Join-Path $root 'borrowed-loader') $game $CandidateRoot $DependencyRoot $repo $ExistingLoaderArchive
    Write-NewJson (Join-Path $root 'acceptance-tests.json') ([pscustomobject]@{status='PASS';scope='Synthetic Windows lifecycle';entrySha256=$given;tests=$results.ToArray();realGame='Not executed'})
}catch{Write-HfFailure $_ 'Acceptance.Isolation' (Join-Path $root 'failure.original.log');exit 1}

