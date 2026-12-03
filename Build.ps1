# Compile only the BepInEx plugin and its project references. Game and dependency
# roots are read-only. The caller owns the new external artifact directory; a
# completed inventory binds the binary versions and symbols to that source copy.
param([string]$GameRoot,[string]$ArtifactRoot,[string]$DependencyRoot=$env:HF1TW_DEPENDENCY_ROOT)
. (Join-Path $PSScriptRoot 'scripts/Common.ps1')
$taskLog = Join-Path $PSScriptRoot 'artifacts/build.log'
try {
    if (-not $GameRoot -or -not $ArtifactRoot) { throw 'Build.ps1 requires -GameRoot and -ArtifactRoot; supply -DependencyRoot or HF1TW_DEPENDENCY_ROOT for a new build.' }
    $taskContext = Resolve-ArtifactWorkspace -ArtifactRoot $ArtifactRoot -DependencyRoot $DependencyRoot -GameRoot $GameRoot -Create
    if ($PSScriptRoot -cne $taskContext.workspace) {
        & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -NonInteractive -File (Join-Path $taskContext.workspace 'Build.ps1') -GameRoot $GameRoot -ArtifactRoot $taskContext.root -DependencyRoot $taskContext.dependencyRoot
        if ($LASTEXITCODE -ne 0) { throw "Isolated build failed (exit=$LASTEXITCODE). Evidence: $($taskContext.root)" }
        return
    }
    Write-ArtifactClaim 'build'
    Initialize-BuildReference $GameRoot
    Push-Location $PSScriptRoot
    try {
        Start-Transcript -LiteralPath $taskLog -NoClobber | Out-Null
        try {
            $taskProject='src/HF1TW.Plugin/HF1TW.Plugin.csproj'
            Invoke-Dotnet @('restore',$taskProject,'--configfile','NuGet.Config','--disable-parallel','-m:1','-nr:false')
            Invoke-Dotnet @('build',$taskProject,'-c','Release','--no-restore','--disable-build-servers','--nologo','-v:minimal','-m:1','-nr:false')
        } finally { Stop-Transcript | Out-Null }
        # Console writes are not reliably included by Start-Transcript. Count the actual
        # captured native results rather than inferring zero warnings from an empty transcript.
        $taskText = (@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'artifacts') -Filter 'native-*.json' -File | ForEach-Object {
            $taskNativeResult=Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
            $taskNativeResult.stdout + "`n" + $taskNativeResult.stderr
        }) -join "`n")
        $taskWarnings = 0
        foreach ($taskMatch in [regex]::Matches($taskText,"(?m)^\s*(\d+)\s+(?:`u{500b}`u{8b66}`u{544a}|Warning\(s\))")) { $taskWarnings += [int]$taskMatch.Groups[1].Value }
        # Symbols accompany the managed assemblies and share their build inventory.
        $taskBinaries = foreach ($project in @('HF1TW.Plugin','HF1TW.Core','HF1TW.Compatibility')) {
            foreach ($extension in @('.dll','.pdb')) {
                $relative = "src/$project/bin/Release/netstandard2.0/$project$extension"
                [pscustomobject]@{path=$relative;sha256=(Get-Sha256 (Join-Path $PSScriptRoot $relative))}
            }
        }
        Assert-FileSnapshot $PSScriptRoot @($taskContext.inputs)
        $identity = Get-HfModuleIdentity
        $assemblyVersions = [Collections.Generic.List[object]]::new()
        foreach ($binary in $taskBinaries | Where-Object path -Like '*.dll') {
            $file = Join-Path $PSScriptRoot $binary.path
            $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($file)
            $assembly = [Reflection.AssemblyName]::GetAssemblyName($file)
            $assemblyVersions.Add([ordered]@{name=$assembly.Name;assemblyVersion=$assembly.Version.ToString();
                fileVersion=$version.FileVersion;informationalVersion=$version.ProductVersion})
            if ($version.FileVersion -cne ($identity.version + '.0') -or
                $assembly.Version.ToString() -cne $version.FileVersion -or
                ($version.ProductVersion -split '[+]')[0] -cne $identity.version) {
                throw "Product identity mismatch: $file, $($assembly.Version), $($version.FileVersion), $($version.ProductVersion)"
            }
        }
        $taskInputs=@(foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '.cache/references') -File){$origin=Join-Path $GameRoot ('HouseFlipper_Data/Managed/'+$file.Name);$hash=Get-Sha256 $origin;if((Get-Sha256 $file.FullName) -cne $hash){throw 'ReadOnlyGameReferenceDrift'};[pscustomobject]@{kind='ReadOnlyGameReference';path=$origin;sha256=$hash;mvid=(Get-AssemblyMvid $origin);copy=$file.FullName}})
        $taskInputs+= [pscustomobject]@{kind='ReadOnlyLoaderArchive';path=$script:LoaderZip;sha256=(Get-Sha256 $script:LoaderZip)}
        foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '.cache/feed') -File){$taskInputs+=[pscustomobject]@{kind='VerifiedOfflineNuGet';path=$file.FullName;sha256=(Get-Sha256 $file.FullName)}}
        Write-NewJson (Join-Path $PSScriptRoot 'artifacts/dependency-inputs.json') $taskInputs
        Write-NewJson (Join-Path $PSScriptRoot 'artifacts/build-result.json') ([pscustomobject]@{schema='HF1TW.Build/1';observedUtc=[DateTime]::UtcNow.ToString('o');sdk=(& dotnet --version).Trim();success=$true;errors=0;warnings=$taskWarnings;pluginTarget='netstandard2.0';offlineOnly=$true;binaries=$taskBinaries;versions=$assemblyVersions.ToArray()})
        # Publish the inventory only after all output and dependency readbacks succeed.
        Write-NewJson (Join-Path $PSScriptRoot 'artifacts/built-files.json') ([pscustomobject]@{schema='HF1TW.BuildFiles/2';sourceRoot=$taskContext.sourceRoot;snapshotRoot=$PSScriptRoot;binaryRoot=$PSScriptRoot;artifactRoot=$taskContext.root;binaries=@($taskBinaries);inputs=@($taskContext.inputs);buildResultSha256=(Get-Sha256 (Join-Path $PSScriptRoot 'artifacts/build-result.json'))})
    } finally { Pop-Location }
} catch { Write-HfFailure -Record $_ -Stage 'Build.ps1';
    exit 1
}
