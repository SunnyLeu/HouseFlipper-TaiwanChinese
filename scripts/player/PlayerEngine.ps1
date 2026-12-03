# Windows PowerShell 5.1. Player tools are independent of engineering controllers.
Set-StrictMode -Version 2
. (Join-Path $PSScriptRoot 'HostChecks.ps1')
# This process owns the short-lived guard set and its measured content reads. The guard set must
# be closed before returning control to the player.
$script:PGuards=@{}
# A borrowed loader can legitimately omit its release marker. Recheck this absence
# alongside the held file identities until the transaction ends.
$script:absentLoaderMarker=$null
$script:PHashReads=New-Object 'Collections.Generic.List[object]'
# These stable product destinations bound repair and removal. A receipt supplies identities for
# these files and cannot introduce a new writable path.
$script:PModule='BepInEx/plugins/HF1TW/'
$script:PConfig='BepInEx/config/tw.sunny.hf1.taiwanchinese.cfg'
$script:PReceipt=$script:PModule+'ownership.json'

# Return the full local path after inspecting each existing ancestor without following reparse points. Prospective destinations may be absent.
function Assert-PlayerPath([string]$Path) {
    $full=[IO.Path]::GetFullPath($Path)
    if($full.StartsWith('\\')){throw ('PlayerNetworkPath:'+ $full)}
    $part=$full
    while($part){
        $attributes=[HF1TW.Player.NativeFile]::Attributes($part)
        if($attributes -ne -1 -and ($attributes -band 1024) -ne 0){throw ('PlayerReparsePoint:'+ $part)}
        $next=[IO.Path]::GetDirectoryName($part);if($part -eq $next){break};$part=$next
    }
    return $full
}
# Resolve a relative manifest entry beneath its owning directory. Reject alternate spellings, reserved components and escapes before accessing the result.
function Resolve-PlayerPath([string]$Root,[string]$Relative) {
    if($Relative -cnotmatch '^[A-Za-z0-9_. /-]+$' -or $Relative.Contains('\')){throw ('PlayerRelativePath:'+ $Relative)}
    foreach($part in $Relative.Split('/')){if($part -in @('','.','..') -or $part -match '[. ]$|^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)'){throw ('PlayerPathSegment:'+ $Relative)}}
    $base=[IO.Path]::GetFullPath($Root).TrimEnd('\','/')
    $full=[IO.Path]::GetFullPath((Join-Path $base $Relative))
    if(-not $full.StartsWith($base+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('PlayerPathEscape:'+ $full)}
    [void](Assert-PlayerPath $full)
    # Case drift on fixed owned names is a conflict, even on a case-insensitive disk.
    $cursor=$base
    foreach($part in $Relative.Split('/')){if([IO.Directory]::Exists($cursor)){$found=@(Get-ChildItem -LiteralPath $cursor -Force | Where-Object {$_.Name -ieq $part});if($found.Count -and $found[0].Name -cne $part){throw ('PlayerPathCase:'+ $full)}};$cursor=Join-Path $cursor $part}
    return $full
}
# Hash a local file through a validated read handle. A caller binding a locator publication
# can also capture that handle's volume/file index without a second open or content read.
function Get-PlayerHash([string]$Path,$Identity=$null,$Length=$null) {
    [void](Assert-PlayerPath $Path)
    $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $fileId=[HF1TW.Player.NativeFile]::Identity($stream)
        if($null -ne $Identity){$Identity.Value=$fileId}
        if($null -ne $Length){$Length.Value=$stream.Length}
        $sha=[Security.Cryptography.SHA256]::Create()
        try{return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
    }finally{$stream.Dispose()}
}
# Observe a transaction destination as either exact regular-file bytes or confirmed absence.
# Inaccessible paths, directories and links are errors, never evidence that a file disappeared.
function Get-PlayerDestinationDigest([string]$Path,$Identity=$null) {
    [void](Assert-PlayerPath $Path)
    $attributes=[HF1TW.Player.NativeFile]::Attributes($Path)
    if($attributes -eq -1){
        # A non-directory ancestor can also yield ERROR_PATH_NOT_FOUND. It is
        # conflicting filesystem state, not an available slot for restoration.
        $parent=[IO.Path]::GetDirectoryName($Path)
        while($parent){
            $ancestor=[HF1TW.Player.NativeFile]::Attributes($parent)
            if($ancestor -ne -1){
                if(($ancestor -band 16) -eq 0){throw [IO.IOException]::new("PlayerExpectedParentDirectory: $Path parent=$parent attributes=$ancestor")}
                break
            }
            $parent=[IO.Path]::GetDirectoryName($parent)
        }
        if($null -ne $Identity){$Identity.Value=$null}
        return $null
    }
    if(($attributes -band 16) -ne 0){throw [IO.IOException]::new("PlayerExpectedRegularFile: $Path attributes=$attributes")}
    return Get-PlayerHash $Path $Identity
}
# Hash a captured image so its identity and its decoded contents refer to the same read.
function Get-PlayerByteHash([byte[]]$Bytes) {
    $sha=[Security.Cryptography.SHA256]::Create();try{return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
}
# Hash the UTF-8 encoding without a BOM for installation identifiers and observed text.
function Get-PlayerTextHash([string]$Text) {
    return Get-PlayerByteHash ([Text.Encoding]::UTF8.GetBytes($Text))
}
# Both distributed removal entries and the packager use this release's policy identity.
function Get-PlayerRemovalPolicyDigest {
    return 'a7ef1bf8d616a193dc330e58460d18302a92e265928885ee750a836c6321347b'
}
# Inspect the complete exception chain to distinguish actual access denial from other file or validation failures.
function Test-PlayerPermissionFailure($Record) {
    $causeError=$Record.Exception
    while($null -ne $causeError){
        if($causeError -is [UnauthorizedAccessException] -or $causeError -is [Security.SecurityException] -or ($causeError -is [ComponentModel.Win32Exception] -and $causeError.NativeErrorCode -in @(5,1314)) -or $causeError.HResult -eq -2147024891){return $true}
        $causeError=$causeError.InnerException
    }
    return $false
}
# Probe the required directory and file rights before the first write. Keep the current affected path available for the failure report.
function Test-PlayerInstallAccess($Context,$Paths) {
    foreach($path in $Paths){
        $Context.affectedPath=$path;[void](Assert-PlayerPath $path)
        $parent=[IO.Path]::GetDirectoryName($path);$missing=$false
        while([HF1TW.Player.NativeFile]::Attributes($parent) -eq -1){$missing=$true;$parent=[IO.Path]::GetDirectoryName($parent)}
        [void](Assert-PlayerPath $parent);[HF1TW.Player.NativeFile]::ProbeDirectory($parent,$missing)
        if([HF1TW.Player.NativeFile]::Attributes($path) -ne -1){[void][HF1TW.Player.NativeFile]::ListedFile($Context.game.root,$path.Substring($Context.game.root.Length+1).Replace('\','/'),$false)}
    }
}
# Validate the closed removal list and module identity. An optional persistent locator can select a verified Steam installation but grants no deletion authority.
function Read-PlayerRemovalPolicy($Context) {
    $identity=Read-PlayerJson (Resolve-PlayerPath $Context.bundle 'tools/module-identity.json')
    Assert-PlayerObjectShape $identity @('schema','id','name','version','source','sourceSha256')
    if($identity.schema -cne 'HF1TW.ModuleIdentity/1' -or $identity.id -cne 'tw.sunny.hf1.taiwanchinese' -or $identity.version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$'){throw 'PlayerModuleIdentity'}
    $Context.release=$identity
    $policyPath=Resolve-PlayerPath $Context.bundle 'tools/removal-list.json'
    $bytes=[IO.File]::ReadAllBytes($policyPath)
    $digest=Get-PlayerByteHash $bytes
    $expected=Get-PlayerRemovalPolicyDigest
    if($digest -cne $expected){Write-PlayerValidationError 'PlayerRemovalPolicyIdentity' $expected $digest $policyPath}
    $policy=ConvertFrom-PlayerJsonBuffer $bytes $policyPath;Assert-PlayerObjectShape $policy @('schema','revision','files')
    if($policy.schema -cne 'HF1TW.PlayerRemoval/1' -or $policy.revision -isnot [long] -or $policy.revision -lt 1 -or @($policy.files).Count -eq 0){throw 'PlayerRemovalPolicy'}
    # Reject duplicate target names before classifying individual rows. One physical name cannot
    # acquire two different removal categories.
    $seen=New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($row in $policy.files){
        Assert-PlayerObjectShape $row @('path','category')
        # Validate only the policy's lexical boundary here; one unsafe target
        # must not prevent processing unrelated, safely listed entries later.
        if($row.path -cnotmatch '^[A-Za-z0-9_. /-]+$' -or -not $seen.Add($row.path)){throw 'PlayerRemovalPolicyPath'}
        foreach($part in $row.path.Split('/')){if($part -in @('','.','..') -or $part -match '[. ]$|^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)'){throw 'PlayerRemovalPolicySegment'}}
        $valid=switch($row.category){
            'Module' {$row.path -cmatch '^BepInEx/plugins/HF1TW/[A-Za-z0-9_.-]+$' -or $row.path -ceq $script:PConfig}
            'Receipt' {$row.path -ceq $script:PReceipt}
            'SharedLoader' {$row.path -cmatch '^BepInEx/core/[A-Za-z0-9.]+\.dll$' -or $row.path -cin @('winhttp.dll','doorstop_config.ini','.doorstop_version')}
            default {$false}
        }
        if(-not $valid){Write-PlayerValidationError 'PlayerRemovalPolicyScope' 'Fixed module / specified loader file within approved category' $row $policyPath}
    }
    $Context.removal=$policy;$Context.removalSha=$digest
    # This is a locator, not an installation receipt or deletion authority.
    # Missing/corrupt receipts (including tool/active receipts) are never read.
    $locator=Join-Path $Context.bundle 'maintenance.json'
    if([IO.File]::Exists($locator)){
        try{
            $data=Read-PlayerJson $locator
            $games=@(Find-PlayerInstallation $Context.environment $Context|Where-Object {$_.root -ieq $data.game.root})
            if($games.Count -ne 1){throw 'PlayerMaintenanceGameMustMatchCurrentSteamManifest'}
            $Context.game=$games[0];$Context.bundleId=$data.bundleId;$Context.binaries=$data.binaries
            $Context.uninstall=Join-Path $Context.bundle 'uninstall.bat'
        }catch{Write-HfFailure $_ 'Player.MaintenanceLocator.Fallback' (Join-Path $Context.records 'failure.original.log') -Quiet;Write-PlayerStage $Context '02' 'SKIP' $Context.messages.locatorFallback}
    }
}
# Raise a terminating exception carrying the failed condition, expected and observed values, affected target and disposition for the local diagnostic chain.
function Write-PlayerValidationError([string]$Code,$Expected,$Observed,[string]$Target='UNKNOWN: not supplied by caller') {
    $failure=[InvalidOperationException]::new($Code)
    $failure.Data['feature']='PlayerDeployment';$failure.Data['condition']=$Code;$failure.Data['target']=$Target
    $failure.Data['expected']=if($null -eq $Expected){'UNKNOWN'}else{$Expected|ConvertTo-Json -Depth 12 -Compress}
    $failure.Data['observed']=if($null -eq $Observed){'UNKNOWN'}else{$Observed|ConvertTo-Json -Depth 12 -Compress}
    $failure.Data['outcome']='Affected operation stopped; unknown originals preserved'
    throw $failure
}
# Read original UTF-8 bytes with strict duplicate-property and number checks. Preserve the source path and parser exception on failure.
function Read-PlayerJson([string]$Path) {
    [void](Assert-PlayerPath $Path)
    return ConvertFrom-PlayerJsonBuffer ([IO.File]::ReadAllBytes($Path)) $Path
}
# Decode the supplied bytes without reopening the path used for diagnostic attribution.
function ConvertFrom-PlayerJsonBuffer([byte[]]$Bytes,[string]$Path) {
    if($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191){throw ('PlayerJsonBom:'+ $Path)}
    try{return [HF1TW.Player.StrictJson]::Read(([Text.UTF8Encoding]::new($false,$true)).GetString($bytes))}
    catch{$_.Exception.Data['sourcePath']=$Path;$_.Exception.Data['expected']='Strict UTF8 JSON with unique fields and integer literals';$_.Exception.Data['observed']=$_.Exception.Message;throw}
}
# Require exactly the named fields in the case-sensitive parsed dictionary. Report the observed keys if the format changed.
function Assert-PlayerObjectShape($Value,[string[]]$Names) {
    if($Value -isnot [Collections.Generic.Dictionary[string,object]]){Write-PlayerValidationError 'PlayerObjectFields' $Names $(if($null -eq $Value){'null'}else{$Value.GetType().FullName})}
    if($Value.Count -ne $Names.Count){Write-PlayerValidationError 'PlayerObjectFields' $Names @($Value.Keys)}
    foreach($name in $Names){if(-not $Value.ContainsKey($name)){Write-PlayerValidationError 'PlayerMissingField' $name @($Value.Keys)}}
}
# Create a new UTF-8 JSON record, flush it to disk and read it back. Existing records are preserved.
function Write-PlayerJson([string]$Path,$Value) {
    [void](Assert-PlayerPath $Path);[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    $bytes=([Text.UTF8Encoding]::new($false)).GetBytes(($Value|ConvertTo-Json -Depth 24))
    $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
    [void](Read-PlayerJson $Path)
}
# Acquire or reuse a short-lived shared read handle and its content hash. The open handle prevents concurrent replacement during this transaction.
function Open-PlayerGuard([string]$Path,[bool]$ReadOnlyShared=$false) {
    $full=Assert-PlayerPath $Path
    if($script:PGuards.ContainsKey($full)){if(-not $ReadOnlyShared){[void][HF1TW.Player.NativeFile]::Identity($script:PGuards[$full].stream)};return $script:PGuards[$full]}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $stream=[IO.File]::Open($full,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $identity=[HF1TW.Player.NativeFile]::Identity($stream,(-not $ReadOnlyShared))
        $sha=[Security.Cryptography.SHA256]::Create();try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
        $entry=[pscustomobject]@{path=$full;stream=$stream;identity=$identity;sha256=$hash;bytes=$stream.Length;readOnlyShared=$ReadOnlyShared}
        $script:PGuards[$full]=$entry;$stream=$null
        $script:PHashReads.Add([pscustomobject]@{path=$full;bytes=$entry.bytes;elapsedMs=[long]$watch.ElapsedMilliseconds})
        return $entry
    }finally{if($null -ne $stream){$stream.Dispose()}}
}
# Reopen each protected path and compare its file identity with the held handle. A changed directory entry invalidates subsequent writes.
function Test-PlayerGuardSet {
    if($script:absentLoaderMarker){
        [void](Assert-PlayerPath $script:absentLoaderMarker)
        $attributes=[HF1TW.Player.NativeFile]::Attributes($script:absentLoaderMarker)
        if($attributes -ne -1){throw "Borrowed loader marker changed: path=$script:absentLoaderMarker expected=absent observedAttributes=$attributes"}
    }
    foreach($entry in $script:PGuards.Values){
        [void](Assert-PlayerPath $entry.path)
        $stream=[IO.File]::Open($entry.path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try{if([HF1TW.Player.NativeFile]::Identity($stream,(-not $entry.readOnlyShared)) -cne $entry.identity){throw ('PlayerFileIdentityDrift:'+ $entry.path)}}finally{$stream.Dispose()}
    }
}
# Release every transaction read handle and propagate the first close failure after recording all secondary failures.
function Close-PlayerGuardSet {
    $failure=$null
    foreach($entry in $script:PGuards.Values){try{$entry.stream.Dispose()}catch{Write-HfFailure $_ 'Player.GuardClose';if($null -eq $failure){$failure=$_}}}
    $script:PGuards=@{};$script:absentLoaderMarker=$null;if($null -ne $failure){throw $failure}
}
# Enumerate ordinary files below the specified root, checking every discovered directory and leaf before descending.
function Get-PlayerFile([string]$Root) {
    [void](Assert-PlayerPath $Root);$queue=New-Object 'Collections.Generic.Queue[string]';$queue.Enqueue([IO.Path]::GetFullPath($Root))
    while($queue.Count){$directory=$queue.Dequeue();foreach($item in Get-ChildItem -LiteralPath $directory -Force){[void](Assert-PlayerPath $item.FullName);if($item.PSIsContainer){$queue.Enqueue($item.FullName)}else{$item}}}
}
# Keep each unavailable export source identifiable in both the index and the full local
# error record. A read failure never authorizes treating that source as absent.
function Write-PlayerExportSourceFailure($Context,$Failures,$Record,[string]$Stage,[string]$Path) {
    $Record.Exception.Data['sourcePath']=$Path
    $Record.Exception.Data['disposition']='Unavailable for this export; continue collecting independent sources'
    $Failures.Add([ordered]@{source=$Path;stage=$Stage;error=$Record.Exception.ToString()})
    Write-HfFailure $Record $Stage (Join-Path $Context.records 'failure.original.log') -Quiet
}
# Copy an available source through one validated handle. Live loader output may grow;
# hash the actual bytes read. Only a completed, independently verified copy joins the ZIP.
# Failures writing or checking the staging area propagate as export failures.
function Copy-PlayerExportSource($Context,$Failures,$Files,[string]$SourceRoot,[string]$Relative,[string]$ExportRoot,[string]$Member,[switch]$Live) {
    $source=Join-Path $SourceRoot $Relative
    $inputStream=$null
    try{
        try{
            $source=Assert-PlayerPath $source
            if([HF1TW.Player.NativeFile]::Attributes($source) -eq -1){return 'ABSENT'}
            $sharing=if($Live){[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete}else{[IO.FileShare]::Read}
            $inputStream=[IO.File]::Open($source,[IO.FileMode]::Open,[IO.FileAccess]::Read,$sharing)
            $identity=[HF1TW.Player.NativeFile]::Identity($inputStream,(-not $Live))
            $initialLength=$inputStream.Length
            $initialWrite=[IO.File]::GetLastWriteTimeUtc($source)
        }catch{
            Write-PlayerExportSourceFailure $Context $Failures $_ 'Player.Export.SourceOpen' $source
            return 'UNAVAILABLE'
        }
        $target=Resolve-PlayerPath $ExportRoot $Member
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        $partial=$target+'.partial'
        $readFailed=$false
        $output=[IO.File]::Open($partial,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{
            $digest=[Security.Cryptography.SHA256]::Create()
            try{
                $buffer=New-Object byte[] 65536
                while($output.Position -lt $initialLength){
                    try{$count=$inputStream.Read($buffer,0,[int][Math]::Min([long]$buffer.Length,$initialLength-$output.Position))}
                    catch{
                        $_.Exception.Data['partialCopy']=$partial
                        $_.Exception.Data['bytesAcquired']=$output.Position
                        Write-PlayerExportSourceFailure $Context $Failures $_ 'Player.Export.SourceRead' $source
                        $readFailed=$true
                        break
                    }
                    if($count -eq 0){break}
                    $output.Write($buffer,0,$count)
                    [void]$digest.TransformBlock($buffer,0,$count,$buffer,0)
                }
                [void]$digest.TransformFinalBlock([byte[]]@(),0,0)
                $expected=[BitConverter]::ToString($digest.Hash).Replace('-','').ToLowerInvariant()
                $bytes=$output.Position
                $output.Flush($true)
            }finally{$digest.Dispose()}
        }finally{$output.Dispose()}
        if($readFailed){$Member+='.partial';$target=$partial}
        else{[IO.File]::Move($partial,$target)}
        $actual=Get-PlayerHash $target
        if($actual -cne $expected){Write-PlayerValidationError 'PlayerExportCopyReadback' $expected $actual $target}
        $lastLength=$null;$lastWrite=$null;$endIdentity=$null
        try{
            $lastLength=$inputStream.Length
            [void](Assert-PlayerPath $source)
            if([HF1TW.Player.NativeFile]::Attributes($source) -ne -1){
                $reopened=[IO.File]::Open($source,'Open','Read',$sharing)
                try{$endIdentity=[HF1TW.Player.NativeFile]::Identity($reopened,$false);$lastWrite=[IO.File]::GetLastWriteTimeUtc($source)}finally{$reopened.Dispose()}
            }
        }catch{Write-PlayerExportSourceFailure $Context $Failures $_ 'Player.Export.EndObservation' $source}
        $changed=$endIdentity -cne $identity -or $lastLength -ne $initialLength -or $initialLength -ne $bytes -or $initialWrite -ne $lastWrite
        $Files.Add([ordered]@{path=$Member;bytes=$bytes;sha256=$expected;source=$source;fileIdentity=$identity;endPathIdentity=$endIdentity;readStartBytes=$initialLength;readEndBytes=$lastLength;readStartWriteUtc=$initialWrite.ToString('o');readEndWriteUtc=$(if($lastWrite){$lastWrite.ToString('o')});changedDuringRead=$changed;sharing=$(if($Live){'OBSERVED_BYTES_SHARED_WRITER'}else{'READ_ONLY_SHARE'})})
        if($readFailed){return 'PARTIAL_READ'}
        return 'COPIED'
    }finally{if($null -ne $inputStream){$inputStream.Dispose()}}
}
# Match the manifest against the actual package, including exact paths, unique entries, byte lengths, hashes and unexpected directories.
function Assert-PlayerInventory([string]$Root,$Rows,[string[]]$Extra=@()) {
    # Bind each proposed relative entry to its actual file and exact bytes before accepting
    # either the module or persistent maintenance inventory.
    $names=New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($row in $Rows){
        Assert-PlayerObjectShape $row @('path','sha256','bytes')
        if($row.sha256 -cnotmatch '^[0-9a-f]{64}$' -or $row.bytes -isnot [long] -or $row.bytes -lt 0 -or -not $names.Add($row.path)){throw 'PlayerInventoryEntry'}
        $path=Resolve-PlayerPath $Root $row.path;$guard=Open-PlayerGuard $path
        if($guard.sha256 -cne $row.sha256 -or $guard.bytes -ne $row.bytes){throw ('PlayerInventoryMismatch:'+ $path+' expected='+$row.sha256+' observed='+$guard.sha256)}
    }
    $allowed=@($Rows|ForEach-Object {$_.path})+$Extra
    $actual=@(Get-PlayerFile $Root|ForEach-Object {$_.FullName.Substring($Root.TrimEnd('\','/').Length+1).Replace('\','/')})
    if($actual.Count -ne $allowed.Count){throw 'PlayerInventoryFileSet'}
    foreach($name in $actual){if($name -cnotin $allowed){throw ('PlayerInventoryUnexpected:'+ $name)}}
    $directories=@(Get-ChildItem -LiteralPath $Root -Recurse -Directory -Force)
    foreach($directory in $directories){$rel=$directory.FullName.Substring($Root.TrimEnd('\','/').Length+1).Replace('\','/')+'/';if(-not @($allowed|Where-Object {$_.StartsWith($rel,[StringComparison]::Ordinal)}).Count){throw ('PlayerInventoryExtraDirectory:'+ $rel)}}
}
# Read the formal module manifest and validate each unique destination against the bounded product layout used by repair.
function Read-PlayerModule([string]$Path) {
    $m=Read-PlayerJson $Path
    if($m.schema -cne 'HF1TW.Package/3' -or $m.owner -cne 'tw.sunny.hf1.taiwanchinese'){throw 'PlayerModuleContract'}
    # Only the product payloads may be overwritten during a repair.
    $fixed=@('HF1TW.Plugin.dll','HF1TW.Core.dll','HF1TW.Compatibility.dll','HF1TW.Plugin.pdb','HF1TW.Core.pdb','HF1TW.Compatibility.pdb','zh-TW.json')|ForEach-Object {$script:PModule+$_}
    if(@($m.moduleFiles).Count -ne $fixed.Count){throw 'PlayerModuleFileCount'}
    $seen=@{}
    foreach($f in $m.moduleFiles){if($f.destination -cnotin $fixed -or $seen.ContainsKey($f.destination) -or $f.sha256 -cnotmatch '^[a-f0-9]{64}$'){throw 'PlayerModuleDestination'};$seen[$f.destination]=$true}
    return $m
}
# A specified Steam library must identify its own app manifest; never fall back to
# a different installation when the selected one is unavailable.
function Get-PlayerEnvironment {
    if(-not [Environment]::Is64BitOperatingSystem -or [Environment]::OSVersion.Version.Major -lt 10){throw 'PlayerRequiresWindows10Or11x64'}
    $roots=@()
    if($env:HF1TW_GAME_ROOT){
        $selected=Assert-PlayerPath $env:HF1TW_GAME_ROOT
        $library=[IO.Path]::GetFullPath((Join-Path $selected '../../..'))
        return [pscustomobject]@{local=$env:LOCALAPPDATA;steam=@($library);selected=$selected}
    }
    foreach($key in @('HKCU:\Software\Valve\Steam','HKLM:\SOFTWARE\WOW6432Node\Valve\Steam','HKLM:\SOFTWARE\Valve\Steam')){
        if(Test-Path -LiteralPath $key){$item=Get-ItemProperty -LiteralPath $key -ErrorAction Stop;foreach($name in @('SteamPath','InstallPath')){if($item.PSObject.Properties[$name] -and $item.$name){$roots+=[IO.Path]::GetFullPath($item.$name)}}}
    }
    return [pscustomobject]@{local=$env:LOCALAPPDATA;steam=@($roots|Select-Object -Unique);selected=$null}
}
# Enumerate registered Steam libraries or the explicitly selected installation. Return only app 613100 entries with the expected executable and data directory.
function Find-PlayerInstallation($Environment,$Context) {
    $libraries=New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($root in $Environment.steam){
        [void]$libraries.Add($root)
        if($Environment.selected){continue}
        $path=$root
        try{
            $path=Join-Path $root 'steamapps/libraryfolders.vdf'
            [void](Assert-PlayerPath $path)
            if([HF1TW.Player.NativeFile]::Attributes($path) -eq -1){continue}
            $text=[IO.File]::ReadAllText($path)
            foreach($match in [regex]::Matches($text,'"(?:path|[0-9]+)"\s+"([^"]+)"')){
                $value=$match.Groups[1].Value.Replace('\\','\');if([IO.Path]::IsPathRooted($value)){
                    [void]$libraries.Add($value)
                }
            }
        }catch{
            $_.Exception.Data['sourcePath']=$path
            Write-HfFailure $_ 'Player.Discovery.LibraryFolders' (Join-Path $Context.records 'failure.original.log') -Quiet
        }
    }
    $found=@()
    foreach($library in $libraries){
        try{
            $match=Get-PlayerLibraryInstallation $library $Environment.selected
            if($null -ne $match){$found+=$match}
        }catch{
            if($Environment.selected){throw}
            $_.Exception.Data['libraryPath']=$library
            Write-HfFailure $_ 'Player.Discovery.AppManifest' (Join-Path $Context.records 'failure.original.log') -Quiet
        }
    }
    return @($found|Sort-Object root -Unique)
}
# Verify one installation independently. The caller retains errors for each automatically
# discovered library; an explicitly selected library keeps its own failure.
function Get-PlayerLibraryInstallation([string]$Library,[string]$Selected) {
    $manifest=Join-Path $Library 'steamapps/appmanifest_613100.acf'
    [void](Assert-PlayerPath $manifest)
    if([HF1TW.Player.NativeFile]::Attributes($manifest) -eq -1){return}
    $text=[IO.File]::ReadAllText($manifest)
    if($text -notmatch '"appid"\s+"613100"'){throw ('PlayerSteamAppId:'+ $manifest)}
    $install=[regex]::Match($text,'"installdir"\s+"([^"/\\:]+)"').Groups[1].Value
    if(-not $install -or $install -in @('.','..')){throw ('PlayerSteamInstallDir:'+ $manifest)}
    $game=[IO.Path]::GetFullPath((Join-Path $library ('steamapps/common/'+$install)));[void](Assert-PlayerPath $game)
    if($Selected -and $game -ine $Selected){return}
    if([IO.File]::Exists((Join-Path $game 'HouseFlipper.exe')) -and [IO.Directory]::Exists((Join-Path $game 'HouseFlipper_Data/Managed'))){[void](Assert-PlayerPath (Join-Path $game 'HouseFlipper.exe'));[void](Assert-PlayerPath (Join-Path $game 'HouseFlipper_Data/Managed'));return [pscustomobject]@{root=$game;manifest=$manifest;buildId=[regex]::Match($text,'"buildid"\s+"([0-9]+)"').Groups[1].Value}}
}
# Recheck the selected game process, Steam manifest identity and update state before mutation. Unreadable state and observed updates carry different errors.
function Assert-PlayerIdle($Context) {
    foreach($process in @(Get-Process -ErrorAction Stop|Where-Object {$_.ProcessName -imatch '^HouseFlipper(?:\.exe)?$'})){
        try{$processPath=$process.Path;if(-not $processPath){throw [IO.IOException]::new('Game process path unavailable')}}
        catch{$failure=[InvalidOperationException]::new('PlayerGameProcessUnverifiable',$_.Exception);$failure.Data['processId']=$process.Id;$failure.Data['gameRoot']=$Context.game.root;$failure.Data['expected']='Known process path before installation writes';throw $failure}
        if([IO.Path]::GetFullPath($processPath) -ieq (Join-Path $Context.game.root 'HouseFlipper.exe')){Write-PlayerValidationError 'PlayerGameRunning' 'Selected game exited' @{processId=$process.Id;path=$processPath;processStartUtc=$process.StartTime.ToUniversalTime().ToString('o')} $Context.game.root}
    }
    [void](Assert-PlayerPath $Context.game.root);[void](Assert-PlayerPath $Context.game.manifest)
    $text=[IO.File]::ReadAllText($Context.game.manifest)
    $flags=Read-HfSteamCounter $text 'StateFlags' $Context.game.manifest
    $target=Read-HfSteamCounter $text 'TargetBuildID' $Context.game.manifest
    if($null -eq $flags -or -not $Context.game.buildId){Write-PlayerValidationError 'PlayerSteamStateUnknown' 'Numeric StateFlags and buildid' @{StateFlags=$flags;buildid=$Context.game.buildId} $Context.game.manifest}
    $pending=@(Get-HfSteamTransfer $text $Context.game.manifest)
    if($flags -ne 4 -or $pending.Count -gt 0 -or ($null -ne $target -and $target -ne 0 -and [string]$target -cne $Context.game.buildId)){
        Write-PlayerValidationError 'PlayerSteamUpdating' @{StateFlags=4;pendingBytes=0;TargetBuildID='0 or selected build'} @{StateFlags=$flags;pending=$pending;TargetBuildID=$target;selectedBuild=$Context.game.buildId} $Context.game.manifest
    }
    if([IO.Directory]::Exists((Join-Path ([IO.Path]::GetDirectoryName($Context.game.manifest)) 'downloading/613100'))){throw 'PlayerSteamDownloading'}
    if((Get-PlayerTextHash $text) -cne $Context.manifestTextSha){throw 'PlayerSteamManifestDrift'}
}
# Append an operation event with UTC and elapsed time, optionally displaying a short player-facing stage message.
function Write-PlayerStage($Context,[string]$Stage,[string]$Status,[string]$Text,[switch]$Quiet) {
    if(-not $Quiet){Show-PlayerText $Context $Text $(if($Status -ceq 'RUNNING'){'Progress'}elseif($Status -ceq 'OK'){'Success'}else{'Muted'})}
    $row=[ordered]@{utc=[DateTime]::UtcNow.ToString('o');operation=$Context.operation;stage=$Stage;status=$Status;elapsedMs=[long]$Context.clock.ElapsedMilliseconds;text=$Text}
    [IO.File]::AppendAllText((Join-Path $Context.records 'operation.jsonl'),(($row|ConvertTo-Json -Compress)+[Environment]::NewLine),[Text.UTF8Encoding]::new($false))
}
# Project package entries into deployment records. Each record binds one fixed destination to its source and expected bytes.
function Get-PlayerOwnedFile($Manifest) {
    foreach($file in $Manifest.moduleFiles){[pscustomobject]@{destination=$file.destination;source=('package/'+$file.source);sha256=$file.sha256}}
}
# Verify the installed module owner, manifest and per-file contents. Only an explicit repair may preserve unknown neighboring files.
function Assert-PlayerReceipt($Receipt,$Manifest,[string]$ManifestHash,[string]$GameRoot,[switch]$Partial,[switch]$PreserveUnknown) {
    Assert-PlayerObjectShape $Receipt @('schema','owner','manifestSha256','phase','files','sharedLoaderPolicy')
    if($Receipt.schema -cne 'HF1TW.Ownership/3' -or $Receipt.owner -cne 'tw.sunny.hf1.taiwanchinese' -or $Receipt.manifestSha256 -cne $ManifestHash -or $Receipt.sharedLoaderPolicy -cne 'NeverRemove' -or $Receipt.phase -cnotin @('Installing','Complete','Removing','Disabling')){Write-PlayerValidationError 'PlayerOwnershipReceiptIdentity' @{schema='HF1TW.Ownership/3';owner='tw.sunny.hf1.taiwanchinese';manifestSha256=$ManifestHash;sharedLoaderPolicy='NeverRemove';phase=@('Installing','Complete','Removing','Disabling')} @{schema=$Receipt.schema;owner=$Receipt.owner;manifestSha256=$Receipt.manifestSha256;sharedLoaderPolicy=$Receipt.sharedLoaderPolicy;phase=$Receipt.phase} $GameRoot}
    $files=@(Get-PlayerOwnedFile $Manifest);if(@($Receipt.files).Count -ne $files.Count){throw 'PlayerOwnershipReceiptCount'}
    $seen=@{}
    foreach($row in $Receipt.files){
        Assert-PlayerObjectShape $row @('destination','sha256');$expected=@($Manifest.moduleFiles|Where-Object {$_.destination -ceq $row.destination})
        if($seen.ContainsKey($row.destination) -or $expected.Count -ne 1){throw 'PlayerOwnershipDestination'};$seen[$row.destination]=$true
        $hashes=@($expected[0].sha256)
        if($row.sha256 -cnotin $hashes){Write-PlayerValidationError 'PlayerOwnershipHash' $hashes $row.sha256 $row.destination}
        $path=Resolve-PlayerPath $GameRoot $row.destination
        if([IO.File]::Exists($path)){if((Get-PlayerHash $path) -cne $row.sha256){throw ('PlayerOwnedFileDrift:'+ $path)}}elseif(-not $Partial){throw ('PlayerOwnedFileMissing:'+ $path)}
    }
    $module=Resolve-PlayerPath $GameRoot 'BepInEx/plugins/HF1TW'
    if(-not $PreserveUnknown -and [IO.Directory]::Exists($module)){foreach($item in Get-ChildItem -LiteralPath $module -Force){if($item.PSIsContainer -or $item.Name -cnotin (@($files.destination|ForEach-Object {[IO.Path]::GetFileName($_)})+@('ownership.json'))){throw ('PlayerUnknownModuleContent:'+ $item.FullName)}}}
}
# Create a previously absent destination and verify its digest. The operation never replaces an existing directory entry.
function Copy-PlayerNew([string]$Source,[string]$Target,[string]$Expected,$CopyIdentity=$null) {
    [void](Assert-PlayerPath $Target);[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Target))
    $sourceStream=[IO.File]::Open($Source,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    $created=$null
    try{
        $output=[IO.File]::Open($Target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{
            if($null -ne $CopyIdentity){
                # Empty means creation succeeded even if the subsequent identity observation fails.
                $CopyIdentity.Value=''
                $created=[HF1TW.Player.NativeFile]::Identity($output);$CopyIdentity.Value=$created
            }
            $sourceStream.CopyTo($output);$output.Flush($true)
        }finally{$output.Dispose()}
    }finally{$sourceStream.Dispose()}
    $readIdentity=$null
    if((Get-PlayerHash $Target ([ref]$readIdentity)) -cne $Expected){throw ('PlayerWriteReadback:'+ $Target)}
    if($null -ne $CopyIdentity -and $readIdentity -cne $created){Write-PlayerValidationError 'PlayerStageIdentityChanged' $created $readIdentity $Target}
}
# Retain the actual current bytes and file identity before replacement. Return a verified rollback record, including any expected prior hash.
function Backup-PlayerOriginal([string]$Path,[string]$Backup,[string]$Expected='') {
    [void](Assert-PlayerPath $Path)
    $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $identity=[HF1TW.Player.NativeFile]::Identity($stream)
        $sha=[Security.Cryptography.SHA256]::Create()
        try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
        if($Expected -and $hash -cne $Expected){Write-PlayerValidationError 'PlayerBackupOriginalDrift' $Expected $hash $Path}
        # Hold the original against write/delete until its actual bytes have a
        # verified backup. The journal records file identity, never old guesses.
        Copy-PlayerNew $Path $Backup $hash
        return [pscustomobject]@{sha256=$hash;identity=$identity;backup=$Backup;bytes=$stream.Length}
    }finally{$stream.Dispose()}
}
# Validate both manifests, payloads, symbols, loader inventory and checksum file before deciding which installation action is appropriate.
function Read-PlayerBundle($Context) {
    $path=Resolve-PlayerPath $Context.bundle 'player-manifest.json';$manifest=Read-PlayerJson $path
    Assert-PlayerObjectShape $manifest @('schema','name','version','moduleManifestSha256','files','game','loader','thirdParty','removalListSha256','moduleIdentitySha256')
    if($manifest.schema -cne 'HF1TW.PlayerBundle/2'){throw 'PlayerBundleSchema'}
    Assert-PlayerInventory $Context.bundle $manifest.files @('player-manifest.json','SHA256SUMS.txt')
    $sums=[IO.File]::ReadAllLines((Resolve-PlayerPath $Context.bundle 'SHA256SUMS.txt'))
    $expected=@{};foreach($row in $manifest.files){$expected[$row.path]=$row.sha256};$expected['player-manifest.json']=Get-PlayerHash $path
    if($sums.Length -ne $expected.Count){throw 'PlayerChecksumCount'}
    $seen=@{};foreach($line in $sums){if($line -cnotmatch '^([0-9a-f]{64})  ([A-Za-z0-9_. /-]+)$' -or $seen.ContainsKey($Matches[2]) -or -not $expected.ContainsKey($Matches[2]) -or $expected[$Matches[2]] -cne $Matches[1]){throw 'PlayerChecksumEntry'};$seen[$Matches[2]]=$true}
    # Connect the outer player inventory to the inner deployment manifest, stable module
    # identity and fixed removal policy before trusting their contents.
    $modulePath=Resolve-PlayerPath $Context.bundle 'package/manifest.json'
    if((Get-PlayerHash $modulePath) -cne $manifest.moduleManifestSha256){throw 'PlayerModuleManifestHash'}
    $module=Read-PlayerModule $modulePath
    if($module.version -cne $manifest.version){throw 'PlayerModuleVersion'}
    $identity=Read-PlayerJson (Resolve-PlayerPath $Context.bundle 'tools/module-identity.json')
    if($identity.version -cne $manifest.version -or $identity.name -cne $manifest.name -or (Get-PlayerHash (Join-Path $Context.bundle 'tools/module-identity.json')) -cne $manifest.moduleIdentitySha256 -or (Get-PlayerHash (Join-Path $Context.bundle 'tools/removal-list.json')) -cne $manifest.removalListSha256){throw 'PlayerIdentityOrRemovalBinding'}
    foreach($file in Get-PlayerOwnedFile $module){if((Open-PlayerGuard (Resolve-PlayerPath $Context.bundle $file.source)).sha256 -cne $file.sha256){throw 'PlayerPayloadHash'}}
    # Read managed identity and MVID without running plugin code. Record them with per-file
    # hashes so the resulting operation report identifies the installed binaries.
    $Context.binaries=@(foreach($file in Get-PlayerOwnedFile $module|Where-Object {$_.destination.EndsWith('.dll')}){
        $path=Resolve-PlayerPath $Context.bundle $file.source;$name=[Reflection.AssemblyName]::GetAssemblyName($path)
        $metadata=[Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($path))
        @{destination=$file.destination;sha256=$file.sha256;version=$name.Version.ToString();mvid=$metadata.ManifestModule.ModuleVersionId.ToString()}
    })
    foreach($row in $manifest.loader){if($row.destination -cnotmatch '^(BepInEx/core/[A-Za-z0-9.]+\.dll|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$' -or $row.ownership -cne 'SharedNeverRemove'){throw 'PlayerSharedDestination'};if((Open-PlayerGuard (Resolve-PlayerPath $Context.bundle ('loader/'+$row.destination))).sha256 -cne $row.sha256){throw 'PlayerSharedSourceHash'}}
    if(@($manifest.loader).Count -ne @($module.sharedLoaderFiles).Count){throw 'PlayerSharedFileSet'}
    foreach($row in $module.sharedLoaderFiles){if(@($manifest.loader|Where-Object {$_.destination -ceq $row.destination -and $_.sha256 -ceq $row.sha256}).Count -ne 1){throw 'PlayerSharedModuleBinding'}}
    $Context.release=$manifest;$Context.module=$module;$Context.bundleId=Get-PlayerHash (Join-Path $Context.bundle 'player-manifest.json')
}
# Derive the per-user maintenance directory from the canonical game root, keeping separate Steam installations independent.
function Get-PlayerInstance($Context) {
    return Resolve-PlayerPath $Context.environment.local ('HF1TW/Player/instances/'+(Get-PlayerTextHash $Context.game.root.ToUpperInvariant()).Substring(0,12))
}
# Read the active maintenance state and verify installed tools. A successful removal preserves historical metadata without requiring old tools for a fresh install.
function Read-PlayerActive($Context) {
    $path=Resolve-PlayerPath (Get-PlayerInstance $Context) 'active.json'
    if(-not [IO.File]::Exists($path)){return $null}
    $state=Read-PlayerJson $path
    Assert-PlayerObjectShape $state @('schema','phase','bundleId','tools','toolReceiptSha256','moduleReceiptSha256','version','gameRoot')
    if($state.schema -cne 'HF1TW.PlayerInstallation/1' -or $state.gameRoot -cne $Context.game.root -or $state.phase -cnotin @('Installed','Removed')){throw 'PlayerActiveState'}
    # Removed records are retained history, not authority over a current module.
    # Their old tools are not dependencies of a fresh installation.
    if($state.phase -ceq 'Removed'){return $state}
    $tools=Resolve-PlayerPath (Get-PlayerInstance $Context) $state.tools
    if((Get-PlayerHash (Join-Path $tools 'tool-receipt.json')) -cne $state.toolReceiptSha256){throw 'PlayerPersistentToolReceiptDrift'}
    $old=Read-PlayerJson (Join-Path $tools 'tool-receipt.json')
    if($old.schema -cne 'HF1TW.PlayerTools/1' -or $old.owner -cne 'tw.sunny.hf1.player' -or $old.bundleId -cne $state.bundleId -or $old.version -cne $state.version -or $old.game.root -cne $Context.game.root){throw 'PlayerActiveToolIdentity'}
    Assert-PlayerInventory $tools $old.files @('tool-receipt.json')
    return $state
}
# Publish a verified replacement for the current installation locator. Its preimage remains available if publication fails.
function Publish-PlayerInstallationState($Context,$State) {
    $path=Resolve-PlayerPath (Get-PlayerInstance $Context) 'active.json';$temporary=$path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    $Context.affectedPath=$path
    Write-PlayerJson $temporary $State
    $expected=Get-PlayerHash $temporary
    $prior=if($Context.action -ceq 'Install'){$Context.activeBefore}else{$Context.activeRemovalBefore}
    $change=$null
    if($Context.action -ceq 'Install'){
        $change=[pscustomobject]@{path=$path;before=$prior;after=$expected;backup=(Join-Path $Context.records 'rollback/active.original.json');published=$false;publishedIdentity=$null}
        $Context.activeChange=$change
    }
    $primary=$null
    try{
        $beforeIdentity=if($null -ne $change){$Context.activeBeforeIdentity}
        Write-PlayerOwnedFile $temporary $path $expected $prior $change $beforeIdentity
        $verifiedIdentity=$null
        $verifiedLocator=Get-PlayerHash $path ([ref]$verifiedIdentity)
        if($verifiedLocator -cne $expected){Write-PlayerValidationError 'PlayerActiveReadback' $expected $verifiedLocator $path}
        if($null -ne $change -and $change.published -and $verifiedIdentity -cne $change.publishedIdentity){
            Write-PlayerValidationError 'PlayerLocatorIdentityDrift' $change.publishedIdentity $verifiedIdentity $path
        }
    }catch{
        $primary=$_
        $primary.Exception.Data['locatorPath']=$path
        $primary.Exception.Data['expectedLocatorSha256']=$expected
        if($null -ne $change){$primary.Exception.Data['published']=$change.published}
        throw
    }
    finally{
        try{[HF1TW.Player.NativeFile]::DeleteMatching($temporary,$expected)}
        catch{
            if($null -eq $primary){throw}
            $primary.Exception.Data['locatorTemporaryCleanup']=Format-HfFailure $_ 'Player.LocatorCleanup.Secondary'
        }
    }
}
# Publish self-contained removal and diagnostic tools with their own receipt. Keep previous tool instances as evidence of earlier operations.
function Save-PlayerMaintenanceInstance($Context) {
    # Instances are content-addressed for ordinary reuse. An explicit repair or fresh post-
    # removal install keeps older maintenance files in separate directories.
    $relative=$Context.bundleId.Substring(0,12)
    # Repair and fresh post-removal installs preserve old maintenance originals
    # and publish a self-contained current-version instance when needed.
    if($Context.forceReinstall -or ($Context.decision.kind -ceq 'Install' -and [HF1TW.Player.NativeFile]::Attributes((Resolve-PlayerPath (Get-PlayerInstance $Context) $relative)) -ne -1)){$relative+='-'+$Context.operation}
    $root=Resolve-PlayerPath (Get-PlayerInstance $Context) $relative
    $Context.affectedPath=$root
    if([IO.Directory]::Exists($root)){
        $prior=Read-PlayerJson (Join-Path $root 'tool-receipt.json')
        if($prior.bundleId -cne $Context.bundleId){throw 'PlayerPersistentToolCollision'}
        Assert-PlayerInventory $root $prior.files @('tool-receipt.json');return $relative
    }
    $rows=@()
    foreach($name in @('uninstall.bat','diagnostics.bat','tools/Player.ps1','tools/PlayerEngine.ps1','tools/PlayerCrashEvidence.ps1','tools/HostChecks.ps1','tools/HostChecks.cs','tools/PlayerConsole.ps1','tools/PlayerSupport.cs','tools/FailureText.ps1','tools/messages.zh-TW.json','tools/removal-list.json','tools/module-identity.json')){
        $source=Resolve-PlayerPath $Context.bundle $name;$target=Resolve-PlayerPath $root $name;$hash=Get-PlayerHash $source
        Copy-PlayerNew $source $target $hash;$rows+=@{path=$name;sha256=$hash;bytes=[long](Get-Item -LiteralPath $target).Length}
    }
    $target=Resolve-PlayerPath $root 'package-manifest.json';Copy-PlayerNew (Join-Path $Context.bundle 'package/manifest.json') $target $Context.release.moduleManifestSha256
    $rows+=@{path='package-manifest.json';sha256=$Context.release.moduleManifestSha256;bytes=[long](Get-Item -LiteralPath $target).Length}
    $target=Resolve-PlayerPath $root 'maintenance.json'
    Write-PlayerJson $target @{schema='HF1TW.PlayerLocator/1';game=$Context.game;bundleId=$Context.bundleId;binaries=$Context.binaries}
    $rows+=@{path='maintenance.json';sha256=(Get-PlayerHash $target);bytes=[long](Get-Item -LiteralPath $target).Length}
    $receipt=[ordered]@{schema='HF1TW.PlayerTools/1';owner='tw.sunny.hf1.player';game=$Context.game;bundleId=$Context.bundleId;version=$Context.release.version;moduleManifestSha256=$Context.release.moduleManifestSha256;files=$rows;gameProtection=$Context.release.game;loader=$Context.release.loader;binaries=$Context.binaries}
    Write-PlayerJson (Join-Path $root 'tool-receipt.json') $receipt
    $read=Read-PlayerJson (Join-Path $root 'tool-receipt.json');Assert-PlayerInventory $root $read.files @('tool-receipt.json')
    return $relative
}
# Guard this transaction's original host files and unowned modules. Capture identities from the selected host after checking that it is idle.
function Protect-PlayerGame($Context) {
    Assert-PlayerIdle $Context
    foreach($row in $Context.release.game.files){
        $path=Resolve-PlayerPath $Context.game.root $row.path;$guard=Open-PlayerGuard $path $true
        # Pin current bytes and file identity until this transaction ends.
        [void]$guard
    }
    $exclusive=@(Get-PlayerOwnedFile $Context.module|ForEach-Object {$_.destination})+@($script:PReceipt)
    foreach($folder in @('BepInEx/plugins','BepInEx/patchers')){
        $path=Resolve-PlayerPath $Context.game.root $folder
        if([IO.Directory]::Exists($path)){foreach($file in Get-PlayerFile $path){$relative=$file.FullName.Substring($Context.game.root.Length+1).Replace('\','/');if($relative -cnotin $exclusive){[void](Open-PlayerGuard $file.FullName $true)}}}
    }
}
# Classify the loader as absent, reusable or interrupted. The verified journal permits completion of this installer's own incomplete creation.
function Get-PlayerSharedState($Context) {
    # A different complete loader is examined in place. An incomplete one can only be resumed
    # from this installer's own matching journal.
    $present=0;$different=@();$missingRequired=@();$absentMarker=$null
    foreach($row in $Context.release.loader){
        $path=Resolve-PlayerPath $Context.game.root $row.destination
        if([IO.File]::Exists($path)){$present++;$observed=(Open-PlayerGuard $path $true).sha256;if($observed -cne $row.sha256){$different+=@([pscustomobject]@{path=$path;relative=$row.destination;observed=$observed;expected=$row.sha256})}}
        elseif([IO.Directory]::Exists($path)){Write-PlayerValidationError 'PlayerSharedLoaderDirectory' 'File or absent path' 'Directory occupies file destination' $path}
        elseif($row.destination -ceq '.doorstop_version'){$absentMarker=$path}
        else{$missingRequired+=$row.destination}
    }
    $journalPath=if(-not $present -or $missingRequired.Count){Resolve-PlayerPath (Get-PlayerInstance $Context) 'shared-loader.json'}
    $stagedOnly=$false
    if(-not $present -and [IO.File]::Exists($journalPath)){
        # The first verified file can still be waiting for its atomic move. An old
        # unrelated or unreadable journal does not prevent starting from total absence.
        try{
            $old=Read-PlayerJson $journalPath
            if($old.schema -ceq 'HF1TW.PlayerSharedInstall/2' -and $old.gameRoot -ceq $Context.game.root -and $old.bundleId -ceq $Context.bundleId -and $old.operation -cmatch '^\d{8}T\d{9}Z-[a-f0-9]{8}$'){
                foreach($row in $Context.release.loader){
                    $staged=(Resolve-PlayerPath $Context.game.root $row.destination)+'.hf1tw-'+$old.operation+'.tmp'
                    if([HF1TW.Player.NativeFile]::Attributes($staged) -ne -1){$stagedOnly=$true;break}
                }
            }
        }catch{Write-HfFailure $_ 'Player.Shared.PriorIntentObservation' (Join-Path $Context.records 'failure.original.log') -Quiet}
    }
    if(($present -ne 0 -and $missingRequired.Count) -or $stagedOnly){
        if($different.Count){Write-PlayerValidationError 'PlayerSharedLoaderMismatch' 'Complete existing loader or exact interrupted installation' @{missing=$missingRequired;different=$different} $Context.game.root}
        if($Context.action -cne 'Install' -or -not [IO.File]::Exists($journalPath)){throw ('PlayerSharedLoaderIncomplete: root='+$Context.game.root+' missing='+($missingRequired -join ', '))}
        $held=Open-PlayerGuard $journalPath
        $journal=Read-PlayerJson $journalPath
        if($journal.schema -cne 'HF1TW.PlayerSharedInstall/2' -or $journal.gameRoot -cne $Context.game.root -or $journal.bundleId -cne $Context.bundleId -or $journal.operation -cnotmatch '^\d{8}T\d{9}Z-[a-f0-9]{8}$'){
            Write-PlayerValidationError 'PlayerSharedResumeIdentity' @{schema='HF1TW.PlayerSharedInstall/2';gameRoot=$Context.game.root;bundleId=$Context.bundleId} $journal $journalPath
        }
        $area=Resolve-PlayerPath (Get-PlayerInstance $Context) ('loader-'+$journal.operation)
        $intent=Resolve-PlayerPath $area 'intent.json'
        if((Get-PlayerHash $intent) -cne $held.sha256 -or [HF1TW.Player.NativeFile]::Attributes((Resolve-PlayerPath $area 'complete.json')) -ne -1){Write-PlayerValidationError 'PlayerSharedResumeNotPending' 'Matching unfinished installation intent' $journal.operation $area}
        Assert-PlayerSharedInventory $Context $journal $journalPath
        foreach($row in $Context.release.loader){
            $target=Resolve-PlayerPath $Context.game.root $row.destination
            $proofPath=Resolve-PlayerPath $area ($row.destination+'.json')
            $proofPresent=[HF1TW.Player.NativeFile]::Attributes($proofPath) -ne -1
            $current=$script:PGuards[$target]
            if($null -eq $current -and -not $proofPresent){continue}
            $proof=if($proofPresent){Read-PlayerJson $proofPath}
            if($null -eq $current){
                $staged=$target+'.hf1tw-'+$journal.operation+'.tmp'
                $id=$null;$hash=Get-PlayerDestinationDigest $staged ([ref]$id)
            }else{$id=$current.identity;$hash=$current.sha256}
            if($null -eq $proof -or $proof.operation -cne $journal.operation -or $proof.destination -cne $row.destination -or $proof.sha256 -cne $row.sha256 -or $proof.sha256 -cne $hash -or $proof.identity -cne $id){
                Write-PlayerValidationError 'PlayerSharedResumePublication' $proof @{destination=$target;identity=$id;sha256=$hash} $proofPath
            }
        }
        return [pscustomobject]@{kind='Interrupted';area=$area;operation=$journal.operation}
    }
    foreach($file in $different){Assert-HfInstalledLoaderFile $file.path $file.relative}
    if($present){
        $script:absentLoaderMarker=$absentMarker
        # A complete compatible loader can be borrowed independently of its history.
        # If this very installation stopped after its last move, retire the still-live
        # authority before publishing success. Unrelated history confers no authority.
        $pending=Find-PlayerSharedCompletion $Context
        if($null -ne $pending){return $pending}
    }
    return [pscustomobject]@{kind=$(if($present){'Borrowed'}else{'Absent'});area=$null;operation=$null}
}
# Require one origin digest for every destination in the verified loader distribution.
function Assert-PlayerSharedInventory($Context,$Journal,[string]$Path) {
    if(@($Journal.files).Count -ne @($Context.release.loader).Count){Write-PlayerValidationError 'PlayerSharedResumeFileSet' $Context.release.loader $Journal.files $Path}
    foreach($row in $Context.release.loader){
        if(@($Journal.files|Where-Object {$_.destination -ceq $row.destination -and $_.sha256 -ceq $row.sha256}).Count -ne 1){Write-PlayerValidationError 'PlayerSharedResumeFileSet' $row $Journal.files $Path}
    }
}
# Identify an existing unfinished journal for an already complete installation.
# An unavailable or unrelated old receipt never grants a write to the borrowed loader.
function Find-PlayerSharedCompletion($Context) {
    $journalPath=Join-Path (Get-PlayerInstance $Context) 'shared-loader.json'
    try{
        if(-not [IO.File]::Exists($journalPath)){return}
        $journal=Read-PlayerJson $journalPath
        if($journal.schema -cne 'HF1TW.PlayerSharedInstall/2' -or $journal.gameRoot -cne $Context.game.root -or $journal.bundleId -cne $Context.bundleId -or $journal.operation -cnotmatch '^\d{8}T\d{9}Z-[a-f0-9]{8}$'){return}
        $area=Resolve-PlayerPath (Get-PlayerInstance $Context) ('loader-'+$journal.operation)
        if([HF1TW.Player.NativeFile]::Attributes((Resolve-PlayerPath $area 'complete.json')) -ne -1){return}
        $intent=Resolve-PlayerPath $area 'intent.json'
        $held=Open-PlayerGuard $journalPath
        $expected=Get-PlayerHash $intent
        if($expected -cne $held.sha256){Write-PlayerValidationError 'PlayerSharedIntentReadback' $expected $held.sha256 $journalPath}
        Assert-PlayerSharedInventory $Context $journal $journalPath
        return [pscustomobject]@{kind='CompletePending';area=$area;operation=$journal.operation}
    }catch{Write-HfFailure $_ 'Player.Shared.BorrowedHistory' (Join-Path $Context.records 'failure.original.log') -Quiet}
}
# Bind the verified same-volume staging file's identity to the transaction before its
# atomic, no-overwrite move. A retry can recognize that exact file on either side.
function Publish-PlayerSharedFile($Context,$State,$Row,[string]$Target) {
    $staged=$Target+'.hf1tw-'+$State.operation+'.tmp'
    $proofPath=Resolve-PlayerPath $State.area ($Row.destination+'.json')
    $fileId=$null;$published=$false
    try{
        if([HF1TW.Player.NativeFile]::Attributes($proofPath) -eq -1){
            $source=Resolve-PlayerPath $Context.bundle ('loader/'+$Row.destination)
            try{Copy-PlayerNew $source $staged $Row.sha256 ([ref]$fileId)}
            finally{if($null -ne $fileId){$Context.gameWrites++}}
            $proof=@{operation=$State.operation;destination=$Row.destination;sha256=$Row.sha256;identity=$fileId}
            Write-PlayerJson $proofPath $proof
        }
        $proof=Read-PlayerJson $proofPath
        $id=$proof.identity
        if($proof.operation -cne $State.operation -or $proof.destination -cne $Row.destination -or $proof.sha256 -cne $Row.sha256 -or
            $id -cnotmatch '^[0-9a-f]{8}:[0-9a-f]{16}$' -or ($fileId -and $id -cne $fileId)){
            Write-PlayerValidationError 'PlayerSharedStageChanged' @{operation=$State.operation;destination=$Row.destination;sha256=$Row.sha256;createdIdentity=$fileId;identityFormat='Volume and file index'} $proof $proofPath
        }
        $fileId=$id
        $publication=[HF1TW.Player.NativeFile+SharedPublication]::new($staged,$Target,$id,$Row.sha256)
        try{
            $Context.pendingSharedStage=$staged
            Assert-PlayerIdle $Context
            $publication.Publish()
            # Record the actual move immediately. A later close or readback failure cannot undo it.
            $published=$true;$Context.pendingSharedStage=$null
            $Context.gameWrites++;$Context.sharedInstalled=$true
            $Context.sharedInstalledFiles.Add([pscustomobject]@{destination=$Row.destination;sha256=$Row.sha256;identity=$id;operation=$State.operation})
        }finally{$publication.Dispose()}
    }catch{
        # Report retained bytes only if the entry still has the creation/proof identity.
        # A failed secondary observation cannot grant ownership or hide the original refusal.
        $Context.pendingSharedStage=$null
        if($fileId -and -not $published){
            try{
                [void](Assert-PlayerPath $staged)
                if([HF1TW.Player.NativeFile]::HasStagingIdentity($staged,$fileId)){$Context.pendingSharedStage=$staged}
            }catch{Write-HfFailure $_ 'Player.Shared.StageObservation' (Join-Path $Context.records 'failure.original.log') -Quiet}
        }
        throw
    }
    $held=Open-PlayerGuard $target
    if($held.sha256 -cne $Row.sha256 -or $held.identity -cne $id){Write-PlayerValidationError 'PlayerSharedReadback' $proof @{sha256=$held.sha256;identity=$held.identity} $target}
}
# Install only missing loader files. Keep the old journal's actual bytes before a fresh
# transaction, bind each resumable creation to its Windows identity, and retain shared files
# independently of module rollback. A complete borrowed loader needs no journal.
function Install-PlayerShared($Context,$State) {
    if($State.kind -ceq 'Borrowed'){Write-PlayerStage $Context '03' 'SKIP' $Context.messages.loaderReused -Quiet;return}
    if($State.kind -ceq 'CompletePending'){
        Assert-PlayerIdle $Context;Test-PlayerGuardSet
        Complete-PlayerSharedJournal $Context $State
        Write-PlayerStage $Context '03' 'SKIP' $Context.messages.loaderReused -Quiet
        return
    }
    Write-PlayerStage $Context '03' 'RUNNING' $Context.messages.loader
    if($State.kind -ceq 'Absent'){
        $journal=Resolve-PlayerPath (Get-PlayerInstance $Context) 'shared-loader.json'
        $Context.affectedPath=$journal
        $oldHash=$null;$oldIdentity=$null
        if([HF1TW.Player.NativeFile]::Attributes($journal) -ne -1){
            $old=Backup-PlayerOriginal $journal (Join-Path $Context.records 'rollback/shared-loader.original.json')
            $oldHash=$old.sha256;$oldIdentity=$old.identity
        }
        # A concurrent installation can finish after classification. Before replacing
        # its journal, confirm that the original absence still holds for this full set.
        foreach($row in $Context.release.loader){
            $target=Resolve-PlayerPath $Context.game.root $row.destination
            $attributes=[HF1TW.Player.NativeFile]::Attributes($target)
            if($attributes -ne -1){Write-PlayerValidationError 'PlayerSharedAbsenceChanged' 'Absent before publishing fresh transaction' $attributes $target}
        }
        $State.operation=$Context.operation
        $State.area=Resolve-PlayerPath (Get-PlayerInstance $Context) ('loader-'+$State.operation)
        $intent=Resolve-PlayerPath $State.area 'intent.json'
        Write-PlayerJson $intent @{schema='HF1TW.PlayerSharedInstall/2';gameRoot=$Context.game.root;bundleId=$Context.bundleId;files=$Context.release.loader;operation=$State.operation;policy='SharedNeverRemove'}
        $expected=Get-PlayerHash $intent
        Write-PlayerOwnedFile $intent $journal $expected $oldHash $null $oldIdentity
        $held=Open-PlayerGuard $journal
        if($held.sha256 -cne $expected){Write-PlayerValidationError 'PlayerSharedIntentReadback' $expected $held.sha256 $journal}
    }
    foreach($row in $Context.release.loader){
        $target=Resolve-PlayerPath $Context.game.root $row.destination
        if($script:PGuards.ContainsKey($target)){continue}
        Assert-PlayerIdle $Context;Test-PlayerGuardSet
        $Context.affectedPath=$target
        Publish-PlayerSharedFile $Context $State $row $target
    }
    Assert-PlayerIdle $Context;Test-PlayerGuardSet
    Complete-PlayerSharedJournal $Context $State
    Write-PlayerJson (Join-Path $Context.records 'shared-loader.json') @{action='InstalledSharedNeverRemove';operation=$State.operation;files=$Context.sharedInstalledFiles.ToArray()}
}
# Close only the matched transaction. A concurrent verified completion is equivalent.
function Complete-PlayerSharedJournal($Context,$State) {
    $path=Resolve-PlayerPath $State.area 'complete.json'
    try{
        Write-PlayerJson $path @{operation=$State.operation;completedBy=$Context.operation;bundleId=$Context.bundleId;disposition=$State.kind}
    }catch [IO.IOException]{
        $code=$_.Exception.GetBaseException().HResult -band 65535
        if($code -notin @(80,183)){throw}
    }
    $read=Read-PlayerJson $path
    if($read.operation -cne $State.operation -or $read.bundleId -cne $Context.bundleId){Write-PlayerValidationError 'PlayerSharedCompletionReadback' @{operation=$State.operation;bundleId=$Context.bundleId} $read $path}
}
# Locate the previous manifest through the installed tool receipt. Unknown ownership cannot supply an upgrade source.
function Get-PlayerPrior($Context,$Active,$Receipt) {
    if($null -ne $Active -and $Active.phase -ceq 'Installed'){
        $path=Resolve-PlayerPath (Resolve-PlayerPath (Get-PlayerInstance $Context) $Active.tools) 'package-manifest.json'
        if((Get-PlayerHash (Resolve-PlayerPath $Context.game.root $script:PReceipt)) -cne $Active.moduleReceiptSha256){throw 'PlayerActiveModuleReceiptDrift'}
        return [pscustomobject]@{manifest=(Read-PlayerModule $path);hash=(Get-PlayerHash $path);version=$Active.version}
    }
    throw 'PlayerReceiptWithoutKnownPackageAuthority'
}
# Publish verified persistent tools and the installed-state locator after module readback. Report the resulting removal entry.
function Complete-PlayerInstall($Context) {
    $tools=Save-PlayerMaintenanceInstance $Context;$toolRoot=Resolve-PlayerPath (Get-PlayerInstance $Context) $tools
    $state=[ordered]@{schema='HF1TW.PlayerInstallation/1';phase='Installed';bundleId=$Context.bundleId;tools=$tools;toolReceiptSha256=(Get-PlayerHash (Join-Path $toolRoot 'tool-receipt.json'));moduleReceiptSha256=(Get-PlayerHash (Resolve-PlayerPath $Context.game.root $script:PReceipt));version=$Context.release.version;gameRoot=$Context.game.root}
    $existing=if($Context.forceReinstall){$null}else{Read-PlayerActive $Context}
    if($null -eq $existing -or $existing.phase -cne 'Installed' -or $existing.bundleId -cne $state.bundleId -or $existing.moduleReceiptSha256 -cne $state.moduleReceiptSha256){$Context.publishing=$true;Publish-PlayerInstallationState $Context $state}
    $Context.committed=$true
    $Context.uninstall=Join-Path $toolRoot 'uninstall.bat'
    try{
        Write-PlayerStage $Context '05' 'OK' ('Persistent uninstall entry: '+$Context.uninstall) -Quiet
        if($Context.reusedModule){Write-PlayerStage $Context '03' 'SKIP' $Context.messages.sameVersion -Quiet}
    }catch{
        # Verified locator publication is complete. A later progress-log write has
        # no authority to undo the chosen maintenance tools or the verified module.
        Write-HfFailure $_ 'Player.Install.CompletionLog.Secondary' (Join-Path $Context.records 'failure.original.log') -Quiet
    }
}
# Distinguish a fresh installation, update, reinstall, downgrade or repair using both actual destinations and independently verified receipts.
function Get-PlayerInstallDecision($Context) {
    # Classify from both the current destinations and the installation record. An old Removed
    # locator cannot establish absence when real files are present.
    $known=@(Get-PlayerOwnedFile $Context.module|ForEach-Object {$_.destination})+@($script:PReceipt)
    $present=@($known|Where-Object {[HF1TW.Player.NativeFile]::Attributes((Resolve-PlayerPath $Context.game.root $_)) -ne -1})
    $module=Resolve-PlayerPath $Context.game.root 'BepInEx/plugins/HF1TW'
    $existing=$present.Count -gt 0 -or ([IO.Directory]::Exists($module) -and @(Get-ChildItem -LiteralPath $module -Force).Count -gt 0)
    if(-not $existing){
        try{
            $previous=Read-PlayerActive $Context
            if($null -eq $previous -or $previous.phase -ceq 'Removed'){return [pscustomobject]@{kind='Install';installedVersion=$null;reason=$null;requiresForce=$false}}
        }catch{Write-HfFailure $_ 'Player.InstallClassification.OldEvidence' (Join-Path $Context.records 'failure.original.log') -Quiet}
        # An Installed or unreadable record still needs the existing recovery
        # choice; only a clean Removed history is known to be non-installation.
    }
    $version=$Context.messages.unknownVersion
    $plugin=Resolve-PlayerPath $Context.game.root ($script:PModule+'HF1TW.Plugin.dll')
    if([IO.File]::Exists($plugin)){
        try{$name=[Reflection.AssemblyName]::GetAssemblyName($plugin);if($name.Name -ceq 'HF1TW.Plugin'){$version=$name.Version.ToString(3)}}
        catch{Write-HfFailure $_ 'Player.ExistingVersion.Unknown' (Join-Path $Context.records 'failure.original.log') -Quiet}
    }
    $kind='Repair';$reason='unknown'
    try{
        $oldActive=Read-PlayerActive $Context
        $receiptPath=Resolve-PlayerPath $Context.game.root $script:PReceipt
        if(-not [IO.File]::Exists($receiptPath)){throw 'PlayerOwnershipReceiptMissing'}
        $oldReceipt=Read-PlayerJson $receiptPath
        $prior=Get-PlayerPrior $Context $oldActive $oldReceipt
        Assert-PlayerReceipt $oldReceipt $prior.manifest $prior.hash $Context.game.root
        if($oldReceipt.phase -cne 'Complete'){throw 'PlayerIncompleteInstallationNeedsOriginalRecovery'}
        $version=$prior.manifest.version
        if([version]$version -lt [version]$Context.release.version){$kind='Update';$reason=$null}
        elseif([version]$version -gt [version]$Context.release.version){$kind='Downgrade';$reason='downgrade'}
        elseif($prior.hash -cne $Context.release.moduleManifestSha256){$reason='content'}
        else{$kind='Reinstall';$reason=$null}
    }catch{
        # An untrusted old record changes the proposed repair, never grants
        # permission to bypass current source, game, path or shared-loader checks.
        Write-HfFailure $_ 'Player.InstallClassification.OldEvidence' (Join-Path $Context.records 'failure.original.log') -Quiet
        if($_.Exception.Message.Contains('PlayerOwnedFileMissing')){$reason='missing'}
        elseif($_.Exception.Message.Contains('PlayerOwnedFileDrift')){$reason='modified'}
        $parsedVersion=$null
        if([version]::TryParse($version,[ref]$parsedVersion) -and $parsedVersion -gt [version]$Context.release.version){$kind='Downgrade';$reason='downgrade'}
    }
    return [pscustomobject]@{kind=$kind;installedVersion=$version;reason=$reason;requiresForce=($kind -cne 'Update')}
}
# Present the applicable single player choice. Cancellation ends before any game-side writes. Explicit automated actions retain their separate authorization.
function Confirm-PlayerReinstall($Context) {
    $decision=$Context.decision
    if($decision.kind -ceq 'Install'){return}
    Show-PlayerText $Context ($Context.messages.existingVersion -f $decision.installedVersion)
    Show-PlayerText $Context ($(if($decision.kind -ceq 'Update'){$Context.messages.availableVersion}else{$Context.messages.packageVersion}) -f $Context.release.version)
    Show-PlayerText $Context ''
    if($decision.reason){Show-PlayerText $Context ($Context.messages.installReasons[$decision.reason] -f $decision.installedVersion,$Context.release.version) 'Warning'}
    if($decision.requiresForce){Show-PlayerText $Context $Context.messages.reinstallScope;Show-PlayerText $Context ''}
    if($Context.noInput -or $Context.forceReinstall){return}
    if(Read-PlayerConfirmation $Context $Context.messages.prompts[$decision.kind]){
        $Context.forceReinstall=$decision.requiresForce
        Write-PlayerStage $Context '03' 'CONFIRMED' ('Player choice: '+$decision.kind) -Quiet
        Show-PlayerText $Context ''
    }else{$Context.cancelled=$true;Write-PlayerStage $Context '03' 'CANCELLED' $Context.messages.cancelled}
}
# Install or repair in a transaction, keeping actual preimages and publishing the plugin last. On failure reverse only the writes that still match their journal.
function Invoke-PlayerInstall($Context) {
    Confirm-PlayerReinstall $Context
    if($Context.cancelled){return}
    Write-PlayerStage $Context '03' 'RUNNING' $Context.messages.verify
    Protect-PlayerGame $Context;$shared=Get-PlayerSharedState $Context
    $active=if($Context.forceReinstall){$null}else{Read-PlayerActive $Context}
    $receiptPath=Resolve-PlayerPath $Context.game.root $script:PReceipt
    $receipt=$null;$prior=$null;$receiptHash=$null;$receiptIdentity=$null;$activeIdentity=$null
    # Keep the actual locator preimage even when an ordinary update fails
    # during final maintenance publication. This snapshot never grants ownership.
    $activePath=Resolve-PlayerPath (Get-PlayerInstance $Context) 'active.json'
    $Context.affectedPath=$activePath
    $activeAttributes=[HF1TW.Player.NativeFile]::Attributes($activePath)
    if($activeAttributes -ne -1 -and ($activeAttributes -band 16) -ne 0){Write-PlayerValidationError 'PlayerActiveDestinationNotFile' 'File or absent maintenance locator' 'Directory occupies locator' $activePath}
    if($activeAttributes -ne -1){
        [void](Assert-PlayerPath $activePath)
        $original=Backup-PlayerOriginal $activePath (Join-Path $Context.records 'rollback/active.original.json')
        $Context.activeBefore=$original.sha256;$activeIdentity=$original.identity
        $Context.activeBeforeIdentity=$activeIdentity
    }
    if($Context.forceReinstall){
        if([IO.File]::Exists($receiptPath)){$Context.affectedPath=$receiptPath;$receiptHash=Get-PlayerHash $receiptPath}
        $modulePrefix=[IO.Path]::GetFullPath((Join-Path $Context.game.root $script:PModule)).TrimEnd('\')+'\'
        $preserved=@($script:PGuards.Values|Where-Object {$_.path.StartsWith($modulePrefix,[StringComparison]::OrdinalIgnoreCase)}|ForEach-Object {@{path=$_.path;sha256=$_.sha256;bytes=$_.bytes;action='PreservedUnknownContent'}})
        $activeParent=[IO.Path]::GetDirectoryName($activePath)
        $parent=$activeParent;$missing=$false
        while([HF1TW.Player.NativeFile]::Attributes($parent) -eq -1){$missing=$true;$parent=[IO.Path]::GetDirectoryName($parent)}
        [void](Assert-PlayerPath $parent);[HF1TW.Player.NativeFile]::ProbeDirectory($parent,$true)
        if(-not $missing){[HF1TW.Player.NativeFile]::ProbeDirectory($parent,$false)}
        if($Context.activeBefore){[void][HF1TW.Player.NativeFile]::ListedFile($Context.environment.local,$activePath.Substring($Context.environment.local.Length+1).Replace('\','/'),$false)}
        Write-PlayerJson (Join-Path $Context.records 'reinstall-decision.json') @{mode='ExplicitForceReinstall';sourceBundle=$Context.bundleId;packageVersion=$Context.release.version;oldReceiptHash=$receiptHash;oldActiveHash=$Context.activeBefore;oldActiveIdentity=$activeIdentity;preserved=$preserved;targets='Current fixed module payload and ownership receipt only';preferences='NOT_ACCESSED'}
    }elseif([IO.File]::Exists($receiptPath)){
        $receipt=Read-PlayerJson $receiptPath;$receiptHash=Get-PlayerHash $receiptPath;$prior=Get-PlayerPrior $Context $active $receipt
        Assert-PlayerReceipt $receipt $prior.manifest $prior.hash $Context.game.root
        if($receipt.phase -cne 'Complete'){throw 'PlayerIncompleteInstallationNeedsOriginalRecovery'}
        if([version]$prior.version -gt [version]$Context.release.version){throw 'PlayerDowngradeRefused'}
        if([version]$prior.version -eq [version]$Context.release.version -and $prior.hash -cne $Context.release.moduleManifestSha256){throw 'PlayerSameVersionDifferentContent'}
    }else{
        if($null -ne $active -and $active.phase -ceq 'Installed'){throw 'PlayerActiveReceiptMissing'}
        foreach($row in Get-PlayerOwnedFile $Context.module){$path=Resolve-PlayerPath $Context.game.root $row.destination;if(Test-Path -LiteralPath $path){throw ('PlayerUnownedDestination:'+ $path)}}
        $module=Resolve-PlayerPath $Context.game.root 'BepInEx/plugins/HF1TW';if([IO.Directory]::Exists($module) -and @(Get-ChildItem -LiteralPath $module -Force).Count){throw 'PlayerUnownedModuleDirectory'}
    }
    $reuseModule=-not $Context.forceReinstall -and $null -ne $prior -and $prior.hash -ceq $Context.release.moduleManifestSha256
    $knownReceipts=@($receiptHash)
    $accessPaths=@()
    if(-not $reuseModule){
        $accessPaths=@(Get-PlayerOwnedFile $Context.module|ForEach-Object {Join-Path $Context.game.root $_.destination})+@($receiptPath)
    }
    if($shared.kind -in @('Absent','Interrupted')){$accessPaths+=@($Context.release.loader|ForEach-Object {Join-Path $Context.game.root $_.destination}|Where-Object {[HF1TW.Player.NativeFile]::Attributes($_) -eq -1})}
    Test-PlayerInstallAccess $Context $accessPaths
    if($reuseModule){
        # The prior manifest, receipt and live payloads already matched. Retain those
        # exact destination images across loader repair and locator publication.
        foreach($row in $Context.module.moduleFiles){
            $held=Open-PlayerGuard (Resolve-PlayerPath $Context.game.root $row.destination)
            if($held.sha256 -cne $row.sha256){Write-PlayerValidationError 'PlayerReuseModuleDrift' $row.sha256 $held.sha256 $held.path}
        }
        $held=Open-PlayerGuard $receiptPath
        if($held.sha256 -cne $receiptHash -or $held.sha256 -cne $active.moduleReceiptSha256){Write-PlayerValidationError 'PlayerReuseReceiptDrift' $active.moduleReceiptSha256 $held.sha256 $receiptPath}
        $Context.reusedModule=$true
    }else{
        # Backups are confined to this operation, and recorded before any module mutation.
        $changes=New-Object 'Collections.Generic.List[object]'
        $planned=@(Get-PlayerOwnedFile $Context.module)
        # Index only reviewed prior receipt entries. A forced repair instead saves the observed
        # bytes at every fixed destination independently of a broken receipt.
        $oldByPath=@{};if($null -ne $receipt){foreach($row in $receipt.files){$oldByPath[$row.destination]=$row.sha256}}
        foreach($row in $planned){
            $path=Resolve-PlayerPath $Context.game.root $row.destination;$before=$null;$backup=$null;$identity=$null
            $Context.affectedPath=$path
            if([HF1TW.Player.NativeFile]::Attributes($path) -ne -1){
                if(-not $Context.forceReinstall -and -not $oldByPath.ContainsKey($row.destination)){throw ('PlayerUpgradeUnownedDestination:'+ $path)}
                $backup=Resolve-PlayerPath $Context.records ('rollback/'+(Get-PlayerTextHash $row.destination).Substring(0,16)+'.original')
                $original=Backup-PlayerOriginal $path $backup $(if($Context.forceReinstall){''}else{$oldByPath[$row.destination]})
                $before=$original.sha256;$identity=$original.identity
            }
            $changes.Add([pscustomobject]@{path=$path;destination=$row.destination;source=(Resolve-PlayerPath $Context.bundle $row.source);before=$before;beforeIdentity=$identity;after=$row.sha256;backup=$backup;published=$false})
        }
        if($null -ne $receipt){foreach($row in $receipt.files){if($row.destination -cnotin @($planned.destination)){$path=Resolve-PlayerPath $Context.game.root $row.destination;$backup=Resolve-PlayerPath $Context.records ('rollback/'+(Get-PlayerTextHash $row.destination).Substring(0,16)+'.original');Copy-PlayerNew $path $backup $row.sha256;$changes.Add([pscustomobject]@{path=$path;destination=$row.destination;source=$null;before=$row.sha256;after=$null;backup=$backup;published=$false})}}}
        if($receiptHash){$Context.affectedPath=$receiptPath;$backup=Join-Path $Context.records 'rollback/ownership.json';$original=Backup-PlayerOriginal $receiptPath $backup $receiptHash;$receiptIdentity=$original.identity}
        # The provisional receipt records the exact planned ownership before plugin publication. The
        # Complete receipt is a distinct journaled write after payload verification.
        $newReceipt=[ordered]@{schema='HF1TW.Ownership/3';owner='tw.sunny.hf1.taiwanchinese';manifestSha256=$Context.release.moduleManifestSha256;phase='Installing';files=@($planned|ForEach-Object {@{destination=$_.destination;sha256=$_.sha256}});sharedLoaderPolicy='NeverRemove'}
        $newReceiptSource=Join-Path $Context.records 'new-ownership.json';Write-PlayerJson $newReceiptSource $newReceipt
        $changes.Add([pscustomobject]@{path=$receiptPath;destination=$script:PReceipt;source=$newReceiptSource;before=$receiptHash;beforeIdentity=$receiptIdentity;after=(Get-PlayerHash $newReceiptSource);published=$false;backup=$(if($receiptHash){Join-Path $Context.records 'rollback/ownership.json'}else{$null})})
        $newReceipt['phase']='Complete';$completeSource=Join-Path $Context.records 'new-ownership-complete.json';Write-PlayerJson $completeSource $newReceipt
        $complete=[pscustomobject]@{path=$receiptPath;destination=$script:PReceipt;source=$completeSource;before=(Get-PlayerHash $newReceiptSource);after=(Get-PlayerHash $completeSource);backup=$newReceiptSource;published=$false}
        Write-PlayerJson (Join-Path $Context.records 'transaction.json') @{schema='HF1TW.PlayerTransaction/1';operation=$Context.operation;forceReinstall=$Context.forceReinstall;changes=$changes.ToArray();receiptCompletion=$complete;sharedLoaderPolicy='NeverRemove';oldActive=$active;oldActiveSha256=$Context.activeBefore;preferences='NOT_ACCESSED'}
        $knownReceipts+=@($complete.before,$complete.after)
    }
    $attempted=New-Object 'Collections.Generic.List[object]'
    try{
        Install-PlayerShared $Context $shared
        if($reuseModule){
            # Both module and loader are now present, verified and held against drift.
            Assert-PlayerIdle $Context
            Test-PlayerGuardSet
            Complete-PlayerInstall $Context
            return
        }
        Write-PlayerStage $Context '04' 'RUNNING' $Context.messages.progress[$Context.decision.kind]
        # The receipt is installed before publishing the plugin; the plugin DLL is last.
        foreach($change in @($changes|Sort-Object {$_.destination -ceq ($script:PModule+'HF1TW.Plugin.dll')})){
            Assert-PlayerIdle $Context;Test-PlayerGuardSet
            if($change.before -ceq $change.after){continue}
            $Context.affectedPath=$change.path;$Context.gameWrites++
            # Keep the attempt for conflict reporting. Rollback authority begins only when
            # the atomic replacement, creation or exact-handle deletion actually succeeds.
            $attempted.Add($change)
            Write-PlayerTransition $change
        }
        Assert-PlayerIdle $Context;$attempted.Add($complete);Write-PlayerTransition $complete
        Assert-PlayerReceipt (Read-PlayerJson $receiptPath) $Context.module $Context.release.moduleManifestSha256 $Context.game.root -PreserveUnknown:$Context.forceReinstall
        Complete-PlayerInstall $Context
    }catch{
        $primary=$_;Write-HfFailure $primary 'Player.Install.Primary' (Join-Path $Context.records 'failure.original.log') -Quiet
        $rollback=@();$rollbackComplete=$true
        # Only this installation's original and two published receipt images can
        # identify it. A new, unrecognized control file is a competing ownership
        # claim. Absence is handled by the corresponding journal entry itself.
        # The final maintenance locator is the last attempted transition. If it drifted,
        # leave that path alone and still assess independent journal destinations.
        if($null -ne $Context.activeChange){$attempted.Add($Context.activeChange)}
        $conflicts=New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        for($i=$attempted.Count-1;$i -ge 0;$i--){
            $change=$attempted[$i]
            if($conflicts.Contains($change.path)){
                $rollback+=@{path=$change.path;status='PreservedForReview';reason='Later transition on this destination could not be reversed'}
                continue
            }
            try{
                Assert-PlayerIdle $Context
                Test-PlayerGuardSet
                $owner=Get-PlayerDestinationDigest $receiptPath
                if($null -ne $owner -and $owner -cnotin $knownReceipts){
                    Write-PlayerValidationError 'PlayerRollbackOwnershipChanged' $knownReceipts $owner $receiptPath
                }
                if($null -ne $Context.activeChange -and $change.path -ine $activePath){
                    $locator=Get-PlayerDestinationDigest $activePath
                    if($null -ne $locator -and $locator -cnotin @($Context.activeChange.before,$Context.activeChange.after)){
                        Write-PlayerValidationError 'PlayerRollbackLocatorClaimChanged' $Context.activeChange $locator $activePath
                    }
                }
            }catch{
                $rollbackComplete=$false
                Write-HfFailure $_ 'Player.Rollback.GlobalProtection' (Join-Path $Context.records 'failure.original.log') -Quiet
                $rollback+=@{path=$change.path;status='PreservedForReview';reason='Host or protected-file boundary failed';remaining=$i+1}
                break
            }
            try{
                $status=Restore-PlayerTransition $change
                $rollback+=@{path=$change.path;status=$status;published=$change.published}
            }catch{
                $rollbackComplete=$false
                [void]$conflicts.Add($change.path)
                $_.Exception.Data['destination']=$change.path
                $_.Exception.Data['published']=$change.published
                $_.Exception.Data['expectedBefore']=$change.before
                $_.Exception.Data['expectedAfter']=$change.after
                Write-HfFailure $_ 'Player.Rollback.Secondary' (Join-Path $Context.records 'failure.original.log') -Quiet
                $rollback+=@{path=$change.path;status='PreservedForReview';published=$change.published;reason=$_.Exception.Message}
            }
        }
        $Context.rollbackComplete=$rollbackComplete
        $reportPath=Join-Path $Context.records 'rollback-result.json'
        try{
            Write-PlayerJson $reportPath @{complete=$rollbackComplete;results=$rollback;sharedLoader='PreservedNeverRemoved'}
            $Context.rollbackReport='VERIFIED'
        }catch{
            # The observations already describe the actual reversals. A report failure
            # belongs to the evidence channel and cannot replace the install ErrorRecord.
            $Context.rollbackReport='UNAVAILABLE_OR_UNVERIFIED'
            $_.Exception.Data['reportPath']=$reportPath
            $_.Exception.Data['rollbackComplete']=$rollbackComplete
            $_.Exception.Data['rollbackResults']=ConvertTo-Json -InputObject @($rollback) -Depth 12 -Compress
            Write-HfFailure $_ 'Player.Rollback.Report.Secondary' (Join-Path $Context.records 'failure.original.log') -Quiet
        }
        throw $primary
    }
}
# Remove the confirmed fixed list through checked file handles. Record per-target disposition, preserve unlisted content and verify final absence.
function Invoke-PlayerUninstall($Context,[string]$Confirmation) {
    Show-PlayerText $Context $Context.messages.removeScope 'Warning'
    Write-PlayerStage $Context '03' 'RUNNING' $Context.messages.removeScope -Quiet
    Show-PlayerText $Context $Context.messages.removePreserves
    Show-PlayerText $Context ''
    if(-not (Read-PlayerConfirmation $Context $Context.messages.confirm $Confirmation)){Write-PlayerStage $Context '03' 'CANCELLED' $Context.messages.cancelled;$Context.cancelled=$true;return}
    Show-PlayerText $Context ''
    Assert-PlayerIdle $Context
    Write-PlayerStage $Context '04' 'RUNNING' $Context.messages.removing
    $results=New-Object 'Collections.Generic.List[object]';$firstFailure=$null;$permissionFailure=$null
    # This preflight opens DELETE handles without deleting or reading content.
    # It can identify an ACL denial before any game-side mutation.
    foreach($file in $Context.removal.files){
        $target=[IO.Path]::GetFullPath((Join-Path $Context.game.root $file.path))
        $row=[ordered]@{path=$file.path;category=$file.category;target=$target;status='PENDING';preflight='UNKNOWN';residual='UNKNOWN';error=$null}
        $Context.affectedPath=$target
        try{$exists=[HF1TW.Player.NativeFile]::ListedFile($Context.game.root,$file.path,$false);$row.preflight=if($exists){'READY'}else{'ABSENT'}}
        catch{
            $row.status=if(Test-PlayerPermissionFailure $_){'FAILED'}else{'REFUSED'};$row.preflight=$row.status;$row.error=$_.Exception.Message
            $_.Exception.Data['fixedListPath']=$file.path;$_.Exception.Data['fixedListSha256']=$Context.removalSha
            Write-HfFailure $_ 'Player.Uninstall.Preflight' (Join-Path $Context.records 'failure.original.log') -Quiet
            if($null -eq $firstFailure){$firstFailure=$_};if(Test-PlayerPermissionFailure $_){$permissionFailure=$_}
        }
        $results.Add($row)
    }
    Write-PlayerJson (Join-Path $Context.records 'remove-plan.json') @{schema='HF1TW.PlayerRemovePlan/2';fixedListSchema=$Context.removal.schema;fixedListRevision=$Context.removal.revision;fixedListSha256=$Context.removalSha;files=$Context.removal.files;sharedLoader='RemoveListedFilesRegardlessOfOrigin';receiptRequired=$false;targetContentHashRequired=$false;preferences='NOT_ACCESSED';permissionReady=($null -eq $permissionFailure)}
    try{
        if($null -ne $permissionFailure){throw $permissionFailure}
        foreach($row in $results){
            if($row.status -cne 'PENDING'){Write-PlayerStage $Context '04' $row.status ($row.path+' / '+$row.error) -Quiet;continue}
            # Process/update observations are global safety boundaries. A changed
            # observation stops all remaining writes, rather than becoming SKIP.
            Assert-PlayerIdle $Context;$Context.affectedPath=$row.target
            try{
                $Context.gameWrites++
                $deleted=[HF1TW.Player.NativeFile]::ListedFile($Context.game.root,$row.path,$true)
                if($deleted){$row.status='DELETED';$Context.deletedCount++}else{$Context.gameWrites--;$row.status='SKIP'}
                Write-PlayerStage $Context '04' $row.status $row.path -Quiet
            }catch{
                $row.status=if($_.Exception.ToString().Contains('PlayerReparsePoint') -or $_.Exception.ToString().Contains('PlayerRemovalFileIsDirectory')){'REFUSED'}else{'FAILED'}
                $row.error=$_.Exception.Message;$_.Exception.Data['fixedListPath']=$row.path;$_.Exception.Data['fixedListSha256']=$Context.removalSha
                Write-HfFailure $_ 'Player.Uninstall.Item' (Join-Path $Context.records 'failure.original.log') -Quiet
                Write-PlayerStage $Context '04' $row.status ($row.path+' / '+$row.error) -Quiet
                if($null -eq $firstFailure){$firstFailure=$_}
            }
        }
        if($null -ne $firstFailure){throw $firstFailure}
        # Optional installation bookkeeping must never authorize or obstruct
        # deletion. Corrupt state is retained with its original diagnostic.
        $activePath=Resolve-PlayerPath (Get-PlayerInstance $Context) 'active.json'
        if([IO.File]::Exists($activePath)){
            try{
                $Context.activeRemovalBefore=Get-PlayerHash $activePath
                $active=Read-PlayerJson $activePath
                Assert-PlayerObjectShape $active @('schema','phase','bundleId','tools','toolReceiptSha256','moduleReceiptSha256','version','gameRoot')
                if($active.schema -cne 'HF1TW.PlayerInstallation/1' -or $active.gameRoot -cne $Context.game.root){throw 'PlayerActiveState'}
                $active['phase']='Removed';$active['moduleReceiptSha256']=$null;Publish-PlayerInstallationState $Context $active
            }catch{Write-HfFailure $_ 'Player.Uninstall.OptionalStatePreserved' (Join-Path $Context.records 'failure.original.log') -Quiet;Write-PlayerStage $Context '05' 'SKIP' $Context.messages.statePreserved}
        }
    }finally{
        foreach($row in $results){
            try{
                [void](Assert-PlayerPath $row.target)
                $row.residual=if([HF1TW.Player.NativeFile]::Attributes($row.target) -eq -1){'ABSENT'}else{'PRESENT'}
            }catch{$row.residual='UNSAFE_OR_UNREADABLE';Write-HfFailure $_ 'Player.Uninstall.Residual' (Join-Path $Context.records 'failure.original.log') -Quiet}
            if($row.status -ceq 'PENDING'){$row.status='NOT_ATTEMPTED'}
        }
        $Context.removalResults=$results.ToArray()
        Write-PlayerJson (Join-Path $Context.records 'uninstall-results.json') @{schema='HF1TW.PlayerRemovalResults/1';fixedListSha256=$Context.removalSha;files=$Context.removalResults;deleted=$Context.deletedCount;successful=(@($results|Where-Object {$_.status -cnotin @('DELETED','SKIP') -or $_.residual -cne 'ABSENT'}).Count -eq 0);tools='RETAINED';diagnostics='RETAINED'}
    }
    # A successful delete request does not prove the path remained absent. Treat any surviving
    # or unreadable listed file as an incomplete removal.
    $remaining=@($Context.removalResults|Where-Object {$_.residual -cne 'ABSENT'})
    if($remaining.Count){Write-PlayerValidationError 'PlayerRemovalReadback' 'All listed files absent after successful removal' $remaining $Context.game.root}
    Write-PlayerStage $Context '04' 'OK' $(if($Context.deletedCount -eq 0){$Context.messages.notInstalled}else{$Context.messages.removed}) -Quiet
}
# Publish an exact regular-file replacement or a new file by a same-directory rename.
# Set the optional journal flag immediately after publication, before independent readback.
function Write-PlayerOwnedFile([string]$Source,[string]$Target,[string]$Expected,[string]$Prior,$Change=$null,[string]$PriorIdentity='') {
    $before=if($Prior){$Prior}else{$null}
    $temporary=$Target+'.hf1tw-'+[Guid]::NewGuid().ToString('N')+'.tmp'
    $failureRecord=$null
    try{
        $stagedIdentity=$null;$currentIdentity=$null
        Copy-PlayerNew $Source $temporary $Expected ([ref]$stagedIdentity)
        $observed=Get-PlayerDestinationDigest $Target ([ref]$currentIdentity)
        if($observed -cne $before){
            $reason=if($null -eq $observed){'PlayerBeforeWriteMissing'}else{'PlayerBeforeWriteDrift'}
            Write-PlayerValidationError $reason $(if($null -eq $before){'Absent'}else{$before}) $(if($null -eq $observed){'Absent'}else{$observed}) $Target
        }
        if($PriorIdentity -and $PriorIdentity -cne $currentIdentity){Write-PlayerValidationError 'PlayerDestinationIdentityDrift' $PriorIdentity $currentIdentity $Target}
        if($null -eq $before){[IO.File]::Move($temporary,$Target)}
        elseif($before -cne $Expected){[IO.File]::Replace($temporary,$Target,[System.Management.Automation.Language.NullString]::Value)}
        else{return}
        if($null -ne $Change){
            $Change.published=$true
            if($Change.PSObject.Properties['publishedIdentity']){$Change.publishedIdentity=$stagedIdentity}
        }
        $actual=Get-PlayerDestinationDigest $Target ([ref]$currentIdentity)
        if($actual -cne $Expected){Write-PlayerValidationError 'PlayerAfterWriteDrift' $Expected $actual $Target}
        if($null -ne $Change -and $Change.PSObject.Properties['publishedIdentity'] -and $currentIdentity -cne $stagedIdentity){
            Write-PlayerValidationError 'PlayerLocatorIdentityDrift' $stagedIdentity $currentIdentity $Target
        }
    }catch{$failureRecord=$_;throw}
    finally{
        try{
            $staged=Get-PlayerDestinationDigest $temporary
            if($null -ne $staged){
                if($staged -cne $Expected){Write-PlayerValidationError 'PlayerTemporaryDrift' $Expected $staged $temporary}
                [HF1TW.Player.NativeFile]::DeleteMatching($temporary,$Expected)
            }
        }catch{
            if($null -eq $failureRecord){throw}
            $failureRecord.Exception.Data['temporaryCleanupSecondary']=Format-HfFailure $_ 'Player.TempCleanup.Secondary'
        }
    }
}

# Apply the journal's forward state once. A successful deletion is a published absence;
# an externally missing destination observed before mutation never sets that flag.
function Write-PlayerTransition($Change) {
    if($null -ne $Change.after){
        Write-PlayerOwnedFile $Change.source $Change.path $Change.after $Change.before $Change
        return
    }
    [void](Assert-PlayerPath $Change.path)
    [HF1TW.Player.NativeFile]::DeleteMatching($Change.path,$Change.before)
    $Change.published=$true
    $remaining=Get-PlayerDestinationDigest $Change.path
    if($null -ne $remaining){Write-PlayerValidationError 'PlayerDeleteReadback' 'Absent' $remaining $Change.path}
}

# Reverse only a known publication whose actual state still equals its postimage. Null
# denotes an observed absence on either side. Recheck the restored state independently.
function Restore-PlayerTransition($Change) {
    $currentIdentity=$null
    $actual=Get-PlayerDestinationDigest $Change.path ([ref]$currentIdentity)
    if($actual -ceq $Change.before){return 'AlreadyOriginal'}
    if(-not $Change.published -or $actual -cne $Change.after){
        $shown=if($null -eq $actual){'Absent'}else{$actual}
        Write-PlayerValidationError 'PlayerRollbackDrift' @{before=$Change.before;after=$Change.after;published=$Change.published} $shown $Change.path
    }
    # A byte-identical locator installed by an independent writer has a distinct
    # file index. Only the directory entry published from our staging file is reversible.
    $publishedIdentity=if($Change.PSObject.Properties['publishedIdentity']){$Change.publishedIdentity}
    if($publishedIdentity -and $publishedIdentity -cne $currentIdentity){
        Write-PlayerValidationError 'PlayerLocatorIdentityDrift' $publishedIdentity $currentIdentity $Change.path
    }
    if($null -ne $Change.before){
        Write-PlayerOwnedFile $Change.backup $Change.path $Change.before $actual $null $publishedIdentity
    }else{
        [HF1TW.Player.NativeFile]::DeleteMatching($Change.path,$Change.after,$publishedIdentity)
    }
    $observed=Get-PlayerDestinationDigest $Change.path
    if($observed -cne $Change.before){Write-PlayerValidationError 'PlayerRollbackReadback' $(if($null -eq $Change.before){'Absent'}else{$Change.before}) $(if($null -eq $observed){'Absent'}else{$observed}) $Change.path}
    return 'RestoredVerifiedOriginal'
}
