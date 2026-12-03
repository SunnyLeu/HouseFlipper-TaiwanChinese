# With -SkipBuild, run the product regressions against the assembled source
# snapshot and its Release binaries. Selected suites use a separate index and
# can reuse evidence only while its concrete inputs, outputs and environment match.
[CmdletBinding(DefaultParameterSetName='Product')]
param(
    [Parameter(ParameterSetName='Product')][Parameter(ParameterSetName='Selected')][string]$GameRoot,
    [string]$ArtifactRoot,
    [string]$DependencyRoot=$env:HF1TW_DEPENDENCY_ROOT,
    [Parameter(ParameterSetName='Product')][switch]$SkipBuild,
    [Parameter(ParameterSetName='Selected')][ValidateNotNullOrEmpty()][string[]]$TestSet,
    [Parameter(ParameterSetName='Selected')][string]$ReuseFrom,
    [Parameter(ParameterSetName='Selected')][switch]$ReusePassed,
    [Parameter(ParameterSetName='Selected')][ValidateRange(1,8)][int]$MaxWorkers=3,
    [Parameter(ParameterSetName='Selected')][ValidateRange(1,14400)][int]$WorkerTimeoutSeconds=1800
)
. (Join-Path $PSScriptRoot 'scripts/Common.ps1')
. (Join-Path $PSScriptRoot 'scripts/TestSelection.ps1')
try {
    if (-not $ArtifactRoot) { throw 'Test.ps1 requires an external -ArtifactRoot.' }
    if ($PSCmdlet.ParameterSetName -ceq 'Product' -and -not $GameRoot) { throw 'Product regressions require -GameRoot for read-only game references.' }
    if ($PSCmdlet.ParameterSetName -ceq 'Selected' -and -not $TestSet) { throw 'Selective regression requires at least one suite in -TestSet.' }
    if ($PSCmdlet.ParameterSetName -ceq 'Selected') {
        Invoke-HfSelectedTest -SourceRoot $PSScriptRoot -ArtifactRoot $ArtifactRoot -Requested $TestSet -ReuseFrom $ReuseFrom -ReusePassed:$ReusePassed -GameRoot $GameRoot -DependencyRoot $DependencyRoot -MaxWorkers $MaxWorkers -WorkerTimeoutSeconds $WorkerTimeoutSeconds
        return
    }

    # Build through the public entry point. Run every product check in its existing
    # external workspace, with separate native command logs and the same binary inventory.
    if (-not $SkipBuild) {
        & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Build.ps1') -GameRoot $GameRoot -DependencyRoot $DependencyRoot -ArtifactRoot $ArtifactRoot
        if ($LASTEXITCODE -ne 0) { throw ("Build.ps1 failed with exit code "+$LASTEXITCODE) }
    }
    $context = Resolve-ArtifactWorkspace -ArtifactRoot $ArtifactRoot -GameRoot $GameRoot
    if ($PSScriptRoot -cne $context.workspace) {
        & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -NonInteractive -File (Join-Path $context.workspace 'Test.ps1') -SkipBuild -GameRoot $GameRoot -ArtifactRoot $context.root -DependencyRoot $context.dependencyRoot
        if ($LASTEXITCODE -ne 0) { throw ("Isolated Test.ps1 failed with exit code "+$LASTEXITCODE) }
        return
    }

    Write-ArtifactClaim 'test'
    Initialize-LocalEnvironment
    Push-Location $context.workspace
    try {
        Assert-BuildUnchanged $context.workspace
        $projects=@('src/HF1TW.Tools','tests/HF1TW.Tests','tests/HF1TW.Font.SyntheticTests')
        $testBinaries=foreach ($project in $projects) {
            $name=Split-Path -Leaf $project
            $projectFile="$project/$name.csproj"
            Invoke-Dotnet @('restore',$projectFile,'--configfile','NuGet.Config','--disable-parallel','-nr:false')
            Invoke-Dotnet @('build',$projectFile,'-c','Release','--no-restore','--disable-build-servers','-m:1','-nr:false')
            $directory="$project/bin/Release/net11.0"
            foreach ($file in Get-ChildItem -File -LiteralPath $directory) {
                [pscustomobject]@{path=($directory+'/'+$file.Name);sha256=(Get-Sha256 $file.FullName)}
            }
        }
        Write-NewJson (Join-Path $PSScriptRoot 'artifacts/test-binaries.json') @($testBinaries)
        # Referenced product assemblies loaded from test output must match the product build.
        $product=Get-Content -Raw -LiteralPath 'artifacts/built-files.json' | ConvertFrom-Json
        foreach ($assembly in $product.binaries) {
            $name=[IO.Path]::GetFileName($assembly.path)
            foreach ($copy in $testBinaries | Where-Object { [IO.Path]::GetFileName($_.path) -ceq $name }) {
                if ($copy.sha256 -cne $assembly.sha256) { throw "Test output contains a different product file: $($copy.path)" }
            }
        }
        $commands=[Collections.Generic.List[object]]::new()
        $reports=[Collections.Generic.List[object]]::new()
        $catalog=Get-HfTestCatalog
        foreach ($name in $catalog.Keys) {
            Write-Information -InformationAction Continue "Testing $name"
            Invoke-HfSelectedSuite $catalog[$name] $PSScriptRoot $context.root $GameRoot $commands
            foreach ($relative in $catalog[$name].reports) {
                $path='artifacts/'+$relative
                $report=Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -Depth 80
                if ($report.failed -ne 0 -or $report.total -lt 1 -or $report.passed -ne $report.total) { throw "Test assertions failed: $path" }
                $reports.Add([pscustomobject]@{suite=$name;path=$path;sha256=(Get-Sha256 $path)})
            }
        }
        $snapshotPath='data/translations/zh-TW.json'
        $glossaryPath='data/translation-glossary.json'
        $verifier='src/HF1TW.Tools/bin/Release/net11.0/HF1TW.Tools.dll'
        $arguments=@($verifier,'translation-verify',$snapshotPath,$glossaryPath)
        $native=Invoke-HfNative 'dotnet' $arguments (Join-Path $context.root 'commands')
        if ($native.exitCode -ne 0) { throw "Snapshot or glossary verification failed ($($native.exitCode)), see $($context.root)/commands" }
        $statistics=$native.stdout | ConvertFrom-Json
        $translationReport='artifacts/translation-verification.json'
        Write-NewJson (Join-Path $PSScriptRoot $translationReport) ([ordered]@{success=$true;statistics=$statistics;
            snapshotSha256=(Get-Sha256 $snapshotPath);glossarySha256=(Get-Sha256 $glossaryPath);verifierSha256=(Get-Sha256 $verifier)})
        $reports.Add([pscustomobject]@{suite='TranslationData';path=$translationReport;sha256=(Get-Sha256 $translationReport)})
        $commands.Add([pscustomobject]@{executable='dotnet';arguments=$arguments;exitCode=$native.exitCode})
        $scan='artifacts/repository.json'
        Invoke-HfTestCommand (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile','-NonInteractive','-File',(Join-Path $PSScriptRoot 'scripts/Verify-Repository.ps1'),'-OutputPath',(Join-Path $context.root 'repository.json')) (Join-Path $context.root 'commands') $commands
        [IO.File]::Copy((Join-Path $context.root 'repository.json'),(Join-Path $PSScriptRoot $scan),$false)
        $reports.Add([pscustomobject]@{suite='Source';path=$scan;sha256=(Get-Sha256 $scan)})
        Assert-BuildUnchanged $context.workspace
        Write-NewJson (Join-Path $PSScriptRoot 'artifacts/test-result.json') ([pscustomobject]@{
            suite='Product';success=$true;buildSha256=(Get-Sha256 'artifacts/built-files.json')
            reports=$reports.ToArray();commands=$commands.ToArray();game='NOT_EXECUTED'
        })
    } finally { Pop-Location }
} catch { Write-HfFailure $_ 'Test.ps1'; exit 1 }
