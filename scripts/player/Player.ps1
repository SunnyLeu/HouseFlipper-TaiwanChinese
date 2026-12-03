# The three player actions share a local diagnostic session. The batch launchers select the
# action; only the interactive player path may ask for a decision.
param([ValidateSet('Install','Uninstall','Export')][string]$Action='Install',[switch]$NonInteractive,[ValidateSet('','Y','N')][string]$Confirmation='',[switch]$ForceReinstall)
$ErrorActionPreference='Stop'
$context=$null;$exitCode=1;$primary=$null;$emergencyRoot=$null
try {
    [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
    [Console]::InputEncoding=[Text.UTF8Encoding]::new($false)
    # Choose a unique operation identity before loading managed support so an initialization
    # failure still has a destination for its original exception.
    $operation=[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
    $earlyLocal=$env:LOCALAPPDATA
    if(-not $earlyLocal -or -not [IO.Path]::IsPathRooted($earlyLocal)){throw 'PlayerLocalApplicationDataUnavailable'}
    $earlyRoot=[IO.Path]::GetFullPath((Join-Path $earlyLocal ('HF1TW/Player/logs/'+$operation)))
    if($earlyRoot.StartsWith('\\')){throw 'PlayerBootstrapNetworkPath'}
    # The runtime path helper is not loaded yet. Inspect existing ancestors before creating the
    # emergency log directory.
    $ancestor=$earlyRoot
    while($ancestor){if(([IO.File]::Exists($ancestor) -or [IO.Directory]::Exists($ancestor)) -and (([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'PlayerBootstrapReparsePoint'};$next=[IO.Path]::GetDirectoryName($ancestor);if($next -eq $ancestor){break};$ancestor=$next}
    [void][IO.Directory]::CreateDirectory($earlyRoot);$emergencyRoot=$earlyRoot
    . (Join-Path $PSScriptRoot 'FailureText.ps1')
    Add-Type -Path (Join-Path $PSScriptRoot 'PlayerSupport.cs')
    . (Join-Path $PSScriptRoot 'PlayerEngine.ps1')
    . (Join-Path $PSScriptRoot 'PlayerConsole.ps1')
    $messages=Read-PlayerJson (Join-Path $PSScriptRoot 'messages.zh-TW.json')
    $environmentError=$null
    try{$environment=Get-PlayerEnvironment}
    catch{
        if($Action -cne 'Export'){throw}
        $environmentError=$_
        $environment=[pscustomobject]@{local=$earlyLocal;steam=@();selected=$null}
    }
    $bundle=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
    $records=Resolve-PlayerPath $environment.local ('HF1TW/Player/logs/'+$operation)
    [void][IO.Directory]::CreateDirectory($records)
    # Track intent, observed mutations and publication separately. A failed or cancelled
    # operation must report what actually happened to the installation.
    $context=[pscustomobject]@{action=$Action;operation=$operation;records=$records;environment=$environment;bundle=$bundle;bundleId=$null;release=$null;module=$null;binaries=@();game=$null;messages=$messages;noInput=([bool]$NonInteractive -or $env:HF1TW_PLAYER_NO_INPUT -eq '1');clock=[Diagnostics.Stopwatch]::StartNew();manifestTextSha=$null;uninstall=$null;cancelled=$false;status='FAILED';publishing=$false;committed=$false;gameWrites=0;deletedCount=0;affectedPath=$null;removal=$null;removalSha=$null;removalResults=@();startedUtc=[DateTime]::UtcNow.ToString('o')}
    $context|Add-Member -NotePropertyMembers @{forceReinstall=[bool]$ForceReinstall;activeBefore=$null;activeBeforeIdentity=$null;activeChange=$null;activeRemovalBefore=$null;rollbackComplete=$null;rollbackReport=$null;exportCompleteness=$null;sharedInstalled=$false;decision=$null;reusedModule=$false}
    Initialize-PlayerConsole $context
    $context|Add-Member -NotePropertyName sharedInstalledFiles -NotePropertyValue (New-Object 'Collections.Generic.List[object]')
    $context|Add-Member -NotePropertyName pendingSharedStage -NotePropertyValue $null
    if($ForceReinstall -and $Action -cne 'Install'){throw 'PlayerForceReinstallRequiresInstall'}
    Write-PlayerStage $context '01' 'RUNNING' $messages.verify -Quiet
    if($Action -ceq 'Install'){
        if(-not [IO.File]::Exists((Join-Path $bundle 'player-manifest.json'))){throw 'PlayerManifestMissing'}
        Read-PlayerBundle $context
    }elseif($Action -ceq 'Uninstall'){
        Read-PlayerRemovalPolicy $context
    }else{
        # A damaged removal policy or unavailable installation does not make
        # existing local logs unreadable. Preserve the cause in this export.
        $exportFailures=New-Object 'Collections.Generic.List[object]'
        if($environmentError){Write-PlayerExportSourceFailure $context $exportFailures $environmentError 'Player.Export.Environment' $earlyLocal}
        try{Read-PlayerRemovalPolicy $context}
        catch{Write-PlayerExportSourceFailure $context $exportFailures $_ 'Player.Export.Maintenance' $bundle}
    }
    # Select one installation using current Steam evidence. Explicit targets and noninteractive
    # callers must never silently choose a different library.
    if($null -eq $context.game){
        try{$games=@(Find-PlayerInstallation $environment $context)}
        catch{
            if($Action -cne 'Export'){throw}
            Write-PlayerExportSourceFailure $context $exportFailures $_ 'Player.Export.Discovery' ($environment.steam -join ', ')
            $games=@()
        }
        if($Action -ceq 'Export' -and $games.Count -ne 1){
            # Export operation records even if no unique native session can be
            # attributed. The empty game location never becomes a write target.
            $games=@([pscustomobject]@{root=$null;manifest=$null;buildId=$null})
        }
        if($games.Count -eq 0){
            if($context.noInput -or $environment.selected){throw 'PlayerSteamGameNotFound'}
            Show-PlayerText $context $messages.manualPath 'Prompt';$manual=[Console]::ReadLine()
            if(-not $manual){throw 'PlayerSteamGameNotFound'}
            $manual=[IO.Path]::GetFullPath($manual.Trim('"'))
            $library=[IO.Path]::GetFullPath((Join-Path $manual '../../..'))
            $manualEnvironment=[pscustomobject]@{steam=@($library);selected=$manual}
            $games=@(Find-PlayerInstallation $manualEnvironment $context|Where-Object {$_.root -ieq $manual})
            if($games.Count -ne 1){throw 'PlayerManualRootNotVerifiedBySteamManifest'}
        }
        $index=0
        if($games.Count -gt 1){
            if($context.noInput){throw 'PlayerMultipleTrustedInstallations'}
            for($i=0;$i -lt $games.Count;$i++){Show-PlayerText $context (($i+1).ToString()+'. '+(Get-PlayerDisplayPath $context $games[$i].root))}
            while($true){
                Show-PlayerText $context $messages.choose 'Prompt' -NoNewline;$answer=[Console]::ReadLine();$number=0
                if($null -eq $answer){throw [OperationCanceledException]::new('PlayerInstallationChoiceCancelled')}
                if([int]::TryParse($answer,[ref]$number) -and $number -ge 1 -and $number -le $games.Count){$index=$number-1;break}
                Show-PlayerText $context $messages.invalidChoice 'Error'
            }
        }
        $context.game=$games[$index]
    }
    if($Action -ceq 'Export'){
        $context.manifestTextSha='UNKNOWN: current Steam manifest unavailable'
        if($context.game.manifest){
            try{$context.manifestTextSha=Get-PlayerTextHash ([IO.File]::ReadAllText($context.game.manifest))}
            catch{Write-PlayerExportSourceFailure $context $exportFailures $_ 'Player.Export.SteamManifest' $context.game.manifest}
        }
    }else{$context.manifestTextSha=Get-PlayerTextHash ([IO.File]::ReadAllText($context.game.manifest))}
    if($Action -ceq 'Install'){$context.decision=Get-PlayerInstallDecision $context}
    Write-PlayerHeader $context
    Write-PlayerStage $context '02' 'OK' ($messages.located+$context.game.root) -Quiet
    if($Action -ceq 'Install'){Invoke-PlayerInstall $context}
    elseif($Action -ceq 'Uninstall'){Invoke-PlayerUninstall $context $Confirmation}
    else{
        $exportRoot=Resolve-PlayerPath $environment.local ('HF1TW/Player/exports/'+$operation);[void][IO.Directory]::CreateDirectory($exportRoot)
        . (Join-Path $PSScriptRoot 'PlayerCrashEvidence.ps1')
        try{Export-PlayerDiagnosticArchive $context $exportFailures $exportRoot}
        catch{
            $_.Exception.Data['stagedOriginals']=$exportRoot
            $_.Exception.Data['stagedIndex']=Join-Path $exportRoot 'export-index.json'
            Show-PlayerText $context ($messages.exportStaging+(Get-PlayerDisplayPath $context $exportRoot)) 'Warning'
            throw
        }
    }
    Test-PlayerGuardSet
    if($context.cancelled){$context.status='CANCELLED';$exitCode=3}else{$context.status='SUCCESS';$exitCode=0}
}catch{
    if($null -ne $context -and $_.Exception -is [OperationCanceledException] -and $_.Exception.Message -ceq 'PlayerInstallationChoiceCancelled' -and $context.gameWrites -eq 0){
        $context.cancelled=$true;$context.status='CANCELLED';$exitCode=3;Write-PlayerHeader $context
        Write-PlayerStage $context '02' 'CANCELLED' $context.messages.cancelled
    }else{
    # Capture the first exception before formatting player guidance. The technical record keeps
    # raw paths, causes and stack information.
    $primary=$_
    if($null -ne $context){
        $primary.Exception.Data['HF1TW.Player.operation']=$context.operation;$primary.Exception.Data['HF1TW.Player.action']=$Action
        $primary.Exception.Data['HF1TW.Player.bundleRoot']=$context.bundle;$primary.Exception.Data['HF1TW.Player.bundleId']=$context.bundleId
        $primary.Exception.Data['HF1TW.Player.gameRoot']=if($null -eq $context.game){'UNKNOWN: game not resolved'}else{$context.game.root}
    }
    if(Get-Command Write-HfFailure -ErrorAction SilentlyContinue){Write-HfFailure $_ ('Player.'+$Action) $(if($null -ne $context){Join-Path $context.records 'failure.original.log'}elseif($emergencyRoot){Join-Path $emergencyRoot 'failure.original.log'}else{$null}) -Quiet}
    else{[Console]::Error.WriteLine($_.ToString());[Console]::Error.WriteLine($_.ScriptStackTrace);[Console]::Error.WriteLine($_.Exception.ToString())}
    if($null -eq $context -and $emergencyRoot){
        try{
            $detail=if(Get-Command Format-HfFailure -ErrorAction SilentlyContinue){Format-HfFailure $primary 'Player.Bootstrap'}else{'Diagnostic support unavailable; raw ErrorRecord follows'+[Environment]::NewLine+($primary|Format-List * -Force|Out-String)+$primary.Exception.ToString()+[Environment]::NewLine+$primary.ScriptStackTrace}
            [IO.File]::WriteAllText((Join-Path $emergencyRoot 'bootstrap.failure.original.log'),$detail,[Text.UTF8Encoding]::new($false));[Console]::Error.WriteLine(('[FAILED] Diagnostics: '+$emergencyRoot))
        }catch{[Console]::Error.WriteLine($_.Exception.ToString())}
    }
    if($null -ne $context){
        Write-PlayerHeader $context
        $reason=$context.messages.nextFailure
        foreach($code in ($context.messages.reasons.Keys|Sort-Object Length -Descending)){if($primary.Exception.Message.Contains($code)){$reason=$context.messages.reasons[$code];break}}
        # When there is no localized reason, show the actual innermost message while the
        # independent diagnostic retains the complete chain.
        $unmappedReason=$reason -ceq $context.messages.nextFailure
        if($unmappedReason){
            $cause=$primary.Exception;while($null -ne $cause.InnerException){$cause=$cause.InnerException}
            $reason=$context.messages.systemReason -f $cause.Message
        }
        $cause=$primary.Exception
        while($null -ne $cause){
            foreach($key in @('targetPath','target','sourcePath')){if($cause.Data.Contains($key) -and [IO.Path]::IsPathRooted([string]$cause.Data[$key])){$context.affectedPath=[string]$cause.Data[$key];break}}
            $cause=$cause.InnerException
        }
        $kind=if($null -ne $context.decision){$context.decision.kind}else{$Action}
        Show-PlayerText $context ''
        Show-PlayerText $context $context.messages.failures[$kind] 'Error'
        if($Action -cne 'Export' -and (Test-PlayerPermissionFailure $primary)){
            $cause=$primary.Exception
            while($null -ne $cause){if($cause.Data.Contains('targetPath')){$context.affectedPath=$cause.Data['targetPath'];break};$cause=$cause.InnerException}
            $entry=if($Action -ceq 'Install'){'install.bat'}elseif($Action -ceq 'Uninstall'){'uninstall.bat'}else{'diagnostics.bat'}
            Show-PlayerText $context ($context.messages.permission -f $entry) 'Warning'
        }else{Show-PlayerText $context $reason $(if($unmappedReason){'Error'}else{'Body'});if($unmappedReason){Show-PlayerText $context $context.messages.nextFailure}}
        if($context.affectedPath){Show-PlayerText $context ($context.messages.affectedPath+(Get-PlayerDisplayPath $context $context.affectedPath))}
        if($context.pendingSharedStage){Show-PlayerText $context $context.messages.partial 'Warning';Show-PlayerText $context ($context.messages.affectedPath+(Get-PlayerDisplayPath $context $context.pendingSharedStage))}
        elseif($context.gameWrites -eq 0){Show-PlayerText $context $context.messages.unchanged}
        elseif($context.rollbackComplete -eq $true){Show-PlayerText $context $context.messages.moduleRestored;if($context.sharedInstalled){Show-PlayerText $context $context.messages.sharedRetained 'Warning'}}
        else{Show-PlayerText $context $context.messages.partial 'Warning'}
        if($context.reusedModule -and $context.rollbackComplete -eq $false){Show-PlayerText $context $context.messages.locatorUnconfirmed 'Warning'}
        if($context.rollbackReport -ceq 'UNAVAILABLE_OR_UNVERIFIED'){Show-PlayerText $context $context.messages.rollbackReportMissing 'Warning'}
        Show-PlayerText $context ($context.messages.records+(Get-PlayerDisplayPath $context $context.records))
    }else{[Console]::Error.WriteLine(('[FAILED] Player initialization: '+$primary.Exception.Message))}
    if($null -eq $context){
        try{
            $bootstrapMessages=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'messages.zh-TW.json') -Raw -Encoding UTF8|ConvertFrom-Json
            $causeError=$primary.Exception;$denied=$false
            while($null -ne $causeError){if($causeError -is [UnauthorizedAccessException] -or $causeError.HResult -eq -2147024891){$denied=$true};$causeError=$causeError.InnerException}
            if($denied){[Console]::Error.WriteLine(($bootstrapMessages.permission -f $(if($Action -ceq 'Uninstall'){'uninstall.bat'}else{'install.bat'})));[Console]::Error.WriteLine($bootstrapMessages.unconfirmed);[Console]::Error.WriteLine(($bootstrapMessages.records+$emergencyRoot))}
        }catch{[Console]::Error.WriteLine($_.Exception.ToString())}
    }
    $exitCode=1
    }
}finally{
    if($null -ne $context){
        # Cleanup and summary failures keep their own diagnostics. Neither may convert an
        # unfinished transaction into a successful player result.
        try{Close-PlayerGuardSet}catch{Write-HfFailure $_ 'Player.Finalize.Secondary' (Join-Path $context.records 'failure.original.log') -Quiet;Show-PlayerText $context $context.messages.finalizeFailed 'Error';Show-PlayerText $context ($context.messages.records+(Get-PlayerDisplayPath $context $context.records));$exitCode=1}
        try{
            $summary=[ordered]@{schema='HF1TW.PlayerOperation/1';operation=$context.operation;action=$Action;status=$(if($exitCode -eq 1){'FAILED'}else{$context.status});exitCode=$exitCode;startedUtc=$context.startedUtc;endedUtc=[DateTime]::UtcNow.ToString('o');elapsedMs=[long]$context.clock.ElapsedMilliseconds;os=[Environment]::OSVersion.VersionString;x64=[Environment]::Is64BitOperatingSystem;game=$context.game;bundleId=$context.bundleId;moduleName=$(if($null -ne $context.release){$context.release.name}else{$null});moduleVersion=$(if($null -ne $context.release){$context.release.version}else{$null});binaries=$context.binaries;uninstall=$context.uninstall;fixedListSha256=$context.removalSha;removalResults=$context.removalResults;deletedCount=$context.deletedCount;gameMutationState=$(if($context.gameWrites -eq 0){'UNCHANGED'}elseif($exitCode -eq 0){'COMPLETED'}else{'PARTIAL_OR_UNCONFIRMED'});affectedPath=$context.affectedPath;fullHashReads=$script:PHashReads.ToArray();preferences='NOT_ACCESSED';saves='NOT_ACCESSED';steamCloud='NOT_ACCESSED';gameLaunch='NOT_EXECUTED';visual='VISUAL_UNVERIFIED';currentGameSession='UNKNOWN';primaryFailure=$(if($null -ne $primary){$primary.Exception.Message}else{$null});rawError='failure.original.log when present';throwPosition='Native ErrorRecord/stack; unavailable locations UNKNOWN';maintenanceTools='Retained fixed list, locator, original diagnostics and export entry'}
            $summary['forceReinstall']=$context.forceReinstall;$summary['rollbackComplete']=$context.rollbackComplete;$summary['sharedInstalled']=$context.sharedInstalled
            $summary['installDecision']=$context.decision;$summary['reusedModule']=$context.reusedModule
            $summary['sharedInstalledFiles']=$context.sharedInstalledFiles.ToArray()
            $summary['pendingSharedStage']=$context.pendingSharedStage
            $summary['rollbackReport']=$context.rollbackReport
            if($Action -ceq 'Export'){$summary['exportCompleteness']=$context.exportCompleteness}
            $summary['presentation']=@{logoLayout=$context.logoLayout;consoleWidth=$context.consoleWidth;colorEnabled=$context.colorEnabled}
            Write-PlayerJson (Join-Path $context.records 'summary.json') $summary
            if($exitCode -eq 0 -and $Action -ceq 'Install'){
                Write-PlayerInstallResult $context
            }
            if($exitCode -eq 0 -and $Action -ceq 'Uninstall'){Show-PlayerText $context '';Show-PlayerText $context $(if($context.deletedCount -eq 0){$context.messages.notInstalled}else{$context.messages.removed}) 'Success'}
            Show-PlayerText $context $context.messages.close 'Muted'
        }catch{Write-HfFailure $_ 'Player.Summary.Secondary';$exitCode=1}
    }
}
exit $exitCode
