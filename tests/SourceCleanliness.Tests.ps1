param(
    [string]$Root,
    [string]$OutputRoot,
    [string]$GameRoot,
    [string]$DependencyRoot=$env:HF1TW_DEPENDENCY_ROOT,
    [switch]$FullPipeline,
    [switch]$StandaloneSource,
    [switch]$ArtifactBoundaryOnly
)
if (!$Root -or !$OutputRoot) { throw 'Supply -Root and a fresh external -OutputRoot.' }
$Root=[IO.Path]::GetFullPath($Root)
. (Join-Path $Root 'scripts/Common.ps1')
$taskProtectedRoot=$Root
$taskInputRows=$null
$taskMarker=Join-Path ([IO.Path]::GetDirectoryName($Root)) 'isolation.json'
if(Test-Path -LiteralPath $taskMarker -PathType Leaf){
    Assert-IsolatedWorkspace
    $taskContext=Get-Content -LiteralPath $taskMarker -Raw|ConvertFrom-Json
    $taskProtectedRoot=$taskContext.sourceRoot
    $taskInputRows=@($taskContext.inputs)
    # Built-tool checks are opt-in for test runs with explicit game references.
}
if(-not $taskInputRows){$taskInputRows=@(Get-HfSourceFile $Root|ForEach-Object{[pscustomobject]@{path=$_;sha256=(Get-Sha256 (Join-Path $Root $_))}})}
$taskOutput=[IO.Path]::GetFullPath($OutputRoot)
Assert-ArtifactPath $taskOutput
if($taskOutput -ieq $taskProtectedRoot -or $taskOutput.StartsWith($taskProtectedRoot.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'SourceCleanlinessOutputMustBeExternal'}
if(Test-Path -LiteralPath $taskOutput){throw 'SourceCleanlinessOutputAlreadyExists'}
if($ArtifactBoundaryOnly -and $FullPipeline){throw 'ArtifactBoundaryOnlyCannotRunFullPipeline'}
if($FullPipeline -and (-not $GameRoot -or -not $DependencyRoot)){throw 'SourceCleanlinessExplicitInputsRequired'}
if($StandaloneSource -and -not $FullPipeline){throw 'StandaloneSourceRequiresFullPipeline'}
[void][IO.Directory]::CreateDirectory($taskOutput)

# Capture file identities and physical directories, ignoring only version-control internals.
function Get-SourceTree {
    param([string]$Source)
    $taskRows=[Collections.Generic.List[object]]::new()
    $taskPending=[Collections.Generic.Stack[string]]::new()
    $taskPending.Push($Source)
    while($taskPending.Count){
        foreach($taskItem in Get-ChildItem -LiteralPath $taskPending.Pop() -Force){
            $taskRelative=[IO.Path]::GetRelativePath($Source,$taskItem.FullName).Replace('\','/')
            if($taskRelative -ceq '.git'){continue}
            if($taskItem.Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('SourceTreeReparsePoint: '+$taskRelative)}
            if($taskItem.PSIsContainer){
                $taskRows.Add([pscustomobject]@{path=$taskRelative;kind='directory';bytes=$null;sha256=$null})
                $taskPending.Push($taskItem.FullName)
            }else{$taskRows.Add([pscustomobject]@{path=$taskRelative;kind='file';bytes=$taskItem.Length;sha256=(Get-Sha256 $taskItem.FullName)})}
        }
    }
    return @($taskRows|Sort-Object path -CaseSensitive)
}
# Compare the full bounded before/after inventory of an isolated fixture.
function Assert-TreeUnchanged {
    param([object[]]$Before,[string]$Source)
    $taskAfter=@(Get-SourceTree $Source)
    if(($Before|ConvertTo-Json -Depth 5 -Compress) -cne ($taskAfter|ConvertTo-Json -Depth 5 -Compress)){throw ('SourceTreeChanged: '+$Source)}
}
# Copy discovered product inputs with independent source and destination readback.
function Copy-SourceSet {
    param([string]$Destination)
    [void][IO.Directory]::CreateDirectory($Destination)
    foreach($taskRow in $taskInputRows){
        $taskSource=Join-Path $Root $taskRow.path
        if((Get-Sha256 $taskSource) -cne $taskRow.sha256){throw 'SourceInputDrift'}
        $taskTarget=Join-Path $Destination $taskRow.path
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget))
        [IO.File]::Copy($taskSource,$taskTarget,$false)
        if((Get-Sha256 $taskTarget) -cne $taskRow.sha256){throw 'SourceCopyMismatch'}
    }
}
# Run the actual CLI from its intended working directory and retain both native streams.
function Invoke-SourceChild {
    param([string]$Name,[string]$WorkingDirectory,[string[]]$Arguments,[string]$Executable=(Join-Path $PSHOME 'pwsh.exe'),[string[]]$Prefix=@('-NoProfile','-NonInteractive'))
    $taskLog=Join-Path $taskOutput ('logs/'+$Name)
    [void][IO.Directory]::CreateDirectory($taskLog)
    Push-Location $WorkingDirectory
    try{
        $taskResult=Invoke-HfNative -FilePath $Executable -Arguments ($Prefix+$Arguments) -EvidenceDirectory $taskLog
        Write-NewJson (Join-Path $taskLog 'command-result.json') ([pscustomobject]@{command=$taskResult.arguments;exitCode=$taskResult.exitCode;workingDirectory=$WorkingDirectory})
        return $taskResult
    }finally{Pop-Location}
}
# Check the selected originals at completion. Unselected local content is
# outside the storage and read scope of this product test.
if($FullPipeline){
    $taskPipelineSource=$Root
    if($StandaloneSource){$taskPipelineSource=Join-Path $taskOutput 'source';Copy-SourceSet $taskPipelineSource}
    $taskPipelineTree=if($StandaloneSource){@(Get-SourceTree $taskPipelineSource)}else{$null}
    $taskBuildRoot=Join-Path $taskOutput 'build'
    $taskSteps=@(
        [pscustomobject]@{name='build';arguments=@('-File',(Join-Path $taskPipelineSource 'Build.ps1'),'-GameRoot',$GameRoot,'-DependencyRoot',$DependencyRoot,'-ArtifactRoot',$taskBuildRoot)},
        [pscustomobject]@{name='test';arguments=@('-File',(Join-Path $taskPipelineSource 'Test.ps1'),'-SkipBuild','-GameRoot',$GameRoot,'-ArtifactRoot',$taskBuildRoot)},
        [pscustomobject]@{name='scan';arguments=@('-File',(Join-Path $taskPipelineSource 'scripts/Verify-Repository.ps1'),'-OutputPath',(Join-Path $taskOutput 'verified-product.json'))}
    )
    $taskStepResults=[Collections.Generic.List[object]]::new()
    try{
        foreach($taskStep in $taskSteps){
            [IO.File]::AppendAllText((Join-Path $taskOutput 'progress.jsonl'),(([pscustomobject]@{step=$taskStep.name;state='START';utc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json -Compress)+"`n"))
            $taskNative=Invoke-SourceChild -Name $taskStep.name -WorkingDirectory $taskPipelineSource -Arguments $taskStep.arguments
            if($taskNative.exitCode -ne 0){throw ('SourcePipelineStepFailed: '+$taskStep.name+' exitCode='+$taskNative.exitCode)}
            if($StandaloneSource){Assert-TreeUnchanged $taskPipelineTree $taskPipelineSource}
            $taskStepResults.Add([pscustomobject]@{step=$taskStep.name;exitCode=0;sourceTreeUnchanged=$true})
        }
        Assert-FileSnapshot $taskProtectedRoot $taskInputRows
        Write-NewJson (Join-Path $taskOutput 'pipeline-result.json') ([pscustomobject]@{status='PASS';standaloneSource=[bool]$StandaloneSource;sourceRoot=$taskPipelineSource;originalSourceRoot=$taskProtectedRoot;artifactRoot=$taskBuildRoot;sourceFiles=$taskInputRows.Count;steps=@($taskStepResults.ToArray());sourceFilesAndDirectoriesUnchanged=$true;gameRuntime='NOT_EXECUTED';SteamWrites=0})
        return
    }catch{Write-HfFailure $_ 'SourceCleanliness.FullPipeline' (Join-Path $taskOutput 'failure-details.log');throw}
}

$taskFixture=Join-Path $taskOutput 'source'
# Boundary cases use the real entry points and a small fixture inventory. The
# explicit full pipeline above uses the complete product snapshot.
$fixtureNames=@('Build.ps1','Test.ps1','Package.ps1','Directory.Build.props','global.json','NuGet.Config','README.md','scripts/Common.ps1','scripts/TestSelection.ps1','scripts/TestScheduler.ps1','scripts/FailureText.ps1','scripts/Deployment.ps1','scripts/TranslationDeployment.ps1','scripts/Diagnostics.ps1','scripts/Diagnose.ps1','scripts/player/HostChecks.ps1','scripts/Deployment.Identity.cs','tests/SourceSnapshot.Tests.ps1')
foreach($name in $fixtureNames){
    $path=Join-Path $taskFixture $name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::Copy((Join-Path $Root $name),$path)
}
$taskFixtureTree=@(Get-SourceTree $taskFixture)
$taskFakeGame=Join-Path $taskOutput 'synthetic-game'
[void][IO.Directory]::CreateDirectory((Join-Path $taskFakeGame 'BepInEx'))
$taskLogText='SYNTHETIC TEST ONLY: diagnostic source boundary'
[IO.File]::WriteAllText((Join-Path $taskFakeGame 'BepInEx/LogOutput.log'),$taskLogText,[Text.Encoding]::ASCII)
$taskGameTree=@(Get-SourceTree $taskFakeGame)
Write-NewJson (Join-Path $taskOutput 'synthetic-game-before.json') $taskGameTree
$taskSyntheticDependencies=Join-Path $taskOutput 'synthetic-dependencies'
[void][IO.Directory]::CreateDirectory($taskSyntheticDependencies)
if($ArtifactBoundaryOnly -or -not $DependencyRoot){$DependencyRoot=$taskSyntheticDependencies}
$taskResults=[Collections.Generic.List[object]]::new()
# Each operation must leave its synthetic source untouched, including on refusal.
function Case {
    param([string]$Name,[scriptblock]$Body)
    try{
        & $Body
        Assert-TreeUnchanged $taskFixtureTree $taskFixture
        $taskResults.Add([pscustomobject]@{name=$Name;status='PASS'})
    }catch{Write-HfFailure $_ $Name (Join-Path $taskOutput 'failure-details.log');$taskResults.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}
}
# Report the original assertion location through the case-level diagnostic path.
function Assert {
    param([bool]$Value)
    if(-not $Value){throw 'SourceCleanlinessAssertionFailed'}
}
# Recheck source and game identities before publishing this test run summary.
function Complete-SourceCleanlinessTest {
    $taskFailed=@($taskResults|Where-Object status -ceq 'FAIL').Count
    Assert-FileSnapshot $taskProtectedRoot $taskInputRows
    Write-NewJson (Join-Path $taskOutput 'synthetic-game-after.json') @(Get-SourceTree $taskFakeGame)
    $taskBoundary=if($ArtifactBoundaryOnly){'SYNTHETIC TEST ONLY; NO REAL GAME INPUTS OR GAME EXECUTION'}else{'OFFLINE ENGINEERING; SYNTHETIC FAILURE CASES AND READ-ONLY FIXED GAME REFERENCES; NO GAME EXECUTION'}
    Write-NewJson (Join-Path $taskOutput 'results.json') ([pscustomobject]@{boundary=$taskBoundary;total=$taskResults.Count;passed=$taskResults.Count-$taskFailed;failed=$taskFailed;sourceFilesAndDirectoriesUnchanged=($taskFailed -eq 0);results=@($taskResults.ToArray());gameRuntime='NOT_EXECUTED';SteamWrites=0})
    Write-Output ('Source cleanliness checks: '+($taskResults.Count-$taskFailed)+'/'+$taskResults.Count)
    if($taskFailed){exit 1}
}
foreach($taskEntry in @('Build','Test','Package')){
    Case ('MissingArtifactRoot/'+$taskEntry) {
        $taskArgs=@('-File',(Join-Path $taskFixture ($taskEntry+'.ps1')))
        if($taskEntry -ne 'Package'){$taskArgs+=@('-GameRoot',$taskFakeGame)}
        if($taskEntry -eq 'Test'){$taskArgs+='-SkipBuild'}
        $taskNative=Invoke-SourceChild -Name ('missing-'+$taskEntry) -WorkingDirectory $taskFixture -Arguments $taskArgs
        Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Length -gt 0)
    }
    Case ('ArtifactRootInsideSource/'+$taskEntry) {
        $taskArgs=@('-File',(Join-Path $taskFixture ($taskEntry+'.ps1')),'-ArtifactRoot',(Join-Path $taskFixture 'artifacts'))
        if($taskEntry -ne 'Package'){$taskArgs+=@('-GameRoot',$taskFakeGame)}
        if($taskEntry -eq 'Build'){$taskArgs+=@('-DependencyRoot',$DependencyRoot)}
        if($taskEntry -eq 'Test'){$taskArgs+='-SkipBuild'}
        $taskNative=Invoke-SourceChild -Name ('inside-'+$taskEntry) -WorkingDirectory $taskFixture -Arguments $taskArgs
        Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Contains('ArtifactRootMustBeOutsideSourceRoot'))
    }
}
foreach($taskEntry in @('Build','Test','Test.SkipBuild')){
    $taskEntryPath=if($taskEntry -ceq 'Test.SkipBuild'){'Test.ps1'}else{$taskEntry+'.ps1'}
    foreach($taskOverlap in @('Child','Equal','Ancestor','ExistingAncestor','NormalizedCase','Relative')){
        Case ('ArtifactGameOverlap/'+$taskEntry+'/'+$taskOverlap) {
            $taskArtifact=Join-Path $taskFakeGame 'hf1-build'
            $taskGame=$taskFakeGame
            $taskWatch=$taskFakeGame
            if($taskOverlap -ceq 'Equal'){$taskArtifact=$taskFakeGame+'\'}
            if($taskOverlap -ceq 'Ancestor'){
                $taskArtifact=Join-Path $taskOutput ('synthetic-ancestor-'+$taskEntry)
                $taskGame=Join-Path $taskArtifact 'not-created/game'
                $taskWatch=$taskArtifact
            }
            if($taskOverlap -ceq 'ExistingAncestor'){
                $taskArtifact=Join-Path $taskOutput ('synthetic-existing-ancestor-'+$taskEntry)
                $taskGame=Join-Path $taskArtifact 'game'
                [void][IO.Directory]::CreateDirectory($taskGame)
                [IO.File]::WriteAllText((Join-Path $taskGame 'synthetic.txt'),'SYNTHETIC TEST ONLY',[Text.Encoding]::ASCII)
                $taskWatch=$taskArtifact
            }
            if($taskOverlap -ceq 'NormalizedCase'){$taskArtifact=$taskFakeGame.ToUpperInvariant()+'/unused/../hf1-build/';$taskGame=$taskFakeGame+'/.'}
            if($taskOverlap -ceq 'Relative'){$taskArtifact='../synthetic-game/unused/../hf1-build';$taskGame='../synthetic-game/.'}
            $taskExisted=Test-Path -LiteralPath $taskWatch
            $taskBefore=if($taskExisted){@(Get-SourceTree $taskWatch)}else{@()}
            $taskArgs=@('-File',(Join-Path $taskFixture $taskEntryPath),'-GameRoot',$taskGame,'-DependencyRoot',$taskSyntheticDependencies,'-ArtifactRoot',$taskArtifact)
            if($taskEntry -ceq 'Test.SkipBuild'){$taskArgs+='-SkipBuild'}
            $taskNative=Invoke-SourceChild -Name ('game-'+$taskEntry+'-'+$taskOverlap) -WorkingDirectory $taskFixture -Arguments $taskArgs
            Assert ($taskNative.exitCode -eq 1 -and $taskNative.stderr.Contains('ArtifactRootMustBeOutsideGameRoot'))
            Assert ($taskNative.stderr.Contains('Resolve-ArtifactWorkspace') -and $taskNative.stderr.Contains('InvocationInfo.ScriptLineNumber='))
            if($taskExisted){Assert-TreeUnchanged $taskBefore $taskWatch}else{Assert (-not (Test-Path -LiteralPath $taskWatch))}
            Assert-TreeUnchanged $taskGameTree $taskFakeGame
            foreach($taskName in @('workspace','.cache','artifacts','isolation.json')){Assert (-not (Test-Path -LiteralPath (Join-Path $taskArtifact $taskName)))}
            Write-NewJson (Join-Path $taskOutput ('game-'+$taskEntry+'-'+$taskOverlap+'.json')) ([pscustomobject]@{classification='SYNTHETIC TEST ONLY';entry=$taskEntry;case=$taskOverlap;gameRoot=$taskGame;artifactRoot=$taskArtifact;exitCode=$taskNative.exitCode;rejectedBeforeOutputs=$true;protectedTreeUnchanged=$true;watchedRoot=$taskWatch;existedBefore=$taskExisted;treeBefore=@($taskBefore);treeAfter=@(if($taskExisted){Get-SourceTree $taskWatch})})
        }
    }
}
$taskProbe=Join-Path $taskOutput 'workspace-probe.ps1'
[IO.File]::WriteAllText($taskProbe,@'
# SYNTHETIC TEST ONLY: exercise the existing resolver without compiling game references.
param([string]$Root,[string]$ArtifactRoot,[string]$GameRoot,[string]$DependencyRoot,[switch]$Create)
. (Join-Path $Root 'scripts/Common.ps1')
try {
    $context=Resolve-ArtifactWorkspace -ArtifactRoot $ArtifactRoot -GameRoot $GameRoot -DependencyRoot $DependencyRoot -Create:$Create
    Assert-FileSnapshot $context.workspace @($context.inputs)
    $context | ConvertTo-Json -Depth 8
} catch { Write-HfFailure $_ 'SyntheticWorkspaceProbe'; exit 1 }
'@,[Text.Encoding]::ASCII)
foreach($taskBoundary in @('SourceEqual','SourceAncestor','DependencyChild','ReparsePoint')){
    Case ('ExistingArtifactProtection/'+$taskBoundary) {
        $taskArtifact=$taskFixture
        if($taskBoundary -ceq 'SourceAncestor'){$taskArtifact=Join-Path $taskFixture '..'}
        if($taskBoundary -ceq 'DependencyChild'){$taskArtifact=Join-Path $taskSyntheticDependencies 'hf1-build'}
        if($taskBoundary -ceq 'ReparsePoint'){
            $taskJunction=Join-Path $taskOutput 'synthetic-game-junction'
            try { New-Item -ItemType Junction -Path $taskJunction -Target $taskFakeGame -ErrorAction Stop | Out-Null }
            catch {
                if ($_.Exception -isnot [ComponentModel.Win32Exception] -or $_.Exception.NativeErrorCode -notin @(5,1314)) { throw }
                Write-HfFailure $_ 'ExistingArtifactProtection/JunctionPreparation' (Join-Path $taskOutput 'junction-preparation-failure.log')
                $taskJunction += '-symbolic'
                [void][IO.Directory]::CreateSymbolicLink($taskJunction,$taskFakeGame)
            }
            Assert (((Get-Item -LiteralPath $taskJunction -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
            $taskArtifact=Join-Path $taskJunction 'hf1-build'
        }
        $taskArgs=@('-File',$taskProbe,'-Root',$taskFixture,'-ArtifactRoot',$taskArtifact,'-DependencyRoot',$taskSyntheticDependencies,'-Create')
        if($taskBoundary -notlike 'Source*'){$taskArgs+=@('-GameRoot',$taskFakeGame)}
        $taskNative=Invoke-SourceChild -Name ('existing-protection-'+$taskBoundary) -WorkingDirectory $taskFixture -Arguments $taskArgs
        $taskReason=if($taskBoundary -like 'Source*'){'ArtifactRootMustBeOutsideSourceRoot'}elseif($taskBoundary -ceq 'DependencyChild'){'DependencyRootMustBeIndependentAndReadOnly'}else{'Assert-ArtifactPath'}
        Assert ($taskNative.exitCode -eq 1 -and $taskNative.stderr.Contains($taskReason))
        Assert (-not (Test-Path -LiteralPath (Join-Path $taskArtifact 'isolation.json')))
        Assert (@(Get-ChildItem -LiteralPath $taskSyntheticDependencies -Force).Count -eq 0)
        Assert-TreeUnchanged $taskGameTree $taskFakeGame
    }
}
foreach($taskSuffix in @('artifact-external','synthetic-game-build','synthetic')){
    Case ('ArtifactExternalAndReuse/'+$taskSuffix) {
        $taskArtifact=Join-Path $taskOutput $taskSuffix
        $taskArgs=@('-File',$taskProbe,'-Root',$taskFixture,'-ArtifactRoot',$taskArtifact,'-DependencyRoot',$taskSyntheticDependencies)
        $taskNative=Invoke-SourceChild -Name ($taskSuffix+'-create') -WorkingDirectory $taskFixture -Arguments ($taskArgs+@('-GameRoot',$taskFakeGame,'-Create'))
        Assert ($taskNative.exitCode -eq 0 -and (Test-Path -LiteralPath (Join-Path $taskArtifact 'isolation.json')))
        $taskBefore=@(Get-SourceTree $taskArtifact)
        $taskNative=Invoke-SourceChild -Name ($taskSuffix+'-read-without-game') -WorkingDirectory $taskFixture -Arguments $taskArgs
        Assert ($taskNative.exitCode -eq 0)
        $taskNative=Invoke-SourceChild -Name ($taskSuffix+'-isolated-reuse') -WorkingDirectory $taskFixture -Arguments @('-File',$taskProbe,'-Root',(Join-Path $taskArtifact 'workspace'),'-ArtifactRoot',$taskArtifact,'-GameRoot',$taskFakeGame,'-Create')
        Assert ($taskNative.exitCode -eq 0)
        Assert-TreeUnchanged $taskBefore $taskArtifact
        Assert-TreeUnchanged $taskGameTree $taskFakeGame
    }
}
foreach($taskEntry in @('Build','Test')){
    Case ('LegalExternalArtifactReachesOwnedStep/'+$taskEntry) {
        $taskEntryPath=$taskEntry+'.ps1'
        $taskArtifact=Join-Path $taskOutput ('legal-entry-'+$taskEntry)
        $taskArgs=@('-File',(Join-Path $taskFixture $taskEntryPath),'-GameRoot',$taskFakeGame,'-DependencyRoot',$taskSyntheticDependencies,'-ArtifactRoot',$taskArtifact)
        $taskNative=Invoke-SourceChild -Name ('legal-entry-'+$taskEntry) -WorkingDirectory $taskFixture -Arguments $taskArgs
        Assert ($taskNative.exitCode -eq 1 -and $taskNative.stderr.Contains('HF1TW.PowerShell.Failure') -and -not $taskNative.stderr.Contains('ArtifactRootMustBeOutsideGameRoot'))
        Assert (Test-Path -LiteralPath (Join-Path $taskArtifact 'isolation.json'))
        $taskStep='build'
        Assert (Test-Path -LiteralPath (Join-Path $taskArtifact ('workspace/artifacts/'+$taskStep+'.claim.json')))
        Assert (-not (Test-Path -LiteralPath (Join-Path $taskArtifact 'workspace/artifacts/build-result.json')))
        Assert-TreeUnchanged $taskGameTree $taskFakeGame
    }
}
Case 'TestSkipBuildReusesExistingWorkspace' {
    $taskArtifact=Join-Path $taskOutput 'artifact-external'
    $taskMarkerSha=Get-Sha256 (Join-Path $taskArtifact 'isolation.json')
    $taskNative=Invoke-SourceChild -Name 'test-skip-build' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'Test.ps1'),'-GameRoot',$taskFakeGame,'-ArtifactRoot',$taskArtifact,'-SkipBuild')
    Assert ($taskNative.exitCode -eq 1 -and $taskNative.stderr.Contains('HF1TW.PowerShell.Failure'))
    Assert ((Get-Sha256 (Join-Path $taskArtifact 'isolation.json')) -ceq $taskMarkerSha)
    Assert (Test-Path -LiteralPath (Join-Path $taskArtifact 'workspace/artifacts/test.claim.json'))
    Assert (-not (Test-Path -LiteralPath (Join-Path $taskArtifact 'workspace/artifacts/build.claim.json')))
    Assert-TreeUnchanged $taskGameTree $taskFakeGame
}
if($ArtifactBoundaryOnly){Complete-SourceCleanlinessTest;return}
# Read-only installation observations require a real-shaped Steam manifest and
# protected files. All bodies here are inert synthetic bytes in the test's own tree.
$diagnosticLibrary=Join-Path $taskOutput 'diagnostic-library/steamapps'
$diagnosticGame=Join-Path $diagnosticLibrary 'common/SyntheticGame'
foreach($relative in @('HouseFlipper.exe','HouseFlipper_Data/resources.assets','HouseFlipper_Data/Managed/Assembly-CSharp.dll','HouseFlipper_Data/Managed/Assembly-CSharp-firstpass.dll','BepInEx/LogOutput.log')) {
    $file=Join-Path $diagnosticGame $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    [IO.File]::WriteAllText($file,$taskLogText,[Text.Encoding]::ASCII)
}
[IO.File]::WriteAllText((Join-Path $diagnosticLibrary 'appmanifest_613100.acf'),'"AppState" { "appid" "613100" "installdir" "SyntheticGame" "StateFlags" "4" "buildid" "1" "TargetBuildID" "0" }')
Case 'DiagnosticSourceOutputRejectedBeforeSnapshot' {
    $taskNative=Invoke-SourceChild -Name 'diagnose-source' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'scripts/Diagnose.ps1'),'-GameRoot',$diagnosticGame,'-EvidenceDirectory','.')
    Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Contains('DiagnosticEvidenceMustBeOutsideSourceRoot'))
}
Case 'DiagnosticExternalOutputPreservesOriginalBytes' {
    $taskEvidence=Join-Path $taskOutput 'diagnostic-external'
    [void][IO.Directory]::CreateDirectory($taskEvidence)
    $taskNative=Invoke-SourceChild -Name 'diagnose-external' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'scripts/Diagnose.ps1'),'-GameRoot',$diagnosticGame,'-EvidenceDirectory',$taskEvidence)
    Assert ($taskNative.exitCode -in @(0,2))
    Assert ([IO.File]::ReadAllText((Join-Path $taskEvidence 'LogOutput.original.log')) -ceq $taskLogText)
    Assert (($taskNative.stdout|ConvertFrom-Json).rawLog.originalStatus -ceq 'SnapshotReadbackVerified')
}
Case 'DiagnosticOtherRepositoryOutputRejected' {
    $taskOther=Join-Path $taskOutput 'synthetic-repository'
    [void][IO.Directory]::CreateDirectory((Join-Path $taskOther '.git'))
    $taskNative=Invoke-SourceChild -Name 'diagnose-repository' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'scripts/Diagnose.ps1'),'-GameRoot',$diagnosticGame,'-EvidenceDirectory',$taskOther)
    Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Contains('DiagnosticEvidenceMustBeOutsideRepository'))
    Assert (-not (Test-Path -LiteralPath (Join-Path $taskOther 'LogOutput.original.log')))
}
Case 'DiagnosticGameOutputRejectedBeforeFailureLogging' {
    $before=@(Get-SourceTree $diagnosticGame)
    $native=Invoke-SourceChild -Name 'diagnose-game' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'scripts/Diagnose.ps1'),'-GameRoot',$diagnosticGame,'-EvidenceDirectory',(Join-Path $diagnosticGame 'evidence'))
    Assert ($native.exitCode -ne 0 -and $native.stderr.Contains('DiagnosticEvidenceMustBeOutsideGameRoot'))
    Assert-TreeUnchanged $before $diagnosticGame
}
Case 'RelativeSourceTestRootCannotCreateSourceOutput' {
    $taskNative=Invoke-SourceChild -Name 'relative-test-root' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'tests/SourceSnapshot.Tests.ps1'),'-Root','.','-OutputRoot',(Join-Path $taskFixture 'test-output'))
    Assert ($taskNative.exitCode -ne 0 -and -not (Test-Path -LiteralPath (Join-Path $taskFixture 'test-output')))
}
Case 'MissingDependencyRefusesWithoutSourceFallback' {
    $taskNative=Invoke-SourceChild -Name 'missing-dependency' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'Build.ps1'),'-GameRoot',$taskFakeGame,'-DependencyRoot',(Join-Path $taskOutput 'missing-dependency'),'-ArtifactRoot',(Join-Path $taskOutput 'missing-dependency-build'))
    Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Contains('DependencyRootMustBeIndependentAndReadOnly'))
}
Case 'FailureAfterWorkspaceCreationStaysExternal' {
    $taskFailureRoot=Join-Path $taskOutput 'failed-build'
    $taskNative=Invoke-SourceChild -Name 'failed-build' -WorkingDirectory $taskFixture -Arguments @('-File',(Join-Path $taskFixture 'Build.ps1'),'-GameRoot',$taskFakeGame,'-DependencyRoot',$DependencyRoot,'-ArtifactRoot',$taskFailureRoot)
    Assert ($taskNative.exitCode -ne 0 -and $taskNative.stderr.Contains('HF1TW.PowerShell.Failure') -and $taskNative.stderr.Contains('ScriptLineNumber'))
    Assert (Test-Path -LiteralPath (Join-Path $taskFailureRoot 'workspace/artifacts/build.claim.json'))
    Assert (-not (Test-Path -LiteralPath (Join-Path $taskFailureRoot 'workspace/artifacts/build-result.json')))
}
if($GameRoot){
Case 'InterruptedOwnedBuildLeavesSourceUnchanged' {
    $taskInterrupted=Join-Path $taskOutput 'interrupted-build'
    $taskInfo=[Diagnostics.ProcessStartInfo]::new()
    $taskInfo.FileName=Join-Path $PSHOME 'pwsh.exe'
    $taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
    $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true;$taskInfo.WorkingDirectory=$taskFixture
    foreach($taskArgument in @('-NoProfile','-NonInteractive','-File',(Join-Path $taskFixture 'Build.ps1'),'-GameRoot',$GameRoot,'-DependencyRoot',$DependencyRoot,'-ArtifactRoot',$taskInterrupted)){[void]$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskInfo
    $taskOut=[IO.File]::Open((Join-Path $taskOutput 'interrupted.stdout.log'),[IO.FileMode]::CreateNew)
    $taskErr=[IO.File]::Open((Join-Path $taskOutput 'interrupted.stderr.log'),[IO.FileMode]::CreateNew)
    $taskStarted=$false
    try{
        $taskStarted=$taskProcess.Start();Assert $taskStarted
        $taskOutCopy=$taskProcess.StandardOutput.BaseStream.CopyToAsync($taskOut)
        $taskErrCopy=$taskProcess.StandardError.BaseStream.CopyToAsync($taskErr)
        $taskDeadline=[DateTime]::UtcNow.AddSeconds(30)
        $taskClaim=Join-Path $taskInterrupted 'workspace/artifacts/build.claim.json'
        while(-not $taskProcess.HasExited -and -not (Test-Path -LiteralPath $taskClaim) -and [DateTime]::UtcNow -lt $taskDeadline){Start-Sleep -Milliseconds 25}
        Assert ((Test-Path -LiteralPath $taskClaim) -and -not $taskProcess.HasExited)
        $taskProcess.Kill($true);$taskProcess.WaitForExit()
        [void]$taskOutCopy.GetAwaiter().GetResult();[void]$taskErrCopy.GetAwaiter().GetResult()
        Write-NewJson (Join-Path $taskOutput 'interruption.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY; EXACT TEST-OWNED PROCESS TREE';processId=$taskProcess.Id;exitCode=$taskProcess.ExitCode;buildClaimObserved=$true;forcedTermination=$true;completeDiagnosticDelivery='NOT_ASSERTED';SteamWrites=0;gameLaunches=0})
        Assert ($taskProcess.ExitCode -ne 0)
    }finally{
        if($taskStarted -and -not $taskProcess.HasExited){$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskOut.Dispose();$taskErr.Dispose();$taskProcess.Dispose()
    }
}
}
Complete-SourceCleanlinessTest
