# SYNTHETIC TEST ONLY. Exercises routing, real selected scripts and refused evidence.
param([string]$Root,[string]$OutputRoot,[string]$ReuseFrom,[string]$DependencyRoot,[string]$OnlyCase)
if (!$Root -or !$OutputRoot) { throw 'Supply -Root and a fresh external -OutputRoot.' }
$ErrorActionPreference='Stop'
. (Join-Path $Root 'scripts/Common.ps1')
. (Join-Path $Root 'scripts/TestSelection.ps1')
# The suite deliberately modifies its own failure and drift fixtures.
$Root=[IO.Path]::GetFullPath($Root)
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
if($OutputRoot -ieq $Root -or $OutputRoot.StartsWith($Root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('SelectionTestOutputMustBeExternal: '+$OutputRoot)}
if(Test-Path -LiteralPath $OutputRoot){throw 'SelectionTestOutputExists'}
Assert-ArtifactPath $OutputRoot
[void][IO.Directory]::CreateDirectory((Join-Path $OutputRoot 'commands'))
$rows=[Collections.Generic.List[object]]::new()
# Turn a failed invariant into a diagnostic attached to its selection case.
function Assert([bool]$Value,[string]$Message='SelectiveDispatchAssertion'){if(-not $Value){throw $Message}}
# Apply the optional case filter and preserve an independent raw failure per executed case.
function Case([string]$Name,[scriptblock]$Body){if($OnlyCase -and $Name -notlike $OnlyCase){return};try{& $Body;$rows.Add([pscustomobject]@{name=$Name;status='PASS'})}catch{Write-HfFailure $_ ('SelectionTests/'+$Name) (Join-Path $OutputRoot 'failure-details.log');$rows.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}}
# Read the result from the latest real scheduler run in the specified fixture.
function Latest([string]$Path){$run=Get-ChildItem -LiteralPath $Path -Directory -Filter 'selected-*'|Sort-Object Name|Select-Object -Last 1;return [IO.File]::ReadAllText((Join-Path $run.FullName 'selected-test-result.json'))|ConvertFrom-Json -Depth 30}
# Launch the real selector in a child process. Its original streams are retained.
function Invoke-SelectionTestCli([string]$Source,[string]$Artifacts,[string]$Name,[switch]$Reuse){
    $childArguments=@('-NoProfile','-NonInteractive','-File',(Join-Path $Source 'Test.ps1'),'-TestSet',$Name,'-ArtifactRoot',$Artifacts,'-DependencyRoot',$selectedDependency)
    if($Reuse){$childArguments+='-ReusePassed'}
    if($Name -cin @('FontProduction','Core')){$childArguments+=@('-ReuseFrom',$selectedBuild)}
    return Invoke-HfNative -FilePath (Join-Path $PSHOME 'pwsh.exe') -Arguments $childArguments -EvidenceDirectory (Join-Path $OutputRoot 'commands')
}
$selectedDependency=$DependencyRoot
$selectedBuild=$ReuseFrom
$catalog=Get-HfTestCatalog
$artifacts=Join-Path $OutputRoot 'real-selected'
Case 'Each product suite declares a unique report and an available entry' {
    $reports=@($catalog.Values|ForEach-Object {$_.reports})
    Assert ($reports.Count -gt 0 -and @($reports|Sort-Object -Unique).Count -eq $reports.Count)
    foreach($suite in $catalog.Values){if($suite.script){Assert ([IO.File]::Exists((Join-Path $Root $suite.script))) ('Missing suite script: '+$suite.script)}}
}
Case 'An independent collection has no unrelated dependencies' {
    Assert ((@(Resolve-HfTestPlan @('RepositoryScanner')) -join '|') -ceq 'RepositoryScanner')
}
Case 'Unknown collection is refused and never turns into full mode' {
    $bad=Join-Path $OutputRoot 'unknown'
    $native=Invoke-SelectionTestCli $Root $bad 'NoSuchCollection'
    Assert ($native.exitCode -ne 0 -and -not (Test-Path -LiteralPath $bad))
    $text=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($native.stderrBase64))
    Assert ($text.Contains('UnknownTestSet'))
}
Case 'Real single collection executes with no unrelated reports or full success' {
    $native=Invoke-SelectionTestCli $Root $artifacts 'RepositoryScanner';Assert ($native.exitCode -eq 0)
    $result=Latest $artifacts
    Assert ($result.mode -ceq 'SELECTIVE_NOT_DELIVERY' -and -not $result.fullQualification)
    Assert (@($result.sets|Where-Object status -ceq 'executed').Count -eq 1)
    Assert (@($result.sets|Where-Object status -ceq 'not_run').Count -eq ($catalog.Count-1))
    $entry=@($result.sets|Where-Object name -ceq 'RepositoryScanner')[0]
    Assert ($entry.commands.Count -eq 1 -and $entry.commands[0].exitCode -eq 0)
    Assert (-not (Test-Path -LiteralPath (Join-Path $entry.workspace 'artifacts/tested-files.json')))
    Assert (-not (Test-Path -LiteralPath (Join-Path $entry.workspace 'artifacts/test-result.json')))
    $script:First=$entry
}
Case 'Exact same evidence is reused without starting test commands' {
    $native=Invoke-SelectionTestCli $Root $artifacts 'RepositoryScanner' -Reuse;Assert ($native.exitCode -eq 0)
    $result=Latest $artifacts;$entry=@($result.sets|Where-Object name -ceq 'RepositoryScanner')[0]
    Assert ($entry.status -ceq 'reused' -and $entry.evidenceStatus -ceq 'valid' -and $entry.commands.Count -eq 0)
    Assert ($entry.workspace -ceq $script:First.workspace -and $entry.avoidedExecutionMs -gt 0)
}
Case 'Partial workspace cannot be accepted by existing package qualification' {
    $rejected=$false
    try{Assert-TestedBuild $script:First.workspace}catch{Write-HfFailure $_ 'ExpectedPartialQualificationRefusal' (Join-Path $OutputRoot 'expected-refusals.log');$rejected=$_.Exception.Message -ceq 'PartialTestEvidenceIsNotDeliveryQualification'}
    Assert $rejected
}
Case 'Wrong content identity is refused before source copy' {
    $file=Join-Path $OutputRoot 'identity.bin';[IO.File]::WriteAllBytes($file,[byte[]]@(1,2,3))
    $destination=Join-Path $OutputRoot 'must-not-copy.bin';$rejected=$false
    try{Copy-HfTestFile $file $destination ('0'*64)}catch{Write-HfFailure $_ 'ExpectedSourceDrift' (Join-Path $OutputRoot 'expected-refusals.log');$rejected=$_.Exception.Message -like 'SelectiveInputDrift:*'}
    Assert ($rejected -and -not (Test-Path -LiteralPath $destination))
}
Case 'Changed output is invalidated and only its selected producer reruns' {
    $index=[IO.File]::ReadAllText((Join-Path $artifacts 'selected-index.json'))|ConvertFrom-Json -Depth 30
    $entry=@($index.entries|Where-Object name -ceq 'RepositoryScanner')[0]
    $corruptRoot=Join-Path $OutputRoot 'corrupt-index';$copy=Join-Path $corruptRoot 'corrupt-workspace'
    [void][IO.Directory]::CreateDirectory((Join-Path $copy 'artifacts'))
    foreach($file in @($entry.sourceInputs)+@($entry.binaryInputs)+@($entry.outputs)){Copy-HfTestFile (Join-Path $entry.workspace $file.path) (Join-Path $copy $file.path) $file.sha256}
    [IO.File]::WriteAllText((Join-Path $copy 'artifacts/repository-scanner-test-results.json'),'{"total":17,"passed":0,"failed":17}',[Text.Encoding]::ASCII)
    $entry.workspace=$copy
    Write-NewJson (Join-Path $corruptRoot 'selected-index.json') ([pscustomobject]@{schema=$index.schema;sourceRoot=$index.sourceRoot;entries=@($entry)})
    $native=Invoke-SelectionTestCli $Root $corruptRoot 'RepositoryScanner' -Reuse
    Assert ($native.exitCode -eq 0)
    $result=Latest $corruptRoot;$selected=@($result.sets|Where-Object name -ceq 'RepositoryScanner')[0]
    Assert ($selected.status -ceq 'executed' -and $selected.evidenceStatus -ceq 'invalidated')
    Assert (@($result.sets|Where-Object status -ceq 'not_run').Count -eq ($catalog.Count-1))
}
Case 'A selected script failure retains nested cause and a nonzero code without retry' {
    $source=Join-Path $OutputRoot 'failure-source';[void][IO.Directory]::CreateDirectory($source)
    $suite=$catalog.RepositoryScanner;$candidates=@(Get-HfSourceFile $Root)
    # Materialize the smallest self-contained source for the injected failure.
    # Its own inventory indexes the copied fixture, not the complete product tree.
    $paths=@(Get-HfTestSourcePath $suite $candidates)+@('README.md','Build.ps1','Test.ps1','Package.ps1','Directory.Build.props','global.json','NuGet.Config')
    foreach($relative in @($paths|Sort-Object -Unique)){Copy-HfTestFile (Join-Path $Root $relative) (Join-Path $source $relative) (Get-Sha256 (Join-Path $Root $relative))}
    $scriptPath=Join-Path $source 'tests/RepositoryScanner.Tests.ps1'
    [IO.File]::WriteAllText($scriptPath,"param([string]`$Root,[string]`$OutputRoot)`n. (Join-Path `$Root 'scripts/Common.ps1')`ntry{throw [InvalidOperationException]::new('SYNTHETIC_SELECTED_OUTER',[IO.IOException]::new('SYNTHETIC_SELECTED_ORIGINAL'))}catch{Write-HfFailure `$_ 'SYNTHETIC_SELECTED_FAILURE';exit 7}`n",[Text.Encoding]::ASCII)
    $out=Join-Path $OutputRoot 'failed-selected';$native=Invoke-SelectionTestCli $source $out 'RepositoryScanner'
    Assert ($native.exitCode -ne 0)
    $result=Latest $out;Assert ($result.status -ceq 'FAILED')
    $entry=@($result.sets|Where-Object name -ceq 'RepositoryScanner')[0]
    Assert ($entry.status -ceq 'failed' -and $entry.commands.Count -eq 1 -and $entry.commands[0].exitCode -ne 0)
    Assert (@($result.sets|Where-Object status -ceq 'not_run').Count -eq ($catalog.Count-1))
    $raw=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($native.stderrBase64))
    Assert ($raw.Contains('SYNTHETIC_SELECTED_ORIGINAL') -and $raw.Contains('RepositoryScanner.Tests.ps1'))
}
Case 'Dependency artifact identity participates in a consumer fingerprint' {
    $first=@([pscustomobject]@{name='Producer';fingerprint=('a'*64);outputs=@([pscustomobject]@{path='artifacts/fixture.json';sha256=('b'*64)})})
    $second=@([pscustomobject]@{name='Producer';fingerprint=('a'*64);outputs=@([pscustomobject]@{path='artifacts/fixture.json';sha256=('c'*64)})})
    $a=Get-HfTestFingerprint 'Consumer' @() @() @() ([pscustomobject]@{machine='SYNTHETIC'}) $first
    $b=Get-HfTestFingerprint 'Consumer' @() @() @() ([pscustomobject]@{machine='SYNTHETIC'}) $second
    Assert ($a -cne $b)
}
Case 'Selected index refuses concurrent writers before any worker starts' {
    $locked=Join-Path $OutputRoot 'locked-index';[void][IO.Directory]::CreateDirectory($locked)
    $lease=[IO.File]::Open((Join-Path $locked 'selected-index.lock'),[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try{$native=Invoke-SelectionTestCli $Root $locked 'RepositoryScanner';Assert ($native.exitCode -ne 0 -and @(Get-ChildItem -LiteralPath $locked -Directory).Count -eq 0)}finally{$lease.Dispose()}
}
Case 'Index commit failure is FAILED after otherwise valid reused results' {
    $originalWriter=(Get-Command Write-NewJson).ScriptBlock;$caught=$null
    function Write-NewJson {
        param([string]$Path,[object]$Value)
        if([IO.Path]::GetFileName($Path) -like 'selected-index.*.tmp'){throw [IO.IOException]::new('SYNTHETIC_INDEX_COMMIT_FAILURE')}
        & $originalWriter $Path $Value
    }
    try{Invoke-HfSelectedTest -SourceRoot $Root -ArtifactRoot $artifacts -Requested @('RepositoryScanner') -ReusePassed -DependencyRoot $DependencyRoot|Out-Null}
    catch{$caught=$_;Write-HfFailure $_ 'ExpectedIndexCommitFailure' (Join-Path $OutputRoot 'expected-refusals.log')}
    finally{Set-Item -LiteralPath Function:Write-NewJson -Value $originalWriter}
    $result=Latest $artifacts
    Assert ($null -ne $caught -and $result.status -ceq 'FAILED' -and $result.failure.Contains('SYNTHETIC_INDEX_COMMIT_FAILURE'))
}
Case 'Additional compiled source cannot borrow previously built test binaries' {
    # Copy the exact compilation inputs to a fresh, purposely unversioned source
    # and then introduce one ordinary C# class. Only the fixture is edited.
    $changedSource=Join-Path $OutputRoot 'source-with-new-input'
    $candidates=@(Get-HfSourceFile $Root)
    $compiled=@(Get-HfCompilationPath $catalog.Core.binaries $candidates)
    $selected=@(Get-HfTestSourcePath $catalog.Core $candidates)
    foreach($relative in @($compiled+$selected+@('Build.ps1','Test.ps1','Package.ps1','README.md')|Sort-Object -Unique)){
        $path=Join-Path $Root $relative
        Copy-HfTestFile $path (Join-Path $changedSource $relative) (Get-Sha256 $path)
    }
    $addition=Join-Path $changedSource 'src/HF1TW.Plugin/SyntheticAdditionalSource.cs'
    [IO.File]::WriteAllText($addition,'// SYNTHETIC TEST ONLY: new project input')
    $changedOutput=Join-Path $OutputRoot 'reused-with-new-input'
    $native=Invoke-SelectionTestCli $changedSource $changedOutput 'Core' -Reuse
    Assert ($native.exitCode -ne 0 -and $native.stderr.Contains('SelectedCompilationSetChanged'))
}
Case 'Linked source and embedded resource paths participate in binary validation' {
    $sample=@('src/Shared/ExceptionText.cs','data/workshop-text.json','data/workshop-defaults.json','data/translations/zh-TW.json')
    $forCore=@(Get-HfCompilationPath $catalog.Core.binaries $sample)
    $forFont=@(Get-HfCompilationPath $catalog.FontProduction.binaries $sample)
    Assert ('src/Shared/ExceptionText.cs' -cin $forFont -and 'data/workshop-text.json' -cin $forFont)
    Assert ('data/workshop-defaults.json' -cin $forCore -and 'data/workshop-defaults.json' -cnotin $forFont)
    Assert ('data/translations/zh-TW.json' -cnotin $forCore -and 'data/translations/zh-TW.json' -cnotin $forFont)
}
Case 'Cached workspace binary drift cannot reuse a valid parent build identity' {
    $native=Invoke-SelectionTestCli $Root $artifacts 'FontProduction'
    Assert ($native.exitCode -eq 0)
    $index=[IO.File]::ReadAllText((Join-Path $artifacts 'selected-index.json'))|ConvertFrom-Json -Depth 30
    $entry=@($index.entries|Where-Object name -ceq 'FontProduction')[0]
    $file=Join-Path $entry.workspace 'tests/HF1TW.Font.SyntheticTests/bin/Release/net11.0/HF1TW.Font.SyntheticTests.dll'
    Copy-HfTestFile $file (Join-Path $OutputRoot 'plugin.before-binary-drift.original.dll') (Get-Sha256 $file)
    [IO.File]::WriteAllBytes($file,[Text.Encoding]::ASCII.GetBytes('SYNTHETIC CACHED BINARY DRIFT'))
    $native=Invoke-SelectionTestCli $Root $artifacts 'FontProduction' -Reuse;Assert ($native.exitCode -eq 0)
    $result=Latest $artifacts;$current=@($result.sets|Where-Object name -ceq 'FontProduction')[0]
    Assert ($current.status -ceq 'executed' -and $current.evidenceStatus -ceq 'invalidated' -and $current.workspace -cne $entry.workspace)
}
Case 'Cached workspace source drift cannot reuse unchanged reports' {
    $index=[IO.File]::ReadAllText((Join-Path $artifacts 'selected-index.json'))|ConvertFrom-Json -Depth 30
    $entry=@($index.entries|Where-Object name -ceq 'RepositoryScanner')[0]
    $file=Join-Path $entry.workspace 'scripts/Verify-Repository.ps1'
    Copy-HfTestFile $file (Join-Path $OutputRoot 'diagnostics.before-source-drift.original.ps1') (Get-Sha256 $file)
    [IO.File]::AppendAllText($file,"`n# SYNTHETIC CACHED SOURCE DRIFT`n",[Text.Encoding]::ASCII)
    $native=Invoke-SelectionTestCli $Root $artifacts 'RepositoryScanner' -Reuse;Assert ($native.exitCode -eq 0)
    $result=Latest $artifacts;$current=@($result.sets|Where-Object name -ceq 'RepositoryScanner')[0]
    Assert ($current.status -ceq 'executed' -and $current.evidenceStatus -ceq 'invalidated' -and $current.workspace -cne $entry.workspace)
}
$failed=@($rows|Where-Object status -ceq 'FAIL').Count
if($rows.Count -eq 0){throw 'NoSelectionValidationCasesMatched'}
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{schema='HF1TW.SelectionDispatchTests/1';boundary='SYNTHETIC TEST ONLY; real selected CLI; no full suite or game executed';filter=$OnlyCase;total=$rows.Count;passed=$rows.Count-$failed;failed=$failed;results=@($rows.ToArray());sourceSha256=(Get-Sha256 $PSCommandPath)})
Write-Output ('Selection dispatch tests: '+($rows.Count-$failed)+'/'+$rows.Count)
if($failed){exit 1}
