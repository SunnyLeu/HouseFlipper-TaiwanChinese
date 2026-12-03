# Exercise source selection against a portable, deliberately small inventory.
param([string]$Root,[string]$OutputRoot)
if (!$Root -or !$OutputRoot) { throw 'Supply -Root and a fresh external -OutputRoot.' }
$Root=[IO.Path]::GetFullPath($Root)
. (Join-Path $Root 'scripts/Common.ps1')
$taskOutput=[IO.Path]::GetFullPath($OutputRoot)
Assert-ArtifactPath $taskOutput
if($taskOutput -ieq $Root -or $taskOutput.StartsWith($Root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('SourceSnapshotTestOutputMustBeExternal: '+$taskOutput)}
if(Test-Path -LiteralPath $taskOutput){throw ('SourceSnapshotTestOutputExists: '+$taskOutput)}
[void][IO.Directory]::CreateDirectory($taskOutput)
$rows=[Collections.Generic.List[object]]::new()
# Use an unversioned tree. The collection inputs, document and future source
# files deliberately have no manifest or git metadata.
$fixture=Join-Path $taskOutput 'source'
foreach ($folder in @('src/Runtime','src/Runtime/obj','data/translations','docs','notes')) {
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture $folder))
}
foreach ($name in @('Build.ps1','README.md','src/Runtime/Independent.cs','src/Runtime/obj/cache','notes/private.txt','unknown.txt')) {
    [IO.File]::WriteAllText((Join-Path $fixture $name),'SYNTHETIC TEST ONLY')
}
[IO.File]::WriteAllBytes((Join-Path $fixture 'data/translations/sample.json'),[byte[]]::new(1048577))
function Case {
    # Preserve the assertion details and every independent case result.
    param([string]$Name,[scriptblock]$Test)
    try{& $Test;$rows.Add([pscustomobject]@{name=$Name;status='PASS'})}
    catch{Write-HfFailure $_ ('SourceSnapshot/'+$Name);$rows.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}
}
Case 'Portable discovery selects new product files and omits unrelated material' {
    $actual=@(Get-HfSourceFile $fixture)
    $expected=@('Build.ps1','README.md','src/Runtime/Independent.cs','data/translations/sample.json')
    $difference=@(Compare-Object $expected $actual -CaseSensitive)
    if ($difference) { throw ('Incorrect source set: '+($difference | Out-String)) }
}
Case 'Directory links cannot extend the product root' {
    $link=Join-Path $fixture 'src/linked'
    try { [void](New-Item -ItemType Junction -Path $link -Target (Join-Path $fixture 'notes') -ErrorAction Stop) }
    catch {
        if ($_.Exception -isnot [ComponentModel.Win32Exception] -or $_.Exception.NativeErrorCode -notin @(5,1314)) { throw }
        Write-HfFailure $_ 'JunctionCreation' (Join-Path $taskOutput 'junction-creation.log')
        [void][IO.Directory]::CreateSymbolicLink(($link+'-symbolic'),(Join-Path $fixture 'notes'))
    }
    try { [void](Get-HfSourceFile $fixture) }
    catch { if ($_.ScriptStackTrace -like '*Assert-ArtifactPath*') { return }; throw }
    throw "Product discovery followed a directory link: $link"
}
$failed=@($rows|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $taskOutput 'results.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY';total=$rows.Count;passed=$rows.Count-$failed;failed=$failed;results=$rows.ToArray()})
Write-Output ('Source snapshot tests: '+($rows.Count-$failed)+'/'+$rows.Count)
if($failed){exit 1}
