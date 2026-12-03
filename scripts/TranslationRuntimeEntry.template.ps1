#requires -Version 7.4
# Standalone engineering transaction. The operator controls Steam and the game.
param([ValidateSet('Preflight','Test','Recovery')][string]$Action='Preflight',[Alias('RunRoot')][Parameter(Mandatory=$false)][string]$ArtifactRoot,[Parameter(Mandatory=$false)][string]$GameRoot,[Parameter(Mandatory=$false)][string]$DependencyRoot,[switch]$AuthorizeTemporaryInstallAndRestore,[switch]$AuthorizeRecoveryRemoval,[switch]$SafeTestSaveConfirmed,[switch]$AuthorizePlayerPreferenceResetAndRestore)
$ErrorActionPreference='Stop'
$entryBodySha256 = '__ENTRY_BODY_SHA__'

# Validate the absolute local entry path and every existing component. Missing, device and
# redirected paths are rejected before extracting or delegating the transaction.
function Assert-AcceptanceEntryPath {
    param([string]$Path,[switch]$MustExist)
    if([string]::IsNullOrWhiteSpace($Path) -or -not [IO.Path]::IsPathFullyQualified($Path) -or $Path.StartsWith('\\') -or $Path.Substring(2).Contains(':')){throw ('AcceptanceLocalAbsolutePathRequired: '+$Path)}
    $full=[IO.Path]::GetFullPath($Path).TrimEnd('\','/')
    if($full.Length -lt 3){throw 'AcceptanceEntryDriveRootRefused'}
    foreach($part in ($full.Substring(3) -split '[/\\]')){if($part -match '[.\s]$|[:*?"<>|]' -or $part -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)'){throw ('AcceptanceEntryUnsafePathSegment: '+$part)}}
    $current=$full
    while($current){
        # Test-Path with Stop distinguishes absence from denied access. Never treat
        # an unreadable ancestor as an absent, safe directory.
        if(Test-Path -LiteralPath $current -ErrorAction Stop){
            $item=Get-Item -LiteralPath $current -Force -ErrorAction Stop
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('AcceptanceEntryReparsePoint: '+$current)}
        }
        $current=[IO.Path]::GetDirectoryName($current)
    }
    if($MustExist -and -not (Test-Path -LiteralPath $full -ErrorAction Stop)){throw ('AcceptanceEntryPathMissing: '+$full)}
    return $full
}

# Tokenize and parse an on-disk Valve data file without evaluating its text. Report the file and
# offset or field when its structure is invalid.
function Read-AcceptanceSteamVdf {
    param([string]$Path)
    $full=Assert-AcceptanceEntryPath $Path -MustExist
    $text=[Text.UTF8Encoding]::new($false,$true).GetString([IO.File]::ReadAllBytes($full))
    $tokens=[Collections.Generic.List[string]]::new();$offset=0
    $pattern='\G(?:\s+|//[^\r\n]*|"((?:\\[\\"]|[^"\\])*)"|([{}]))'
    while($offset -lt $text.Length){
        $match=[regex]::Match($text.Substring($offset),$pattern)
        if(-not $match.Success){throw ('AcceptanceSteamVdfSyntax: '+$full+' offset='+$offset)}
        if($match.Groups[1].Success){$tokens.Add('s'+$match.Groups[1].Value.Replace('\"','"').Replace('\\','\'))}
        elseif($match.Groups[2].Success){$tokens.Add($match.Groups[2].Value)}
        $offset+=$match.Length
    }
    # Consume one bounded VDF object from the shared token cursor, checking duplicate keys and
    # balanced delimiters at the current depth.
    function Read-AcceptanceVdfObject([string[]]$Tokens,[hashtable]$Cursor,[int]$Depth){
        if($Depth -gt 16){throw 'AcceptanceSteamVdfDepth'}
        $values=@{}
        while($Cursor.index -lt $Tokens.Count){
            $key=$Tokens[$Cursor.index];++$Cursor.index
            if($key -ceq '}'){if($Depth -eq 0){throw 'AcceptanceSteamVdfUnexpectedClose'};return $values}
            if(-not $key.StartsWith('s') -or $Cursor.index -ge $Tokens.Count){throw 'AcceptanceSteamVdfKey'}
            $key=$key.Substring(1);$value=$Tokens[$Cursor.index];++$Cursor.index
            if($values.ContainsKey($key)){throw ('AcceptanceSteamVdfDuplicateKey: '+$key)}
            if($value -ceq '{'){$values[$key]=Read-AcceptanceVdfObject $Tokens $Cursor ($Depth+1)}
            elseif($value.StartsWith('s')){$values[$key]=$value.Substring(1)}
            else{throw 'AcceptanceSteamVdfValue'}
        }
        if($Depth -ne 0){throw 'AcceptanceSteamVdfMissingClose'}
        return $values
    }
    return Read-AcceptanceVdfObject $tokens.ToArray() @{index=0} 0
}

# Read available per-user and machine Steam registrations and return unique validated roots.
# This read-only discovery does not start the client.
function Get-AcceptanceSteamRoot {
    $roots=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($registry in @('HKCU:\Software\Valve\Steam','HKLM:\SOFTWARE\WOW6432Node\Valve\Steam')){
        if(Test-Path -LiteralPath $registry -ErrorAction Stop){
            $settings=Get-ItemProperty -LiteralPath $registry -ErrorAction Stop
            foreach($property in @('SteamPath','InstallPath')){
                if($settings.PSObject.Properties.Name -contains $property -and $settings.$property){[void]$roots.Add((Assert-AcceptanceEntryPath $settings.$property -MustExist))}
            }
        }
    }
    return @($roots)
}

# Resolve app 613100 across registered libraries. Each reported directory must match the actual
# Steam manifest, app identifier and bounded install-directory name.
function Get-AcceptanceSteamGame {
    param([string[]]$SteamRoots)
    $libraries=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($steam in $SteamRoots){
        $vdf=Read-AcceptanceSteamVdf (Join-Path $steam 'steamapps/libraryfolders.vdf')
        if($vdf.Count -ne 1 -or -not $vdf.ContainsKey('libraryfolders') -or $vdf.libraryfolders -isnot [hashtable]){throw 'AcceptanceSteamLibraryShape'}
        foreach($key in $vdf.libraryfolders.Keys){
            if($key -notmatch '^\d+$'){continue}
            $library=$vdf.libraryfolders[$key]
            $path=if($library -is [string]){$library}elseif($library -is [hashtable] -and $library.ContainsKey('path')){$library.path}else{throw 'AcceptanceSteamLibraryPath'}
            [void]$libraries.Add((Assert-AcceptanceEntryPath $path -MustExist))
        }
    }
    $games=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($library in $libraries){
        $manifest=Join-Path $library 'steamapps/appmanifest_613100.acf'
        if(-not (Test-Path -LiteralPath $manifest -ErrorAction Stop)){continue}
        $state=(Read-AcceptanceSteamVdf $manifest).AppState
        if($state -isnot [hashtable] -or $state.appid -cne '613100' -or $state.installdir -isnot [string] -or $state.installdir -notmatch '^[^\\/:*?"<>|]+$' -or $state.installdir -match '[.\s]$' -or $state.installdir -cin @('.','..')){throw 'AcceptanceSteamManifestIdentity'}
        [void]$games.Add((Assert-AcceptanceEntryPath (Join-Path $library ('steamapps/common/'+$state.installdir)) -MustExist))
    }
    return @($games)
}

# Resolve prepared or explicit roots, Steam readiness and dependency identity. Require a fresh
# external transaction directory except when reopening the original one for Recovery.
function Resolve-AcceptanceLocation {
    param([string]$Action,[string]$ArtifactRoot,[string]$GameRoot,[string]$DependencyRoot,[object]$Prepared,[string]$EntryDirectory,[string]$RunPrefix='observation')
    if(-not $GameRoot){
        # An explicit environment selection has the same validation as an explicit
        # parameter. Otherwise enumerate all registered libraries, never pick first.
        if($env:HF1TW_GAME_ROOT){$GameRoot=$env:HF1TW_GAME_ROOT}
        else{$games=@(Get-AcceptanceSteamGame @(Get-AcceptanceSteamRoot));if($games.Count -ne 1){$causeError=[InvalidOperationException]::new('AcceptanceGameCandidateCount: '+$games.Count);$causeError.Data['candidates']=$games|ConvertTo-Json -Compress;throw $causeError};$GameRoot=$games[0]}
    }
    $game=Assert-AcceptanceEntryPath $GameRoot -MustExist
    if([IO.Path]::GetFileName([IO.Path]::GetDirectoryName($game)) -ine 'common'){throw 'AcceptanceSteamGameLayout'}
    $manifest=Join-Path ([IO.Path]::GetFullPath((Join-Path $game '../..'))) 'appmanifest_613100.acf'
    $state=(Read-AcceptanceSteamVdf $manifest).AppState
    if($state -isnot [hashtable] -or $state.appid -cne '613100' -or $state.installdir -cne [IO.Path]::GetFileName($game) -or $state.buildid -notmatch '^\d+$'){throw 'AcceptanceSteamManifestNotReadyOrMismatch'}
    # Only the persistent Recovery controller owns a bounded ready-state wait.
    # Path/app identity is still mandatory before loading any control files.
    if($state.StateFlags -notmatch '^[0-9]+$'){throw ('Unknown Steam StateFlags in '+$manifest)}
    $busy=$state.StateFlags -cne '4' -or ($state.ContainsKey('TargetBuildID') -and $state.TargetBuildID -cne '0' -and $state.TargetBuildID -cne $state.buildid) -or (Test-Path -LiteralPath (Join-Path ([IO.Path]::GetDirectoryName($manifest)) 'downloading/613100') -ErrorAction Stop)
    if($busy -and -not ($Action -ceq 'Recovery')){throw 'AcceptanceSteamManifestNotReadyOrMismatch'}
    [void](Assert-AcceptanceEntryPath (Join-Path $game 'HouseFlipper.exe') -MustExist)
    if(-not $DependencyRoot){
        $candidates=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach($path in @($env:HF1TW_DEPENDENCY_ROOT,$(if($Prepared.dependency){[IO.Path]::GetFullPath((Join-Path $EntryDirectory $Prepared.dependency))}))){if($path){[void]$candidates.Add((Assert-AcceptanceEntryPath $path -MustExist))}}
        if($candidates.Count -ne 1){$causeError=[InvalidOperationException]::new('AcceptanceDependencyCandidateCount: '+$candidates.Count);$causeError.Data['candidates']=@($candidates)|ConvertTo-Json -Compress;throw $causeError}
        $DependencyRoot=@($candidates)[0]
    }
    $dependency=Assert-AcceptanceEntryPath $DependencyRoot -MustExist
    $loader=Assert-AcceptanceEntryPath (Join-Path $dependency 'BepInEx_win_x64_5.4.23.6.zip') -MustExist
    if((Get-FileHash -LiteralPath $loader -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant() -cne '6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755'){throw 'AcceptanceDependencyLoaderIdentity'}
    if(-not $ArtifactRoot){
        if($Action -ceq 'Recovery'){throw 'AcceptanceRecoveryOriginalRunRootRequired'}
        $ArtifactRoot=Join-Path ([IO.Path]::GetFullPath((Join-Path $EntryDirectory $Prepared.artifacts))) ('runs/'+$RunPrefix+'-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')+'-'+[Guid]::NewGuid().ToString('N'))
    }
    $run=Assert-AcceptanceEntryPath $ArtifactRoot
    $source=[IO.Path]::GetFullPath((Join-Path $EntryDirectory $Prepared.source))
    $protected=@($game,$dependency,$source)
    for($i=0;$i -lt $protected.Count;$i++){
        $left=$protected[$i].TrimEnd('\','/')
        foreach($right in @($run)+@($protected|Select-Object -Skip ($i+1))){$right=$right.TrimEnd('\','/');if($left -ieq $right -or $left.StartsWith($right+'\',[StringComparison]::OrdinalIgnoreCase) -or $right.StartsWith($left+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('AcceptanceProtectedRootOverlap: '+$left+' | '+$right)}}
    }
    $ancestor=$run
    while($ancestor){if(Test-Path -LiteralPath (Join-Path $ancestor '.git') -ErrorAction Stop){throw 'AcceptanceRunRootInsideRepository'};$ancestor=[IO.Path]::GetDirectoryName($ancestor)}
    if($Action -cne 'Recovery' -and (Test-Path -LiteralPath $run -ErrorAction Stop)){throw 'TranslationRunRootAlreadyExists'}
    if($Action -ceq 'Recovery'){[void](Assert-AcceptanceEntryPath $run -MustExist)}
    return [pscustomobject]@{game=$game;dependency=$dependency;run=$run}
}

# Report only an established location. A broken output stream must not redirect the
# transaction or replace its failure. Before extraction no shared logger is available.
function Write-AcceptanceLocation {
    param([string]$Message)
    try { Write-Information $Message -InformationAction Continue }
    catch {
        $noticeError=$_
        try { [Console]::Error.WriteLine($Message + [Environment]::NewLine + $noticeError.Exception.ToString() + [Environment]::NewLine + $noticeError.ScriptStackTrace) }
        catch { $script:AcceptanceLocationOutputErrors=@($noticeError,$_) }
    }
}

$establishedRun=$null
try{
    $entryPreparationWatch=[Diagnostics.Stopwatch]::StartNew()
    Write-Information '[Phase/start] EntryIdentityAndExtraction; kind=Automatic' -InformationAction Continue
    # Validate the delivered script's canonical bytes before interpreting embedded materials.
    # The original hash-bound entry also identifies subsequent Recovery.
    $entryBytes=[IO.File]::ReadAllBytes($PSCommandPath)
    $entryText=[Text.Encoding]::ASCII.GetString($entryBytes)
    $canonical=$entryText.Replace(("`$entryBodySha256 = '"+$entryBodySha256+"'"),("`$entryBodySha256 = '"+('0'*64)+"'"))
    if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::ASCII.GetBytes($canonical))).ToLowerInvariant() -cne $entryBodySha256){throw 'AcceptanceEntryBodyChangedRequiresRevalidation'}
    $identityBytes=[Convert]::FromBase64String('__IDENTITY_BASE64__')
    $identity=[Text.UTF8Encoding]::new($false,$true).GetString($identityBytes)|ConvertFrom-Json
    if($identity.schema -cne 'HF1TW.Acceptance/1'){throw 'Unknown engineering transaction'}
    if($Action -ceq 'Test' -and (-not $AuthorizeTemporaryInstallAndRestore -or -not $SafeTestSaveConfirmed -or -not $AuthorizePlayerPreferenceResetAndRestore)){throw 'Missing installation, preference or safe-save authorization'}
    if($Action -ceq 'Recovery' -and $AuthorizeRecoveryRemoval -and -not $AuthorizePlayerPreferenceResetAndRestore){throw 'Missing preference restoration authorization'}
    $prepared=[Text.UTF8Encoding]::new($false,$true).GetString([Convert]::FromBase64String('__PREPARED_PATHS_BASE64__'))|ConvertFrom-Json
    $paths=Resolve-AcceptanceLocation $Action $ArtifactRoot $GameRoot $DependencyRoot $prepared $PSScriptRoot
    $ArtifactRoot=$paths.run;$GameRoot=$paths.game;$DependencyRoot=$paths.dependency
    $root=[IO.Path]::GetFullPath($ArtifactRoot).TrimEnd('\','/')
    foreach($protected in @($GameRoot,$DependencyRoot)){$path=[IO.Path]::GetFullPath($protected).TrimEnd('\','/');if($root -ieq $path -or $root.StartsWith($path+'\',[StringComparison]::OrdinalIgnoreCase) -or $path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'TranslationArtifactBoundary'}}
    $ancestor=$root
    while($ancestor){if(Test-Path -LiteralPath (Join-Path $ancestor '.git')){throw 'TranslationArtifactInsideRepository'};$item=Get-Item -LiteralPath $ancestor -ErrorAction SilentlyContinue;if($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'TranslationArtifactReparsePoint'};$ancestor=[IO.Path]::GetDirectoryName($ancestor)}
    # Fresh operations exclusively create their own extracted inputs. Recovery reopens the
    # original journal and checks existing bytes instead of re-creating them.
    if($Action -ceq 'Recovery'){
        $establishedRun=$root
        Write-AcceptanceLocation ('Recovery RunRoot: '+$root)
    }else{
        if(Test-Path -LiteralPath $root){throw 'TranslationRunRootAlreadyExists'}
        $payload=[Convert]::FromBase64String('__ARCHIVE_BASE64__')
        if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($payload)).ToLowerInvariant() -cne '__ARCHIVE_SHA__'){throw 'TranslationEntryPayloadSha'}
        [void][IO.Directory]::CreateDirectory($root)
        $establishedRun=$root
        Write-AcceptanceLocation ('RunRoot: '+$root)
        [IO.File]::WriteAllBytes((Join-Path $root 'control.json'),$identityBytes)
        $stream=[IO.MemoryStream]::new($payload,$false);$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read)
        try{
            $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach($entry in $zip.Entries){
                $expected=@($identity.files|Where-Object path -ceq $entry.FullName)
                if($expected.Count -ne 1 -or -not $seen.Add($entry.FullName) -or $entry.FullName -match '(^|/)\.\.?(/|$)|[:\\]' -or [IO.Path]::IsPathRooted($entry.FullName)){throw 'TranslationEntryZipPath'}
                $target=[IO.Path]::GetFullPath((Join-Path $root ('package/'+$entry.FullName)))
                if(-not $target.StartsWith($root+'\package\',[StringComparison]::OrdinalIgnoreCase)){throw 'TranslationEntryZipEscape'}
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
                $inputStream=$entry.Open();$outputStream=[IO.File]::Open($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                try{$inputStream.CopyTo($outputStream)}finally{$inputStream.Dispose();$outputStream.Dispose()}
                if((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected[0].sha256){throw 'TranslationEntryFileSha'}
            }
            if($seen.Count -ne $identity.files.Count){throw 'TranslationEntryZipSet'}
        }finally{$zip.Dispose();$stream.Dispose()}
    }
    if((Get-FileHash -LiteralPath (Join-Path $root 'control.json') -Algorithm SHA256).Hash.ToLowerInvariant() -cne '__IDENTITY_SHA__'){throw 'TranslationEntryIdentitySha'}
    $controller=Join-Path $root 'package/scripts/TranslationRuntimeTest.ps1'
    $expected=@($identity.files|Where-Object path -ceq 'scripts/TranslationRuntimeTest.ps1')
    if($expected.Count -ne 1 -or (Get-FileHash -LiteralPath $controller -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected[0].sha256){throw 'TranslationEntryControllerSha'}
    # Recheck the extracted controller and every reachable source immediately before calling it,
    # including when reopening an older transaction for Recovery.
    foreach($file in $identity.files){
        $target=[IO.Path]::GetFullPath((Join-Path $root ('package/'+$file.path)))
        if(-not $target.StartsWith($root+'\package\',[StringComparison]::OrdinalIgnoreCase)){throw 'TranslationRecoveryPath'}
        $current=$target
        while($current -and $current.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){$item=Get-Item -LiteralPath $current -ErrorAction Stop;if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'TranslationRecoveryReparsePoint'};$current=[IO.Path]::GetDirectoryName($current)}
        if((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256){throw 'TranslationRecoveryFileSha'}
    }
    $arguments=@{Action=$Action;RunRoot=$root;GameRoot=$GameRoot;DependencyRoot=$DependencyRoot;IdentitySha256='__IDENTITY_SHA__';EntryPath=$PSCommandPath}
    if($AuthorizeTemporaryInstallAndRestore){$arguments.AuthorizeTemporaryInstallAndRestore=$true}
    if($AuthorizeRecoveryRemoval){$arguments.AuthorizeRecoveryRemoval=$true}
    if($SafeTestSaveConfirmed){$arguments.SafeTestSaveConfirmed=$true}
    if($AuthorizePlayerPreferenceResetAndRestore){$arguments.AuthorizePlayerPreferenceResetAndRestore=$true}
    $global:LASTEXITCODE=0
    Write-Information ('[Phase/end] EntryIdentityAndExtraction; elapsedSeconds='+[Math]::Round($entryPreparationWatch.Elapsed.TotalSeconds,3)) -InformationAction Continue
    & $controller @arguments
    if($LASTEXITCODE -and $LASTEXITCODE -ne 0){exit $LASTEXITCODE}
}catch{
    # Before authenticated extraction the shared formatter is not available.
    # Preserve the actual ErrorRecord and full exception on the caller's stderr.
    $primary=$_
    if($establishedRun){
        Write-AcceptanceLocation ('Entry preparation failed. Retain original RunRoot: '+$establishedRun)
    }else{
        Write-AcceptanceLocation 'No transaction RunRoot was created or reopened.'
    }
    [Console]::Error.WriteLine(($primary|Format-List * -Force|Out-String -Width 4096)+"`n"+$primary.Exception.ToString()+"`n"+$primary.ScriptStackTrace+"`n"+$primary.InvocationInfo.PositionMessage)
    try{[Console]::Error.WriteLine([Management.Automation.PSSerializer]::Serialize($primary,100))}
    catch{[Console]::Error.WriteLine('AcceptanceEntryErrorSerializationFailed: '+$_.Exception.ToString()+"`n"+$_.ScriptStackTrace)}
    exit 2
}
