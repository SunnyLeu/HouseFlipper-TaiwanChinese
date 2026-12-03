$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$script:ProjectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$script:DefaultGameRoot = $env:HF1TW_GAME_ROOT
$taskDependencyVariable = Get-Variable -Name DependencyRoot -Scope Script -ErrorAction Ignore
$script:DependencyRoot = if ($taskDependencyVariable -and $taskDependencyVariable.Value) { $taskDependencyVariable.Value } else { $env:HF1TW_DEPENDENCY_ROOT }
$script:LoaderZip = if ($script:DependencyRoot) { Join-Path $script:DependencyRoot 'BepInEx_win_x64_5.4.23.6.zip' } else { $null }

. (Join-Path $PSScriptRoot 'FailureText.ps1')

# Decode a native stream strictly. Preserve raw bytes even when the current Windows code page is the only usable interpretation.
function Convert-HfNativeText {
    param([byte[]]$Bytes)
    try{return [pscustomobject]@{text=[Text.UTF8Encoding]::new($false,$true).GetString($Bytes);encoding='utf-8';status='StrictDecode'}}
    catch [Text.DecoderFallbackException]{
        # Native Windows children can use the system OEM code page. This is an explicit
        # decoding interpretation; the original bytes remain authoritative and reversible.
        $taskCodePage=[Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage
        try{
            $taskEncoding=[Text.Encoding]::GetEncoding($taskCodePage,[Text.EncoderExceptionFallback]::new(),[Text.DecoderExceptionFallback]::new())
            return [pscustomobject]@{text=$taskEncoding.GetString($Bytes);encoding=$taskEncoding.WebName;status='SystemOemInterpretation; verify original bytes'}
        }catch{return [pscustomobject]@{text='';encoding='unknown';status=('DecodeFailed; original bytes retained; '+(Format-HfFailure $_ 'NativeDecode'))}}
    }
}

# Run an explicit command without a shell, close stdin, drain both streams, and persist original bytes and exit status in the supplied evidence directory.
function Invoke-HfNative {
    param([Parameter(Mandatory)][string]$FilePath,[string[]]$Arguments=@(),[string]$EvidenceDirectory,[string]$Activity)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName=$FilePath;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardInput=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.WorkingDirectory=(Get-Location).ProviderPath
    foreach($taskArgument in $Arguments){[void]$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskInfo
    $taskResult=$null
    try{
        $elapsed=[Diagnostics.Stopwatch]::StartNew()
        if ($Activity) { Write-Information -InformationAction Continue "Starting $Activity. Evidence directory: $EvidenceDirectory" }
        if(-not $taskProcess.Start()){throw 'NativeProcessNotStarted'}
        $taskProcess.StandardInput.Close()
        $taskOutBytes=[IO.MemoryStream]::new();$taskErrBytes=[IO.MemoryStream]::new()
        $taskOut=$taskProcess.StandardOutput.BaseStream.CopyToAsync($taskOutBytes);$taskErr=$taskProcess.StandardError.BaseStream.CopyToAsync($taskErrBytes)
        # The byte-copy tasks continue draining both streams during progress updates.
        # Elapsed time describes observed work and never predicts completion.
        if ($Activity) {
            while (-not $taskProcess.WaitForExit(30000)) {
                Write-Information -InformationAction Continue "$Activity is running ($([int]$elapsed.Elapsed.TotalSeconds) seconds)."
            }
        } else { $taskProcess.WaitForExit() }
        [void]$taskOut.GetAwaiter().GetResult();[void]$taskErr.GetAwaiter().GetResult()
        $taskRawOut=$taskOutBytes.ToArray();$taskRawErr=$taskErrBytes.ToArray();$taskOutBytes.Dispose();$taskErrBytes.Dispose()
        $taskDecodedOut=Convert-HfNativeText $taskRawOut;$taskDecodedErr=Convert-HfNativeText $taskRawErr
        $taskResult=[pscustomobject]@{started=$true;executable=$FilePath;arguments=$Arguments;workingDirectory=$taskInfo.WorkingDirectory;elapsedMilliseconds=$elapsed.ElapsedMilliseconds;exitCode=$taskProcess.ExitCode;stdout=$taskDecodedOut.text;stderr=$taskDecodedErr.text;stdoutEncoding=$taskDecodedOut.encoding;stderrEncoding=$taskDecodedErr.encoding;stdoutDecoding=$taskDecodedOut.status;stderrDecoding=$taskDecodedErr.status;stdoutBase64=[Convert]::ToBase64String($taskRawOut);stderrBase64=[Convert]::ToBase64String($taskRawErr)}
        if($EvidenceDirectory){
            $taskPrefix=Join-Path $EvidenceDirectory ('native-'+[guid]::NewGuid().ToString('N'))
            try{
                [IO.File]::WriteAllBytes($taskPrefix+'.stdout.original.bin',$taskRawOut)
                [IO.File]::WriteAllBytes($taskPrefix+'.stderr.original.bin',$taskRawErr)
                [IO.File]::WriteAllText($taskPrefix+'.stdout.txt',$taskResult.stdout,[Text.UTF8Encoding]::new($false))
                [IO.File]::WriteAllText($taskPrefix+'.stderr.txt',$taskResult.stderr,[Text.UTF8Encoding]::new($false))
                Write-NewJson ($taskPrefix+'.json') $taskResult
            }catch{
                $_.Exception.Data['nativeExitCode']=$taskResult.exitCode
                $_.Exception.Data['stdout']=$taskResult.stdout;$_.Exception.Data['stderr']=$taskResult.stderr
                $_.Exception.Data['stdoutBase64']=$taskResult.stdoutBase64;$_.Exception.Data['stderrBase64']=$taskResult.stderrBase64
                Write-HfFailure $_ 'NativeOutputExport';throw
            }
        }
        try{[Console]::Out.Write($taskResult.stdout);[Console]::Error.Write($taskResult.stderr)}
        catch{Write-HfFailure $_ 'NativeConsoleDelivery'}
        if ($Activity) { Write-Information -InformationAction Continue "$Activity finished in $($elapsed.Elapsed.TotalSeconds.ToString('F1')) seconds (exit=$($taskResult.exitCode))." }
        return $taskResult
    }catch{Write-HfFailure $_ ('NativeProcess executable='+$FilePath);throw}
    finally{try{$taskProcess.Dispose()}catch{Write-HfFailure $_ 'NativeProcess.Dispose'}}
}

# Bind SDK, package, temporary and user caches to this isolated workspace before running child tools.
function Initialize-LocalEnvironment {
    # Only external workspaces initialize build caches. Deployment readers do not need them.
    Assert-IsolatedWorkspace
    $taskProof = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $script:ProjectRoot) 'isolation.json') -Raw | ConvertFrom-Json
    if ($taskProof.schema -cne 'HF1TW.ArtifactWorkspace/2') { throw "Unsupported build workspace schema $($taskProof.schema) at $($taskProof.root)" }
    $script:DependencyRoot = $taskProof.dependencyRoot
    $script:LoaderZip = Join-Path $script:DependencyRoot 'BepInEx_win_x64_5.4.23.6.zip'
    $env:HF1TW_DEPENDENCY_ROOT = $script:DependencyRoot
    $env:HF1TW_ARTIFACT_ROOT = $taskProof.root
    $env:HF1TW_BUILD_WORKSPACE = $script:ProjectRoot.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    $taskCache = Join-Path $script:ProjectRoot '.cache'
    foreach ($taskName in @('dotnet-home','nuget','nuget-http','temp','feed','references','loader','appdata','localappdata','profile','nuget-plugins','temp/nuget-scratch')) {
        [void][IO.Directory]::CreateDirectory((Join-Path $taskCache $taskName))
    }
    $env:DOTNET_CLI_HOME = Join-Path $taskCache 'dotnet-home'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:MSBuildEnableWorkloadResolver = 'false'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:NUGET_PACKAGES = Join-Path $taskCache 'nuget'
    $env:HF1TW_LOCAL_FEED = Join-Path $taskCache 'feed'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $taskCache 'nuget-http'
    $env:NUGET_SCRATCH = Join-Path $taskCache 'temp/nuget-scratch'
    $env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskCache 'nuget-plugins'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:APPDATA = Join-Path $taskCache 'appdata'
    $env:LOCALAPPDATA = Join-Path $taskCache 'localappdata'
    $env:USERPROFILE = Join-Path $taskCache 'profile'
    $env:TEMP = Join-Path $taskCache 'temp'
    $env:TMP = $env:TEMP
    [void][IO.Directory]::CreateDirectory((Join-Path $script:ProjectRoot 'artifacts'))
}

# Return the lowercase content digest used by source, build and ownership manifests.
function Get-Sha256 { param([string]$Path); (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
# Read the exact machine identity and semantic version used to compile the plugin and build its distribution.
function Get-HfModuleIdentity {
    param([string]$Root=$script:ProjectRoot)
    $path=Join-Path $Root 'src/HF1TW.Core/ModuleIdentity.cs'
    $text=[IO.File]::ReadAllText($path)
    $values=@{}
    foreach($key in @('Id','Name','Version')){
        $fieldsFound=[regex]::Matches($text,('public const string '+$key+' = "([^"\r\n]+)";'))
        if($fieldsFound.Count -ne 1){throw ('ModuleIdentityConstantRequired:'+ $key)}
        $values[$key]=[regex]::Unescape($fieldsFound[0].Groups[1].Value)
    }
    if($values.Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or -not $values.Name -or -not $values.Id){throw 'ModuleIdentityInvalid'}
    [pscustomobject]@{schema='HF1TW.ModuleIdentity/1';id=$values.Id;name=$values.Name;version=$values.Version;source='src/HF1TW.Core/ModuleIdentity.cs';sourceSha256=(Get-Sha256 $path)}
}
# Read the managed module identifier directly from PE metadata without loading the target assembly.
function Get-AssemblyMvid {
    param([string]$Path)
    Add-Type -AssemblyName System.Reflection.Metadata
    $stream=[IO.File]::OpenRead($Path)
    $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
    try{$metadata=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe);$metadata.GetGuid($metadata.GetModuleDefinition().Mvid).ToString()}
    finally{$pe.Dispose();$stream.Dispose()}
}
# Publish a UTF-8 JSON record once. Preserve the first I/O failure if closing the output stream also fails.
function Write-NewJson {
    param([string]$Path,[object]$Value)
    $taskBytes = [Text.UTF8Encoding]::new($false).GetBytes(($Value | ConvertTo-Json -Depth 30) + "`n")
    $taskStream = [IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    $taskPrimaryWriteError=$null
    try { $taskStream.Write($taskBytes,0,$taskBytes.Length) }
    catch { $taskPrimaryWriteError=$_;Write-HfFailure $_ ('JsonWrite path='+$Path);throw }
    finally {
        try { $taskStream.Dispose() }
        catch { Write-HfFailure $_ ('JsonDispose path='+$Path);if($null -eq $taskPrimaryWriteError){throw} }
    }
}
# Reject remote roots and existing reparse-point ancestors before accessing an engineering artifact.
function Assert-ArtifactPath {
    param([string]$Path)
    $taskPath = [IO.Path]::GetFullPath($Path)
    if ($taskPath.StartsWith('\\')) { throw "Expected a local artifact path: $taskPath" }
    while ($taskPath) {
        $taskItem = Get-Item -LiteralPath $taskPath -Force -ErrorAction SilentlyContinue
        if ($null -ne $taskItem -and ($taskItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Reparse point in the artifact path: $taskPath" }
        $taskPath = [IO.Path]::GetDirectoryName($taskPath)
    }
}
# Ensure each relative path remains inside its root and corresponds to the recorded bytes.
function Assert-FileSnapshot {
    param([string]$Root,[object[]]$Rows)
    if ($Rows.Count -eq 0) { throw "Empty file inventory for $Root" }
    foreach ($taskRow in $Rows) {
        $taskPath = [IO.Path]::GetFullPath((Join-Path $Root $taskRow.path))
        if (-not $taskPath.StartsWith([IO.Path]::GetFullPath($Root).TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw "File inventory entry escapes root: $taskPath (root $Root)" }
        Assert-ArtifactPath $taskPath
        $observed=Get-Sha256 $taskPath
        if ($observed -cne $taskRow.sha256) { throw "File changed since the snapshot: $taskPath expected=$($taskRow.sha256) observed=$observed" }
    }
}
# Enumerate maintained product and tooling roles independently of Git, excluding local compiler outputs.
function Get-HfSourceFile {
    param([string]$Root=$script:ProjectRoot)
    $taskSourceRoot = [IO.Path]::GetFullPath($Root)
    Assert-ArtifactPath $taskSourceRoot
    # Discover files by product role. Ignored local settings and unrelated root
    # documents are never inputs. Do not follow directory links during discovery.
    $pending = [Collections.Generic.Stack[string]]::new()
    $paths = [Collections.Generic.List[string]]::new()
    foreach ($entry in Get-ChildItem -Force -LiteralPath $taskSourceRoot) {
        if ($entry.PSIsContainer) {
            if ($entry.Name -in @('src','tests','scripts','docs','data','.github')) {
                Assert-ArtifactPath $entry.FullName
                $pending.Push($entry.FullName)
            }
        } elseif ($entry.Name -match '^(README(?:[.][a-zA-Z-]+)?[.]md|LICENSE|[.]editorconfig|[.]gitattributes|[.]gitignore|global[.]json|NuGet[.]Config|Directory[.]Build[.](props|targets))$' -or $entry.Extension -eq '.ps1') {
            Assert-ArtifactPath $entry.FullName
            $paths.Add($entry.Name)
        }
    }
    while ($pending.Count) {
        foreach ($entry in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
            if ($entry.PSIsContainer -and $entry.Name -in @('obj','bin','.git','.cache','artifacts')) { continue }
            Assert-ArtifactPath $entry.FullName
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
            else { $paths.Add([IO.Path]::GetRelativePath($taskSourceRoot,$entry.FullName).Replace('\','/')) }
        }
    }
    return $paths | Sort-Object -CaseSensitive
}
# Create or reuse a source-bound external build directory with independent dependency and game inputs.
function Resolve-ArtifactWorkspace {
    param([string]$ArtifactRoot,[switch]$Create,[string]$DependencyRoot=$env:HF1TW_DEPENDENCY_ROOT,[string]$GameRoot)
    if ($ArtifactRoot -and $GameRoot) {
        $taskArtifactPath = [IO.Path]::GetFullPath($ArtifactRoot).TrimEnd('\','/')
        $taskGamePath = [IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/')
        $taskSeparator = [IO.Path]::DirectorySeparatorChar
        if ($taskArtifactPath -ieq $taskGamePath -or $taskArtifactPath.StartsWith($taskGamePath+$taskSeparator,[StringComparison]::OrdinalIgnoreCase) -or $taskGamePath.StartsWith($taskArtifactPath+$taskSeparator,[StringComparison]::OrdinalIgnoreCase)) {
            throw ('ArtifactRootMustBeOutsideGameRoot: artifactRoot='+$taskArtifactPath+'; gameRoot='+$taskGamePath)
        }
    }
    $taskMarker = Join-Path ([IO.Path]::GetDirectoryName($script:ProjectRoot)) 'isolation.json'
    if (Test-Path -LiteralPath $taskMarker -PathType Leaf) {
        $taskContext = Get-Content -LiteralPath $taskMarker -Raw | ConvertFrom-Json
        if ($taskContext.workspace -cne $script:ProjectRoot -or ($ArtifactRoot -and [IO.Path]::GetFullPath($ArtifactRoot) -cne $taskContext.root)) { throw "Workspace binding differs: proof=$taskMarker requested=$ArtifactRoot current=$script:ProjectRoot" }
        Assert-IsolatedWorkspace
        return $taskContext
    }
    if (-not $ArtifactRoot) { throw 'ExplicitExternalArtifactRootRequired' }
    $taskRoot = [IO.Path]::GetFullPath($ArtifactRoot)
    $taskSourcePrefix = $script:ProjectRoot.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    if ($taskRoot -ieq $script:ProjectRoot -or $taskRoot.StartsWith($taskSourcePrefix,[StringComparison]::OrdinalIgnoreCase) -or $script:ProjectRoot.StartsWith($taskRoot.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'ArtifactRootMustBeOutsideSourceRoot' }
    Assert-ArtifactPath $taskRoot
    if (Test-Path -LiteralPath $taskRoot) {
        if ($Create) { throw "Artifact root already exists: $taskRoot" }
        $taskContext = Get-Content -LiteralPath (Join-Path $taskRoot 'isolation.json') -Raw | ConvertFrom-Json
        if ($taskContext.originalRoot -cne $script:ProjectRoot -or $taskContext.root -cne $taskRoot -or $taskContext.workspace -cne (Join-Path $taskRoot 'workspace')) { throw "Source binding differs: root=$taskRoot current=$script:ProjectRoot observedSource=$($taskContext.originalRoot)" }
        $current = @(Get-HfSourceFile $script:ProjectRoot)
        if (Compare-Object $current @($taskContext.inputs.path) -CaseSensitive) { throw "Product source set changed since build: $taskRoot" }
        Assert-FileSnapshot $script:ProjectRoot @($taskContext.inputs)
        return $taskContext
    }
    if (-not $Create) { throw "Missing artifact directory: $taskRoot" }
    if (-not $DependencyRoot) { throw 'ExplicitReadOnlyDependencyRootRequired' }
    $taskDependencies = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($DependencyRoot))
    Assert-ArtifactPath $taskDependencies
    $protectedInputs=@($taskRoot,$script:ProjectRoot)
    if ($GameRoot) { $protectedInputs += [IO.Path]::GetFullPath($GameRoot) }
    if (-not (Test-Path -LiteralPath $taskDependencies -PathType Container)) { throw "DependencyRootMustBeIndependentAndReadOnly: missing directory $taskDependencies" }
    foreach ($location in $protectedInputs) {
        $absolute=[IO.Path]::TrimEndingDirectorySeparator($location)
        if ($absolute -ieq $taskDependencies -or $absolute.StartsWith($taskDependencies+'\',[StringComparison]::OrdinalIgnoreCase) -or
            $taskDependencies.StartsWith($absolute+'\',[StringComparison]::OrdinalIgnoreCase)) {
            throw "DependencyRootMustBeIndependentAndReadOnly: $taskDependencies overlaps $absolute"
        }
    }
    $taskSources = @(Get-HfSourceFile)
    [void](New-Item -ItemType Directory -Path $taskRoot -ErrorAction Stop)
    $taskWorkspace = Join-Path $taskRoot 'workspace'
    [void][IO.Directory]::CreateDirectory($taskWorkspace)
    $taskInputs = foreach ($taskRelative in $taskSources) {
        $taskSource = Join-Path $script:ProjectRoot $taskRelative
        Assert-ArtifactPath $taskSource
        $taskHash = Get-Sha256 $taskSource
        $taskDestination = Join-Path $taskWorkspace $taskRelative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskDestination))
        [IO.File]::Copy($taskSource,$taskDestination,$false)
        if ((Get-Sha256 $taskDestination) -cne $taskHash) { throw "Copied bytes differ: $taskSource -> $taskDestination expected=$taskHash" }
        [pscustomobject]@{path=$taskRelative;sha256=$taskHash}
    }
    $taskPriorOutputs = @(Get-ChildItem -LiteralPath $taskWorkspace -Recurse -Force | Where-Object {$_.Name -in @('bin','obj','.cache','artifacts')})
    if ($taskPriorOutputs.Count -ne 0) { throw "Snapshot contains existing output directories: $($taskPriorOutputs.FullName)" }
    $taskContext = [pscustomobject]@{schema='HF1TW.ArtifactWorkspace/2';root=$taskRoot;originalRoot=$script:ProjectRoot;sourceRoot=$script:ProjectRoot;dependencyRoot=$taskDependencies;gameRoot=$GameRoot;workspace=$taskWorkspace;observedUtc=[DateTime]::UtcNow.ToString('o');inputs=@($taskInputs);preExistingOutputDirectories=$taskPriorOutputs.Count;outputs='workspace/artifacts';intermediates='workspace/**/bin, workspace/**/obj';caches='workspace/.cache';network='Local NuGet.Config only; no downloads';thirdPartyCopies='Local references only; excluded from package'}
    Write-NewJson (Join-Path $taskRoot 'isolation.json') $taskContext
    Write-Output ("Isolated workspace: " + $taskWorkspace) | Out-Host
    return $taskContext
}
# Verify the ownership marker before a build helper may initialize caches or write evidence.
function Assert-IsolatedWorkspace {
    $taskMarker = Join-Path ([IO.Path]::GetDirectoryName($script:ProjectRoot)) 'isolation.json'
    if (-not (Test-Path -LiteralPath $taskMarker -PathType Leaf)) { throw "Isolated workspace marker is missing: $taskMarker" }
    $taskContext = Get-Content -LiteralPath $taskMarker -Raw | ConvertFrom-Json
    if ($taskContext.workspace -cne $script:ProjectRoot -or $taskContext.root -cne [IO.Path]::GetDirectoryName($script:ProjectRoot)) { throw "Unexpected workspace in $taskMarker, expected $script:ProjectRoot observed $($taskContext.workspace)" }
    Assert-ArtifactPath $script:ProjectRoot
    if ($taskContext.PSObject.Properties.Name -contains 'schema' -and $taskContext.schema -ceq 'HF1TW.ArtifactWorkspace/2') {
        if ($script:ProjectRoot.StartsWith($taskContext.sourceRoot.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'SourceRootIsReadOnly' }
    }
}
# Record a single execution of the named step. CreateNew prevents concurrent or repeated writers.
function Write-ArtifactClaim {
    param([string]$Name)
    Assert-IsolatedWorkspace
    [void][IO.Directory]::CreateDirectory((Join-Path $script:ProjectRoot 'artifacts'))
    Write-NewJson (Join-Path $script:ProjectRoot ('artifacts/'+$Name+'.claim.json')) ([pscustomobject]@{startedUtc=[DateTime]::UtcNow.ToString('o');step=$Name;overwrite=$false})
}
# Compute an inventory digest from bytes that have already been read.
function Get-ByteSha256 { param([byte[]]$Bytes); [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant() }
# Package and test consumers verify the same product binaries built by MSBuild.
function Assert-BuildUnchanged {
    param([string]$Root=$script:ProjectRoot)
    $proof = Get-Content -Raw -LiteralPath (Join-Path $Root 'artifacts/built-files.json') | ConvertFrom-Json
    if ($proof.snapshotRoot -cne $Root) { throw "Unexpected build source: $($proof.snapshotRoot)" }
    $completionPath=Join-Path $Root 'artifacts/build-result.json'
    $completed=Get-Content -Raw -LiteralPath $completionPath | ConvertFrom-Json
    if ($completed.success -ne $true -or $completed.errors -ne 0 -or $completed.warnings -ne 0 -or
        $proof.buildResultSha256 -cne (Get-Sha256 $completionPath)) {
        throw "Missing or inconsistent successful build completion: $completionPath"
    }
    Assert-FileSnapshot $Root @($proof.binaries)
    Assert-FileSnapshot $Root @($proof.inputs)
}

# The product gate is earned by the complete pre-package suite. The ZIP then
# has its own lifecycle and byte-level checks on the actual candidate.
function Assert-TestedBuild {
    param([string]$Root=$script:ProjectRoot)
    if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $Root) 'partial-test.json')) { throw 'PartialTestEvidenceIsNotDeliveryQualification' }
    Assert-BuildUnchanged $Root
    $path = Join-Path $Root 'artifacts/test-result.json'
    $result = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
    if ($result.success -isnot [bool] -or !$result.success -or $result.suite -cne 'Product' -or
        $result.buildSha256 -cne (Get-Sha256 (Join-Path $Root 'artifacts/built-files.json'))) {
        throw "A successful product run for these binaries is required: $path"
    }
    # A matching digest only identifies the supplied file. Require every actual
    # producer exactly once before accepting the set as full pre-package evidence.
    . (Join-Path $PSScriptRoot 'TestSelection.ps1')
    $remaining = Get-HfRequiredReport
    foreach ($record in $result.reports) {
        if (!$remaining.ContainsKey($record.path) -or $remaining[$record.path] -cne $record.suite) {
            throw "Unexpected, duplicate or misattributed test report: $($record.path) suite=$($record.suite)"
        }
        [void]$remaining.Remove($record.path)
    }
    if ($remaining.Count) { throw ('Missing required test reports: ' + ($remaining.Keys -join ', ')) }
    Assert-FileSnapshot $Root @($result.reports)
}

# Preserve SDK streams and propagate a nonzero native exit status as a terminating build error.
function Invoke-Dotnet {
    param([string[]]$Arguments)
    $taskNative=Invoke-HfNative -FilePath 'dotnet' -Arguments $Arguments -EvidenceDirectory (Join-Path $script:ProjectRoot 'artifacts')
    if ($taskNative.exitCode -ne 0) {
        $taskError=[InvalidOperationException]::new("dotnet failed (exit=$($taskNative.exitCode)): $($Arguments -join ' ')")
        $taskError.Data['exitCode']=$taskNative.exitCode;$taskError.Data['stderr']=$taskNative.stderr;$taskError.Data['stdout']=$taskNative.stdout
        throw $taskError
    }
}

function Get-HfReferencePackage {
    # Both formal restore and IDE restore consume the same pinned offline feed.
    [pscustomobject]@{path='netstandard.library/2.0.3/netstandard.library.2.0.3.nupkg';sha256='3eb87644f79bcffb3c0331dbdac3c7837265f2cdf58a7bfd93e431776f77c9ba'}
    [pscustomobject]@{path='microsoft.netcore.platforms/1.1.0/microsoft.netcore.platforms.1.1.0.nupkg';sha256='15e338d24b5c39b4099389cc612841eb51ff13c07bb4829f97d39b27420e7023'}
}
# Stage fixed NuGet and loader inputs and current game reference copies for the isolated build.
function Initialize-BuildReference {
    param([string]$GameRoot = $script:DefaultGameRoot)
    Initialize-LocalEnvironment
    Push-Location $script:ProjectRoot
    try {
        $taskSdk = (& dotnet --version).Trim()
        $pinnedSdk=(Get-Content -Raw -LiteralPath 'global.json' | ConvertFrom-Json).sdk.version
        if ($LASTEXITCODE -ne 0 -or $taskSdk -ne $pinnedSdk) { throw "Expected SDK $pinnedSdk, observed $taskSdk (exit=$LASTEXITCODE)" }
        $expectedLoader=(Get-Content -Raw -LiteralPath 'data/player/third-party.json' | ConvertFrom-Json).loaderArchiveSha256
        $observedLoader=Get-Sha256 $script:LoaderZip
        if ($observedLoader -cne $expectedLoader) { throw "Unexpected loader archive: $script:LoaderZip expected=$expectedLoader observed=$observedLoader" }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $taskArchive = [IO.Compression.ZipFile]::OpenRead($script:LoaderZip)
        try {
            foreach ($taskEntry in $taskArchive.Entries) {
                if ($taskEntry.FullName.EndsWith('/')) { continue }
                $taskTarget = [IO.Path]::GetFullPath((Join-Path (Join-Path $script:ProjectRoot '.cache/loader') $taskEntry.FullName))
                if (-not $taskTarget.StartsWith((Join-Path $script:ProjectRoot '.cache/loader') + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw "ZIP entry escapes loader directory: $($taskEntry.FullName)" }
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget))
                [IO.Compression.ZipFileExtensions]::ExtractToFile($taskEntry,$taskTarget,$true)
            }
        } finally { $taskArchive.Dispose() }
        $taskManaged = Join-Path $GameRoot 'HouseFlipper_Data/Managed'
        foreach ($taskName in @('Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.IMGUIModule.dll','UnityEngine.InputLegacyModule.dll','UnityEngine.TextRenderingModule.dll','UnityEngine.UI.dll','UnityEngine.UIModule.dll','Unity.TextMeshPro.dll','UnityEngine.TextCoreModule.dll','Newtonsoft.Json.dll')) {
            Copy-Item -LiteralPath (Join-Path $taskManaged $taskName) -Destination (Join-Path $script:ProjectRoot ".cache/references/$taskName") -Force
        }
        foreach ($taskPackage in Get-HfReferencePackage) {
            $taskSource = Join-Path (Join-Path $script:DependencyRoot 'NuGetCache') $taskPackage.path
            $taskExpectedPackageHash = $taskPackage.sha256
            $observedPackage=Get-Sha256 $taskSource
            if($observedPackage -cne $taskExpectedPackageHash){throw "Unexpected reference package: $taskSource expected=$taskExpectedPackageHash observed=$observedPackage"}
            Copy-Item -LiteralPath $taskSource -Destination (Join-Path $script:ProjectRoot '.cache/feed') -Force
        }
    } finally { Pop-Location }
}
