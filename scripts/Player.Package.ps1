# Private final-assembly step. The public Package.ps1 entry has verified the
# immutable sources, completed build and full suite before supplying this proof.
. (Join-Path $PSScriptRoot 'Archive.ps1')

# Assemble the player bundle from staged bytes, preserve third-party materials,
# verify the reopened archive, then return the actual candidate identity.
function Write-PlayerBundle {
    param([object]$Context,[string]$ModuleRoot,[object]$Proof,[string]$ThirdPartyRoot,[string]$OutputRoot)
    $script:DependencyRoot=$Context.dependencyRoot
    $script:LoaderZip=Join-Path $Context.dependencyRoot 'BepInEx_win_x64_5.4.23.6.zip'
    $module=Read-Package $ModuleRoot
    $expected=@{}
    foreach ($file in @($proof.binaries)+@($proof.inputs | Where-Object path -CEQ 'data/translations/zh-TW.json')) {
        $expected[[IO.Path]::GetFileName($file.path)]=$file.sha256
    }
    foreach ($file in $module.Manifest.moduleFiles) {
        if ($expected[[IO.Path]::GetFileName($file.destination)] -cne $file.sha256) {
            throw "Staged payload differs from tested input: $($file.destination)"
        }
    }
    $identity=Get-HfModuleIdentity $context.workspace
    $compiled=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $moduleRoot 'module/HF1TW.Core.dll'))).GetType('HF1TW.Core.ModuleIdentity',$true)
    foreach($key in @('Id','Name','Version')){if($compiled.GetField($key).GetRawConstantValue() -cne $identity.($key.ToLowerInvariant())){throw ('PlayerCompiledModuleIdentity:'+ $key)}}
    if($module.Manifest.name -cne $identity.name -or $module.Manifest.version -cne $identity.version){throw 'PlayerModuleIdentityMismatch'}
    # The fixed player removal policy must cover exactly this module, its receipt and the documented shared components.
    $policyPath=Join-Path $context.workspace 'data/player/removal-list.json'
    $expectedPolicy=& { . (Join-Path $context.workspace 'scripts/player/PlayerEngine.ps1'); Get-PlayerRemovalPolicyDigest }
    $observedPolicy=Get-Sha256 $policyPath
    if($observedPolicy -cne $expectedPolicy){throw "Removal policy identity mismatch: path=$policyPath expected=$expectedPolicy observed=$observedPolicy"}
    $removal=Read-HfStrictJson $policyPath
    $expectedRemoval=@($module.Manifest.moduleFiles.destination)+@('BepInEx/plugins/HF1TW/ownership.json')+@($module.Manifest.sharedLoaderFiles.destination)
    $expectedRemoval=@($expectedRemoval|Sort-Object -Unique)
    if($removal.schema -cne 'HF1TW.PlayerRemoval/1' -or $removal.revision -lt 1 -or @($removal.files).Count -ne $expectedRemoval.Count -or @($removal.files.path|Sort-Object -Unique).Count -ne $expectedRemoval.Count){throw 'PlayerRemovalListSet'}
    foreach($row in $removal.files){
        if($row.path -cnotin $expectedRemoval){throw ('PlayerRemovalListUnexpected:'+ $row.path)}
        $category=if($row.path -cin $module.Manifest.sharedLoaderFiles.destination){'SharedLoader'}elseif($row.path -ceq 'BepInEx/plugins/HF1TW/ownership.json'){'Receipt'}else{'Module'}
        if($row.category -cne $category){throw 'PlayerRemovalListCategory'}
    }
    $output=[IO.Path]::GetFullPath($OutputRoot);Assert-ArtifactPath $output;Assert-NoReparsePath $output
    if(Test-Path -LiteralPath $output){throw 'PlayerOutputMustBeNew'}
    foreach($protected in @($context.sourceRoot,$context.workspace,$context.dependencyRoot,$context.gameRoot,$ThirdPartyRoot,$moduleRoot)){
        $full=[IO.Path]::GetFullPath($protected).TrimEnd('\','/')
        if($output -ieq $full -or $output.StartsWith($full+'\',[StringComparison]::OrdinalIgnoreCase) -or $full.StartsWith($output.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'PlayerOutputOverlapsProtectedInput'}
    }
    [void][IO.Directory]::CreateDirectory($output)
    $bundle=Join-Path $output 'bundle';[void][IO.Directory]::CreateDirectory($bundle)
    # The verified stage or source input supplies the hash. Verify the destination
    # after the copy; the later ZIP check is independent of this in-memory receipt.
    $sourceHashes=@{}
    foreach ($inputFile in $proof.inputs) {
        $sourceHashes[[IO.Path]::GetFullPath((Join-Path $context.workspace $inputFile.path))]=$inputFile.sha256
    }
    function Copy-PlayerInput([string]$Source,[string]$Relative,[string]$ExpectedHash) {
        $target=Resolve-SafeDestination $bundle $Relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy($Source,$target,$false)
        if (-not $ExpectedHash) { $ExpectedHash=$sourceHashes[[IO.Path]::GetFullPath($Source)] }
        if (-not $ExpectedHash) { throw "Missing source identity for $Source -> $target" }
        $observed=Get-Sha256 $target
        if ($observed -cne $ExpectedHash) { throw "Player copy mismatch at $target expected=$ExpectedHash observed=$observed" }
    }
    $support=@('Player.ps1','PlayerEngine.ps1','PlayerCrashEvidence.ps1','PlayerConsole.ps1','PlayerSupport.cs','HostChecks.ps1','HostChecks.cs')
    foreach($name in $support){Copy-PlayerInput (Join-Path $context.workspace ('scripts/player/'+$name)) ('tools/'+$name)}
    Copy-PlayerInput (Join-Path $context.workspace 'scripts/FailureText.ps1') 'tools/FailureText.ps1'
    Copy-PlayerInput (Join-Path $context.workspace 'data/player/messages.zh-TW.json') 'tools/messages.zh-TW.json'
    Copy-PlayerInput (Join-Path $context.workspace 'data/player/removal-list.json') 'tools/removal-list.json'
    Write-NewJson (Join-Path $bundle 'tools/module-identity.json') $identity
    foreach($name in @('install.bat','uninstall.bat','diagnostics.bat')){Copy-PlayerInput (Join-Path $context.workspace ('scripts/player/'+$name)) $name}
    foreach ($file in $module.Manifest.moduleFiles) {
        Copy-PlayerInput (Resolve-SafeDestination $moduleRoot $file.source) ('package/'+$file.source) $file.sha256
    }
    Copy-PlayerInput (Join-Path $moduleRoot 'manifest.json') 'package/manifest.json' $module.ManifestSha256
    $thirdParty=Read-HfStrictJson (Join-Path $context.workspace 'data/player/third-party.json')
    foreach($row in @($thirdParty.licenses)+@($thirdParty.doorstopSource)){
        $path=Resolve-SafeDestination $ThirdPartyRoot $row.file
        if((Get-Sha256 $path) -cne $row.sha256){throw ('PlayerThirdPartyRightsInputMismatch:'+ $path)}
        Copy-PlayerInput $path ('third-party/'+$row.file) $row.sha256
    }
    $playerTitle=(Read-HfStrictJson (Join-Path $context.workspace 'data/player/messages.zh-TW.json')).title
    $playerReadme=[IO.File]::ReadAllText((Join-Path $context.workspace 'docs/player-readme.template.md')).Replace('{{MODULE_NAME}}',$playerTitle).Replace('{{MODULE_VERSION}}',$identity.version)
    if($playerReadme -match '\{\{MODULE_'){throw 'PlayerReadmeIdentityUnresolved'}
    [IO.File]::WriteAllText((Join-Path $bundle 'README.md'),$playerReadme,[Text.UTF8Encoding]::new($false))
    Copy-PlayerInput (Join-Path $context.workspace 'LICENSE') 'LICENSE'
    Copy-PlayerInput (Join-Path $context.workspace 'docs/third-party-sources.md') 'third-party/THIRD-PARTY-NOTICES.md'
    # Extract only the loader entries described by the verified module manifest.
    $loaderArchive=Join-Path $context.dependencyRoot 'BepInEx_win_x64_5.4.23.6.zip'
    if((Get-Sha256 $loaderArchive) -cne $thirdParty.loaderArchiveSha256 -or $module.Manifest.loaderArchiveSha256 -cne $thirdParty.loaderArchiveSha256){throw 'PlayerLoaderArchiveIdentity'}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive=[IO.Compression.ZipFile]::OpenRead($loaderArchive)
    try{
        foreach($file in $module.Manifest.sharedLoaderFiles){
            $target=Resolve-SafeDestination $bundle ('loader/'+$file.destination);[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            $entry=$archive.GetEntry($file.archiveEntry);if($null -eq $entry){throw 'PlayerLoaderArchiveEntryMissing'}
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$target,$false)
            if((Get-Sha256 $target) -cne $file.sha256){throw 'PlayerLoaderReadback'}
        }
    }finally{$archive.Dispose()}
    $game=Read-HfStrictJson (Join-Path $context.workspace 'data/player/safety.json')
    # Inventory the complete delivery after the last generated or copied file is closed.
    $rows=@(foreach($file in Get-ChildItem -LiteralPath $bundle -File -Recurse -Force){[pscustomobject]@{path=$file.FullName.Substring($bundle.Length+1).Replace('\','/');sha256=(Get-Sha256 $file.FullName);bytes=$file.Length}})
    $rows=@($rows|Sort-Object path)
    $manifest=[ordered]@{schema='HF1TW.PlayerBundle/2';name=$identity.name;version=$identity.version;moduleManifestSha256=$module.ManifestSha256;files=$rows;game=$game;loader=@($module.Manifest.sharedLoaderFiles|ForEach-Object {[pscustomobject]@{destination=$_.destination;sha256=$_.sha256;ownership='SharedNeverRemove'}});thirdParty=$thirdParty;removalListSha256=(Get-Sha256 (Join-Path $bundle 'tools/removal-list.json'));moduleIdentitySha256=(Get-Sha256 (Join-Path $bundle 'tools/module-identity.json'))}
    Write-NewJson (Join-Path $bundle 'player-manifest.json') $manifest
    $sums=@($rows|ForEach-Object {$_.sha256+'  '+$_.path})+@((Get-Sha256 (Join-Path $bundle 'player-manifest.json'))+'  player-manifest.json')
    [IO.File]::WriteAllLines((Join-Path $bundle 'SHA256SUMS.txt'),$sums,[Text.UTF8Encoding]::new($false))
    [void](Read-Package (Join-Path $bundle 'package'))
    $zip=Join-Path $output ('HF1TW-Player-'+$module.Manifest.version+'.zip')
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,$zip)
    $archiveReadback=Assert-PlayerArchive $bundle $zip
    Write-NewJson (Join-Path $output 'archive-readback.json') $archiveReadback
    $result=[ordered]@{schema='HF1TW.PlayerCandidate/1';status='OFFLINE_CANDIDATE_REQUIRES_PLAYER_ISOLATION';archive=$zip;archiveSha256=(Get-Sha256 $zip);bundle=$bundle;bundleManifestSha256=(Get-Sha256 (Join-Path $bundle 'player-manifest.json'));moduleManifestSha256=$module.ManifestSha256;version=$module.Manifest.version;files=$rows.Count+2;modulePayloadCount=@($module.Manifest.moduleFiles).Count;loaderFileCount=@($manifest.loader).Count;testResultSha256=(Get-Sha256 (Join-Path $context.workspace 'artifacts/test-result.json'));runtime='WindowsPowerShell5.1_DotNetFramework';game='NOT_EXECUTED';visual='VISUAL_UNVERIFIED'}
    Write-NewJson (Join-Path $output 'candidate.json') $result
    return [pscustomobject]$result
}
