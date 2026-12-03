param([Parameter(Mandatory)][string]$OutputRoot,[Parameter(Mandatory)][string]$CandidateRoot,[string]$SourceRoot=(Split-Path -Parent $PSScriptRoot),[string]$LoadGameRoot,[string]$CaseFilter='',[string]$ExistingLoaderArchive)
$ErrorActionPreference='Stop'
. (Join-Path $SourceRoot 'scripts/FailureText.ps1')
. (Join-Path $SourceRoot 'tests/ExistingLoader.Tests.ps1')
$testRoot=[IO.Path]::GetFullPath($OutputRoot).TrimEnd('\','/')
if(Test-Path -LiteralPath $testRoot){throw 'PlayerTestOutputMustBeNew'}
[void][IO.Directory]::CreateDirectory($testRoot)
$cases=New-Object 'Collections.Generic.List[object]'
$script:testSequence=0;$script:commandSequence=0
# Return a lowercase SHA-256 digest for byte comparisons between the isolated original,
# installed product and exported diagnostics.
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
# Create the parent and write deterministic UTF-8 test JSON without a BOM. Only the fixture,
# evidence or intentionally derived bundle is modified.
function Json([string]$Path,$Value){[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path));[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 24),[Text.UTF8Encoding]::new($false))}
# Fail the current Windows CLI scenario with a concrete reason when the observed transaction or
# console output does not match its expected result.
function Check([bool]$Value,[string]$Reason){if(-not $Value){throw ('PlayerTestAssertion:'+ $Reason)}}
# Write controlled UTF-8 fixture or capture inputs while preserving exact line endings and
# deliberate malformed text.
function Write-Text([string]$Path,[string]$Text){[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path));[IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($false))}
# Apply the optional case filter and store the observed duration and full failure. Every
# executed case has its own result in the external report.
function Case([string]$Name,[scriptblock]$Body){
    if($CaseFilter -and $Name -notmatch $CaseFilter){return}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try{& $Body;$cases.Add([pscustomobject]@{name=$Name;status='PASS';elapsedMs=[long]$watch.ElapsedMilliseconds});Write-Information ('PASS '+$Name) -InformationAction Continue}
    catch{$detail=Format-HfFailure $_ ('SYNTHETIC TEST ONLY '+$Name);[IO.File]::AppendAllText((Join-Path $testRoot 'failure.original.log'),$detail,[Text.UTF8Encoding]::new($false));$cases.Add([pscustomobject]@{name=$Name;status='FAIL';elapsedMs=[long]$watch.ElapsedMilliseconds;error=$_.Exception.Message});Write-Information ('FAIL '+$Name+' '+$_.Exception.Message) -InformationAction Continue}
}
# Create a synthetic Steam library, inert executable and protected sentinel files. Record their
# initial hashes and place user preferences under the isolated local-data root.
function Initialize-PlayerFixture([switch]$NoHost) {
    $script:testSequence++;$root=Join-Path $testRoot ('c'+$script:testSequence.ToString('00'))
    $game=Join-Path $root 'Steam/steamapps/common/House Flipper';$manifest=Join-Path $root 'Steam/steamapps/appmanifest_613100.acf'
    if($NoHost){
        # An explicit absent installation prevents discovery from consulting real Steam.
        Json (Join-Path $root 'fixture.json') @{boundary='SYNTHETIC TEST ONLY; NO GAME HOST'}
        return [pscustomobject]@{root=$root;game=$game}
    }
    Write-Text (Join-Path $game 'HouseFlipper.exe') 'SYNTHETIC TEST ONLY; never executable'
    $rows=@()
    foreach($name in @('HouseFlipper_Data/resources.assets','HouseFlipper_Data/Managed/Assembly-CSharp.dll','HouseFlipper_Data/Managed/Assembly-CSharp-firstpass.dll')){Write-Text (Join-Path $game $name) ('SYNTHETIC TEST ONLY '+$name);$rows+=@{path=$name;sha256=(Hash (Join-Path $game $name))}}
    Write-Text $manifest '"AppState" { "appid" "613100" "installdir" "House Flipper" "StateFlags" "4" "buildid" "123456" "TargetBuildID" "0" "BytesToDownload" "5000000000" "BytesDownloaded" "5000000000" "BytesToStage" "15000000000" "BytesStaged" "15000000000" }'
    $fixture=@{schema='HF1TW.SYNTHETIC.Player/1';running=$false;buildId='123456';protection=@{buildId='123456';files=$rows}}
    Json (Join-Path $root 'fixture.json') $fixture
    $preference=Join-Path $root 'LocalData/HF1TW/preferences.json'
    Write-Text $preference '{"schemaVersion":1,"translationEnabled":true,"fontEnabled":true,"fontId":"iansui"}'
    Write-Text (Join-Path $game 'BepInEx/plugins/Other/other.dll') 'SYNTHETIC OTHER MODULE; never executable'
    $protected=@(foreach($path in @((Join-Path $root 'SaveData/player-save.dat'),(Join-Path $root 'Steam/userdata/123/613100/remote/mock-cloud.dat'))){Write-Text $path 'SYNTHETIC SAVE/CLOUD SENTINEL; NEVER REAL DATA';@{path=$path;sha256=(Hash $path)}})
    [pscustomobject]@{root=$root;game=$game;manifest=$manifest;fixture=$fixture;preferences=$preference;preferenceHash=(Hash $preference);otherHash=(Hash (Join-Path $game 'BepInEx/plugins/Other/other.dll'));protected=$protected}
}
# Make a separate writable copy of the tested bundle for tampering, relocation or deleting the
# download. Keep the original candidate available for identity verification.
function Copy-TestBundle {
    $script:testSequence++;$root=Join-Path $testRoot ('b'+$script:testSequence.ToString('00'))
    Copy-Item -LiteralPath $CandidateRoot -Destination $root -Recurse
    return $root
}
# Launch the actual BAT or specified stock PowerShell entry with fixture-only locations. Capture
# original output bytes, exit code and operation record before decoding presentation text.
function Invoke-Cli($Fixture,[string]$Action,[string]$Bundle=$CandidateRoot,[string]$Answer='', [switch]$DirectEntry,[switch]$CloseInputOnly,[switch]$ConsoleAnswer,[switch]$ForceReinstall,[switch]$NoColor,[switch]$RejectColor,[switch]$BlockMaintenance,[switch]$ConcurrentDrift,[switch]$RemovePublishedFile,[switch]$BlockRollbackReport,[switch]$BlockExportArchive,[switch]$ChangeExportMember,[string]$LocatorReadback='',[switch]$InterruptShared) {
    $script:commandSequence++;$commandRoot=Join-Path $testRoot ('commands/n'+$script:commandSequence.ToString('000'));[void][IO.Directory]::CreateDirectory($commandRoot)
    $temp=Join-Path $commandRoot 'tmp';[void][IO.Directory]::CreateDirectory($temp)
    $start=[Diagnostics.ProcessStartInfo]::new();$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true;$start.RedirectStandardInput=$true
    $start.StandardOutputEncoding=[Text.UTF8Encoding]::new($false);$start.StandardErrorEncoding=[Text.UTF8Encoding]::new($false)
    $selected=[IO.Path]::GetFullPath($Fixture.game)
    Check ($selected.StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase) -and [IO.File]::Exists((Join-Path $Fixture.root 'fixture.json'))) 'test must select its isolated app only'
    $logRoot=Join-Path $Fixture.root 'LocalData/HF1TW/Player/logs'
    $priorOperations=@(Get-ChildItem -LiteralPath $logRoot -Directory -ErrorAction SilentlyContinue|ForEach-Object Name)
    $start.EnvironmentVariables['HF1TW_GAME_ROOT']=$selected;$start.EnvironmentVariables['LOCALAPPDATA']=(Join-Path $Fixture.root 'LocalData');$start.EnvironmentVariables['TEMP']=$temp;$start.EnvironmentVariables['TMP']=$temp
    if($Action -ceq 'Export'){
        # The actual BAT loads the test-side event provider only in this child. All report
        # directories and configured dump locations resolve to this synthetic profile.
        $start.EnvironmentVariables['ProgramData']=Join-Path $Fixture.root 'ProgramData'
        $modules=Join-Path $testRoot 'event-modules'
        $provider=Join-Path $modules 'Microsoft.PowerShell.Diagnostics/Microsoft.PowerShell.Diagnostics.psm1'
        if(-not [IO.File]::Exists($provider)){
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($provider))
            [IO.File]::Copy((Join-Path $SourceRoot 'tests/PlayerEventFixture.psm1'),$provider)
        }
        $start.EnvironmentVariables['PSModulePath']=$modules+';'+$env:PSModulePath
    }
    if($NoColor){$start.EnvironmentVariables['NO_COLOR']='1'}else{$start.EnvironmentVariables.Remove('NO_COLOR')}
    if($RejectColor -or $LocatorReadback){$DirectEntry=$true}
    if(-not $DirectEntry -and $Answer){$ConsoleAnswer=$true}
    if(-not $DirectEntry){$start.FileName=Join-Path $env:SystemRoot 'System32/cmd.exe';$entry=Join-Path $Bundle ($(if($Action -ceq 'Install'){'install.bat'}elseif($Action -ceq 'Uninstall'){'uninstall.bat'}else{'diagnostics.bat'}));$start.Arguments='/d /c ""'+$entry+'" '+$(if($ConsoleAnswer){'--window'}else{'--non-interactive'})+'"'}
    else{$start.FileName=Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe';$entry=Join-Path $Bundle 'tools/Player.ps1';$start.Arguments='-NoLogo -NoProfile -ExecutionPolicy Bypass -File "'+$entry+'" -Action '+$Action;if($Answer -and -not $ConsoleAnswer){$start.Arguments+=' -Confirmation '+$Answer};if($CloseInputOnly){$start.Arguments+=' -NonInteractive'};if($ForceReinstall){$start.Arguments+=' -ForceReinstall'}}
    if($RejectColor){
        $wrapper=Join-Path $commandRoot 'reject-color.ps1'
        # The generated Write-Host test double rejects colored output, then delegates plain
        # output to the real cmdlet. Only this test process loads the substitute.
        Write-Text $wrapper @'
param([string]$Entry,[string]$Action)
function global:Write-Host {
    [CmdletBinding()]param([Parameter(Position=0)]$Object,[ConsoleColor]$ForegroundColor,[switch]$NoNewline)
    if($PSBoundParameters.ContainsKey('ForegroundColor')){throw [IO.IOException]::new('SYNTHETIC TEST ONLY: host color unavailable')}
    Microsoft.PowerShell.Utility\Write-Host @PSBoundParameters
}
& $Entry -Action $Action -NonInteractive
exit $LASTEXITCODE
'@
        $start.Arguments='-NoLogo -NoProfile -ExecutionPolicy Bypass -File "'+$wrapper+'" -Entry "'+$entry+'" -Action '+$Action
    }
    if($LocatorReadback){
        $wrapper=Join-Path $SourceRoot 'tests/PlayerLocatorReadback.ps1'
        $start.Arguments='-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "'+$wrapper+'" -Entry "'+$entry+'" -Evidence "'+$commandRoot+'" -Mode '+$LocatorReadback
    }
    if($DirectEntry){
        # Match the BAT code page before Windows PowerShell bootstrap output.
        $stockPowerShell=$start.FileName;$powerShellArguments=$start.Arguments
        $start.FileName=Join-Path $env:SystemRoot 'System32/cmd.exe'
        $start.Arguments='/d /c "chcp 65001 >nul & "'+$stockPowerShell+'" '+$powerShellArguments+'"'
    }
    $watch=[Diagnostics.Stopwatch]::StartNew();$process=[Diagnostics.Process]::new();$process.StartInfo=$start
    try{
        [void]$process.Start()
        $outStream=[IO.File]::Open((Join-Path $commandRoot 'stdout.original.bin'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
        $errStream=[IO.File]::Open((Join-Path $commandRoot 'stderr.original.bin'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
        $outTask=$process.StandardOutput.BaseStream.CopyToAsync($outStream);$errTask=$process.StandardError.BaseStream.CopyToAsync($errStream)
        if($BlockMaintenance -or $BlockExportArchive -or $ChangeExportMember){
            # The player is waiting for repair confirmation. Occupy only the
            # prospective tool directory in this isolated user's own instance.
            $deadline=[Diagnostics.Stopwatch]::StartNew()
            do {
                $new=@(Get-ChildItem -LiteralPath $logRoot -Directory -ErrorAction SilentlyContinue|Where-Object {$_.Name -notin $priorOperations -and $_.Name -match '^\d{8}T\d+Z-[0-9a-f]{8}$'})
                if($new.Count -eq 1){break}
                if($deadline.Elapsed.TotalSeconds -ge 15 -or $process.HasExited){throw 'Isolated repair failed to reach bootstrap'}
                Start-Sleep -Milliseconds 25
            } while ($true)
            if($BlockMaintenance){
                $active=Get-ChildItem -LiteralPath (Join-Path $Fixture.root 'LocalData/HF1TW/Player/instances') -Recurse -File -Filter active.json|Select-Object -First 1
                $bundlePrefix=(Hash (Join-Path $Bundle 'player-manifest.json')).Substring(0,12)
                $collision=Join-Path $active.DirectoryName ($bundlePrefix+'-'+$new[0].Name)
                Write-Text $collision 'TEST-OWNED MAINTENANCE COLLISION'
                if($BlockRollbackReport){[void][IO.Directory]::CreateDirectory((Join-Path $new[0].FullName 'rollback-result.json'))}
            }elseif($BlockExportArchive){
                $collision=Join-Path $Fixture.root ('LocalData/HF1TW/Player/exports/'+$new[0].Name+'.zip')
                [void][IO.Directory]::CreateDirectory($collision)
            }else{
                # Acquisition is ordered. A copy of the second source proves that the
                # first was verified and indexed. Change only the fixture's staging file.
                $stage=Join-Path $Fixture.root ('LocalData/HF1TW/Player/exports/'+$new[0].Name+'/saved')
                $second=Join-Path $stage 'summary.json'
                while(-not [IO.File]::Exists($second+'.partial') -and -not [IO.File]::Exists($second)){
                    if($deadline.Elapsed.TotalSeconds -ge 20 -or $process.HasExited){throw 'Export did not reach the second source'}
                    Start-Sleep -Milliseconds 2
                }
                [IO.File]::WriteAllText((Join-Path $stage 'operation.jsonl'),'SYNTHETIC EXTERNAL STAGING CHANGE')
            }
        }
        if($ConsoleAnswer -and -not $CloseInputOnly){$process.StandardInput.WriteLine($Answer)};$process.StandardInput.Close()
        if($InterruptShared){
            # A test-side Steam state change interrupts the real installation between
            # file creations. The inert fixture is the only manifest this observer writes.
            $marker=Join-Path $Fixture.game '.doorstop_version'
            $deadline=[Diagnostics.Stopwatch]::StartNew()
            while(-not [IO.File]::Exists($marker)){
                if($process.HasExited -or $deadline.Elapsed.TotalSeconds -ge 30){throw 'Fixture loader never began publication'}
                Start-Sleep -Milliseconds 10
            }
            $before=[IO.File]::ReadAllText($Fixture.manifest)
            Write-Text $Fixture.manifest ($before.Replace('"StateFlags" "4"','"StateFlags" "1026"'))
        }
        if($ConcurrentDrift -or $RemovePublishedFile){
            # A separate writer owns this simulated change. Wait for the actual
            # product DLL to replace the small test preimage, then drift it while
            # the remaining payloads and maintenance transaction are running.
            $watched=Join-Path $Fixture.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
            $deadline=[Diagnostics.Stopwatch]::StartNew()
            while($true){
                if($process.HasExited -or $deadline.Elapsed.TotalSeconds -gt 40){throw ('Concurrent fixture write was not observed: '+$watched)}
                if([IO.File]::Exists($watched) -and ([IO.FileInfo]$watched).Length -gt 1024){
                    try{
                        if($RemovePublishedFile){[IO.File]::Delete($watched)}
                        else{[IO.File]::WriteAllText($watched,'FOREIGN CHANGE DURING REPAIR',[Text.UTF8Encoding]::new($false))}
                        break
                    }
                    catch [IO.IOException]{Write-HfFailure $_ 'SyntheticDrift.ShareRetry' (Join-Path $commandRoot 'writer-contention.log') -Quiet}
                }
                Start-Sleep -Milliseconds 5
            }
        }
        if(-not $process.WaitForExit(60000)){throw ('PlayerCliTimeout:pid='+$process.Id+'; no input was sent')}
        $outTask.GetAwaiter().GetResult();$errTask.GetAwaiter().GetResult();$code=$process.ExitCode
    }finally{if($null -ne $outStream){$outStream.Dispose()};if($null -ne $errStream){$errStream.Dispose()};$process.Dispose()}
    # Record invocation and native exit before decoding. Bootstrap/code-page
    # failures must still have a command identity and their original bytes.
    Json (Join-Path $commandRoot 'command.json') @{executable=$start.FileName;arguments=$start.Arguments;entry=$entry;entrySha256=(Hash $entry);exitCode=$code;elapsedMs=[long]$watch.ElapsedMilliseconds;stdin=$(if($ConsoleAnswer -and -not $CloseInputOnly){'PLAYER_LINE_SEQUENCE_THEN_CLOSED; PLAYER_CLI'}else{'CLOSED_NO_SIMULATED_INPUT'});boundary='SYNTHETIC TEST ONLY; REAL STEAM/GAME NOT_EXECUTED'}
    $stdout=([Text.UTF8Encoding]::new($false,$true)).GetString([IO.File]::ReadAllBytes((Join-Path $commandRoot 'stdout.original.bin')))
    $stderr=([Text.UTF8Encoding]::new($false,$true)).GetString([IO.File]::ReadAllBytes((Join-Path $commandRoot 'stderr.original.bin')))
    [IO.File]::WriteAllText((Join-Path $commandRoot 'stdout.original.log'),$stdout,[Text.UTF8Encoding]::new($false));[IO.File]::WriteAllText((Join-Path $commandRoot 'stderr.original.log'),$stderr,[Text.UTF8Encoding]::new($false))
    $summaries=@(Get-ChildItem -LiteralPath $logRoot -Directory -ErrorAction SilentlyContinue|Where-Object {$_.Name -notin $priorOperations -and $_.Name -match '^\d{8}T\d+Z-[0-9a-f]{8}$'}|ForEach-Object {Get-Item -LiteralPath (Join-Path $_.FullName 'summary.json') -ErrorAction SilentlyContinue})
    Check ($summaries.Count -le 1) 'ambiguous operation summary for this invocation'
    $summary=if($summaries.Count){Get-Content -LiteralPath $summaries[0].FullName -Raw|ConvertFrom-Json}else{$null}
    return [pscustomobject]@{exitCode=$code;stdout=$stdout;stderr=$stderr;summary=$summary;records=$commandRoot}
}
# Verify that player preferences, other mods, official fixture files and save/cloud sentinels
# retain their original contents.
function Assert-PreservedFile($Fixture){Check ((Hash $Fixture.preferences) -ceq $Fixture.preferenceHash) 'preference bytes changed';Check ((Hash (Join-Path $Fixture.game 'BepInEx/plugins/Other/other.dll')) -ceq $Fixture.otherHash) 'other module changed';foreach($row in $Fixture.fixture.protection.files){Check ((Hash (Join-Path $Fixture.game $row.path)) -ceq $row.sha256) 'official file changed'};foreach($row in $Fixture.protected){Check ((Hash $row.path) -ceq $row.sha256) 'synthetic save/cloud sentinel changed'}}
# Locate the fixed product receipt beneath the synthetic installation independently of what an
# untrusted receipt claims to own.
function Get-ModuleReceiptPath($Fixture){Join-Path $Fixture.game 'BepInEx/plugins/HF1TW/ownership.json'}
$removalCount=@((Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/removal-list.json') -Encoding UTF8 -Raw|ConvertFrom-Json).files).Count
$messages=Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/messages.zh-TW.json') -Raw -Encoding UTF8|ConvertFrom-Json
# Check player-facing output omits engineering hashes and raw stack details. Full technical
# diagnostics are verified through the operation files and export.
function Assert-PlayerOutput($Result){
    Check ($Result.stdout -notmatch 'SHA256|\[HF1TW.PowerShell.Failure\]|BepInEx/core/|ScriptStackTrace=') 'engineering detail leaked into player console'
    Check (-not $Result.stdout.Contains(([regex]::Unescape('\u672c\u6a5f\u96e2\u7dda\u5019\u9078')))) 'candidate handoff text in console'
    Check (-not $Result.stdout.Contains(([regex]::Unescape('\u7d50\u679c\u50c5\u4ee3\u8868')))) 'generic disclaimer in console'
    Check (-not $Result.stdout.Contains(([regex]::Unescape('\u65e5\u5f8c\u89e3\u9664\u5b89\u88dd')))) 'removed persistent-path line still in player screen'
}

Case 'final candidate static player/engineering boundaries and ASCII sources' {
    $commands=@()
    foreach($name in @('Player.ps1','PlayerEngine.ps1','PlayerCrashEvidence.ps1','PlayerConsole.ps1')){
        $tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $CandidateRoot ('tools/'+$name)),[ref]$tokens,[ref]$errors);Check ($errors.Count -eq 0) 'parser errors'
        $commands+=@($ast.FindAll({param($n)$n -is [Management.Automation.Language.CommandAst]},$true)|ForEach-Object {$_.GetCommandName()})
        $text=[IO.File]::ReadAllText((Join-Path $CandidateRoot ('tools/'+$name)))
        Check ($text -notmatch 'Start-Process|Process\]::Start|\.Kill\(|Stop-Process|steam://|TranslationRuntimeTest|ReadKey|\bpause\b') 'forbidden player call or engineering coupling'
    }
    foreach($name in @('install.bat','uninstall.bat','diagnostics.bat','tools/Player.ps1','tools/PlayerEngine.ps1','tools/PlayerCrashEvidence.ps1','tools/PlayerConsole.ps1','tools/PlayerSupport.cs','tools/FailureText.ps1')){Check (-not @([IO.File]::ReadAllBytes((Join-Path $CandidateRoot $name))|Where-Object {$_ -gt 127}).Count) ('non-ASCII '+$name)}
    Check ($commands -notcontains 'Read-Host') 'interactive engineering helper reused'
}
Case 'root install.bat installs verified files with UTF8 and stock Windows PowerShell' {
    $script:normal=Initialize-PlayerFixture;$result=Invoke-Cli $normal Install
    Check ($result.exitCode -eq 0) ('install failed: '+$result.stdout);Check ($result.stdout.Contains([char]0x81fa)) 'Chinese output missing';Check ($result.stdout -notmatch [char]0xfffd) 'UTF8 replacement character'
    Check ([IO.File]::Exists((Get-ModuleReceiptPath $normal))) 'receipt missing';Assert-PreservedFile $normal
    Check ($result.summary.gameLaunch -ceq 'NOT_EXECUTED' -and $result.summary.game.root -ieq $normal.game) 'evidence classification'
    $script:persistent=Split-Path -Parent $result.summary.uninstall
    Assert-PlayerOutput $result;Check ($result.stdout.Contains($messages.installed) -and $result.stdout.Contains($messages.startGame) -and [IO.File]::Exists($result.summary.uninstall)) 'install result, next step or persistent tool missing'
}
Case 'same version reentry preserves module bytes and preference state' {
    $before=Hash (Get-ModuleReceiptPath $normal);$result=Invoke-Cli $normal Install
    Check ($result.exitCode -eq 0 -and $result.stdout.Contains($messages.sameVersion)) 'reentry failed';Check ((Hash (Get-ModuleReceiptPath $normal)) -ceq $before) 'receipt overwritten';Assert-PreservedFile $normal
}
Case 'single N cancellation and closed-stdin cancellation delete nothing' {
    $before=Hash (Get-ModuleReceiptPath $normal);$a=Invoke-Cli $normal Uninstall -Bundle $persistent -Answer N -ConsoleAnswer;$b=Invoke-Cli $normal Uninstall -Bundle $persistent -ConsoleAnswer -CloseInputOnly
    Check ($a.exitCode -eq 3 -and $b.exitCode -eq 3) 'cancel codes';Check ((Hash (Get-ModuleReceiptPath $normal)) -ceq $before) 'cancel changed module';Assert-PreservedFile $normal
    Check ([regex]::Matches($a.stdout,'Y/N').Count -eq 1 -and [regex]::Matches($b.stdout,'Y/N').Count -eq 1) 'player confirmation count, including true EOF'
    Check ($a.stdout.Contains($messages.cancelled) -and -not $a.stdout.Contains($messages.startGame)) 'cancel incorrectly printed installation instructions';Assert-PlayerOutput $a
}
Case 'source folder removed then persistent launcher removes fixed module and shared list; diagnostics survive' {
    $fixture=Initialize-PlayerFixture;$bundle=Copy-TestBundle;$result=Invoke-Cli $fixture Install -Bundle $bundle
    Check ($result.exitCode -eq 0) 'install before source removal';$maintenance=Split-Path -Parent $result.summary.uninstall
    $resolved=[IO.Path]::GetFullPath($bundle);Check ($resolved.StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase)) 'cleanup escape';Remove-Item -LiteralPath $resolved -Recurse -Force
    $result=Invoke-Cli $fixture Uninstall -Bundle $maintenance -Answer Y -ConsoleAnswer
    Check ($result.exitCode -eq 0 -and -not [IO.File]::Exists((Get-ModuleReceiptPath $fixture))) 'persistent uninstall failed'
    foreach($row in (Get-Content -LiteralPath (Join-Path $maintenance 'tools/removal-list.json') -Raw|ConvertFrom-Json).files){Check (-not [IO.File]::Exists((Join-Path $fixture.game $row.path))) ('listed residual '+$row.path)}
    Assert-PreservedFile $fixture;$export=Invoke-Cli $fixture Export -Bundle $maintenance
    Check ($result.stdout.Contains($messages.removed) -and -not $result.stdout.Contains($messages.startGame)) 'uninstall result or next step wrong';Assert-PlayerOutput $result
    Check ($export.exitCode -eq 0) 'post-uninstall diagnostics export failed';Check (@(Get-ChildItem -LiteralPath (Join-Path $fixture.root 'LocalData/HF1TW/Player/exports') -Filter '*.zip' -File).Count -eq 1) 'export missing'
}
Case 'uninstall before install and first-install missing preference are safe' {
    $f=Initialize-PlayerFixture;$result=Invoke-Cli $f Uninstall -Answer Y;Check ($result.exitCode -eq 0 -and $result.stdout.Contains($messages.notInstalled)) 'not installed rejected';Assert-PlayerOutput $result
    [IO.File]::Delete($f.preferences);$result=Invoke-Cli $f Install;Check ($result.exitCode -eq 0 -and -not [IO.File]::Exists($f.preferences)) 'installer created preference'
    # Inspect the exact Core assembly installed by this BAT. Validate its
    # embedded resource independently so an absent or broken resource cannot
    # pass the first-use assertion by falling back to identical disabled values.
    $core=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
    Check ((Hash $core) -ceq (Hash (Join-Path $CandidateRoot 'package/module/HF1TW.Core.dll'))) 'installed Core identity differs from candidate'
    $assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($core))
    $stream=$assembly.GetManifestResourceStream('HF1TW.WorkshopDefaults')
    Check ($null -ne $stream) 'candidate is missing its workshop defaults resource'
    $buffer=[IO.MemoryStream]::new()
    try{$stream.CopyTo($buffer);$resourceBytes=$buffer.ToArray()}finally{$buffer.Dispose();$stream.Dispose()}
    $schema=([Text.UTF8Encoding]::new($false,$true).GetString($resourceBytes)|ConvertFrom-Json).schemaVersion
    $preferenceType=$assembly.GetType('HF1TW.Core.WorkshopPreferences',$true)
    $defaults=$preferenceType.GetMethod('Parse').Invoke($null,[object[]]@(,$resourceBytes))
    Check ($schema -eq 1 -and -not $defaults.TranslationEnabled -and -not $defaults.FontEnabled -and $defaults.FontId -ceq 'jhenghei-ui') 'invalid embedded first-use preferences'
    # Exercise the same store Load path as the plugin, confined to this
    # fixture's missing preference file. Reading defaults must not persist them.
    $type=$assembly.GetType('HF1TW.Core.WorkshopPreferenceStore',$true)
    $store=[Activator]::CreateInstance($type,[object[]]@([IO.Path]::GetDirectoryName($f.preferences)))
    $loaded=$store.Load()
    Check ($store.FilePath -ieq $f.preferences -and -not [IO.File]::Exists($f.preferences)) 'first-use read changed or escaped the selected preference file'
    Check ($loaded.TranslationEnabled -eq $defaults.translationEnabled -and $loaded.FontEnabled -eq $defaults.fontEnabled -and $loaded.FontId -ceq $defaults.fontId) 'first-use store values differ from installed resource'
    Json (Join-Path $testRoot 'first-use-preferences.json') @{coreSha256=(Hash $core);resource='HF1TW.WorkshopDefaults';resourceSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($resourceBytes)).ToLowerInvariant();schemaVersion=$schema;storePath=$store.FilePath;filePresentAfterLoad=[IO.File]::Exists($store.FilePath);loaded=@{translationEnabled=$loaded.TranslationEnabled;fontEnabled=$loaded.FontEnabled;fontId=$loaded.FontId}}
}
# Snapshot every path in the fixed removal policy as its digest or original absence before
# cancellation, repair or rollback.
function Get-InstalledFileState($Fixture){
    @((Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/removal-list.json') -Raw|ConvertFrom-Json).files|Where-Object category -CNE 'SharedLoader'|ForEach-Object {
        $path=Join-Path $Fixture.game $_.path;@{path=$_.path;sha256=$(if([IO.File]::Exists($path)){Hash $path}else{$null})}
    })
}
# Compare each current destination with the recorded original bytes or absence, including files
# whose contents had drifted before the repair began.
function Assert-InstalledFileState($Fixture,$Before){foreach($row in $Before){$path=Join-Path $Fixture.game $row.path;if($row.sha256){Check ([IO.File]::Exists($path) -and (Hash $path) -ceq $row.sha256) ('actual original not restored: '+$row.path)}else{Check (-not [IO.File]::Exists($path)) ('original absence not restored: '+$row.path)}}}
# Preserve the active state, installed payload digests and preference observation at this
# specific stage of the remove/reinstall sequence.
function Save-LifecycleCheckpoint([string]$Name,$Fixture,$Result){
    $active=Get-ChildItem -LiteralPath (Join-Path $Fixture.root 'LocalData/HF1TW/Player/instances') -Filter active.json -Recurse -File|Select-Object -First 1
    $manifest=Get-Content -LiteralPath (Join-Path $CandidateRoot 'package/manifest.json') -Raw|ConvertFrom-Json
    $files=@(foreach($row in $manifest.moduleFiles){
        $path=Join-Path $Fixture.game $row.destination
        $expected=$row.sha256
        @{path=$row.destination;expectedSha256=$expected;exists=[IO.File]::Exists($path);actualSha256=$(if([IO.File]::Exists($path)){Hash $path}else{$null})}
    })
    $checkpoint=@{boundary='SYNTHETIC TEST ONLY; REAL STEAM/GAME NOT_EXECUTED';command=$Result.records;summary=$Result.summary;activePath=$active.FullName;active=(Get-Content -LiteralPath $active.FullName -Raw|ConvertFrom-Json);files=$files;preferenceSha256=(Hash $Fixture.preferences);expectedPreferenceSha256=$Fixture.preferenceHash}
    Json (Join-Path $testRoot ('lifecycle/'+$Name+'.json')) $checkpoint
    return $checkpoint
}
# Check the published maintenance state and ownership receipt against the actual installed
# payloads, then verify protected originals and player presentation.
function Assert-InstalledState($Fixture,$Result,$Checkpoint){
    Check ($Result.exitCode -eq 0 -and $Result.summary.status -ceq 'SUCCESS' -and $Result.summary.installDecision.kind -ceq 'Install' -and -not $Result.summary.forceReinstall -and -not $Result.summary.reusedModule) 'lifecycle must complete a normal fresh installation'
    Check ($Result.stdout.Contains($messages.titles.Install) -and $Result.stdout.Contains($messages.completed.Install) -and $Result.stdout.Contains($messages.startGame) -and -not $Result.stdout.Contains('Y/N')) 'lifecycle fresh installation displayed a maintenance choice or wrong result'
    Check ($Checkpoint.active.phase -ceq 'Installed' -and $Checkpoint.active.moduleReceiptSha256 -ceq (Hash (Get-ModuleReceiptPath $Fixture))) 'lifecycle active installation was not published'
    foreach($row in $Checkpoint.files){Check ($row.exists -and $row.actualSha256 -ceq $row.expectedSha256) ('lifecycle installed payload mismatch: '+$row.path)}
    $receipt=Get-Content -LiteralPath (Get-ModuleReceiptPath $Fixture) -Raw|ConvertFrom-Json
    Check ($receipt.phase -ceq 'Complete') 'lifecycle module transaction incomplete'
    Assert-PreservedFile $Fixture;Assert-PlayerOutput $Result
}
Case 'lifecycle install then persistent uninstall then complete bundle install is fresh without input' {
    $f=Initialize-PlayerFixture;$first=Invoke-Cli $f Install -ConsoleAnswer -CloseInputOnly
    $installed=Save-LifecycleCheckpoint 'first-installed' $f $first;Assert-InstalledState $f $first $installed
    $maintenance=Split-Path -Parent $first.summary.uninstall;$toolHash=Hash (Join-Path $maintenance 'tool-receipt.json')
    $log=Join-Path $f.game 'BepInEx/LogOutput.log';Write-Text $log 'SYNTHETIC TEST ONLY: original loader diagnostic retained';$logHash=Hash $log
    $firstSummary=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$first.summary.operation+'/summary.json');$firstHash=Hash $firstSummary
    $removed=Invoke-Cli $f Uninstall -Bundle $maintenance -Answer Y -ConsoleAnswer
    $history=Save-LifecycleCheckpoint 'removed' $f $removed
    Check ($removed.exitCode -eq 0 -and $history.active.phase -ceq 'Removed' -and $null -eq $history.active.moduleReceiptSha256) 'lifecycle successful removal state missing'
    Check (@($removed.summary.removalResults).Count -eq $removalCount) 'lifecycle did not execute the fixed removal list'
    foreach($row in $removed.summary.removalResults){Check ($row.status -cin @('DELETED','SKIP') -and $row.residual -ceq 'ABSENT' -and -not (Test-Path -LiteralPath (Join-Path $f.game $row.path))) ('lifecycle removal residual: '+$row.path)}
    Check ([IO.File]::Exists($first.summary.uninstall) -and (Hash (Join-Path $maintenance 'tool-receipt.json')) -ceq $toolHash -and (Hash $firstSummary) -ceq $firstHash -and (Hash $log) -ceq $logHash) 'lifecycle removed historical tools or diagnostics'
    Assert-PreservedFile $f
    $again=Invoke-Cli $f Install -ConsoleAnswer -CloseInputOnly
    $reinstalled=Save-LifecycleCheckpoint 'fresh-after-removal' $f $again;Assert-InstalledState $f $again $reinstalled
    Check ((Hash (Join-Path $maintenance 'tool-receipt.json')) -ceq $toolHash -and (Hash $firstSummary) -ceq $firstHash -and (Hash $log) -ceq $logHash) 'lifecycle reinstall changed historical tools or diagnostics'
    $current=Split-Path -Parent $again.summary.uninstall
    Check ((Hash (Join-Path $current 'tools/PlayerEngine.ps1')) -ceq (Hash (Join-Path $CandidateRoot 'tools/PlayerEngine.ps1'))) 'lifecycle persistent engine differs from tested candidate'
}
Case 'lifecycle Removed history does not depend on damaged historical maintenance tools' {
    $f=Initialize-PlayerFixture;$first=Invoke-Cli $f Install;Check ($first.exitCode -eq 0) 'history setup install'
    $maintenance=Split-Path -Parent $first.summary.uninstall
    Check ((Invoke-Cli $f Uninstall -Bundle $maintenance -Answer Y).exitCode -eq 0) 'history setup removal'
    $receipt=Join-Path $maintenance 'tool-receipt.json';Write-Text $receipt '{SYNTHETIC BROKEN HISTORICAL RECEIPT';$original=Hash $receipt
    $again=Invoke-Cli $f Install -ConsoleAnswer -CloseInputOnly
    $checkpoint=Save-LifecycleCheckpoint 'fresh-with-damaged-history' $f $again;Assert-InstalledState $f $again $checkpoint
    Check ((Hash $receipt) -ceq $original -and (Split-Path -Parent $again.summary.uninstall) -cne $maintenance) 'damaged historical original was overwritten or reused'
}
foreach($condition in @('cancelled','partial-removal','removed-owned-file','removed-receipt','removed-unknown-content','removed-shared-conflict','removed-with-installed-files','installed-without-files')){
    Case ('lifecycle actual residue keeps maintenance or safety boundary '+$condition) {
        $f=Initialize-PlayerFixture;$first=Invoke-Cli $f Install;Check ($first.exitCode -eq 0) 'residue setup install'
        $maintenance=Split-Path -Parent $first.summary.uninstall
        if($condition -ceq 'cancelled'){
            Check ((Invoke-Cli $f Uninstall -Bundle $maintenance -Answer N).exitCode -eq 3) 'residue cancellation setup'
        }elseif($condition -ceq 'partial-removal'){
            $lock=[IO.File]::Open((Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            try{Check ((Invoke-Cli $f Uninstall -Bundle $maintenance -Answer Y).exitCode -eq 1) 'residue partial removal setup'}finally{$lock.Dispose()}
        }elseif($condition -cne 'removed-with-installed-files'){
            Check ((Invoke-Cli $f Uninstall -Bundle $maintenance -Answer Y).exitCode -eq 0) 'residue removal setup'
        }
        switch($condition){
            'removed-owned-file'{Copy-Item -LiteralPath (Join-Path $CandidateRoot 'package/module/HF1TW.Core.dll') -Destination (Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll')}
            'removed-receipt'{Write-Text (Get-ModuleReceiptPath $f) '{SYNTHETIC UNKNOWN OWNERSHIP'}
            'removed-unknown-content'{Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/unknown.txt') 'SYNTHETIC UNKNOWN CONTENT; KEEP'}
            'removed-shared-conflict'{Write-Text (Join-Path $f.game 'winhttp.dll') 'SYNTHETIC FOREIGN SHARED LOADER; KEEP'}
        }
        if($condition -cin @('removed-with-installed-files','installed-without-files')){
            $active=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Filter active.json -Recurse -File|Select-Object -First 1
            $state=Get-Content -LiteralPath $active.FullName -Raw|ConvertFrom-Json;$state.phase=if($condition -ceq 'installed-without-files'){'Installed'}else{'Removed'};Json $active.FullName $state
        }
        $before=Get-InstalledFileState $f;$unknown=Join-Path $f.game 'BepInEx/plugins/HF1TW/unknown.txt';$shared=Join-Path $f.game 'winhttp.dll'
        $extra=if($condition -ceq 'removed-unknown-content'){@{path=$unknown;sha256=(Hash $unknown)}}elseif($condition -ceq 'removed-shared-conflict'){@{path=$shared;sha256=(Hash $shared)}}else{$null}
        $result=Invoke-Cli $f Install -Answer N -ConsoleAnswer
        if($condition -ceq 'removed-shared-conflict'){
            Check ($result.exitCode -eq 1 -and $result.summary.primaryFailure.Contains('PlayerSharedLoader')) 'Removed state bypassed actual shared conflict'
        }else{
            Check ($result.exitCode -eq 3 -and $result.summary.installDecision.kind -cne 'Install' -and [regex]::Matches($result.stdout,'Y/N').Count -eq 1) 'actual or unfinished module misclassified as clean installation'
        }
        Check ($result.summary.gameMutationState -ceq 'UNCHANGED') 'residue refusal or cancellation wrote game files'
        Assert-InstalledFileState $f $before;if($null -ne $extra){Check ((Hash $extra.path) -ceq $extra.sha256) 'unknown residual changed'};Assert-PreservedFile $f
    }
}
foreach($reason in @('unknown-state','pending-transfer','missing-counter','updating','wrong-root','missing-steam','unknown-destination','bad-receipt','unknown-loader','partial-loader','permission-denied')){
    Case ('isolated refusal '+$reason) {
        $f=Initialize-PlayerFixture
        switch($reason){
            'unknown-state'{Write-Text $f.manifest ([IO.File]::ReadAllText($f.manifest).Replace('"StateFlags"','"UnknownFlags"'))}
            'pending-transfer'{Write-Text $f.manifest ([IO.File]::ReadAllText($f.manifest).Replace('"BytesStaged" "15000000000"','"BytesStaged" "0"'))}
            'missing-counter'{Write-Text $f.manifest ([IO.File]::ReadAllText($f.manifest).Replace('"BytesStaged"','"MissingCounter"'))}
            'updating'{Write-Text $f.manifest '"AppState" { "appid" "613100" "installdir" "House Flipper" "StateFlags" "1026" "buildid" "123456" }'}
            'wrong-root'{[IO.File]::Delete((Join-Path $f.game 'HouseFlipper.exe'))}
            'missing-steam'{[IO.File]::Delete($f.manifest)}
            'unknown-destination'{Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Plugin.dll') 'OTHER OWNER'}
            'bad-receipt'{Write-Text (Get-ModuleReceiptPath $f) '{"schema":"HF1TW.Ownership/3"}'}
            'unknown-loader'{Write-Text (Join-Path $f.game 'winhttp.dll') 'UNKNOWN LOADER'}
            'partial-loader'{Copy-Item -LiteralPath (Join-Path $CandidateRoot 'loader/winhttp.dll') -Destination (Join-Path $f.game 'winhttp.dll')}
            'permission-denied'{$denyPath=Join-Path $f.game 'BepInEx/plugins/HF1TW';[void][IO.Directory]::CreateDirectory($denyPath);$savedAcl=Get-Acl -LiteralPath $denyPath;$denied=Get-Acl -LiteralPath $denyPath;$rule=[Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.AccessControl.FileSystemRights]::CreateFiles,[Security.AccessControl.AccessControlType]::Deny);$denied.AddAccessRule($rule);Set-Acl -LiteralPath $denyPath -AclObject $denied}
        }
        try{
            $result=Invoke-Cli $f Install;Check ($result.exitCode -eq 1) ('unsafe case accepted '+$reason);Check ((Hash $f.preferences) -ceq $f.preferenceHash) 'preference changed on refusal'
            if($reason -ceq 'permission-denied'){
                $messages=Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/messages.zh-TW.json') -Raw|ConvertFrom-Json
                Check ($result.stdout.Contains(($messages.permission -f 'install.bat')) -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'permission guidance or pre-write state missing'
                Check (-not [IO.File]::Exists((Join-Path $f.game 'winhttp.dll'))) 'permission preflight wrote loader'
            }
        }finally{if($reason -ceq 'permission-denied'){Set-Acl -LiteralPath $denyPath -AclObject $savedAcl}}
        if($reason -ceq 'permission-denied'){$retry=Invoke-Cli $f Install;Check ($retry.exitCode -eq 0) 'retry after effective write permission restored failed'}
    }
}
foreach($tamper in @('missing','replaced','extra','extra-directory','case','duplicate-json','traversal')){
    Case ('actual bundle integrity refusal '+$tamper) {
        $f=Initialize-PlayerFixture;$bundle=Copy-TestBundle
        switch($tamper){
            'missing'{[IO.File]::Delete((Join-Path $bundle 'package/module/zh-TW.json'))}
            'replaced'{Write-Text (Join-Path $bundle 'package/module/HF1TW.Core.dll') 'REPLACED'}
            'extra'{Write-Text (Join-Path $bundle 'hidden.txt') 'EXTRA'}
            'extra-directory'{[void][IO.Directory]::CreateDirectory((Join-Path $bundle 'hidden'))}
            'case'{Rename-Item -LiteralPath (Join-Path $bundle 'package/module/zh-TW.json') -NewName 'ZH-tw.json'}
            'duplicate-json'{$p=Join-Path $bundle 'player-manifest.json';$text=[IO.File]::ReadAllText($p);$text=$text.Replace('"schema":','"schema":"duplicate", "schema":');[IO.File]::WriteAllText($p,$text,[Text.UTF8Encoding]::new($false))}
            'traversal'{$p=Join-Path $bundle 'player-manifest.json';$m=Get-Content -LiteralPath $p -Raw|ConvertFrom-Json;$m.files[0].path='../outside.txt';Json $p $m}
        }
        $result=Invoke-Cli $f Install -Bundle $bundle;Check ($result.exitCode -eq 1 -and -not [IO.File]::Exists((Get-ModuleReceiptPath $f))) ('tampered bundle accepted '+$tamper)
    }
}
Case 'reparse point and hard-link payload are refused without following targets' {
    $f=Initialize-PlayerFixture;$bundle=Copy-TestBundle;$target=Join-Path $bundle 'package/module/zh-TW.json';$original=Join-Path $f.root 'original.bin';Copy-Item -LiteralPath $target -Destination $original;[IO.File]::Delete($target)
    New-Item -ItemType HardLink -Path $target -Target $original|Out-Null
    $result=Invoke-Cli $f Install -Bundle $bundle;Check ($result.exitCode -eq 1) 'hard link accepted'
    $f=Initialize-PlayerFixture;$bundle=Copy-TestBundle;$target=Join-Path $bundle 'package/module';$outside=Join-Path $f.root 'outside'
    foreach($path in @($target,$outside)){Check (([IO.Path]::GetFullPath($path)).StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase)) 'move escape'}
    Move-Item -LiteralPath $target -Destination $outside
    New-Item -ItemType Junction -Path $target -Target $outside|Out-Null
    $result=Invoke-Cli $f Install -Bundle $bundle;Check ($result.exitCode -eq 1) 'junction accepted'
}
Case 'drift and fake ownership never obstruct fixed-list deletion' {
    $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll';Write-Text $target 'THIRD PARTY REPLACED'
    $result=Invoke-Cli $f Uninstall -Answer Y;Check ($result.exitCode -eq 0 -and -not [IO.File]::Exists($target)) 'drift blocked removal'
    $f=Initialize-PlayerFixture;Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll') 'OTHER OWNER';Write-Text (Get-ModuleReceiptPath $f) '{"schema":"HF1TW.Ownership/3","owner":"tw.sunny.hf1.taiwanchinese","manifestSha256":"fake","phase":"Complete","files":[],"sharedLoaderPolicy":"NeverRemove"}'
    $result=Invoke-Cli $f Uninstall -Answer Y;Check ($result.exitCode -eq 0 -and -not [IO.File]::Exists((Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'))) 'fake receipt blocked fixed list'
}
Case 'persistent diagnosis exports local raw errors when game and removal policy are unavailable' {
    $f=Initialize-PlayerFixture
    $install=Invoke-Cli $f Install
    Check ($install.exitCode -eq 0) 'diagnostic setup'
    $tools=Split-Path -Parent $install.summary.uninstall
    $record=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$install.summary.operation+'/failure.original.log')
    $text='SYNTHETIC original diagnostic '+$f.root+' '+[char]0x932f
    Write-Text $record $text
    [IO.File]::Delete($f.manifest)
    [IO.File]::Delete((Join-Path $tools 'tools/removal-list.json'))
    $result=Invoke-Cli $f Export -Bundle $tools
    Check ($result.exitCode -eq 0) 'local export wrongly required an installed plugin or working removal policy'
    $archive=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/exports') -File -Filter '*.zip'|Select-Object -Last 1
    $zip=[IO.Compression.ZipFile]::OpenRead($archive.FullName)
    try{
        $entry=$zip.GetEntry($install.summary.operation+'/failure.original.log')
        $reader=[IO.StreamReader]::new($entry.Open())
        try{Check ($reader.ReadToEnd() -ceq $text) 'original local error changed'}finally{$reader.Dispose()}
        Check ($null -ne $zip.GetEntry('export-diagnostics.original.log')) 'export context lost its own maintenance discovery failure'
    }finally{$zip.Dispose()}
}

Case 'fixed list and identity match actual payload and persistent copies' {
    $policy=Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/removal-list.json') -Raw|ConvertFrom-Json
    $sourcePolicy=Join-Path $SourceRoot 'data/player/removal-list.json'
    Check ((Hash $sourcePolicy) -ceq (Hash (Join-Path $CandidateRoot 'tools/removal-list.json'))) 'list source mismatch'
    $manifest=Get-Content -LiteralPath (Join-Path $CandidateRoot 'player-manifest.json') -Raw|ConvertFrom-Json
    $module=Get-Content -LiteralPath (Join-Path $CandidateRoot 'package/manifest.json') -Raw|ConvertFrom-Json
    $expected=@($module.moduleFiles.destination)+@($manifest.loader.destination)+@('BepInEx/plugins/HF1TW/ownership.json')|Sort-Object -Unique
    Check (($expected -join '|') -ceq (($policy.files.path|Sort-Object -Unique) -join '|')) 'payload and removal set differ'
    $sharedPolicy=@($policy.files|Where-Object category -CEQ 'SharedLoader'|ForEach-Object path|Sort-Object)
    $sharedPayload=@($manifest.loader.destination|Sort-Object)
    Check ($sharedPayload.Count -gt 0 -and ($sharedPolicy -join '|') -ceq ($sharedPayload -join '|')) 'shared removal entries differ from the distributed loader'
    $identity=Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/module-identity.json') -Raw|ConvertFrom-Json
    Check ($identity.version -ceq $manifest.version -and $identity.name -ceq $manifest.name -and $normal -and $identity.version -ceq $module.version) 'metadata differs'
    Check ((Hash (Join-Path $persistent 'tools/removal-list.json')) -ceq (Hash $sourcePolicy)) 'persistent list differs'
}
foreach($condition in @('missing-receipts','corrupt-receipts','partial-loader','foreign-shared-content','partial-module')){
    Case ('persistent receipt-independent removal '+$condition) {
        $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
        $maintenance=Split-Path -Parent $installed.summary.uninstall
        switch($condition){
            'missing-receipts'{[IO.File]::Delete((Get-ModuleReceiptPath $f));[IO.File]::Delete((Join-Path $maintenance 'tool-receipt.json'));$active=Get-ChildItem -LiteralPath (Split-Path -Parent $maintenance) -Filter active.json -File;[IO.File]::Delete($active.FullName)}
            'corrupt-receipts'{Write-Text (Get-ModuleReceiptPath $f) '{broken';Write-Text (Join-Path $maintenance 'tool-receipt.json') '{broken';$active=Get-ChildItem -LiteralPath (Split-Path -Parent $maintenance) -Filter active.json -File;Write-Text $active.FullName '{broken'}
            'partial-loader'{[IO.File]::Delete((Join-Path $f.game 'BepInEx/core/BepInEx.dll'));[IO.File]::Delete((Join-Path $f.game 'doorstop_config.ini'))}
            'foreign-shared-content'{Write-Text (Join-Path $f.game 'winhttp.dll') 'SYNTHETIC FOREIGN LOADER';Write-Text (Join-Path $f.game 'BepInEx/core/MonoMod.Utils.dll') 'SYNTHETIC DIFFERENT TOOL';Write-Text (Join-Path $f.game 'BepInEx/core/Unlisted.dll') 'KEEP UNLISTED CORE'}
            'partial-module'{[IO.File]::Delete((Get-ModuleReceiptPath $f));[IO.File]::Delete((Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Plugin.dll'));Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/extra-history.json') 'SYNTHETIC OLD PATH'}
        }
        Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/user-data.txt') 'KEEP MODULE DIRECTORY UNKNOWN CONTENT'
        $result=Invoke-Cli $f Uninstall -Bundle $maintenance -Answer Y
        Check ($result.exitCode -eq 0) ('fixed removal blocked '+$result.stdout)
        foreach($row in (Get-Content -LiteralPath (Join-Path $maintenance 'tools/removal-list.json') -Raw|ConvertFrom-Json).files){Check (-not [IO.File]::Exists((Join-Path $f.game $row.path))) ('residual '+$row.path)}
        Check ([IO.File]::Exists((Join-Path $f.game 'BepInEx/plugins/HF1TW/user-data.txt'))) 'non-list module data deleted'
        if($condition -ceq 'foreign-shared-content'){Check ([IO.File]::Exists((Join-Path $f.game 'BepInEx/core/Unlisted.dll'))) 'non-list loader DLL deleted'}
        Check ($result.summary.fullHashReads.Count -eq 0) 'uninstaller content-hashed targets'
        Assert-PreservedFile $f;$export=Invoke-Cli $f Export -Bundle $maintenance;Check ($export.exitCode -eq 0) 'export depended on receipt'
    }
}
foreach($condition in @('unknown-state','updating')){
    Case ('uninstall safety boundary '+$condition) {
        $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install';$before=Hash (Get-ModuleReceiptPath $f)
        if($condition -ceq 'unknown-state'){Write-Text $f.manifest ([IO.File]::ReadAllText($f.manifest).Replace('"StateFlags"','"UnknownFlags"'))}else{Write-Text $f.manifest '"AppState" { "appid" "613100" "installdir" "House Flipper" "StateFlags" "1026" "buildid" "123456" }'}
        $result=Invoke-Cli $f Uninstall -Answer Y;Check ($result.exitCode -eq 1 -and (Hash (Get-ModuleReceiptPath $f)) -ceq $before -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'unsafe uninstall wrote files'
    }
}
Case 'junction refuses affected subtree but removes safe list entries and preserves outside bytes' {
    $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW';$outside=Join-Path $f.root 'outside-module'
    foreach($path in @($target,$outside)){Check (([IO.Path]::GetFullPath($path)).StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase)) 'junction move escape'}
    Move-Item -LiteralPath $target -Destination $outside;New-Item -ItemType Junction -Path $target -Target $outside|Out-Null
    $before=Hash (Join-Path $outside 'HF1TW.Plugin.dll');$result=Invoke-Cli $f Uninstall -Answer Y
    Check ($result.exitCode -eq 1 -and (Hash (Join-Path $outside 'HF1TW.Plugin.dll')) -ceq $before) 'junction target deleted'
    Check (-not [IO.File]::Exists((Join-Path $f.game 'winhttp.dll'))) 'unrelated safe target blocked'
    Check (@($result.summary.removalResults|Where-Object status -CEQ 'REFUSED').Count -gt 0) 'unsafe item not identified'
}
Case 'leaf symbolic link is refused; a listed hard-link entry cannot delete its other name' {
    $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll';$outside=Join-Path $f.root 'outside-original.bin';Write-Text $outside 'SYNTHETIC OUTSIDE ORIGINAL';$before=Hash $outside
    [IO.File]::Delete($target);New-Item -ItemType SymbolicLink -Path $target -Target $outside|Out-Null
    $result=Invoke-Cli $f Uninstall -Answer Y;Check ($result.exitCode -eq 1 -and (Hash $outside) -ceq $before) 'symbolic link followed'
    # Remove only the known link object inside this fixture, never its target.
    [IO.File]::Delete($target);New-Item -ItemType HardLink -Path $target -Target $outside|Out-Null
    $retry=Invoke-Cli $f Uninstall -Answer Y;Check ($retry.exitCode -eq 0 -and (Hash $outside) -ceq $before -and -not [IO.File]::Exists($target)) 'hard-link entry escaped boundary'
}
foreach($badPath in @('../outside.txt','C:/outside.txt','BepInEx/plugins/Other/other.dll','BepInEx/core/*.dll','%TEMP%/outside.txt')){
    Case ('uninstaller fixed policy refuses injected path '+$badPath) {
        $f=Initialize-PlayerFixture;$bundle=Copy-TestBundle;$path=Join-Path $bundle 'tools/removal-list.json';$policy=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json;$policy.files[0].path=$badPath;Json $path $policy
        $result=Invoke-Cli $f Uninstall -Bundle $bundle -Answer Y;Check ($result.exitCode -eq 1 -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'injected removal target accepted';Assert-PreservedFile $f
    }
}
Case 'ACL delete denial is detected before mutation; restored permission allows same entry retry' {
    $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
    $deny=Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json';$parent=Split-Path -Parent $deny
    $saved=Get-Acl -LiteralPath $deny;$savedParent=Get-Acl -LiteralPath $parent
    $acl=Get-Acl -LiteralPath $deny;$aclParent=Get-Acl -LiteralPath $parent;$user=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($user,[Security.AccessControl.FileSystemRights]::Delete,[Security.AccessControl.AccessControlType]::Deny))
    $aclParent.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($user,[Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles,[Security.AccessControl.AccessControlType]::Deny))
    $primary=$null
    try{
        Set-Acl -LiteralPath $deny -AclObject $acl;Set-Acl -LiteralPath $parent -AclObject $aclParent
        $result=Invoke-Cli $f Uninstall -Answer Y;$messages=Get-Content -LiteralPath (Join-Path $CandidateRoot 'tools/messages.zh-TW.json') -Raw|ConvertFrom-Json
        Check ($result.exitCode -eq 1 -and $result.stdout.Contains(($messages.permission -f 'uninstall.bat')) -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'ACL guidance / preflight failed'
        Check ([IO.File]::Exists((Join-Path $f.game 'winhttp.dll'))) 'ACL preflight removed files'
    }catch{$primary=$_;throw}finally{
        foreach($restore in @(@{path=$parent;acl=$savedParent},@{path=$deny;acl=$saved})){
            try{Set-Acl -LiteralPath $restore.path -AclObject $restore.acl}
            catch{Write-HfFailure $_ 'PlayerTest.AclCleanup.Secondary' (Join-Path $testRoot 'failure.original.log');if($null -eq $primary){throw}}
        }
    }
    $retry=Invoke-Cli $f Uninstall -Answer Y;Check ($retry.exitCode -eq 0) 'effective permission retry failed';Assert-PreservedFile $f
}
Case 'real read-only delete failure preserves partial results and retries missing items safely' {
    $f=Initialize-PlayerFixture;$installed=Invoke-Cli $f Install;Check ($installed.exitCode -eq 0) 'setup install'
    $target=Join-Path $f.game 'BepInEx/core/MonoMod.Utils.dll';[IO.File]::SetAttributes($target,[IO.FileAttributes]::ReadOnly)
    try{
        $result=Invoke-Cli $f Uninstall -Answer Y
        Check ($result.exitCode -eq 1 -and $result.summary.deletedCount -gt 0 -and $result.summary.gameMutationState -ceq 'PARTIAL_OR_UNCONFIRMED') 'partial mutation misreported'
        Check ([IO.File]::Exists($target) -and @($result.summary.removalResults|Where-Object status -CEQ 'FAILED').Count -eq 1) 'per-file failure lost'
    }finally{[IO.File]::SetAttributes($target,[IO.FileAttributes]::Normal)}
    Check ($result.stdout.Contains($messages.partial) -and -not $result.stdout.Contains($messages.removed)) 'partial removal reported as complete';Assert-PlayerOutput $result
    $retry=Invoke-Cli $f Uninstall -Answer Y;Check ($retry.exitCode -eq 0 -and $retry.stdout.Contains($messages.removed)) 'partial retry failed';Assert-PreservedFile $f
}
Case 'real BAT repair rolls back modified bytes and absence after a maintenance write fails' {
    $f=Initialize-PlayerFixture
    Check ((Invoke-Cli $f Install).exitCode -eq 0) 'rollback setup'
    Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll') 'ORIGINAL DRIFT TO PRESERVE'
    [IO.File]::Delete((Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json'))
    $before=Get-InstalledFileState $f
    $f|Add-Member operationNames @(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/logs') -Directory|ForEach-Object Name)
    $result=Invoke-Cli $f Install -Answer Y -BlockMaintenance
    Check ($result.exitCode -eq 1 -and $result.summary.rollbackComplete) 'repair did not restore after a real late write failure'
    Assert-InstalledFileState $f $before
    Assert-PreservedFile $f
    $raw=[IO.File]::ReadAllText((Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation+'/failure.original.log')))
    Check ($raw.Contains('ScriptStackTrace=') -and $raw.Contains('InvocationInfo.ScriptLineNumber=') -and $raw.Contains($f.root)) 'original path or failure lost'
}

# Derive a synthetic prior distribution with a distinct manifest and checksum
# inventory. Its module bytes are from this run; this tests maintenance version
# transitions, not the compatibility of a historical game build.
Case 'external absence after a repair publication is preserved while independent writes reverse' {
    $f=Initialize-PlayerFixture
    Check ((Invoke-Cli $f Install).exitCode -eq 0) 'deletion setup failed'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
    $absent=Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json'
    $receipt=Get-ModuleReceiptPath $f
    $receiptHash=Hash $receipt
    Write-Text $target 'SYNTHETIC ORIGINAL BEFORE EXTERNAL DELETION'
    $before=Hash $target
    [IO.File]::Delete($absent)
    $f|Add-Member operationNames @(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/logs') -Directory|ForEach-Object Name)
    $outcome=Invoke-Cli $f Install -Answer Y -BlockMaintenance -RemovePublishedFile
    Check ($outcome.exitCode -eq 1 -and $outcome.summary.rollbackComplete -eq $false) 'external absence reported as restored'
    Check (-not [IO.File]::Exists($target) -and -not [IO.File]::Exists($absent) -and (Hash $receipt) -ceq $receiptHash) 'independent rollback or preserved absence changed'
    $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$outcome.summary.operation)
    $tx=Get-Content -Raw (Join-Path $records 'transaction.json') | ConvertFrom-Json
    $original=@($tx.changes|Where-Object path -ceq $target)
    $undo=Get-Content -Raw (Join-Path $records 'rollback-result.json') | ConvertFrom-Json
    $conflict=@($undo.results|Where-Object {$_.path -ceq $target -and $_.published -and $_.status -ceq 'PreservedForReview'})
    Check ($conflict.Count -eq 1 -and $original.Count -eq 1 -and (Hash $original[0].backup) -ceq $before) 'missing preimage or destination-specific conflict'
    $errors=[IO.File]::ReadAllText((Join-Path $records 'failure.original.log'))
    Check ($errors.Contains('Player.Install.Primary') -and $errors.Contains('Player.Rollback.Secondary') -and $errors.Contains('PlayerRollbackDrift') -and $errors.Contains('Absent') -and $errors.Contains($target)) 'missing primary or actual external absence'
    Assert-PreservedFile $f
}
# The current manifests have identical fixed destinations. Exercise the retained
# obsolete-file journal operation directly, through the same installed transaction helpers.
Case 'journal reverses a published deletion and refuses an unpublished or unreadable state' {
    . (Join-Path $CandidateRoot 'tools/PlayerEngine.ps1')
    if(-not ('HF1TW.Player.NativeFile' -as [type])){Add-Type -Path (Join-Path $CandidateRoot 'tools/PlayerSupport.cs')}
    $area=Join-Path $testRoot 'journal-state'
    $target=Join-Path $area 'owned';$backup=Join-Path $area 'original'
    Write-Text $target 'SYNTHETIC ORIGINAL';Copy-Item -LiteralPath $target -Destination $backup
    $change=[pscustomobject]@{path=$target;source=$null;before=(Hash $backup);after=$null;backup=$backup;published=$false}
    Write-PlayerTransition $change
    Check ($change.published -and -not [IO.File]::Exists($target)) 'legal deletion was not recorded'
    Check ((Restore-PlayerTransition $change) -ceq 'RestoredVerifiedOriginal' -and (Hash $target) -ceq $change.before) 'published absence was not reversed'
    $time=[IO.File]::GetLastWriteTimeUtc($target)
    Check ((Restore-PlayerTransition $change) -ceq 'AlreadyOriginal' -and [IO.File]::GetLastWriteTimeUtc($target) -eq $time) 'preimage was rewritten'
    [IO.File]::Delete($target);$change.published=$false;$change.source=Join-Path $area 'planned'
    Write-Text $change.source 'PLANNED CONTENT';$change.after=Hash $change.source
    $rejected=$false
    try{Write-PlayerTransition $change}catch{$rejected=$_.Exception.Message -ceq 'PlayerBeforeWriteMissing' -and $_.Exception.Data['observed'] -eq '"Absent"'}
    Check ($rejected -and -not $change.published) 'external pre-write deletion incorrectly acquired ownership'
    $rejected=$false
    try{Restore-PlayerTransition $change}catch{$rejected=$_.Exception.Message -ceq 'PlayerRollbackDrift'}
    Check ($rejected -and -not [IO.File]::Exists($target)) 'unpublished absence was reversed'
    [void][IO.Directory]::CreateDirectory($target)
    $rejected=$false
    try{Restore-PlayerTransition $change}catch{$rejected=$_.Exception.Message -like '*PlayerExpectedRegularFile*'}
    Check ($rejected -and [IO.Directory]::Exists($target)) 'directory was classified as absence'
    $notDirectory=Join-Path $area 'other-file';Write-Text $notDirectory 'EXTERNAL FILE'
    $change.path=Join-Path $notDirectory 'missing-child'
    $rejected=$false
    try{Restore-PlayerTransition $change}catch{$rejected=$_.Exception.Message -like '*PlayerExpectedParentDirectory*'}
    Check ($rejected -and [IO.File]::ReadAllText($notDirectory) -ceq 'EXTERNAL FILE') 'obstructed parent was classified as absence'

    # The maintenance locator uses the same publication record, including when
    # another writer removed it after the installer retained its original bytes.
    $ctx=[pscustomobject]@{action='Install';environment=@{local=$area};game=@{root=$area};records=$area;affectedPath=$null;activeBefore=$null;activeBeforeIdentity=$null;activeChange=$null}
    $locator=Resolve-PlayerPath (Get-PlayerInstance $ctx) 'active.json'
    Write-Text $locator '{"fixture":"original locator"}'
    $ctx.activeBefore=Hash $locator
    $originalLocator=Join-Path $area 'rollback/active.original.json'
    [void](Backup-PlayerOriginal $locator $originalLocator $ctx.activeBefore)
    [IO.File]::Delete($locator)
    $rejected=$false
    try{Publish-PlayerInstallationState $ctx @{fixture='new locator'}}catch{$rejected=$_.Exception.Message -ceq 'PlayerBeforeWriteMissing'}
    Check ($rejected -and -not $ctx.activeChange.published) 'failed locator publication acquired ownership'
    $rejected=$false
    try{Restore-PlayerTransition $ctx.activeChange}catch{$rejected=$_.Exception.Message -ceq 'PlayerRollbackDrift'}
    Check ($rejected -and -not [IO.File]::Exists($locator)) 'external locator deletion was reversed'
    [IO.File]::Copy($originalLocator,$locator,$false)
    Publish-PlayerInstallationState $ctx @{fixture='new locator'}
    Check ($ctx.activeChange.published -and (Hash $locator) -ceq $ctx.activeChange.after) 'locator publication evidence missing'
    Check ((Restore-PlayerTransition $ctx.activeChange) -ceq 'RestoredVerifiedOriginal' -and (Hash $locator) -ceq $ctx.activeBefore) 'verified locator postimage could not be reversed'
}
Case 'concurrent change during a failed repair is retained and the original cause exported' {
    $f=Initialize-PlayerFixture
    Check ((Invoke-Cli $f Install).exitCode -eq 0) 'concurrent setup'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
    Write-Text $target 'ORIGINAL DRIFT TO PRESERVE'
    [IO.File]::Delete((Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json'))
    $f|Add-Member operationNames @(Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/logs') -Directory|ForEach-Object Name)
    $result=Invoke-Cli $f Install -Answer Y -BlockMaintenance -ConcurrentDrift
    Check ($result.exitCode -eq 1 -and $result.summary.rollbackComplete -eq $false) 'unexpected rollback qualification'
    Check ([IO.File]::ReadAllText($target) -ceq 'FOREIGN CHANGE DURING REPAIR') 'concurrent content replaced during rollback'
    $export=Invoke-Cli $f Export
    Check ($export.exitCode -eq 0) 'diagnostic export failed'
    $archive=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/exports') -File -Filter '*.zip'|Select-Object -Last 1
    $zip=[IO.Compression.ZipFile]::OpenRead($archive.FullName)
    try{
        $entry=$zip.GetEntry($result.summary.operation+'/failure.original.log')
        $reader=[IO.StreamReader]::new($entry.Open())
        try{$original=$reader.ReadToEnd()}finally{$reader.Dispose()}
        Check ($original.Contains('Player.Rollback.Secondary') -and $original.Contains('Player.Install.Primary') -and $original.Contains($target)) 'initial error or rollback cause absent from final archive'
    }finally{$zip.Dispose()}
}

# Derive an explicitly synthetic earlier distribution from this batch to exercise a real update.
# Recalculate the modified manifest, identity and checksum inventory before installation.
function Get-TestVersionBundle {
    $root=Join-Path $testRoot 'prior-product'
    if(Test-Path -LiteralPath $root){return $root}
    Copy-Item -LiteralPath $CandidateRoot -Destination $root -Recurse
    foreach($name in @('package/manifest.json','tools/module-identity.json')){
        $path=Join-Path $root $name
        $data=Get-Content -Raw -Encoding UTF8 -LiteralPath $path|ConvertFrom-Json
        $data.version='0.9.0';Json $path $data
    }
    $path=Join-Path $root 'player-manifest.json'
    $data=Get-Content -Raw -Encoding UTF8 -LiteralPath $path|ConvertFrom-Json
    $data.version='0.9.0';$data.moduleManifestSha256=Hash (Join-Path $root 'package/manifest.json')
    $data.moduleIdentitySha256=Hash (Join-Path $root 'tools/module-identity.json')
    foreach($row in $data.files){$file=Join-Path $root $row.path;$row.sha256=Hash $file;$row.bytes=(Get-Item -LiteralPath $file).Length}
    Json $path $data
    [IO.File]::WriteAllLines((Join-Path $root 'SHA256SUMS.txt'),[string[]](@($data.files|ForEach-Object {$_.sha256+'  '+$_.path})+@((Hash $path)+'  player-manifest.json')),[Text.UTF8Encoding]::new($false))
    return $root
}
# Install a fixture through the product CLI, then establish the specified intact, missing,
# modified or later-version state for the player confirmation tests.
function Initialize-PresentationFixture([string]$Mode){
    $fixture=Initialize-PlayerFixture
    if($Mode -ceq 'Update'){
        # The synthetic previous release goes through the same installer and
        # publishes its own tool instance and ownership receipt.
        Check ((Invoke-Cli $fixture Install -Bundle (Get-TestVersionBundle)).exitCode -eq 0) 'previous version setup'
    }else{
        Check ((Invoke-Cli $fixture Install).exitCode -eq 0) 'UX setup install failed'
        $core=Join-Path $fixture.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
        switch($Mode){
            'RepairModified'{Write-Text $core 'SYNTHETIC ACTUAL MODIFIED CORE'}
            'RepairMissing'{[IO.File]::Delete($core)}
            'RepairUnknown'{Write-Text (Get-ModuleReceiptPath $fixture) '{SYNTHETIC BROKEN OLD RECORD'}
            'Downgrade'{
                if(-not ('Mono.Cecil.AssemblyDefinition' -as [type])){Add-Type -Path (Join-Path $CandidateRoot 'loader/BepInEx/core/Mono.Cecil.dll')}
                $plugin=Join-Path $fixture.game 'BepInEx/plugins/HF1TW/HF1TW.Plugin.dll';$stream=[IO.MemoryStream]::new([IO.File]::ReadAllBytes($plugin),$false)
                $assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($stream)
                try{$assembly.Name.Version=[version]'99.0.0.0';$assembly.Write($plugin)}finally{$assembly.Dispose();$stream.Dispose()}
            }
        }
    }
    return $fixture
}
foreach($mode in @('Update','Reinstall','RepairModified','RepairMissing','RepairUnknown','Downgrade','Uninstall')){
    Case ('UX exact YN retry N EOF and real transaction '+$mode) {
        $f=Initialize-PresentationFixture $mode;$before=Get-InstalledFileState $f
        $kind=if($mode.StartsWith('Repair')){'Repair'}else{$mode}
        $action=if($mode -ceq 'Uninstall'){'Uninstall'}else{'Install'}
        $prompt=if($mode -ceq 'Uninstall'){$messages.confirm}else{$messages.prompts.$kind}
        foreach($answer in @('n','X')){
            $result=Invoke-Cli $f $action -Answer $answer -ConsoleAnswer
            Check ($result.exitCode -eq 3 -and $result.summary.gameMutationState -ceq 'UNCHANGED') ('N/EOF mutation '+$mode)
            $invalid=if($answer -ceq 'n'){0}else{1}
            Check ([regex]::Matches($result.stdout,[regex]::Escape($messages.invalidInput)).Count -eq $invalid) ('invalid must be distinguished from N/EOF '+$mode)
            Check ([regex]::Matches($result.stdout,[regex]::Escape($prompt)).Count -eq $invalid+1) ('same question not repeated '+$mode)
            Assert-InstalledFileState $f $before;Assert-PreservedFile $f
        }
        $sequence=[string]::Join([Environment]::NewLine,@('',' ','X','1','yes','no',' y','y'))
        $result=Invoke-Cli $f $action -Answer $sequence -ConsoleAnswer
        Check ($result.exitCode -eq 0) ('invalid-then-Y failed '+$mode+': '+$result.stdout)
        Check ([regex]::Matches($result.stdout,[regex]::Escape($messages.invalidInput)).Count -eq 7) ('invalid inputs silently accepted/cancelled '+$mode)
        Check ([regex]::Matches($result.stdout,[regex]::Escape($prompt)).Count -eq 8) ('confirmation retry count '+$mode)
        Check ($result.stdout.Contains($messages.title+' - '+$messages.titles.$kind)) ('incorrect dynamic title '+$mode)
        if($action -ceq 'Install'){
            Check ($result.summary.installDecision.kind -ceq $kind) ('wrong classification '+$mode)
            Check ($result.summary.forceReinstall -eq ($kind -cne 'Update')) ('wrong transaction branch '+$mode)
            Check ([IO.File]::Exists($result.summary.uninstall)) ('persistent entry missing '+$mode)
            $console=Join-Path (Split-Path -Parent $result.summary.uninstall) 'tools/PlayerConsole.ps1'
            Check ((Hash $console) -ceq (Hash (Join-Path $CandidateRoot 'tools/PlayerConsole.ps1'))) 'persistent presentation not updated'
            $transaction=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation+'/transaction.json')
            Check ([IO.File]::Exists($transaction)) ('no real transaction '+$mode)
            if($kind -ceq 'Update'){Check ($result.summary.installDecision.installedVersion -ceq '0.9.0' -and -not $result.stdout.Contains($messages.prompts.Repair) -and $result.stdout.Contains(($messages.updatedVersion -f '0.9.0',$result.summary.moduleVersion))) 'normal update mislabeled as force'}
        }else{
            Check ($result.summary.removalResults.Count -eq $removalCount -and -not $result.stdout.Contains($messages.startGame)) 'uninstall instructions/list wrong'
        }
        Check ($result.stdout -notmatch ([regex]::Unescape('\uff1a')+' ')) 'extra space after full-width colon'
        Check ($result.stdout.StartsWith('  _    _') -and [regex]::Matches($result.stdout,[regex]::Escape('  _    _')).Count -eq 1) 'approved logo missing, preceded by rule, or repeated'
        Assert-PlayerOutput $result;Assert-PreservedFile $f
    }
}
Case 'UX actual filesystem case is display only and NO_COLOR keeps installation usable' {
    $f=Initialize-PlayerFixture;$displayGame=$f.game;$f.game=$f.game.ToLowerInvariant()
    $result=Invoke-Cli $f Install -NoColor
    Check ($result.exitCode -eq 0 -and -not $result.summary.presentation.colorEnabled) 'plain host blocked install'
    Check ($result.summary.game.root -cne $displayGame -and $result.stdout.Contains($messages.located+$displayGame)) 'display case did not come from filesystem or changed execution root'
    Check ($result.stdout -notmatch ([char]27)) 'ANSI escapes leaked';Assert-PreservedFile $f
}
Case 'UX actual host color exception falls back without obstructing core installation' {
    $f=Initialize-PlayerFixture;$result=Invoke-Cli $f Install -RejectColor
    Check ($result.exitCode -eq 0 -and -not $result.summary.presentation.colorEnabled -and $result.stdout.Contains($messages.installed)) 'color exception blocked installation'
    $raw=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation+'/failure.original.log')
    Check ([IO.File]::ReadAllText($raw).Contains('SYNTHETIC TEST ONLY: host color unavailable')) 'color root cause not preserved';Assert-PreservedFile $f
}
# Read back real Windows console character and color buffers for the BAT.
# Narrow and regular layouts use separate result roots so either can be selected.
function Invoke-ConsoleCaptureTest([switch]$Narrow) {
    # In the private console, compare actual character cells and foreground attributes with the
    # requested width. The rendered PNG supplements the authoritative cell data.
    $captureRoot=Join-Path $testRoot $(if($Narrow){'native-console-narrow'}else{'native-console'});[void][IO.Directory]::CreateDirectory($captureRoot)
    $compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $captureExe=Join-Path $captureRoot 'PlayerConsoleCapture.exe'
    & $compiler /nologo /utf8output /optimize+ /target:exe ('/out:'+$captureExe) /reference:System.Drawing.dll /reference:System.Web.Extensions.dll (Join-Path $SourceRoot 'tests/PlayerConsoleCapture.cs') *> (Join-Path $captureRoot 'compiler.original.log')
    Check ($LASTEXITCODE -eq 0 -and [IO.File]::Exists($captureExe)) 'native capture compiler failed'
    $endFile=Join-Path $captureRoot 'end.txt';Write-Text $endFile $messages.close
    $captures=New-Object 'Collections.Generic.List[object]'
    $plans=@(foreach($width in @(80,120,140)){foreach($mode in @('Install','Update','Reinstall','Uninstall')){@{width=$width;mode=$mode;plain=$false;invalid=$false}}})
    $plans+=@(@{width=120;mode='RepairModified';plain=$false;invalid=$true},@{width=120;mode='Downgrade';plain=$false;invalid=$false},@{width=80;mode='Install';plain=$true;invalid=$false})
    if($Narrow){$plans=@(@{width=42;mode='Install';plain=$false;invalid=$false})}
    foreach($plan in $plans){
        $mode=$plan.mode;$width=$plan.width;$f=if($mode -ceq 'Install'){Initialize-PlayerFixture}else{Initialize-PresentationFixture $mode}
        $kind=if($mode.StartsWith('Repair')){'Repair'}else{$mode}
        $entry=Join-Path $CandidateRoot 'install.bat'
        if($mode -ceq 'Uninstall'){
            $activeFile=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Recurse -File -Filter active.json|Select-Object -First 1
            $active=Get-Content -LiteralPath $activeFile.FullName -Raw -Encoding UTF8|ConvertFrom-Json
            $entry=Join-Path (Join-Path $activeFile.DirectoryName $active.tools) 'uninstall.bat'
        }
        $name=$mode+'-'+$width+$(if($plan.plain){'-plain'}else{''})
        $output=Join-Path $captureRoot $name;[void][IO.Directory]::CreateDirectory($output)
        $answerFile=Join-Path $output 'input.txt'
        Write-Text $answerFile $(if($mode -ceq 'Install'){''}elseif($plan.invalid){"X`n`nY`n"}else{"Y`n"})
        $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$captureExe;$start.UseShellExecute=$false;$start.CreateNoWindow=$true
        $start.Arguments='"'+$entry+'" "'+$f.root+'" "'+$output+'" '+$width+' "'+$answerFile+'" "'+$endFile+'" '+$(if($plan.plain){'plain'}else{'color'})
        $process=[Diagnostics.Process]::Start($start)
        try{Check ($process.WaitForExit(75000)) ('native console timeout; private process='+$process.Id);Check ($process.ExitCode -eq 0) ('native capture failed; see '+$output)}finally{$process.Dispose()}
        $capture=Get-Content -LiteralPath (Join-Path $output 'console.json') -Raw -Encoding UTF8|ConvertFrom-Json
        $screen=[IO.File]::ReadAllText((Join-Path $output 'screen.txt'))
        Check ($capture.requestedWidth -eq $width -and $capture.observedWidth -eq $width -and $capture.exitCode -eq 0) ('native width or BAT exit '+$name)
        $operationFile=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/logs') -Recurse -File -Filter summary.json|Sort-Object FullName|Select-Object -Last 1
        $operation=Get-Content -LiteralPath $operationFile.FullName -Raw -Encoding UTF8|ConvertFrom-Json
        Check ($operation.presentation.consoleWidth -eq $width) ('player initialized at a different native width '+$name)
        Check ($screen.Contains($messages.title+' - '+$messages.titles.$kind)) ('native title '+$name)
        Check ($screen.Contains($(if($mode -ceq 'Uninstall'){$messages.removed}else{$messages.completed.$kind}))) ('native success '+$name)
        if(-not $plan.plain){Check ($capture.colors -contains 11 -and $capture.colors -contains 10 -and $capture.colors -contains 14 -and $capture.colors -contains 15 -and $capture.colors -contains 8) ('native foreground roles '+$name)}
        if($plan.invalid){
            $screenLines=@($screen -split '\r?\n');$errorRow=[Array]::IndexOf($screenLines,$messages.invalidInput)
            Check ($errorRow -ge 0 -and @($capture.rows[$errorRow].attributes|Where-Object {($_ -band 15) -eq 12}).Count -gt 0) 'native red input error missing'
        }
        Check ($screen -notmatch ([regex]::Unescape('\u7a84\u8996\u7a97|\u6b04\u5bec')+'|logoLayout|colorEnabled|StackedLarge')) ('debug layout details in player screen '+$name)
        Check (-not $screen.Contains(([regex]::Unescape('\u65e5\u5f8c\u89e3\u9664\u5b89\u88dd')))) ('removed persistent-path line in native screen '+$name)
        if($width -lt 52){
            Check ($operation.presentation.logoLayout -ceq 'CompactNarrowException' -and $screen.Contains('House Flipper') -and $screen.Contains('Taiwan Chinese')) ('compact two-line logo missing '+$name)
        }elseif($width -eq 80){Check ($operation.presentation.logoLayout -ceq 'StackedLarge') ('large lettering lost at 80 columns '+$name)}else{Check ($screen.Contains('  _    _                                  ______   _   _')) ('full approved logo '+$name)}
        Assert-PreservedFile $f
        $captures.Add(@{name=$name;output=$output;entry=$entry;entrySha256=(Hash $entry);captureSha256=(Hash (Join-Path $output 'console.json'));screenSha256=(Hash (Join-Path $output 'screen.txt'));imageSha256=(Hash (Join-Path $output 'buffer-render.png'));width=$width;colors=$capture.colors;exitCode=$capture.exitCode;elapsedMs=$capture.elapsedMs})
    }
    Json (Join-Path $captureRoot 'index.json') @{schema='HF1TW.NativeConsoleCaptureIndex/1';boundary='SYNTHETIC TEST ONLY; ACTUAL WINDOWS CONSOLE CHARACTER/COLOR BUFFERS; NOT UNITY';captureSourceSha256=(Hash (Join-Path $SourceRoot 'tests/PlayerConsoleCapture.cs'));captures=$captures.ToArray();png='Cell reconstruction for review; raw console.json is authoritative, not desktop pixels'}
}
Case 'UX native Windows console capture actual double-click BAT 80 120 140 columns' {Invoke-ConsoleCaptureTest}
Case 'UX native Windows console capture 42-column compact layout' {Invoke-ConsoleCaptureTest -Narrow}
foreach($condition in @('same-complete','modified','missing','newer','missing-receipt','corrupt-receipt','missing-tools','corrupt-active','old-source-unavailable','unknown-content')){
    Case ('force reinstall final BAT '+$condition) {
        $f=Initialize-PlayerFixture;$initialBundle=if($condition -ceq 'old-source-unavailable'){Copy-TestBundle}else{$CandidateRoot}
        $installed=Invoke-Cli $f Install -Bundle $initialBundle;Check ($installed.exitCode -eq 0) 'force setup'
        $maintenance=Split-Path -Parent $installed.summary.uninstall
        $core=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll'
        switch($condition){
            'modified'{Write-Text $core 'SYNTHETIC ACTUAL MODIFIED OLD BYTES'}
            'missing'{[IO.File]::Delete($core);[IO.File]::Delete((Join-Path $f.game 'BepInEx/plugins/HF1TW/zh-TW.json'))}
            'newer'{
                Add-Type -Path (Join-Path $CandidateRoot 'loader/BepInEx/core/Mono.Cecil.dll')
                $path=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Plugin.dll';$stream=[IO.MemoryStream]::new([IO.File]::ReadAllBytes($path),$false)
                $assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($stream)
                try{$assembly.Name.Version=[version]'99.0.0.0';$assembly.Write($path)}finally{$assembly.Dispose();$stream.Dispose()}
            }
            'missing-receipt'{[IO.File]::Delete((Get-ModuleReceiptPath $f))}
            'corrupt-receipt'{Write-Text (Get-ModuleReceiptPath $f) '{SYNTHETIC BROKEN RECEIPT'}
            'missing-tools'{[IO.File]::Delete((Join-Path $maintenance 'tool-receipt.json'));[IO.File]::Delete((Join-Path $maintenance 'package-manifest.json'));[IO.File]::Delete((Join-Path $maintenance 'tools/PlayerEngine.ps1'))}
            'corrupt-active'{$active=Get-ChildItem -LiteralPath (Split-Path -Parent $maintenance) -Filter active.json -File;Write-Text $active.FullName '{SYNTHETIC BROKEN ACTIVE'}
            'old-source-unavailable'{$resolved=[IO.Path]::GetFullPath($initialBundle);Check ($resolved.StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase)) 'old source cleanup escape';Remove-Item -LiteralPath $resolved -Recurse -Force}
            'unknown-content'{Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/user-file.txt') 'SYNTHETIC KEEP UNKNOWN';Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/user-folder/nested.bin') 'SYNTHETIC KEEP UNKNOWN SUBDIRECTORY';Write-Text (Join-Path $f.game 'BepInEx/plugins/HF1TW/extra-history.json') 'SYNTHETIC OBSOLETE KNOWN TARGET'}
        }
        $result=Invoke-Cli $f Install -Answer Y -ConsoleAnswer
        Check ($result.exitCode -eq 0 -and $result.summary.forceReinstall -eq $true) ('force blocked: '+$result.stdout+' '+$result.stderr)
        Check ([regex]::Matches($result.stdout,'Y/N').Count -eq 1 -and $result.stdout.Contains($messages.completed.($result.summary.installDecision.kind))) 'force must have one meaningful player confirmation and matching result'
        if($condition -ceq 'newer'){Check ($result.stdout.Contains('99.0.0')) 'confirmed current DLL version not shown'}
        $manifest=Get-Content -LiteralPath (Join-Path $CandidateRoot 'package/manifest.json') -Raw|ConvertFrom-Json
        foreach($row in $manifest.moduleFiles){$expected=$row.sha256;Check ((Hash (Join-Path $f.game $row.destination)) -ceq $expected) ('force payload mismatch '+$row.destination)}
        Check ([IO.File]::Exists($result.summary.uninstall) -and $result.summary.uninstall -cne $installed.summary.uninstall) 'current maintenance entry not refreshed'
        $records=Join-Path $f.root ('LocalData/HF1TW/Player/logs/'+$result.summary.operation)
        $transaction=Get-Content -LiteralPath (Join-Path $records 'transaction.json') -Raw|ConvertFrom-Json
        foreach($change in $transaction.changes){
            if($change.before){Check ($change.beforeIdentity -cmatch '^[a-f0-9]{8}:[a-f0-9]{16}$' -and (Hash $change.backup) -ceq $change.before) 'actual original identity/backup missing'}
            else{Check ($null -eq $change.beforeIdentity -and $null -eq $change.backup) 'original absence became a guessed file identity'}
        }
        if($condition -ceq 'unknown-content'){
            Check ([IO.File]::ReadAllText((Join-Path $f.game 'BepInEx/plugins/HF1TW/user-file.txt')) -ceq 'SYNTHETIC KEEP UNKNOWN') 'unknown file changed'
            Check ([IO.File]::ReadAllText((Join-Path $f.game 'BepInEx/plugins/HF1TW/user-folder/nested.bin')) -ceq 'SYNTHETIC KEEP UNKNOWN SUBDIRECTORY') 'unknown folder changed'
            Check ([IO.File]::Exists((Join-Path $f.game 'BepInEx/plugins/HF1TW/extra-history.json'))) 'unlisted user data removed'
        }
        Assert-PlayerOutput $result;Assert-PreservedFile $f
    }
}
Case 'force reinstall N and real EOF cancel before any game-side writes' {
    $f=Initialize-PlayerFixture;Check ((Invoke-Cli $f Install).exitCode -eq 0) 'cancel setup';Write-Text (Get-ModuleReceiptPath $f) '{BROKEN BEFORE CHOICE'
    $before=Get-InstalledFileState $f
    foreach($eof in @($false,$true)){
        $result=if($eof){Invoke-Cli $f Install -ConsoleAnswer -CloseInputOnly}else{Invoke-Cli $f Install -Answer N -ConsoleAnswer}
        Check ($result.exitCode -eq 3 -and $result.summary.status -ceq 'CANCELLED' -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'default cancel wrote or reported failure'
        Check ([regex]::Matches($result.stdout,'Y/N').Count -eq 1 -and $result.stdout.Contains($messages.cancelled)) 'cancel prompt/result wrong'
        Assert-InstalledFileState $f $before;Assert-PreservedFile $f;Assert-PlayerOutput $result
    }
}
Case 'explicit force switch supports closed stdin without a hidden input wait' {
    $f=Initialize-PlayerFixture;Check ((Invoke-Cli $f Install).exitCode -eq 0) 'explicit setup';Write-Text (Get-ModuleReceiptPath $f) '{BROKEN'
    $result=Invoke-Cli $f Install -DirectEntry -ForceReinstall -CloseInputOnly
    Check ($result.exitCode -eq 0 -and $result.summary.forceReinstall -eq $true -and [regex]::Matches($result.stdout,'Y/N').Count -eq 0) 'explicit noninteractive force failed';Assert-PreservedFile $f
}
Case 'force original read denial identifies the actual file before any game mutation' {
    $f=Initialize-PlayerFixture;Check ((Invoke-Cli $f Install).exitCode -eq 0) 'read denial setup'
    $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll';$before=Hash $target
    $saved=Get-Acl -LiteralPath $target;$denied=Get-Acl -LiteralPath $target
    $denied.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.AccessControl.FileSystemRights]::ReadData,[Security.AccessControl.AccessControlType]::Deny))
    try{
        Set-Acl -LiteralPath $target -AclObject $denied
        $result=Invoke-Cli $f Install -DirectEntry -ForceReinstall -CloseInputOnly
        Check ($result.exitCode -eq 1 -and $result.summary.gameMutationState -ceq 'UNCHANGED') 'unreadable original allowed a write'
        Check ($result.summary.affectedPath -ceq $target -and $result.stdout.Contains($target) -and $result.stdout.Contains(($messages.permission -f 'install.bat'))) 'read denial points at a previous preflight target'
    }finally{Set-Acl -LiteralPath $target -AclObject $saved}
    Check ((Hash $target) -ceq $before) 'unreadable original changed';Assert-PreservedFile $f
}
foreach($condition in @('hard-link','junction','unknown-state','updating','changed-loader','active-directory')){
    Case ('force retains true safety boundary '+$condition) {
        $f=Initialize-PlayerFixture;Check ((Invoke-Cli $f Install).exitCode -eq 0) 'safety setup'
        $target=Join-Path $f.game 'BepInEx/plugins/HF1TW/HF1TW.Core.dll';$outside=Join-Path $f.root 'outside-original.bin';Write-Text $outside 'SYNTHETIC OUTSIDE UNCHANGED';$outsideHash=Hash $outside
        switch($condition){
            'hard-link'{[IO.File]::Delete($target);New-Item -ItemType HardLink -Path $target -Target $outside|Out-Null}
            'junction'{$folder=Split-Path -Parent $target;$destination=Join-Path $f.root 'outside-module';foreach($path in @($folder,$destination)){Check (([IO.Path]::GetFullPath($path)).StartsWith($testRoot+'\',[StringComparison]::OrdinalIgnoreCase)) 'junction move escape'};Move-Item -LiteralPath $folder -Destination $destination;New-Item -ItemType Junction -Path $folder -Target $destination|Out-Null}
            'unknown-state'{Write-Text $f.manifest ([IO.File]::ReadAllText($f.manifest).Replace('"StateFlags"','"UnknownFlags"'))}
            'updating'{Write-Text $f.manifest '"AppState" { "appid" "613100" "installdir" "House Flipper" "StateFlags" "1026" "buildid" "123456" }'}
            'changed-loader'{Write-Text (Join-Path $f.game 'winhttp.dll') 'SYNTHETIC FOREIGN LOADER'}
            'active-directory'{$active=Get-ChildItem -LiteralPath (Join-Path $f.root 'LocalData/HF1TW/Player/instances') -Filter active.json -File -Recurse|Select-Object -First 1;[IO.File]::Delete($active.FullName);[void][IO.Directory]::CreateDirectory($active.FullName)}
        }
        $result=Invoke-Cli $f Install -Answer Y -ConsoleAnswer
        Check ($result.exitCode -eq 1 -and $result.summary.gameMutationState -ceq 'UNCHANGED' -and (Hash $outside) -ceq $outsideHash) 'force bypassed true safety boundary';Assert-PreservedFile $f
    }
}
. (Join-Path $SourceRoot 'tests/PlayerMaintenance.Tests.ps1')
if($LoadGameRoot){
    Case 'representative actual official bytes are hashed once each per isolated automatic stage' {
        $f=Initialize-PlayerFixture
        foreach($row in $f.fixture.protection.files){Copy-Item -LiteralPath (Join-Path $LoadGameRoot $row.path) -Destination (Join-Path $f.game $row.path) -Force;$row.sha256=Hash (Join-Path $f.game $row.path)}
        Json (Join-Path $f.root 'fixture.json') $f.fixture
        $result=Invoke-Cli $f Install;Check ($result.exitCode -eq 0) 'actual-load install failed'
        foreach($row in $f.fixture.protection.files){$reads=@($result.summary.fullHashReads|Where-Object {$_.path -ceq (Join-Path $f.game $row.path)});Check ($reads.Count -eq 1) 'large official bytes reread in nested actions'}
        Json (Join-Path $testRoot 'actual-load-cost.json') @{schema='HF1TW.PlayerLoadCost/1';boundary='ISOLATED COPY OF ACTUAL OFFICIAL BYTES; GAME NOT_EXECUTED';elapsedMs=$result.summary.elapsedMs;reads=$result.summary.fullHashReads;originalReadOnlyRoot=$LoadGameRoot}
    }
}
# Each real BAT invocation sees a distinct borrowed loader. Compare all file bytes
# and original absence after the transaction, regardless of the expected disposition.
foreach($scenario in Get-LoaderScenario $ExistingLoaderArchive $testRoot (-not $CaseFilter -or 'borrowed loader ShortName' -match $CaseFilter)){
    Case ('borrowed loader '+$scenario) {
        $f=Initialize-PlayerFixture
        $archive=if($scenario -ceq 'AlternateDistribution' -or $scenario -ceq 'AbsentMarker'){$ExistingLoaderArchive}
        Initialize-ExistingLoaderFixture $f.game $CandidateRoot $scenario $archive $f.root
        $before=@(Get-LoaderFixtureState $f.game $CandidateRoot)
        $result=Invoke-Cli $f Install
        $expected=Get-LoaderFixtureRefusal $scenario $f.game
        if($expected){
            Check ($result.exitCode -eq 1 -and $result.summary.primaryFailure -match $expected) ('unexpected refusal '+$scenario+' '+$result.summary.primaryFailure)
            Check (-not [IO.File]::Exists((Get-ModuleReceiptPath $f))) ('rejected loader installed a receipt '+$scenario)
        }else{
            Check ($result.exitCode -eq 0 -and [IO.File]::Exists((Get-ModuleReceiptPath $f))) ('compatible loader refused '+$scenario+' '+$result.stdout)
        }
        $after=@(Get-LoaderFixtureState $f.game $CandidateRoot)
        Check ((ConvertTo-Json -InputObject $before -Compress) -ceq (ConvertTo-Json -InputObject $after -Compress)) ('borrowed loader changed '+$scenario)
        Assert-PreservedFile $f
        Json (Join-Path $f.root 'loader-readback.json') @{scenario=$scenario;before=$before;after=$after;exitCode=$result.exitCode;command=$result.records}
    }
}
$failed=@($cases|Where-Object status -CEQ 'FAIL').Count
Json (Join-Path $testRoot 'player-test-results.json') @{schema='HF1TW.PlayerIsolation/1';mode=$(if($CaseFilter){'SELECTED_NOT_DELIVERY'}else{'FULL'});caseFilter=$CaseFilter;boundary='SYNTHETIC TEST ONLY; WINDOWS POWERSHELL 5.1 PROCESS; REAL STEAM/GAME NOT_EXECUTED';total=$cases.Count;passed=$cases.Count-$failed;failed=$failed;cases=$cases.ToArray();testSourceSha256=(Hash $PSCommandPath);candidateManifestSha256=(Hash (Join-Path $CandidateRoot 'player-manifest.json'));entrySha256=(Hash (Join-Path $CandidateRoot 'tools/Player.ps1'));win10And11Matrix='NOT_EXECUTED';doubleClickPixels='VISUAL_UNVERIFIED';friends='NOT_EXECUTED'}
Write-Information ('Player total='+$cases.Count+' failed='+$failed) -InformationAction Continue
if(-not $cases.Count){throw ('No player test matched: '+$CaseFilter)}
if($failed){exit 1}
