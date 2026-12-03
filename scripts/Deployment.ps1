. (Join-Path $PSScriptRoot 'Common.ps1')
$script:ModuleOwner = 'tw.sunny.hf1.taiwanchinese'
$script:ReceiptRelative = 'BepInEx/plugins/HF1TW/ownership.json'
$script:ModuleDestinations = @('HF1TW.Plugin.dll','HF1TW.Core.dll','HF1TW.Compatibility.dll','HF1TW.Plugin.pdb','HF1TW.Core.pdb','HF1TW.Compatibility.pdb','zh-TW.json') |
    ForEach-Object { 'BepInEx/plugins/HF1TW/'+$_ }

. (Join-Path $PSScriptRoot 'TranslationDeployment.ps1')
. (Join-Path $PSScriptRoot 'player/HostChecks.ps1')

# Create one phase's observation state for the specified host and package. Its owner must close
# the scope before the manual game session or after a failed operation.
function Open-DeploymentValidationScope {
    param([string]$GameRoot,[string]$PackageRoot,[string]$Stage)
    if(-not ('HF1TW.DeploymentIdentity' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'Deployment.Identity.cs')}
    [pscustomobject]@{GameRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($GameRoot));PackageRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PackageRoot));Stage=$Stage;Active=$true;ManifestSha256=$null;Package=$null;Files=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase);Hashes=[Collections.Generic.List[object]]::new();Invalidations=[Collections.Generic.List[string]]::new()}
}

# Dispose invalidated read handles and forget their file identities. A Steam transition
# invalidates only host-side observations while unrelated package inputs may remain reusable.
function Clear-DeploymentReadLease {
    param([object]$ValidationScope,[string]$Reason,[switch]$GameOnly)
    if($null -eq $ValidationScope){return}
    $ValidationScope.Invalidations.Add($Reason)
    $firstFailure=$null
    foreach($entry in @($ValidationScope.Files.Values)){
        if($GameOnly -and -not $entry.path.StartsWith($ValidationScope.GameRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){continue}
        try{$entry.stream.Dispose()}catch{Write-HfFailure $_ 'DeploymentValidationScope.Dispose';if($null -eq $firstFailure){$firstFailure=$_}}
        if($entry.path.StartsWith($ValidationScope.PackageRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){$ValidationScope.Package=$null}
        [void]$ValidationScope.Files.Remove($entry.path)
    }
    if(-not $GameOnly){$ValidationScope.Package=$null}
    $ValidationScope.ManifestSha256=$null
    if($null -ne $firstFailure){throw $firstFailure}
}

# Release remaining handles and expire the scope, including when cleanup itself encounters an
# error.
function Close-DeploymentValidationScope {
    param([object]$ValidationScope)
    if($null -ne $ValidationScope){try{Clear-DeploymentReadLease $ValidationScope 'ScopeClosed'}finally{$ValidationScope.Active=$false}}
}

# Open a local file without write/delete sharing. Return the cached entry only when the reopened
# path still names the same file and its original handle remains open.
function Open-DeploymentValidationFile {
    param([string]$Path,[object]$ValidationScope)
    if(-not $ValidationScope.Active){throw 'DeploymentValidationScopeExpired'}
    $full=[IO.Path]::GetFullPath($Path)
    Assert-NoReparsePath $full
    $stream=[IO.File]::Open($full,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $identity=[HF1TW.DeploymentIdentity]::Read($stream)
        if($ValidationScope.Files.ContainsKey($full)){
            $entry=$ValidationScope.Files[$full]
            if($entry.stream.SafeFileHandle.IsClosed -or $entry.identity -cne $identity){throw ('DeploymentValidationFileReplaced:'+ $full)}
            return $entry
        }
        $entry=[pscustomobject]@{path=$full;identity=$identity;stream=$stream;sha256=$null}
        $ValidationScope.Files.Add($full,$entry);$stream=$null
        return $entry
    }finally{if($null -ne $stream){$stream.Dispose()}}
}

# Read a file's SHA-256 once per valid lease and record its size and elapsed time. Outside a
# scope, take a fresh observation on each call.
function Get-DeploymentSha256 {
    param([string]$Path,[object]$ValidationScope)
    if($null -eq $ValidationScope){return Get-Sha256 $Path}
    $entry=Open-DeploymentValidationFile $Path $ValidationScope
    if($null -eq $entry.sha256){
        $watch=[Diagnostics.Stopwatch]::StartNew()
        if($entry.stream.Length -ge 8388608){Write-Information ('[SHA256] '+$ValidationScope.Stage+' '+$entry.path) -InformationAction Continue}
        $entry.sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($entry.stream)).ToLowerInvariant()
        $ValidationScope.Hashes.Add([pscustomobject]@{path=$entry.path;identity=$entry.identity;bytes=$entry.stream.Length;elapsedMs=$watch.Elapsed.TotalMilliseconds})
    }
    return $entry.sha256
}

# Act on the exact candidate-only file observed before restoration to absence.
# This operation is used only after authorization and original transaction checks.
function Invoke-VerifiedDestinationRemoval {
    param([string]$Path,[string]$Identity,[string]$Sha256)
    Assert-NoReparsePath $Path
    [HF1TW.DeploymentIdentity]::DeleteVerified($Path,$Identity,$Sha256)
}

# Reject remote and redirected ancestors before accessing a protected input or destination.
# Missing leaf components may be created later under the checked root.
function Assert-NoReparsePath {
    param([string]$Path)
    $taskFull = [IO.Path]::GetFullPath($Path)
    if ($taskFull.StartsWith('\\')) { throw "A local volume is required: path=$taskFull" }
    $taskCurrent = $taskFull
    while ($taskCurrent) {
        # Native metadata avoids repeated provider initialization on each
        # ancestor. Absence is expected for prospective destinations; an access
        # failure is retained as a real error, not interpreted as absence.
        try { $attributes=[IO.File]::GetAttributes($taskCurrent) }
        catch [IO.FileNotFoundException],[IO.DirectoryNotFoundException] { $attributes=$null }
        if ($null -ne $attributes -and ($attributes -band [IO.FileAttributes]::ReparsePoint)) { throw ("DeploymentReparsePoint: "+$taskCurrent) }
        $taskParent = [IO.Path]::GetDirectoryName($taskCurrent)
        if ($taskParent -eq $taskCurrent) { break }
        $taskCurrent = $taskParent
    }
}

# Resolve a bounded relative entry, rejecting traversal, device names and alternate data
# streams. Return the canonical path only after inspecting its ancestors.
function Resolve-SafeDestination {
    param([string]$Root,[string]$Relative)
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative -match '[:*?"<>|]' -or [string]::IsNullOrWhiteSpace($Relative)) { throw "Invalid relative destination: root=$Root entry=$Relative" }
    foreach ($taskPart in ($Relative -split '[/\\]')) {
        if ($taskPart -in @('','.','..') -or $taskPart -match '[.\s]$' -or $taskPart -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') { throw "Unsafe destination component: path=$Relative component=$taskPart" }
    }
    $taskBase = [IO.Path]::GetFullPath($Root).TrimEnd('\','/')
    $taskFull = [IO.Path]::GetFullPath((Join-Path $taskBase $Relative))
    if (-not $taskFull.StartsWith($taskBase + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw "Destination escaped its root: root=$taskBase path=$taskFull" }
    Assert-NoReparsePath $taskFull
    return $taskFull
}

# Capture Steam app identity, process and update state and the current protected game files.
# Skip content leases while busy and invalidate the prior phase on manifest drift.
function Read-GameObservation {
    param([string]$GameRoot,[object]$ValidationScope)
    Assert-NoReparsePath $GameRoot
    if (-not (Test-Path -LiteralPath (Join-Path $GameRoot 'HouseFlipper.exe') -PathType Leaf)) { throw "Game executable is missing: directory=$GameRoot expected=HouseFlipper.exe" }
    $taskProcesses = @(Get-Process -ErrorAction Stop | Where-Object {$_.ProcessName -match '^(HouseFlipper|HouseFlipper\.exe)$'})
    $taskManifest = Join-Path ([IO.Path]::GetFullPath((Join-Path $GameRoot '../..'))) 'appmanifest_613100.acf'
    Assert-NoReparsePath $taskManifest
    # Decode and hash the same short-lived byte snapshot. Never hold the Steam file open across observations.
    if ($null -ne $ValidationScope -and (-not $ValidationScope.Active -or $ValidationScope.GameRoot -ine [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($GameRoot)))) { throw 'DeploymentValidationGameScopeMismatch' }
    $taskManifestBytes = [IO.File]::ReadAllBytes($taskManifest)
    $taskManifestHash=Get-ByteSha256 $taskManifestBytes
    # Invalidate even when the replacement bytes cannot identify the app or
    # install directory. A rejected observation must not keep the old leases.
    if ($null -ne $ValidationScope -and $ValidationScope.ManifestSha256 -and $ValidationScope.ManifestSha256 -cne $taskManifestHash) {
        Clear-DeploymentReadLease $ValidationScope ("SteamManifestChanged: prior="+$ValidationScope.ManifestSha256+" observed="+$taskManifestHash) -GameOnly
    }
    $taskManifestText = [Text.UTF8Encoding]::new($false,$true).GetString($taskManifestBytes)
    $taskApp = [regex]::Match($taskManifestText,'"appid"\s+"(\d+)"').Groups[1].Value
    $taskState = Read-HfSteamCounter $taskManifestText 'StateFlags' $taskManifest
    $taskBuild = [regex]::Match($taskManifestText,'"buildid"\s+"(\d+)"').Groups[1].Value
    $taskTargetBuild = Read-HfSteamCounter $taskManifestText 'TargetBuildID' $taskManifest
    $taskInstallDir = [regex]::Match($taskManifestText,'"installdir"\s+"([^"]+)"').Groups[1].Value
    if ($taskApp -cne '613100' -or $taskInstallDir -ine [IO.Path]::GetFileName($GameRoot.TrimEnd('\','/'))) {
        throw ("SteamManifestIdentity: path=$taskManifest expectedApp=613100 observedApp=$taskApp expectedRoot=$GameRoot observedInstallDir=$taskInstallDir")
    }
    # Take a fresh baseline for this transaction. Updates invalidate the observation.
    $protectedFiles=@('HouseFlipper_Data/resources.assets','HouseFlipper_Data/Managed/Assembly-CSharp.dll','HouseFlipper_Data/Managed/Assembly-CSharp-firstpass.dll')
    $taskDownloading = Join-Path ([IO.Path]::GetDirectoryName($taskManifest)) 'downloading/613100'
    $downloadActive=Test-Path -LiteralPath $taskDownloading -ErrorAction Stop
    if($null -eq $taskState -or -not $taskBuild){throw ("Steam state unknown: StateFlags='$taskState' buildid='$taskBuild' manifest=$taskManifest")}
    $pendingBytes=@(Get-HfSteamTransfer $taskManifestText $taskManifest)
    $taskUpdating=$taskState -ne '4' -or ($taskTargetBuild -and $taskTargetBuild -ne '0' -and $taskTargetBuild -ne $taskBuild) -or $downloadActive -or $pendingBytes.Count -gt 0
    if($null -ne $ValidationScope){
        if ($taskProcesses.Count -or $taskUpdating) {
            Clear-DeploymentReadLease $ValidationScope ("ProcessOrSteamBoundary: running="+$taskProcesses.Count+" updating="+$taskUpdating+" observedSteam="+$taskManifestHash) -GameOnly
        }
        $ValidationScope.ManifestSha256=$taskManifestHash
    }
    if ($taskProcesses.Count -or $taskUpdating) {
        return [pscustomobject]@{GameRoot=[IO.Path]::GetFullPath($GameRoot);ObservedUtc=[DateTime]::UtcNow.ToString('o');Running=($taskProcesses.Count -gt 0);Updating=$taskUpdating;BuildId=$taskBuild;AppId=$taskApp;StateFlags=$taskState;Downloading=$downloadActive;TargetBuildId=$taskTargetBuild;ManifestSha256=$taskManifestHash;Hashes=[ordered]@{};BaselineAvailable=$false;Safety='PointInTimeOnly'}
    }
    $taskHashes = [ordered]@{}
    foreach ($taskRelative in $protectedFiles) { $taskHashes[$taskRelative] = Get-DeploymentSha256 (Resolve-SafeDestination $GameRoot $taskRelative) $ValidationScope }
    [pscustomobject]@{GameRoot=[IO.Path]::GetFullPath($GameRoot);ObservedUtc=[DateTime]::UtcNow.ToString('o');Running=($taskProcesses.Count -gt 0);Updating=$taskUpdating;BuildId=$taskBuild;AppId=$taskApp;StateFlags=$taskState;Downloading=$downloadActive;TargetBuildId=$taskTargetBuild;ManifestSha256=$taskManifestHash;Hashes=$taskHashes;BaselineAvailable=$true;Safety='PointInTimeOnly'}
}

# Verify module ownership, exact destinations, payload bytes and the distributed loader archive.
# Reuse the manifest only while all input identities remain bound to this scope.
function Read-Package {
    param([string]$PackageRoot,[object]$ValidationScope)
    Assert-NoReparsePath $PackageRoot
    if($null -ne $ValidationScope){
        if(-not $ValidationScope.Active -or $ValidationScope.PackageRoot -ine [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PackageRoot))){throw 'DeploymentValidationPackageScopeMismatch'}
        if($null -ne $ValidationScope.Package){
            foreach($entry in @($ValidationScope.Files.Values)){if($entry.path.StartsWith($ValidationScope.PackageRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){[void](Open-DeploymentValidationFile $entry.path $ValidationScope)}}
            [void](Open-DeploymentValidationFile $script:LoaderZip $ValidationScope)
            return $ValidationScope.Package
        }
        foreach($file in Get-ChildItem -LiteralPath $PackageRoot -Recurse -File){[void](Open-DeploymentValidationFile $file.FullName $ValidationScope)}
        [void](Open-DeploymentValidationFile $script:LoaderZip $ValidationScope)
    }
    $taskManifestPath = Resolve-SafeDestination $PackageRoot 'manifest.json'
    $taskManifest=Read-HfStrictJson $taskManifestPath
    if ($taskManifest.schema -cne 'HF1TW.Package/3' -or $taskManifest.owner -cne $script:ModuleOwner) { throw ('Package identity mismatch: '+$taskManifestPath) }
    $taskDestinations=@(Get-PackageDestination $taskManifest)
    if (@($taskManifest.moduleFiles).Count -ne $taskDestinations.Count) { throw "Module file count mismatch: manifest=$taskManifestPath expected=$($taskDestinations.Count) observed=$(@($taskManifest.moduleFiles).Count)" }
    $taskSeen = @{}
    foreach ($taskFile in $taskManifest.moduleFiles) {
        if ($taskFile.destination -cnotin $taskDestinations -or $taskSeen.ContainsKey($taskFile.destination)) { throw "Unknown or duplicate destination: manifest=$taskManifestPath destination=$($taskFile.destination)" }
        $taskSeen[$taskFile.destination] = $true
        $taskSource = Resolve-SafeDestination $PackageRoot $taskFile.source
        if ($taskFile.source -cne ('module/'+[IO.Path]::GetFileName($taskFile.destination)) -or (Get-DeploymentSha256 $taskSource $ValidationScope) -cne $taskFile.sha256) { throw "Module source identity mismatch: path=$taskSource expected=$($taskFile.sha256)" }
    }
    if ($taskManifest.loaderArchiveSha256 -cne '6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755' -or (Get-FileHash -LiteralPath $script:LoaderZip -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskManifest.loaderArchiveSha256) { throw "Loader archive identity mismatch: path=$script:LoaderZip manifest=$($taskManifest.loaderArchiveSha256)" }
    $taskLoaderSeen = @{}
    foreach ($taskFile in $taskManifest.sharedLoaderFiles) {
        if ($taskFile.destination -cne $taskFile.archiveEntry -or $taskFile.destination -notmatch '^(BepInEx/core/[A-Za-z0-9.]+\.dll|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$' -or $taskLoaderSeen.ContainsKey($taskFile.destination)) { throw "Unexpected or repeated loader destination: source=$($taskFile.archiveEntry) destination=$($taskFile.destination)" }
        $taskLoaderSeen[$taskFile.destination] = $true
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $taskArchive=[IO.Compression.ZipFile]::OpenRead($script:LoaderZip)
    try {
        $taskEntries=@($taskArchive.Entries | Where-Object {$_.FullName -match '^(BepInEx/core/[A-Za-z0-9.]+\.dll|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$'})
        if($taskEntries.Count -ne $taskLoaderSeen.Count){throw "Loader member count mismatch: archive=$script:LoaderZip archiveCount=$($taskEntries.Count) manifestCount=$($taskLoaderSeen.Count)"}
        foreach($taskEntry in $taskEntries) {
            $taskExpected=@($taskManifest.sharedLoaderFiles | Where-Object {$_.archiveEntry -ceq $taskEntry.FullName})
            if($taskExpected.Count -ne 1){throw "Loader member is missing or duplicated: entry=$($taskEntry.FullName) matches=$($taskExpected.Count)"}
            $taskSha=[Security.Cryptography.SHA256]::Create();$taskStream=$taskEntry.Open()
            try{$taskHash=[BitConverter]::ToString($taskSha.ComputeHash($taskStream)).Replace('-','').ToLowerInvariant()}finally{$taskStream.Dispose();$taskSha.Dispose()}
            if($taskHash -cne $taskExpected[0].sha256){throw "Loader member digest mismatch: entry=$($taskEntry.FullName) expected=$($taskExpected[0].sha256) observed=$taskHash"}
        }
    }finally{$taskArchive.Dispose()}
    $result=[pscustomobject]@{Root=[IO.Path]::GetFullPath($PackageRoot);Manifest=$taskManifest;ManifestSha256=(Get-FileHash -LiteralPath $taskManifestPath -Algorithm SHA256).Hash.ToLowerInvariant()}
    if($null -ne $ValidationScope){$ValidationScope.Package=$result}
    return $result
}
