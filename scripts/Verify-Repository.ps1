# Scan maintained sources. For a targeted literal audit the caller may supply
# specific strings; the scan does not need a separate source corpus or its format.
param([Parameter(Mandatory)][string]$OutputPath,[string[]]$ReferenceLiteral=@())
. (Join-Path $PSScriptRoot 'Common.ps1')

function Find-HfSourceFinding {
    # Inspect source bytes before decoding so an ASCII code file with a BOM is
    # detected. Positions refer to UTF-16 offsets in the decoded file text.
    param([string]$RelativePath,[byte[]]$Bytes,[string[]]$Literals)
    $text=[Text.UTF8Encoding]::new($false,$true).GetString($Bytes)
    $isCode=[IO.Path]::GetExtension($RelativePath) -in @('.cs','.ps1','.bat','.py','.csproj','.props','.targets','.html','.cfg')
    if($isCode -and $text -cmatch '[^\x00-\x7f]'){
        [pscustomobject]@{path=$RelativePath;reason='NonAsciiCodeOrBom';offsetUtf16=[regex]::Match($text,'[^\x00-\x7f]').Index}
    }
    $slash=$text.IndexOf([char]0xff0f)
    if($slash -ge 0 -and $RelativePath -notlike 'data/translations/*'){[pscustomobject]@{path=$RelativePath;reason='FullWidthSlash';offsetUtf16=$slash}}
    $secret=[regex]::Match($text,'-----BEGIN [A-Z ]*PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{32,}|AKIA[A-Z0-9]{16}')
    if($secret.Success){[pscustomobject]@{path=$RelativePath;reason='PossibleCredential';offsetUtf16=$secret.Index}}
    foreach($literal in $Literals){
        $quoted='"'+$literal.Replace('\','\\').Replace('"','\"')+'"'
        $offset=0
        while(($offset=$text.IndexOf($quoted,$offset,[StringComparison]::Ordinal)) -ge 0){
            [pscustomobject]@{path=$RelativePath;reason='QuotedReferenceLiteral';offsetUtf16=$offset;literal=$literal}
            $offset+=$quoted.Length
        }
    }
}

# Dot sourcing loads the scanner for local synthetic tests without a report write.
if($MyInvocation.InvocationName -eq '.'){return}
try {
    $output=[IO.Path]::GetFullPath($OutputPath)
    Assert-ArtifactPath $output
    if($output.StartsWith($script:ProjectRoot.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){throw ('RepositoryReportMustBeExternal: '+$output)}
    $candidates=@(Get-HfSourceFile $script:ProjectRoot)
    $literals=@($ReferenceLiteral | Where-Object { $_.Length -gt 0 } | Sort-Object -CaseSensitive -Unique)
    $findings=[Collections.Generic.List[object]]::new()
    $inventory=foreach($relative in $candidates){
        $file=Get-Item -LiteralPath (Join-Path $script:ProjectRoot $relative)
        $bytes=[IO.File]::ReadAllBytes($file.FullName)
        # Raster samples are identified by their bytes. The translation verifier
        # checks the structured snapshot in the product test, including terminology.
        if ($file.Extension -notin @('.png','.jpg','.jpeg')) {
            $applicable = if ($relative -eq 'data/translations/zh-TW.json') { @() } else { $literals }
            foreach ($finding in Find-HfSourceFinding -RelativePath $relative -Bytes $bytes -Literals $applicable) { $findings.Add($finding) }
        }
        if ($relative -cmatch '[^\x00-\x7f]') { $findings.Add([pscustomobject]@{path=$relative;reason='NonAsciiFileName'}) }
        $sha=Get-ByteSha256 $bytes
        [pscustomobject]@{path=$relative;bytes=$file.Length;sha256=$sha}
    }
    $result=[pscustomobject]@{schema='HF1TW.RepositoryCheck/2';observedUtc=[DateTime]::UtcNow.ToString('o');success=($findings.Count -eq 0);inventory=@($inventory);referenceLiteralAudit=if($literals.Count){'REQUESTED'}else{'NOT_REQUESTED'};findings=$findings.ToArray()}
    Write-NewJson $output $result
    Write-Output ('Product source scan: '+$candidates.Count+' files, '+$findings.Count+' findings; full report: '+$output)
    if(-not $result.success){exit 1}
}catch{Write-HfFailure $_ 'Verify-Repository';exit 1}
