# SYNTHETIC TEST ONLY. Exercise findings used by the product source scanner.
param([string]$Root,[string]$OutputRoot)
if (!$Root -or !$OutputRoot) { throw 'Supply -Root and a fresh external -OutputRoot.' }
$Root=[IO.Path]::GetFullPath($Root)
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
. (Join-Path $Root 'scripts/Verify-Repository.ps1') -OutputPath (Join-Path $OutputRoot 'unused.json')
Assert-ArtifactPath $OutputRoot
if($OutputRoot -ieq $Root -or $OutputRoot.StartsWith($Root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('ScannerTestOutputMustBeExternal: '+$OutputRoot)}
if(Test-Path -LiteralPath $OutputRoot){throw ('ScannerTestOutputAlreadyExists: '+$OutputRoot)}
[void][IO.Directory]::CreateDirectory($OutputRoot)
$rows=[Collections.Generic.List[object]]::new()

function Test-Finding {
    # Verify the reason, exact position and filename, including repeated hits.
    param([string]$Name,[string]$Path,[string]$Text,[string[]]$Literals,[string]$Expected,[int[]]$Offsets)
    try{
        $found=@(Find-HfSourceFinding -RelativePath $Path -Bytes ([Text.Encoding]::UTF8.GetBytes($Text)) -Literals $Literals)
        if($found.Count -ne $Offsets.Count){throw ('Expected '+$Offsets.Count+' findings, observed '+($found|ConvertTo-Json -Compress))}
        for($i=0;$i -lt $Offsets.Count;$i++){
            if($found[$i].reason -cne $Expected -or $found[$i].path -cne $Path -or $found[$i].offsetUtf16 -ne $Offsets[$i]){throw ('Unexpected finding: '+($found[$i]|ConvertTo-Json -Compress))}
        }
        $rows.Add([pscustomobject]@{name=$Name;status='PASS'})
    }catch{Write-HfFailure $_ ('RepositoryScanner/'+$Name);$rows.Add([pscustomobject]@{name=$Name;status='FAIL';diagnostic=(Format-HfFailure $_ $Name)})}
}
Test-Finding -Name 'Two quoted occurrences both located' -Path 'src/Example.cs' -Text '"synthetic" "synthetic"' -Literals @('synthetic') -Expected 'QuotedReferenceLiteral' -Offsets @(0,12)
Test-Finding -Name 'Escaped embedded quote' -Path 'tests/example.json' -Text '{"a":"b\"c"}' -Literals @('b"c') -Expected 'QuotedReferenceLiteral' -Offsets @(5)
Test-Finding -Name 'Unquoted substring allowed' -Path 'scripts/Example.ps1' -Text '# synthetic' -Literals @('synthetic') -Expected '' -Offsets @()
Test-Finding -Name 'ASCII check sees leading BOM' -Path 'src/Example.cs' -Text ([string][char]0xfeff+'//') -Literals @() -Expected 'NonAsciiCodeOrBom' -Offsets @(0)
Test-Finding -Name 'Unicode in player resource is allowed' -Path 'data/player/example.json' -Text ([string][char]0x4e2d) -Literals @() -Expected '' -Offsets @()
Test-Finding -Name 'Fullwidth slash in documentation' -Path 'docs/example.md' -Text ('ab'+[char]0xff0f+'cd') -Literals @() -Expected 'FullWidthSlash' -Offsets @(2)
Test-Finding -Name 'Synthetic credential marker' -Path 'config/example.cfg' -Text ('id=AK'+'IA'+('0'*16)) -Literals @() -Expected 'PossibleCredential' -Offsets @(3)
$failed=@($rows|Where-Object status -ceq 'FAIL').Count
Write-NewJson (Join-Path $OutputRoot 'results.json') ([pscustomobject]@{boundary='SYNTHETIC TEST ONLY';total=$rows.Count;passed=$rows.Count-$failed;failed=$failed;results=$rows.ToArray()})
Write-Output ('Repository scanner tests: '+($rows.Count-$failed)+'/'+$rows.Count)
if($failed){exit 1}
