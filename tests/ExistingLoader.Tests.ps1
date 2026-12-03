# Return independent reuse/refusal cases. A separate caller-supplied official archive also
# exercises real managed and native version differences without pinning an old dependency.
function Get-LoaderScenario([string]$ExistingLoaderArchive,[string]$FixtureRoot,[bool]$ProbeShortName=$true) {
    if($ExistingLoaderArchive){'AlternateDistribution'}
    'DefaultEnabled';'EquivalentTarget';'CaseVariantTarget';'GameDriveRelative';'AbsentMarker';'ShortCoff';'ShortSection';'Disabled';'Redirected';'MissingRuntime'
    'EqualBytesRedirect'
    if($ProbeShortName){
        $probe=Join-Path $FixtureRoot 'short-name-capability'
        [void](New-Item -ItemType Directory -Path $probe -ErrorAction Stop)
        $file=Join-Path $probe 'BepInEx.Preloader.dll'
        [IO.File]::WriteAllText($file,'SYNTHETIC TEST ONLY; inert new file for Windows name capability.')
        $record=Get-LoaderFixtureAlias $file $probe
        [IO.File]::WriteAllText((Join-Path $probe 'observation.json'),($record|ConvertTo-Json -Depth 4))
        if($record.available){'ShortName'}
        else{Write-Information -InformationAction Continue "Windows short-name coverage unavailable. See $probe/observation.json"}
    }
}

# Observe a real short name, optionally requesting registration only on this fixture's
# own regular file. Keep the native failure and never manufacture a passing spelling.
function Get-LoaderFixtureAlias([string]$Path,[string]$FixtureRoot){
    $base=[IO.Path]::GetFullPath($FixtureRoot).TrimEnd('\')+'\'
    $full=[IO.Path]::GetFullPath($Path)
    if(-not $full.StartsWith($base,[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($full) -cne 'BepInEx.Preloader.dll'){throw "Unexpected short-name fixture: root=$base path=$full"}
    # All ancestors belong to the local fixture before its alternate name is registered.
    $cursor=$full
    while($cursor){
        if(([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Linked short-name fixture: $cursor"}
        $cursor=[IO.Path]::GetDirectoryName($cursor)
    }
    if(-not ('ShortNameFixture' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'ShortNameFixture.cs')}
    if(-not ('HF1TW.Player.NativeFile' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot '../scripts/player/PlayerSupport.cs')}
    $hash=(Get-FileHash -LiteralPath $full).Hash
    $stream=[IO.File]::OpenRead($full)
    try{$firstId=[HF1TW.Player.NativeFile]::Identity($stream,$true)}finally{$stream.Dispose()}
    $short=[ShortNameFixture]::Read($full)
    $origin='ObservedExisting';$failure=$null
    if([string]::Equals($short,$full,[StringComparison]::OrdinalIgnoreCase)){
        try{[ShortNameFixture]::Register($full);$origin='RegisteredOnFixture'}
        catch{
            $cause=$_.Exception.GetBaseException()
            if($cause -isnot [ComponentModel.Win32Exception] -or $cause.NativeErrorCode -notin @(1,5,50,305,1314)){throw}
            $origin='RegistrationUnavailable';$failure=Format-HfFailure $_ 'IsolatedShortNameRegistration'
        }
        $short=[ShortNameFixture]::Read($full)
    }
    $available=-not [string]::Equals($short,$full,[StringComparison]::OrdinalIgnoreCase)
    $stream=[IO.File]::OpenRead($full)
    try{
        $alias=[IO.File]::OpenRead($short)
        try{$originalId=[HF1TW.Player.NativeFile]::Identity($stream,$true);$aliasId=[HF1TW.Player.NativeFile]::Identity($alias,$true)}
        finally{$alias.Dispose()}
    }finally{$stream.Dispose()}
    if($originalId -cne $firstId -or $aliasId -cne $originalId -or (Get-FileHash -LiteralPath $short).Hash -cne $hash){throw "Fixture identity or content changed: $full $short"}
    [pscustomobject]@{available=$available;origin=$origin;longPath=$full;shortPath=$short;longId=$originalId;shortId=$aliasId;sha256=$hash;registrationFailure=$failure}
}

# Install test inputs only below a fresh synthetic game. Every case begins with the
# complete distribution; only the condition named by the case is then changed.
function Initialize-ExistingLoaderFixture([string]$Game,[string]$Candidate,[string]$Scenario,[string]$ArchivePath,[string]$FixtureRoot) {
    $manifest=Get-Content -Raw -LiteralPath (Join-Path $Candidate 'player-manifest.json')|ConvertFrom-Json
    $archive=if($ArchivePath){[IO.Compression.ZipFile]::OpenRead($ArchivePath)}
    try{
        foreach($row in $manifest.loader){
            $path=Join-Path $Game $row.destination
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            if($archive){
                $entry=$archive.GetEntry($row.destination)
                if(-not $entry){throw ('Released loader fixture lacks '+$row.destination)}
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path,$false)
            }else{[IO.File]::Copy((Join-Path $Candidate ('loader/'+$row.destination)),$path,$false)}
        }
    }finally{if($archive){$archive.Dispose()}}
    $iniPath=Join-Path $Game 'doorstop_config.ini'
    $encoding=[Text.Encoding]::ASCII
    switch($Scenario){
        DefaultEnabled {[IO.File]::WriteAllText($iniPath,"[General]`r`ntarget_assembly=BepInEx\core\BepInEx.Preloader.dll`r`n",$encoding)}
        EquivalentTarget {[IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=TRUE`r`ntarget_assembly=`"./BepInEx/core/BepInEx.Preloader.dll`"`r`n",$encoding)}
        CaseVariantTarget {[IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=true`r`ntarget_assembly=BePiNeX/core/BepInEx.Preloader.dll`r`n",$encoding)}
        GameDriveRelative {
            $volume=[IO.Path]::GetPathRoot($Game).TrimEnd('\')
            [IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=true`r`ntarget_assembly="+$volume+"BepInEx/core/BepInEx.Preloader.dll`r`n",$encoding)
        }
        AbsentMarker {[IO.File]::Delete((Join-Path $Game '.doorstop_version'))}
        Disabled {[IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=false`r`ntarget_assembly=BepInEx\core\BepInEx.Preloader.dll`r`n",$encoding)}
        Redirected {[IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=true`r`ntarget_assembly=OtherPreloader.dll`r`n",$encoding)}
        EqualBytesRedirect {
            $original=Join-Path $Game 'BepInEx/core/BepInEx.Preloader.dll'
            $copy=Join-Path $Game 'BepInEx/core/OtherPreloader.dll'
            [IO.File]::Copy($original,$copy,$false)
            [IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=true`r`ntarget_assembly=BepInEx/core/OtherPreloader.dll`r`n",$encoding)
        }
        ShortName {
            $original=Join-Path $Game 'BepInEx/core/BepInEx.Preloader.dll'
            $observed=Get-LoaderFixtureAlias $original $FixtureRoot
            [IO.File]::WriteAllText((Join-Path $FixtureRoot 'short-name-target.json'),($observed|ConvertTo-Json -Depth 4))
            if(-not $observed.available){throw "No distinct Windows short name for the actual fixture: $original"}
            [IO.File]::WriteAllText($iniPath,"[General]`r`nenabled=true`r`ntarget_assembly="+$observed.shortPath+"`r`n",[Text.Encoding]::Unicode)
        }
        MissingRuntime {[IO.File]::Delete((Join-Path $Game 'BepInEx/core/BepInEx.Preloader.dll'))}
        AlternateDistribution {
            $borrowed=(Get-FileHash -LiteralPath (Join-Path $Game 'winhttp.dll')).Hash
            $distributed=(Get-FileHash -LiteralPath (Join-Path $Candidate 'loader/winhttp.dll')).Hash
            if($borrowed -eq $distributed){throw 'Alternate distribution must exercise a different complete native image'}
        }
    }
    if($Scenario -in @('ShortCoff','ShortSection')){
        # Truncate an inert copy at a boundary derived from this image. No loader fixture
        # is loaded into a process; a partial set must not mask the intended rejection.
        $path=Join-Path $Game 'winhttp.dll'
        $file=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        try{
            $reader=[IO.BinaryReader]::new($file)
            $file.Position=60;$pe=[long]$reader.ReadUInt32()
            $end=$pe+24
            if($Scenario -ceq 'ShortSection'){
                $file.Position=$pe+6;$sections=$reader.ReadUInt16()
                $file.Position=$pe+20;$table=$pe+24+$reader.ReadUInt16()
                $end=0L
                for($i=0;$i -lt $sections;$i++){
                    $file.Position=$table+40*$i+16
                    $size=$reader.ReadUInt32();$offset=[long]$reader.ReadUInt32()
                    if($size){$end=[Math]::Max($end,$offset+$size)}
                }
            }
            if($end -le 0 -or $end -gt $file.Length){throw "Fixture image lacks the expected boundary: $Scenario $path end=$end"}
            $file.SetLength($end-1)
        }finally{$file.Dispose()}
    }
}

# Observe every listed distribution file, including the marker's actual absence.
function Get-LoaderFixtureState([string]$Game,[string]$Candidate) {
    $manifest=Get-Content -LiteralPath (Join-Path $Candidate 'player-manifest.json') -Raw | ConvertFrom-Json
    foreach($row in $manifest.loader){
        $path=Join-Path $Game $row.destination
        $hash=if([IO.File]::Exists($path)){(Get-FileHash -LiteralPath $path).Hash}
        [pscustomobject]@{path=$row.destination;sha256=$hash}
    }
    $rel='BepInEx/core/OtherPreloader.dll'
    $copy=Join-Path $Game $rel
    if([IO.File]::Exists($copy)){[pscustomobject]@{path=$rel;sha256=(Get-FileHash -LiteralPath $copy).Hash}}
}

# Identify the actual condition expected from either player or engineering diagnostics.
function Get-LoaderFixtureRefusal([string]$Scenario,[string]$Game) {
    switch($Scenario){
        ShortCoff {return 'field=PE header offset'}
        ShortSection {return 'field=section\[\d+\]\.rawOffset'}
        Disabled {return 'Doorstop is disabled'}
        Redirected {return 'Doorstop preloader redirected'}
        EqualBytesRedirect {return 'Doorstop preloader redirected'}
        MissingRuntime {return '(?s)(Incomplete pre-existing loader|PlayerSharedLoaderIncomplete|PlayerSharedLoaderMismatch).*BepInEx.Preloader.dll'}
        CaseVariantTarget {
            if(-not [IO.File]::Exists((Join-Path $Game 'BePiNeX/core/BepInEx.Preloader.dll'))){return 'Unsafe Doorstop target'}
        }
    }
    return ''
}

# Exercise the real preparation and generated entry for a borrowed loader. Only the baseline
# synthetic official inputs are copied; the test never runs the loader or the inert game.
function Test-PreparedLoaderHost([string]$Output,[string]$ReferenceGame,[string]$Candidate,[string]$Dependencies,[string]$Source,[string]$ExistingLoaderArchive) {
    [void](New-Item -ItemType Directory -Path $Output -ErrorAction Stop)
    $rows=@(foreach($scenario in Get-LoaderScenario $ExistingLoaderArchive $Output){
        $case=Join-Path $Output $scenario
        $game=Join-Path $case 'steam/steamapps/common/House Flipper'
        [void][IO.Directory]::CreateDirectory($game)
        $sourceApps=[IO.Directory]::GetParent([IO.Directory]::GetParent($ReferenceGame).FullName).FullName
        [IO.File]::Copy((Join-Path $sourceApps 'appmanifest_613100.acf'),(Join-Path $case 'steam/steamapps/appmanifest_613100.acf'))
        [IO.File]::Copy((Join-Path $ReferenceGame 'HouseFlipper.exe'),(Join-Path $game 'HouseFlipper.exe'))
        Copy-Item -Recurse -LiteralPath (Join-Path $ReferenceGame 'HouseFlipper_Data') -Destination $game
        $archive=if($scenario -ceq 'AlternateDistribution' -or $scenario -ceq 'AbsentMarker'){$ExistingLoaderArchive}
        Initialize-ExistingLoaderFixture $game $Candidate $scenario $archive $case
        $before=@(Get-LoaderFixtureState $game $Candidate)
        $expected=Get-LoaderFixtureRefusal $scenario $game
        $plan=Join-Path $case 'plan.md';[IO.File]::WriteAllText($plan,'SYNTHETIC TEST ONLY; no process launch.')
        $prepared=Join-Path $case 'prepared';$run=Join-Path $case 'run'
        $evidence=Join-Path $case 'commands';[void][IO.Directory]::CreateDirectory($evidence)
        $shell=Join-Path $PSHOME 'pwsh.exe'
        $prefix=@('-NoProfile','-NonInteractive','-File')
        $preparation=Invoke-HfNative $shell ($prefix+@((Join-Path $Source 'scripts/Prepare-Acceptance.ps1'),'-CandidateRoot',$Candidate,'-DependencyRoot',$Dependencies,'-GameRoot',$game,'-OutputRoot',$prepared,'-ObservationPlan',$plan,'-LaunchTimeoutSeconds','1')) $evidence
        $entryHash=$null;$entryExit=$null;$markerDriftExit=$null;$disposition='RejectedAtPreparation'
        if($expected){
            if($preparation.exitCode -eq 0 -or $preparation.stderr -notmatch $expected -or [IO.File]::Exists((Join-Path $prepared 'Observe.ps1'))){throw "Wrong loader preparation refusal: $scenario; see $evidence"}
        }else{
            if($preparation.exitCode -ne 0){throw "Loader preparation failed: $scenario; see $evidence"}
            $entry=Join-Path $prepared 'Observe.ps1';$entryHash=Get-Sha256 $entry
            $action='Preflight';$argsForEntry=@()
            if($scenario -ceq 'AbsentMarker'){
                $action='Test'
                $argsForEntry=@('-AuthorizeTemporaryInstallAndRestore','-SafeTestSaveConfirmed','-AuthorizePlayerPreferenceResetAndRestore')
            }
            $savedLocal=$env:LOCALAPPDATA
            try{
                $env:LOCALAPPDATA=Join-Path $case 'local';[void][IO.Directory]::CreateDirectory($env:LOCALAPPDATA)
                $result=Invoke-HfNative $shell ($prefix+@($entry,'-Action',$action,'-GameRoot',$game,'-DependencyRoot',$Dependencies,'-RunRoot',$run)+$argsForEntry) $evidence
                $entryExit=$result.exitCode
                if($scenario -in @('AbsentMarker','DefaultEnabled')){
                    # Test-side drift after preparation must be refused by the actual final entry.
                    # Reinstate the fixture state before independently checking every host file.
                    $marker=Join-Path $game '.doorstop_version'
                    $original=if([IO.File]::Exists($marker)){,[IO.File]::ReadAllBytes($marker)}
                    try{
                        [IO.File]::WriteAllText($marker,'SYNTHETIC TEST ONLY: changed release marker')
                        $drift=Invoke-HfNative $shell ($prefix+@($entry,'-Action','Preflight','-GameRoot',$game,'-DependencyRoot',$Dependencies,'-RunRoot',(Join-Path $case 'marker-drift'))) $evidence
                        $markerDriftExit=$drift.exitCode
                        if($markerDriftExit -ne 2 -or ($drift.stderr+$drift.stdout) -notmatch 'TranslationSharedLoaderDrift'){throw "Changed borrowed marker escaped its prepared binding: $case"}
                    }finally{
                        if($null -eq $original){[IO.File]::Delete($marker)}else{[IO.File]::WriteAllBytes($marker,$original)}
                    }
                }
            }finally{$env:LOCALAPPDATA=$savedLocal}
            if($action -ceq 'Test'){
                $rec=Get-ChildItem -LiteralPath $run -Directory -Filter 'records-*'|Select-Object -First 1
                $summary=Read-HfStrictJson (Join-Path $rec.FullName 'summary.json') 32 -ReportNumbers
                if($entryExit -ne 2 -or $summary.removal -cne 'PASS' -or -not [IO.File]::Exists((Join-Path $rec.FullName 'restore-preview.json'))){throw "Borrowed loader did not reach normal install/timeout/restore: $case"}
                $disposition='InstalledTimedOutAndRestored'
            }else{
                if($entryExit -ne 0){throw "Borrowed loader failed actual preflight: $scenario; see $evidence"}
                $disposition='PreflightPassed'
            }
        }
        $after=@(Get-LoaderFixtureState $game $Candidate)
        if((ConvertTo-Json -Compress -InputObject $before) -cne (ConvertTo-Json -Compress -InputObject $after)){throw "Borrowed loader changed: $case"}
        [pscustomobject]@{scenario=$scenario;result=$disposition;entrySha256=$entryHash;entryExit=$entryExit;prepareExit=$preparation.exitCode;markerDriftRefusal=$markerDriftExit;stdin='Closed';originals=$before}
    })
    # Exercise the same identity guard with two existing, regular files on this actual
    # volume and with an absent endpoint. Neither check needs an OS-wide case policy.
    $testedPath=Join-Path $Output 'EqualBytesRedirect/steam/steamapps/common/House Flipper'
    $iniPath=Join-Path $testedPath 'doorstop_config.ini'
    $trusted=Join-Path $testedPath 'BepInEx/core/BepInEx.Preloader.dll'
    if(-not ('HF1TW.Player.NativeFile' -as [type])){Add-Type -Path (Join-Path $Source 'scripts/player/PlayerSupport.cs')}
    $copy=Join-Path $testedPath 'BepInEx/core/OtherPreloader.dll'
    if((Get-FileHash -LiteralPath $trusted).Hash -cne (Get-FileHash -LiteralPath $copy).Hash){throw 'Expected identical bytes for the independent identity probe'}
    $identityRefusals=@(foreach($probe in @(@('BepInEx/core/OtherPreloader.dll','Doorstop preloader identity mismatch'),@('missing-target.dll','Unsafe Doorstop target'))){
        $target=Join-Path $testedPath $probe[0]
        try{
            if($probe[0] -ceq 'missing-target.dll'){Assert-HfPreloaderIdentity $iniPath $target $target}
            else{Assert-HfPreloaderFileId $iniPath $trusted $target}
        }
        catch{
            if($_.Exception.Message -notlike ($probe[1]+'*') -or -not $_.Exception.Message.Contains($target)){throw}
            [pscustomobject]@{expected=$trusted;observed=$target;failure=(Format-HfFailure $_ 'ExistingLoader.IdentityProbe')};continue
        }
        throw ('Accepted an unrelated or missing fixture endpoint: '+$target)
    })
    Write-NewJson (Join-Path $Output 'loader-host-results.json') ([pscustomobject]@{scope='Windows isolation; no game or loader executed';cases=$rows;identityRefusals=$identityRefusals})
}
