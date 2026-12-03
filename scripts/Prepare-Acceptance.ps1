#requires -Version 7.4
<#
.SYNOPSIS
Binds an engineering observation to this source tree, a player candidate, and a selected host.
.DESCRIPTION
Preparation only reads the host. The output is a private, standalone controller with
reproducible inputs. Its existence does not establish operator or launch authorization.
#>
param([string]$CandidateRoot,[string]$DependencyRoot,[string]$GameRoot,[string]$OutputRoot,
      [string]$ObservationPlan,[string]$PriorPackageRoot,[ValidateRange(0.1,300)][double]$LaunchTimeoutSeconds=300)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Deployment.ps1')
try {
    foreach($value in @($CandidateRoot,$GameRoot,$DependencyRoot,$OutputRoot,$ObservationPlan)){
        if(-not $value -or -not [IO.Path]::IsPathFullyQualified($value)){throw 'Explicit absolute preparation paths are required'}
        Assert-NoReparsePath $value
    }
    $output=[IO.Path]::GetFullPath($OutputRoot).TrimEnd('\','/')
    Assert-ArtifactPath $output
    if(Test-Path -LiteralPath $output){throw ('Output already exists: '+$output)}
    foreach($protected in @($CandidateRoot,$GameRoot,$DependencyRoot,$script:ProjectRoot,$PriorPackageRoot)|Where-Object {$_}){
        $bound=[IO.Path]::GetFullPath($protected).TrimEnd('\','/')
        if($output -ieq $bound -or $output.StartsWith($bound+'\',[StringComparison]::OrdinalIgnoreCase) -or $bound.StartsWith($output+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('Preparation output overlaps '+$bound)}
    }
    $manifest=Read-Package (Join-Path $CandidateRoot 'package')
    $package=$manifest.Manifest
    $outer=Read-HfStrictJson (Join-Path $CandidateRoot 'player-manifest.json') 20
    if($outer.schema -cne 'HF1TW.PlayerBundle/2' -or $outer.moduleManifestSha256 -cne $manifest.ManifestSha256){throw 'Outer/inner package identity mismatch'}
    # If a product is already installed, bind the exact original receipt to the corresponding
    # prior manifest. An absent installation is recorded as absence.
    $receiptPath=Resolve-SafeDestination $GameRoot $script:ReceiptRelative
    $originalHash=$null;$receiptHash=$null
    if([IO.File]::Exists($receiptPath)){
        $prior=if($PriorPackageRoot){Read-Package $PriorPackageRoot}else{$manifest}
        $receipt=Read-HfStrictJson $receiptPath
        if($receipt.phase -cne 'Complete' -or $receipt.schema -cne 'HF1TW.Ownership/3' -or $receipt.owner -cne $script:ModuleOwner -or $receipt.manifestSha256 -cne $prior.ManifestSha256){throw 'The existing installation needs its matching product manifest'}
        if($receipt.files.Count -ne $prior.Manifest.moduleFiles.Count){throw 'Original receipt has an unexpected file count'}
        foreach($file in $prior.Manifest.moduleFiles){
            if(@($receipt.files|Where-Object {$_.destination -ceq $file.destination -and $_.sha256 -ceq $file.sha256}).Count -ne 1){throw ('Unverified original file: '+$file.destination)}
        }
        $originalHash=$prior.ManifestSha256;$receiptHash=Get-Sha256 $receiptPath
    }
    # Preserve the host's actual shared files as borrowed inputs. Partial ownership is ambiguous
    # and does not authorize filling in another loader distribution.
    $missingRequired=@();$missingMarker=$false
    $loader=@(foreach($file in $package.sharedLoaderFiles){
        $path=Resolve-SafeDestination $GameRoot $file.destination
        if([IO.File]::Exists($path)){
            $sha=Get-Sha256 $path
            if($sha -cne $file.sha256){Assert-HfInstalledLoaderFile $path $file.destination}
            [pscustomobject]@{path=$file.destination;sha256=$sha}
        }elseif([IO.Directory]::Exists($path)){throw "Expected loader file or absence: path=$path observed=directory"}
        elseif($file.destination -ceq '.doorstop_version'){$missingMarker=$true}
        else{$missingRequired+=$file.destination}
    })
    if($loader.Count -and $missingRequired.Count){throw ('Incomplete pre-existing loader: root='+$GameRoot+' missing='+($missingRequired -join ', '))}
    # A nonempty borrowed set explicitly binds the marker's absence. An empty set still
    # means this transaction must stage the entire verified distribution and undo its writes.
    if($loader.Count -and $missingMarker){$loader+=@([pscustomobject]@{path='.doorstop_version';sha256=$null})}
    $observation=Read-GameObservation $GameRoot
    if(-not $observation.BaselineAvailable){throw ('Host unavailable: '+($observation|ConvertTo-Json -Compress))}
    $official=@(foreach($key in $observation.Hashes.Keys){@{path=$key;sha256=$observation.Hashes[$key]}})
    foreach($name in @('Unity.TextMeshPro.dll','UnityEngine.TextCoreModule.dll','UnityEngine.UI.dll','UnityEngine.CoreModule.dll')){
        $rel='HouseFlipper_Data/Managed/'+$name
        $official+=@{path=$rel;sha256=(Get-Sha256 (Resolve-SafeDestination $GameRoot $rel))}
    }
    # Archive exact product payloads, the prepared human observation plan, and
    # the controller's direct source dependencies. It never embeds game files.
    $inputs=[ordered]@{'manifest.json'=(Join-Path $manifest.Root 'manifest.json');'observation-plan.md'=$ObservationPlan}
    foreach($file in $package.moduleFiles){$inputs[$file.source]=Resolve-SafeDestination $manifest.Root $file.source}
    if(-not $loader.Count){foreach($file in $package.sharedLoaderFiles){
        $rel='loader/'+$file.destination;$source=Resolve-SafeDestination $CandidateRoot $rel
        if((Get-Sha256 $source) -cne $file.sha256){throw ('Candidate loader file changed: '+$source)}
        $inputs[$rel]=$source
    }}
    foreach($name in @('TranslationRuntimeTest.ps1','Translation.Persistent.ps1','Translation.PlayerPreferences.ps1','TranslationDeployment.ps1','GameProcess.ps1','Diagnostics.ps1','Deployment.ps1','Deployment.Identity.cs','Common.ps1','FailureText.ps1','player/HostChecks.ps1')){
        $inputs['scripts/'+$name]=Join-Path $PSScriptRoot $name
    }
    [void][IO.Directory]::CreateDirectory($output)
    $archivePath=Join-Path $output 'control.zip'
    $archive=[IO.Compression.ZipFile]::Open($archivePath,[IO.Compression.ZipArchiveMode]::Create)
    try {$files=@(foreach($rel in $inputs.Keys){
        $path=$inputs[$rel];Assert-NoReparsePath $path
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$path,$rel)
        [pscustomobject]@{path=$rel;sha256=(Get-Sha256 $path)}
    })} finally {$archive.Dispose()}
    # The standalone controller binds its inputs, host observations and original ownership
    # independently of the source checkout; Recovery must reuse the same identity.
    $identity=[ordered]@{schema='HF1TW.Acceptance/1';classification='ManualObservation';manifestSha256=$manifest.ManifestSha256;files=$files;officialFiles=$official;launchTimeoutSeconds=$LaunchTimeoutSeconds;hostBinding=@{receiptSha256=$receiptHash;originalManifestSha256=$originalHash;sharedLoaderFiles=$loader}}
    # Integer-only control metadata except for execution reports.
    $identity.launchTimeoutSeconds=[int][Math]::Ceiling($LaunchTimeoutSeconds)
    $encoded=[Text.UTF8Encoding]::new($false)
    $identityBytes=$encoded.GetBytes(($identity|ConvertTo-Json -Depth 12))
    $prepared=@{dependency=[IO.Path]::GetRelativePath($output,$DependencyRoot);source=[IO.Path]::GetRelativePath($output,$script:ProjectRoot);artifacts='.'}
    $template=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TranslationRuntimeEntry.template.ps1'))
    $body=$template.Replace('__IDENTITY_BASE64__',[Convert]::ToBase64String($identityBytes)).Replace('__IDENTITY_SHA__',(Get-ByteSha256 $identityBytes)).Replace('__ARCHIVE_SHA__',(Get-Sha256 $archivePath)).Replace('__ARCHIVE_BASE64__',[Convert]::ToBase64String([IO.File]::ReadAllBytes($archivePath)))
    $body=$body.Replace('__PREPARED_PATHS_BASE64__',[Convert]::ToBase64String($encoded.GetBytes(($prepared|ConvertTo-Json -Compress)))).Replace('__ENTRY_BODY_SHA__',('0'*64))
    # Hash the template with the digest slot zeroed, then fill that single slot. Verification
    # re-creates the canonical bytes before any delegation.
    $selfHash=Get-ByteSha256 ([Text.Encoding]::ASCII.GetBytes($body))
    $body=$body.Replace(("`$entryBodySha256 = '"+('0'*64)+"'"),("`$entryBodySha256 = '"+$selfHash+"'"))
    $entry=Join-Path $output 'Observe.ps1'
    [IO.File]::WriteAllText($entry,$body,[Text.Encoding]::ASCII)
    Write-NewJson (Join-Path $output 'entry.json') ([pscustomobject]@{path=$entry;sha256=(Get-Sha256 $entry);manifestSha256=$manifest.ManifestSha256;references=$files;status='Prepared'})
} catch {Write-HfFailure $_ 'Acceptance.Preparation';exit 1}

